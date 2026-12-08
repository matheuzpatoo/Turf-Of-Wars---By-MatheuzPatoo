using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using Il2CppScheduleOne.PlayerScripts;
using Random = UnityEngine.Random;

[assembly: MelonInfo(typeof(TurfWars.Battles), "TurfWars - Batalhas Vis�veis", "0.0.8", "MatheuzPatoo")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonAdditionalDependencies("FortifyYourBase.TurfWars")]

namespace TurfWars
{
    public sealed class Battles : MelonMod
    {
        private const float VisibleRange = 90f;
        private const float PendingSeconds = 10f;
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static Battles mod;
        private static Type turf, block, fighter, crews, crewId, info, world, api, gate, map;
        private static MethodInfo near, recruit, navPoint, covered, attack, standDown, hide, despawn, setOwner, notify, colour, crewName, endFight, nearestPlayer, attackPlayer;
        private static FieldInfo blocks, owner, corner, blockName, phase, activeBlock, own, weapon, markers;
        private static PropertyInfo up, gun, go, native, mapRoot, benziesAround;
        private static Battle current;
        private static readonly List<Combatant> aftermath = new List<Combatant>();
        private static float nextAftermath;
        private static object phoneMap;
        private static readonly string[] weapons = {
            "Avatar/Equippables/M1911", "Avatar/Equippables/Revolver", "Avatar/Equippables/PumpShotgun"
        };

        private sealed class Combatant
        {
            internal object Fighter;
            internal Combatant Target;
            internal bool AmmoSet;
            internal Vector3 SpawnPoint, Origin;
            internal Player PlayerTarget;
            internal bool Dead, Retreating;
            internal float NextMove;
        }

        private sealed class Battle
        {
            internal object Block, Defender, Attacker;
            internal Vector3 Corner;
            internal float NextCheck, PendingUntil;
            internal bool Pending;
            internal readonly List<Combatant> Defenders = new List<Combatant>();
            internal readonly List<Combatant> Attackers = new List<Combatant>();
        }

        public override void OnInitializeMelon()
        {
            mod = this;
            try
            {
                Bind();
                Patch(turf, "GangWar", nameof(BeforeGangWar));
                Patch(turf, "StageNearest", nameof(AllowStaging));
                Patch(turf, "ParkIdle", nameof(AllowNormalCombat));
                Patch(turf, "UpdateThreat", nameof(AllowNormalCombat));
                Patch(turf, "Reset", nameof(BeforeReset));
                Patch(crews, "Hide", nameof(AllowHide));
                Patch(turf, "Recruit", nameof(AllowRecruit));
                Patch(map, "Fill", nameof(AfterMap), true);
            }
            catch (Exception ex)
            {
                HarmonyInstance.UnpatchSelf();
                LoggerInstance.Error("Batalhas vis�veis indispon�veis: " + ex.GetBaseException().Message);
            }
        }

        private void Bind()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "FortifyYourBase.TurfWars");
            Type T(string name) => assembly.GetType(name, true);
            turf = T("FortifyTurfWars.Turf");
            block = T("FortifyTurfWars.Block");
            fighter = T("FortifyTurfWars.Fighter");
            crews = T("FortifyTurfWars.Crews");
            crewId = T("FortifyTurfWars.CrewId");
            info = T("FortifyTurfWars.CrewInfo");
            map = T("FortifyTurfWars.TurfMap");
            world = T("FortifyTurfWars.World");
            gate = T("Schedule2.Game.Gate");
            api = T("S2_TW.FybCommon.FortifyApi");
            nearestPlayer = Method(world, "NearestPlayer"); attackPlayer = fighter.GetMethod("Attack", Members, null, new[] { typeof(Player) }, null) ?? throw new MissingMethodException("Fighter.Attack"); endFight = Method(turf, "EndFight"); near = Method(turf, "Near"); recruit = Method(turf, "Recruit"); navPoint = Method(world, "NavPoint"); covered = Method(world, "Covered");
            attack = Method(fighter, "AttackNpc"); standDown = Method(fighter, "StandDown"); hide = Method(crews, "Hide");
            despawn = Method(fighter, "Despawn"); setOwner = Method(turf, "SetOwner"); notify = Method(api, "Notify");
            colour = Method(info, "Colour"); crewName = Method(info, "Title");
            blocks = Field(turf, "Blocks"); owner = Field(block, "Owner"); corner = Field(block, "Corner");
            blockName = Field(block, "Name"); phase = Field(turf, "_phase"); activeBlock = Field(turf, "_block");
            own = Field(fighter, "Own"); weapon = Field(fighter, "Weapon"); markers = Field(map, "_blocks");
            up = Property(fighter, "Up"); gun = Property(fighter, "Gun"); go = Property(fighter, "Go");
            native = Property(fighter, "Native"); mapRoot = Property(map, "Root"); benziesAround = Property(gate, "BenziesAround");
        }

        private static MethodInfo Method(Type type, string name) =>
            type.GetMethod(name, Members) ?? throw new MissingMethodException(type.FullName, name);
        private static FieldInfo Field(Type type, string name) =>
            type.GetField(name, Members) ?? throw new MissingFieldException(type.FullName, name);
        private static PropertyInfo Property(Type type, string name) =>
            type.GetProperty(name, Members) ?? throw new MissingMemberException(type.FullName, name);

        private void Patch(Type type, string target, string patch, bool postfix = false)
        {
            var hook = new HarmonyMethod(Method(typeof(Battles), patch));
            HarmonyInstance.Patch(Method(type, target), prefix: postfix ? null : hook, postfix: postfix ? hook : null);
        }

        private static bool AllowNormalCombat() => current == null || current.Pending;

        private static bool AllowStaging() => AllowNormalCombat() && !aftermath.Any(unit => unit.Retreating && IsUp(unit));
        private static bool AllowHide(object __0) =>
            !aftermath.Any(unit => ReferenceEquals(own.GetValue(unit.Fighter), __0));

        private static bool AllowRecruit(object __0, int __1)
        {
            if (aftermath.Count == 0) return true;
            var roster = Method(crews, "Of").Invoke(null, new[] { __0 }) as Array;
            if (roster == null || __1 < 0 || __1 >= roster.Length) return true;
            return AllowHide(roster.GetValue(__1));
        }
        private static void BeforeReset()
        {
            Cancel();
            var remaining = aftermath.ToArray();
            aftermath.Clear();
            nextAftermath = 0;
            foreach (var unit in remaining) Release(unit);
            phoneMap = null;
        }

        private static bool BeforeGangWar() => StartGangWar(false);

        private static bool StartGangWar(bool test)
        {
            if (current != null) return false;
            string stage = phase.GetValue(null).ToString();
            if (stage != "None" && stage != "Staged") return true;

            try
            {
                var owned = ((IList)blocks.GetValue(null)).Cast<object>()
                    .Where(x => Convert.ToInt32(owner.GetValue(x)) > 0).ToList();
                if (owned.Count < 2) return false;
                object target = test
                    ? owned.OrderBy(x => (float)near.Invoke(null, new[] { corner.GetValue(x) })).First()
                    : owned[Random.Range(0, owned.Count)];


                object defender = owner.GetValue(target);
                var rivals = new[] { "Benzies", "LosRojos", "BlueTide" }
                    .Where(x => x != "Benzies" || (bool)benziesAround.GetValue(null))
                    .Select(x => Enum.Parse(crewId, x)).Where(x => !Equals(x, defender)).ToArray();
                if (rivals.Length == 0) return false;
                var battle = new Battle {
                    Block = target, Defender = defender, Attacker = rivals[Random.Range(0, rivals.Length)],
                    Corner = (Vector3)corner.GetValue(target)
                };
                if ((float)near.Invoke(null, new object[] { battle.Corner }) > VisibleRange)
                {
                    if (!test && !ReferenceEquals(target, activeBlock.GetValue(null)))
                    {
                        battle.Pending = true;
                        battle.PendingUntil = Time.unscaledTime + PendingSeconds;
                        current = battle;
                        ApplyMapColour();
                    }
                    return false;
                }

                BeginCombat(battle);
                ApplyMapColour();
                return false;
            }
            catch (Exception ex)
            {
                Cancel();
                mod.LoggerInstance.Warning("Falha ao iniciar disputa vis�vel: " + ex.GetBaseException().Message);
                return true;
            }
        }

        private static bool BeginCombat(Battle battle)
        {
            string stage = phase.GetValue(null).ToString();
            if (stage != "None" && stage != "Staged") return false;
            if (stage == "Staged") endFight.Invoke(null, new object[] { false });

            current = battle;
            battle.Pending = false;
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 axis = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var occupied = new List<Vector3>();
            Spawn(battle.Defenders, battle.Defender, battle.Corner, -axis, occupied, null);
            Spawn(battle.Attackers, battle.Attacker, battle.Corner, axis, occupied,
                battle.Defenders.Select(unit => unit.SpawnPoint).ToList());
            if (battle.Defenders.Count < 2 || battle.Attackers.Count < 2)
            {
                Cancel();
                return false;
            }
            battle.NextCheck = Time.time;
            return true;
        }

        internal static string JumpToNoon()
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            try
            {
                S1API.GameTime.TimeManager.SetTime(1200);
                return "Hora ajustada para 12:00. A disputa di�ria segue a chance normal.";
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Cheats: " + ex.GetBaseException().Message);
                return "N�o foi poss�vel alterar a hora agora.";
            }
        }

        internal static string TestNearby()
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            if (current != null && !current.Pending) return "J� existe uma batalha acontecendo.";
            if (!CanStartNear()) return "Aproxime-se de um territ�rio rival. � preciso haver pelo menos dois territ�rios de NPCs.";
            if (current == null) StartGangWar(true);
            else if ((float)near.Invoke(null, new object[] { current.Corner }) <= VisibleRange) BeginCombat(current);
            else return "J� h� uma disputa marcada no mapa. Aproxime-se do territ�rio piscando.";
            return current != null && !current.Pending ? "Batalha iniciada. Feche o celular para ver o confronto."
                : "A batalha n�o iniciou. Verifique se h� NPCs dispon�veis e se voc� j� est� em outro confronto.";
        }

        private static string CheckHost()
        {
            if (mod == null || api == null || turf == null || near == null) return "O complemento n�o est� dispon�vel.";
            if ((bool)Property(api, "IsGuest").GetValue(null)) return "S� o anfitri�o pode usar o Cheats.";
            if (!(bool)Property(turf, "Ready").GetValue(null)) return "Carregue um save e aguarde o Turf Wars iniciar.";
            return null;
        }

        private static bool CanStartNear()
        {
            var owned = ((IList)blocks.GetValue(null)).Cast<object>().Where(x => Convert.ToInt32(owner.GetValue(x)) > 0).ToList();
            return owned.Count >= 2 && owned.Any(x => (float)near.Invoke(null, new[] { corner.GetValue(x) }) <= VisibleRange);
        }
        private static void Spawn(List<Combatant> side, object crew, Vector3 centre, Vector3 sideDirection, List<Vector3> occupied, List<Vector3> opposing)
        {
            int count = Random.Range(2, 7);
            int[] slots = { 0, 1, 2, 3, 4, 5 };
            for (int i = slots.Length - 1; i > 0; i--)
            {
                int other = Random.Range(0, i + 1);
                (slots[i], slots[other]) = (slots[other], slots[i]);
            }
            foreach (int slot in slots)
            {
                if (side.Count == count) break;
                if (!TrySpawnPoint(centre, sideDirection, occupied, opposing, out var placement)) break;
                object unit = recruit.Invoke(null, new[] { crew, (object)slot });
                if (unit == null) continue;
                var member = new Combatant { Fighter = unit, SpawnPoint = placement };
                occupied.Add(placement);
                side.Add(member);
                Method(fighter, "WarpTo").Invoke(unit, new object[] { placement });
                Method(fighter, "Show").Invoke(unit, new object[] { true });
                weapon.SetValue(unit, weapons[Random.Range(0, weapons.Length)]);
                Method(fighter, "Arm").Invoke(unit, null);
            }
        }

        private static bool TrySpawnPoint(Vector3 centre, Vector3 side, List<Vector3> occupied,
            List<Vector3> opposing, out Vector3 point)
        {
            Vector3 across = new Vector3(-side.z, 0, side.x);
            for (int i = 0; i < 28; i++)
            {
                Vector3 candidate = centre + side * Random.Range(5f, 16f) + across * Random.Range(-10f, 10f);
                object[] sample = { candidate, 1.1f, Vector3.zero };
                if (!(bool)navPoint.Invoke(null, sample)) continue;
                Vector3 at = (Vector3)sample[2];
                if (Mathf.Abs(at.y - centre.y) > 2.2f || (bool)covered.Invoke(null, new object[] { at }) ||
                    (float)near.Invoke(null, new object[] { at }) < 4f ||
                    occupied.Any(other => (other - at).sqrMagnitude < 4f) ||
                    Physics.OverlapCapsule(at + Vector3.up * 0.45f, at + Vector3.up * 1.55f,
                        0.33f, ~0, QueryTriggerInteraction.Ignore).Any(IsWorldObstacle) ||
                    (opposing != null && !opposing.Any(other => ClearShot(at, other)))) continue;
                point = at;
                return true;
            }
            point = default;
            return false;
        }

        private static bool IsWorldObstacle(Collider collider) =>
            collider != null &&
            collider.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>() == null &&
            collider.GetComponentInParent<Il2CppScheduleOne.PlayerScripts.Player>() == null;

        private static bool ClearShot(Vector3 from, Vector3 to)
        {
            Vector3 start = from + Vector3.up * 1.35f;
            Vector3 end = to + Vector3.up * 1.25f;
            Vector3 offset = end - start;
            float distance = offset.magnitude;
            return distance > 0.25f && !Physics.RaycastAll(start, offset / distance, distance,
                ~0, QueryTriggerInteraction.Ignore).Any(hit => IsWorldObstacle(hit.collider));
        }

        public override void OnUpdate()
        {
            try { UpdateAftermath(); }
            catch (Exception ex) { LoggerInstance.Warning("Falha na retirada: " + ex.GetBaseException().Message); }
            var battle = current;
            if (battle == null) return;
            try
            {
                ApplyMapColour();
                if (battle.Pending)
                {
                    if (!Equals(owner.GetValue(battle.Block), battle.Defender)) Cancel();
                    else if (Time.unscaledTime >= battle.PendingUntil)
                    {
                        Cancel();
                        Claim(battle);
                    }
                    else if ((float)near.Invoke(null, new object[] { battle.Corner }) <= VisibleRange &&
                        (phase.GetValue(null).ToString() == "None" || phase.GetValue(null).ToString() == "Staged"))
                    {
                        BeginCombat(battle);
                    }
                    return;
                }
                if (Time.time < battle.NextCheck) return;
                battle.NextCheck = Time.time + 0.5f;
                var defenders = battle.Defenders.Where(IsUp).ToList();
                var attackers = battle.Attackers.Where(IsUp).ToList();
                bool defendersEliminated = battle.Defenders.All(IsDead);
                bool attackersEliminated = battle.Attackers.All(IsDead);
                if (defendersEliminated || attackersEliminated || (defenders.Count == 0 && attackers.Count == 0))
                {
                    Finish(battle);
                    if (defendersEliminated && !attackersEliminated && Equals(owner.GetValue(battle.Block), battle.Defender))
                        Claim(battle);
                    return;
                }
                Direct(defenders, battle.Attackers.Where(unit => !IsDead(unit)).ToList());
                Direct(attackers, battle.Defenders.Where(unit => !IsDead(unit)).ToList());
            }
            catch (Exception ex)
            {
                Cancel();
                LoggerInstance.Warning("Disputa vis�vel encerrada: " + ex.GetBaseException().Message);
            }
        }

        private static bool IsUp(Combatant unit) => (bool)up.GetValue(unit.Fighter);

        private static Il2CppScheduleOne.NPCs.NPC Native(Combatant unit) => native.GetValue(unit.Fighter) as Il2CppScheduleOne.NPCs.NPC;
        private static bool IsDead(Combatant unit)
        {
            var npc = Native(unit);
            unit.Dead |= npc != null && npc.Health != null && npc.Health.IsDead;
            return unit.Dead;
        }

        private static bool Move(Combatant unit, Vector3 destination, bool fighting)
        {
            var npc = Native(unit);
            if (npc == null || npc.Movement == null) return false;
            object[] args = {destination, 3f, Vector3.zero};
            if (!(bool)navPoint.Invoke(null, args)) return false;
            var point = (Vector3)args[2];
            if (fighting && npc.Behaviour?.CombatBehaviour != null)
                npc.Behaviour.CombatBehaviour.SetDestination(point, false, 1.4f);
            else
            {
                npc.Movement.SetAgentSpeed(npc.Movement.DefaultWalkSpeed * 1.65f);
                npc.Movement.SetDestination(point);
            }
            return true;
        }

        private static bool DetectPlayer(Combatant unit, Vector3 position, float range)
        {
            var player = nearestPlayer.Invoke(null, new object[] {position}) as Player;
            if (player == null || player.Health == null || !player.Health.IsAlive ||
                (player.transform.position - position).sqrMagnitude > range * range ||
                !ClearShot(position, player.transform.position)) return false;
            if (unit.PlayerTarget == null || unit.PlayerTarget != player)
                attackPlayer.Invoke(unit.Fighter, new object[] {player});
            unit.Target = null;
            unit.PlayerTarget = player;
            return true;
        }

        private static void Direct(List<Combatant> side, List<Combatant> enemies)
        {
            var allies = side.Where(x => go.GetValue(x.Fighter) is GameObject actor && actor != null).ToList();
            var targets = enemies.Select(x => (Unit: x, Body: go.GetValue(x.Fighter) as GameObject))
                .Where(x => x.Body != null).ToList();
            if (allies.Count == 0 || targets.Count == 0) return;
            Vector3 centre = Vector3.zero;
            foreach (var ally in allies) centre += ((GameObject)go.GetValue(ally.Fighter)).transform.position;
            centre /= allies.Count;
            targets = targets.OrderBy(x => !IsUp(x.Unit)).ThenBy(x => (x.Body.transform.position - centre).sqrMagnitude).ToList();

            for (int i = 0; i < allies.Count; i++)
            {
                var unit = allies[i];
                var position = ((GameObject)go.GetValue(unit.Fighter)).transform.position;
                var firearm = gun.GetValue(unit.Fighter) as Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon;
                if (!unit.AmmoSet && firearm != null)
                {
                    int capacity = Mathf.Max(1, firearm.MagazineSize);
                    firearm.currentAmmo = Random.Range(Mathf.Max(1, capacity / 2), capacity + 1);
                    firearm.HitChance_MinRange = 0.78f;
                    firearm.HitChance_MaxRange = 0.48f;
                    firearm.CanShootWhileMoving = true;
                    unit.AmmoSet = true;
                }
                if (DetectPlayer(unit, position, 9f)) continue;
                var target = targets.FirstOrDefault(x => ClearShot(position, x.Body.transform.position));
                bool visible = target.Unit != null;
                if (visible)
                {
                    if (unit.Target != target.Unit || unit.PlayerTarget != null)
                        attack.Invoke(unit.Fighter, new[] {target.Unit.Fighter});
                    unit.Target = target.Unit;
                    unit.PlayerTarget = null;
                    if (!IsUp(target.Unit) && firearm != null && firearm.CanShoot() &&
                        (target.Body.transform.position - position).sqrMagnitude <= 80f)
                    {
                        var health = Native(target.Unit)?.Health;
                        if (health != null && !health.IsDead)
                        {
                            firearm.Shoot(target.Body.transform.position + Vector3.up * 0.35f);
                            health.TakeDamage(Mathf.Max(1f, firearm.Damage), true);
                        }
                    }
                }
                else
                {
                    if (unit.Target != null || unit.PlayerTarget != null) standDown.Invoke(unit.Fighter, null);
                    unit.Target = null;
                    unit.PlayerTarget = null;
                }
                if (Time.time < unit.NextMove) continue;
                unit.NextMove = Time.time + Random.Range(2.2f, 4f);
                var focus = targets[0];
                Vector3 forward = focus.Body.transform.position - centre;
                forward.y = 0;
                if (forward.sqrMagnitude < 1f) continue;
                forward.Normalize();
                float offset = i == 0 ? 0f : (i % 2 == 0 ? -1f : 1f) * Mathf.Min(9f, 3f + i * 1.4f);
                Vector3 flank = Vector3.Cross(Vector3.up, forward) * offset;
                Vector3 destination = focus.Body.transform.position - forward * (IsUp(focus.Unit) ? 9f : 3f) + flank;
                if ((position - centre).sqrMagnitude > 225f) destination = centre + forward * 3f + flank * 0.4f;
                Move(unit, destination, visible);
            }
        }

        private static void Finish(Battle battle)
        {
            current = null;
            foreach (var unit in battle.Attackers.Concat(battle.Defenders))
            {
                standDown.Invoke(unit.Fighter, null);
                unit.Target = null;
                unit.PlayerTarget = null;
                unit.NextMove = 0;
                unit.Retreating = IsUp(unit);
                unit.Origin = battle.Corner;
                aftermath.Add(unit);
            }
        }

        private static void UpdateAftermath()
        {
            if (aftermath.Count == 0 || Time.time < nextAftermath) return;
            nextAftermath = Time.time + 0.5f;
            for (int i = aftermath.Count - 1; i >= 0; i--)
            {
                var unit = aftermath[i];
                if (!(go.GetValue(unit.Fighter) is GameObject body) || body == null ||
                    (float)near.Invoke(null, new object[] {body.transform.position}) > 110f)
                {
                    aftermath.RemoveAt(i);
                    Release(unit);
                    continue;
                }
                if (!unit.Retreating || !IsUp(unit)) continue;
                Vector3 position = body.transform.position;
                if (DetectPlayer(unit, position, 17f)) continue;
                if (unit.PlayerTarget != null)
                {
                    standDown.Invoke(unit.Fighter, null);
                    unit.PlayerTarget = null;
                    unit.NextMove = 0;
                }
                if (Time.time < unit.NextMove) continue;
                unit.NextMove = Time.time + 1.5f;
                Vector3 direction = position - unit.Origin;
                direction.y = 0;
                if (direction.sqrMagnitude < 0.25f) direction = Vector3.right;
                direction.Normalize();
                Vector3 lateral = Vector3.Cross(Vector3.up, direction);
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    float offset = attempt == 0 ? 0f : (attempt % 2 == 0 ? -1f : 1f) * attempt * 5f;
                    if (Move(unit, position + direction * (22f - attempt * 4f) + lateral * offset, false)) break;
                }
            }
        }


        private static void Claim(Battle battle)
        {
            setOwner.Invoke(null, new[] { battle.Block, battle.Attacker });
            var name = crewName.Invoke(null, new[] { battle.Attacker });
            var territory = blockName.GetValue(battle.Block);
            var language = turf.Assembly.GetType("FortifyTurfWars.Localization")?.GetMethod("UseEnglish", Members);
            bool english = language != null && (bool)language.Invoke(null, null);
            notify.Invoke(null, new object[] { english ? "Gang war" : "Guerra de gangues",
                english ? $"{name} took control of {territory}." : $"{name} assumiu o controle de {territory}." });
        }

        private static void Cancel()
        {
            var battle = current;
            current = null;
            if (battle == null) return;
            foreach (var unit in battle.Attackers.Concat(battle.Defenders)) Release(unit);
        }

        private static void Release(Combatant unit)
        {
            try
            {
                standDown.Invoke(unit.Fighter, null);
                var npc = Native(unit);
                if (npc != null && npc.Movement != null)
                {
                    npc.Movement.Stop();
                    npc.Movement.SetAgentSpeed(npc.Movement.DefaultWalkSpeed);
                }
                object owned = own.GetValue(unit.Fighter);
                if (owned == null) despawn.Invoke(unit.Fighter, null);
                else hide.Invoke(null, new[] { owned });
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Falha ao liberar NPC: " + ex.GetBaseException().Message);
            }
        }


        private static void AfterMap(object __instance)
        {
            phoneMap = __instance;
            ApplyMapColour();
        }

        private static void ApplyMapColour()
        {
            if (current == null || phoneMap == null || !(mapRoot.GetValue(phoneMap) is GameObject root) ||
                root == null || !root.activeInHierarchy) return;
            int index = ((IList)blocks.GetValue(null)).IndexOf(current.Block);
            var pins = (IList)markers.GetValue(phoneMap);
            if (index < 0 || index >= pins.Count) return;
            var pin = ((Image, Image, Text, Image, Text))pins[index];
            if (pin.Item1 == null || pin.Item2 == null) return;
            object crew = (int)(Time.unscaledTime * 2f) % 2 == 0 ? current.Defender : current.Attacker;
            var c = (Color)colour.Invoke(null, new[] { crew });
            pin.Item1.color = new Color(c.r, c.g, c.b, 0.38f);
            pin.Item2.color = new Color(c.r, c.g, c.b, 1f);
        }
    }
}


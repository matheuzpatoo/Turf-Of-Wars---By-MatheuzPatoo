using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

[assembly: MelonInfo(typeof(TurfWars.Battles), "TurfWars - Batalhas Vis�veis", "0.0.7", "MatheuzPatoo")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonAdditionalDependencies("FortifyYourBase.TurfWars")]

namespace TurfWars
{
    public sealed class Battles : MelonMod
    {
        private const float VisibleRange = 90f;
        private const float BattleSeconds = 60f;
        private const float PendingSeconds = 10f;
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static Battles mod;
        private static Type turf, block, fighter, crews, crewId, info, world, api, gate, map;
        private static MethodInfo near, recruit, navPoint, covered, attack, standDown, hide, despawn, setOwner, notify, colour, crewName, endFight;
        private static FieldInfo blocks, owner, corner, blockName, phase, activeBlock, own, weapon, markers;
        private static PropertyInfo up, gun, go, native, mapRoot, benziesAround;
        private static Battle current;
        private static object phoneMap;
        private static readonly string[] weapons = {
            "Avatar/Equippables/M1911", "Avatar/Equippables/Revolver", "Avatar/Equippables/PumpShotgun"
        };

        private sealed class Combatant
        {
            internal object Fighter;
            internal Combatant Target;
            internal bool AmmoSet;
            internal Vector3 SpawnPoint;
        }

        private sealed class Battle
        {
            internal object Block, Defender, Attacker;
            internal Vector3 Corner;
            internal float Deadline, NextCheck, PendingUntil;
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
                Patch(turf, "StageNearest", nameof(AllowNormalCombat));
                Patch(turf, "ParkIdle", nameof(AllowNormalCombat));
                Patch(turf, "UpdateThreat", nameof(AllowNormalCombat));
                Patch(turf, "Reset", nameof(BeforeReset));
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
            endFight = Method(turf, "EndFight"); near = Method(turf, "Near"); recruit = Method(turf, "Recruit"); navPoint = Method(world, "NavPoint"); covered = Method(world, "Covered");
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

        private static void BeforeReset()
        {
            Cancel();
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
            battle.Deadline = Time.time + BattleSeconds;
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
                if (defendersEliminated || attackersEliminated || Time.time >= battle.Deadline)
                {
                    Cancel();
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

        private static bool IsDead(Combatant unit)
        {
            var npc = native.GetValue(unit.Fighter) as Il2CppScheduleOne.NPCs.NPC;
            return npc != null && npc.Health != null && npc.Health.IsDead;
        }

        private static void Direct(List<Combatant> side, List<Combatant> enemies)
        {
            if (enemies.Count == 0) return;
            foreach (var unit in side)
            {
                if (go.GetValue(unit.Fighter) is GameObject body && body != null)
                {
                    if (!unit.AmmoSet && gun.GetValue(unit.Fighter) is Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon firearm && firearm != null)
                    {
                        int capacity = Mathf.Max(1, firearm.MagazineSize);
                        firearm.currentAmmo = Random.Range(Mathf.Max(1, capacity / 2), capacity + 1);
                        unit.AmmoSet = true;
                    }
                    bool Visible(Combatant candidate) =>
                        go.GetValue(candidate.Fighter) is GameObject target && target != null &&
                        ClearShot(body.transform.position, target.transform.position);
                    if (unit.Target != null && enemies.Contains(unit.Target) && Visible(unit.Target)) continue;
                    var visible = enemies.Where(Visible).ToList();
                    if (visible.Count == 0)
                    {
                        if (unit.Target != null) standDown.Invoke(unit.Fighter, null);
                        unit.Target = null;
                        continue;
                    }
                    unit.Target = visible[Random.Range(0, visible.Count)];
                    attack.Invoke(unit.Fighter, new[] { unit.Target.Fighter });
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
            foreach (var unit in battle.Attackers.Concat(battle.Defenders))
            {
                try
                {
                    standDown.Invoke(unit.Fighter, null);
                    object npc = own.GetValue(unit.Fighter);
                    if (npc == null) despawn.Invoke(unit.Fighter, null);
                    else hide.Invoke(null, new[] { npc });
                }
                catch (Exception ex)
                {
                    mod.LoggerInstance.Warning("Falha ao liberar NPC da disputa: " + ex.GetBaseException().Message);
                }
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


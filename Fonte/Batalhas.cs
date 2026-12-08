using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.AI;
using Il2CppScheduleOne.Combat;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.Police;
using Random = UnityEngine.Random;

[assembly: MelonInfo(typeof(TurfWars.Battles), "TurfWars - Batalhas Visíveis", "0.0.23", "MatheuzPatoo")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonAdditionalDependencies("FortifyYourBase.TurfWars")]

namespace TurfWars
{
    public sealed class Battles : MelonMod
    {
        private const float VisibleRange = 90f;
        private const float PendingSeconds = 10f;
        private const int PoliceOwner = 4;
        private static readonly List<GameObject> drops = new List<GameObject>();
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static Battles mod;
        private static Type turf, block, fighter, crews, crewId, info, world, api, gate, map;
        private static MethodInfo near, recruit, navPoint, covered, attack, standDown, hide, despawn, setOwner, notify, colour, crewName, endFight, nearestPlayer, attackPlayer, attackObject, copsTick, copsRelease, copsEngage, copsReleaseOfficer;
        private static FieldInfo blocks, owner, corner, blockName, phase, activeBlock, own, weapon, markers, copsBusy;
        private static PropertyInfo up, gun, go, native, mapRoot, benziesAround;
        private static Battle current, retreat;
        private static bool ready;
        private static float nextUpdateWarning;
        private static readonly List<Combatant> aftermath = new List<Combatant>();
        private static readonly Dictionary<IntPtr, PoliceOfficer> testPolice = new Dictionary<IntPtr, PoliceOfficer>();
        private static float nextAftermath, nextPursuit, nextDistanceCleanup, nextExteriorCheck;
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
            internal float NextMove, RemoveAfter, FollowSince = -1f, NextEngage, LastShotAt, NextArm;
            internal int LastAmmo = -1;
            internal Battle Encounter;
            internal IntPtr HealthPointer, PoliceTarget;
            internal Vector3 LastPosition, LastOutside, BlockedDestination;
            internal bool NeedsDetour;
            internal float DetourUntil;
        }

        private sealed class Battle
        {
            internal object Block, Defender, Attacker, Winner;
            internal Vector3 Corner;
            internal float NextCheck, PendingUntil, PreviousHealth = -1f, LastProgress;
            internal readonly Dictionary<IntPtr, PoliceOfficer> Police = new Dictionary<IntPtr, PoliceOfficer>();
            internal readonly Dictionary<IntPtr, Combatant> PursuitTargets = new Dictionary<IntPtr, Combatant>();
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
                Patch(crews, "Park", nameof(AllowHide));
                Patch(turf, "Recruit", nameof(AllowRecruit));
                Patch(fighter, "Show", nameof(AllowFighterHide));
                Patch(fighter, "Despawn", nameof(AllowDespawn));
                Patch(map, "Fill", nameof(AfterMap), true);
                Patch(typeof(CombatBehaviour), "ClearWeapon", nameof(KeepCombatWeapon));
                Patch(typeof(CombatBehaviour), "SetWeaponRaised", nameof(KeepWeaponRaised));
                Patch(typeof(CombatBehaviour), "SetDestination", nameof(LimitNativeDestination),
                    arguments: new[] { typeof(Vector3), typeof(bool), typeof(float) });
                Patch(typeof(NPC), "SetVisible", nameof(AllowNativeHide),
                    arguments: new[] { typeof(bool), typeof(bool) });
                Patch(typeof(Il2CppScheduleOne.Cartel.CartelGoon), "Despawn", nameof(AllowGoonDespawn),
                    arguments: Type.EmptyTypes);
                foreach (var destination in typeof(NPCMovement).GetMethods(Members).Where(method =>
                    method.Name == "SetDestination" && method.GetParameters().Length > 0))
                {
                    Type argument = destination.GetParameters()[0].ParameterType;
                    string hook = argument == typeof(Vector3) ? nameof(CheckWalkingPoint)
                        : argument == typeof(Transform) ? nameof(CheckWalkingTransform) : nameof(BlockTransitForGangsters);
                    HarmonyInstance.Patch(destination, prefix: new HarmonyMethod(Method(typeof(Battles), hook)));
                }
                Patch(typeof(NPCHealth), "Die", nameof(DeathObserved));
                Patch(info, "Colour", nameof(PoliceColour), true);
                Patch(info, "Name", nameof(PoliceName), true);
                Patch(info, "Title", nameof(PoliceName), true);
                ready = true;
                LoggerInstance.Msg("Proteção de visibilidade das batalhas ativa.");
            }
            catch (Exception ex)
            {
                HarmonyInstance.UnpatchSelf();
                LoggerInstance.Error("Batalhas visíveis indisponíveis: " + ex);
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
            var cops = T("FortifyTurfWars.Cops");
            copsTick = Method(cops, "Tick"); copsRelease = Method(cops, "ReleaseAll"); copsBusy = Field(cops, "Busy"); copsEngage = Method(cops, "Engage"); copsReleaseOfficer = Method(cops, "Release");
            attackObject = Method(fighter, "AttackGo");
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

        private void Patch(Type type, string target, string patch, bool postfix = false, Type[] arguments = null)
        {
            var original = arguments == null ? Method(type, target) :
                type.GetMethod(target, Members, null, arguments, null) ??
                throw new MissingMethodException(type.FullName, target);
            var hook = new HarmonyMethod(Method(typeof(Battles), patch));
            HarmonyInstance.Patch(original, prefix: postfix ? null : hook, postfix: postfix ? hook : null);
        }

        private static bool AllowNormalCombat() => (current == null || current.Pending) && retreat == null;

        private static bool AllowStaging() => AllowNormalCombat() && !aftermath.Any(unit => unit.Retreating && IsUp(unit));
        private static bool AllowHide(object __0)
        {
            if (!(__0 is S1API.Entities.NPC candidate)) return true;
            return !ProtectActor(candidate.gameObject);
        }


        private static bool AllowFighterHide(object __instance, bool __0) =>
            __0 || !ProtectActor(go.GetValue(__instance) as GameObject);

        private static bool AllowDespawn(object __instance) =>
            !ProtectActor(go.GetValue(__instance) as GameObject);

        private static bool AllowNativeHide(NPC __instance, bool __0) =>
            __0 || !ProtectActor(__instance.gameObject);

        private static bool AllowGoonDespawn(Il2CppScheduleOne.Cartel.CartelGoon __instance) =>
            !ProtectActor(__instance.gameObject);

        private static bool ProtectActor(GameObject target) =>
            target != null && (aftermath.Any(unit => target == go.GetValue(unit.Fighter) as GameObject) ||
                current != null && current.Attackers.Concat(current.Defenders)
                    .Any(unit => target == go.GetValue(unit.Fighter) as GameObject));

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
            ResetParticipants();
            RestorePolice(true);
            testPolice.Clear();
            nextDistanceCleanup = 0;
            nextAftermath = 0;
            phoneMap = null;
        }

        private static bool BeforeGangWar() => StartGangWar(false);

        private static bool StartGangWar(bool test)
        {
            if (current != null || retreat != null) return false;
            string stage = phase.GetValue(null).ToString();
            if (stage != "None" && stage != "Staged") return true;

            try
            {
                var owned = ((IList)blocks.GetValue(null)).Cast<object>()
                    .Where(x => Convert.ToInt32(owner.GetValue(x)) is >= 1 and <= 3).ToList();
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
                mod.LoggerInstance.Warning("Falha ao iniciar disputa visível: " + ex.GetBaseException().Message);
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
            int defendersWanted = Random.Range(2, 7), attackersWanted = Random.Range(2, 7);
            var rivals = new[] { battle.Attacker }.Concat(new[] { "Benzies", "LosRojos", "BlueTide" }
                .Where(name => name != "Benzies" || (bool)benziesAround.GetValue(null))
                .Select(name => Enum.Parse(crewId, name)))
                .Where(crew => !Equals(crew, battle.Defender)).Distinct().ToArray();
            foreach (var rival in rivals)
            {
                battle.Attacker = rival;
                var defenders = new List<Vector3>();
                var attackers = new List<Vector3>();
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    float angle = Random.Range(0f, Mathf.PI * 2f);
                    Vector3 axis = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    var occupied = new List<Vector3>();
                    var left = PlanSpawns(defendersWanted, battle.Corner, -axis, occupied);
                    var right = left.Count < 2 ? new List<Vector3>() :
                        PlanSpawns(attackersWanted, battle.Corner, axis, occupied);
                    if (left.Count >= 2 && right.Count >= 2 &&
                        left.Count + right.Count > defenders.Count + attackers.Count)
                    {
                        defenders = left;
                        attackers = right;
                    }
                    if (defenders.Count == defendersWanted && attackers.Count == attackersWanted) break;
                }
                if (defenders.Count < 2 || attackers.Count < 2) break;
                Spawn(battle.Defenders, battle.Defender, defenders);
                Spawn(battle.Attackers, battle.Attacker, attackers);
                if (battle.Defenders.Count >= 2 && battle.Attackers.Count >= 2)
                {
                    battle.NextCheck = Time.time;
                    battle.LastProgress = Time.time;
                    return true;
                }
                Cancel();
                battle.Defenders.Clear();
                battle.Attackers.Clear();
                current = battle;
            }
            Cancel();
            return false;
        }

        private static List<Vector3> PlanSpawns(int count, Vector3 centre, Vector3 direction, List<Vector3> occupied)
        {
            var positions = new List<Vector3>();
            while (positions.Count < count && TrySpawnPoint(centre, direction, occupied, out var point))
            {
                occupied.Add(point);
                positions.Add(point);
            }
            return positions;
        }

        internal static string JumpToNoon()
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            try
            {
                S1API.GameTime.TimeManager.SetTime(1200);
                return "Hora ajustada para 12:00. A disputa diária segue a chance normal.";
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Cheats: " + ex.GetBaseException().Message);
                return "Não foi possível alterar a hora agora.";
            }
        }

        internal static string TestNearby()
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            if (current != null && !current.Pending) return "Já existe uma batalha acontecendo.";
            if (retreat != null) return "Os sobreviventes ainda estão fugindo. Aguarde ou use Encerrar teste.";
            if (!CanStartNear()) return "Aproxime-se de um território rival. É preciso haver pelo menos dois territórios de NPCs.";
            if (current == null) StartGangWar(true);
            else if ((float)near.Invoke(null, new object[] { current.Corner }) <= VisibleRange) BeginCombat(current);
            else return "Já há uma disputa marcada no mapa. Aproxime-se do território piscando.";
            return current != null && !current.Pending
                ? $"Batalha iniciada: {current.Attackers.Count} atacantes e {current.Defenders.Count} defensores."
                : "Não foi possível reunir pelo menos dois membros de cada gangue em pontos externos conectados.";
        }

        private static string CheckHost()
        {
            if (!ready) return "O complemento não está disponível.";
            if ((bool)Property(api, "IsGuest").GetValue(null)) return "Só o anfitrião pode usar o Cheats.";
            if (!(bool)Property(turf, "Ready").GetValue(null)) return "Carregue um save e aguarde o Turf Wars iniciar.";
            return null;
        }

        private static bool CanStartNear()
        {
            var owned = ((IList)blocks.GetValue(null)).Cast<object>().Where(x => Convert.ToInt32(owner.GetValue(x)) is >= 1 and <= 3).ToList();
            return owned.Count >= 2 && owned.Any(x => (float)near.Invoke(null, new[] { corner.GetValue(x) }) <= VisibleRange);
        }
        private static void Spawn(List<Combatant> side, object crew, List<Vector3> positions)
        {
            int[] slots = { 0, 1, 2, 3, 4, 5 };
            for (int i = slots.Length - 1; i > 0; i--)
            {
                int other = Random.Range(0, i + 1);
                (slots[i], slots[other]) = (slots[other], slots[i]);
            }
            foreach (int slot in slots)
            {
                if (side.Count == positions.Count) break;
                var placement = positions[side.Count];
                object unit = recruit.Invoke(null, new[] { crew, (object)slot });
                if (unit == null) continue;
                var member = new Combatant { Fighter = unit, SpawnPoint = placement, LastPosition = placement, LastOutside = placement, LastShotAt = Time.time };
                var health = Native(member)?.Health;
                if (health != null) member.HealthPointer = health.Pointer;
                side.Add(member);
                Method(fighter, "WarpTo").Invoke(unit, new object[] { placement });
                Method(fighter, "Show").Invoke(unit, new object[] { true });
                if (!IsUp(member) || Native(member) == null)
                {
                    side.RemoveAt(side.Count - 1);
                    Release(member);
                    continue;
                }
                string selectedWeapon = weapons[Random.Range(0, weapons.Length)];
                weapon.SetValue(unit, selectedWeapon);
                ReconcileWeaponInventory(member, selectedWeapon);
                ArmParticipant(member);
            }
        }

        private static bool TrySpawnPoint(Vector3 centre, Vector3 side, List<Vector3> occupied,
            out Vector3 point)
        {
            Vector3 across = new Vector3(-side.z, 0, side.x);
            for (int i = 0; i < 48; i++)
            {
                Vector3 candidate = centre + side * Random.Range(3f, 24f) + across * Random.Range(-16f, 16f);
                object[] sample = { candidate, 1.1f, Vector3.zero };
                if (!(bool)navPoint.Invoke(null, sample)) continue;
                Vector3 at = (Vector3)sample[2];
                if (Mathf.Abs(at.y - centre.y) > 2.2f || (bool)covered.Invoke(null, new object[] { at }) ||
                    (float)near.Invoke(null, new object[] { at }) < 4f ||
                    occupied.Any(other => (other - at).sqrMagnitude < 4f) ||
                    Physics.OverlapCapsule(at + Vector3.up * 0.45f, at + Vector3.up * 1.55f,
                        0.33f, ~0, QueryTriggerInteraction.Ignore).Any(IsWorldObstacle) ||
                    (occupied.Count > 0 && !OutsidePath(occupied[0], at, centre))) continue;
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
            if (!ready) return;
            try { UpdateDistanceCleanup(); GuardExterior(); UpdatePolicePursuit(); UpdateAftermath(); ApplyMapColour(); }
            catch (Exception ex) { ReportUpdateError("Falha na retirada", ex); }
            var battle = current;
            if (battle == null) return;
            try
            {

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
                var participants = battle.Defenders.Concat(battle.Attackers).ToArray();
                foreach (var unit in participants)
                {
                    IsDead(unit);
                    KeepParticipantVisible(unit);
                }
                UpdatePolice(battle);
                var defenders = battle.Defenders.Where(IsUp).ToList();
                var attackers = battle.Attackers.Where(IsUp).ToList();
                bool defendersEliminated = battle.Defenders.All(IsDead);
                bool attackersEliminated = battle.Attackers.All(IsDead);
                var police = battle.Police.Values.Where(PoliceUp).ToList();
                var attackerCanTake = defendersEliminated && attackers.Count > 0;
                var policeCanTake = police.Count > 0 && defendersEliminated && attackersEliminated;
                if (policeCanTake || attackerCanTake || attackersEliminated ||
                    (defendersEliminated && attackersEliminated))
                {
                    battle.Winner = policeCanTake ? Enum.ToObject(crewId, PoliceOwner) :
                        attackerCanTake ? battle.Attacker : null;
                    Finish(battle);
                    return;
                }

                float healthTotal = participants.Sum(unit => Native(unit)?.Health?.Health ?? 0f)
                    + police.Sum(cop => cop.Health.Health);
                if (Mathf.Abs(healthTotal - battle.PreviousHealth) >= 0.5f)
                {
                    battle.LastProgress = Time.time;
                    battle.PreviousHealth = healthTotal;
                }
                if (Time.time - battle.LastProgress >= 45f)
                {
                    foreach (var unit in defenders.Concat(attackers))
                    {
                        unit.NextMove = 0;
                        unit.NextEngage = 0;
                    }
                    battle.LastProgress = Time.time;
                }

                Direct(defenders, battle.Attackers.Where(unit => !IsDead(unit)).ToList(), police);
                Direct(attackers, battle.Defenders.Where(unit => !IsDead(unit)).ToList(), police);
            }
            catch (Exception ex)
            {
                ReportUpdateError("Falha ao atualizar a disputa", ex);
            }
        }

        private static void ReportUpdateError(string context, Exception error)
        {
            if (Time.unscaledTime < nextUpdateWarning) return;
            nextUpdateWarning = Time.unscaledTime + 5f;
            mod.LoggerInstance.Warning(context + ": " + error);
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
            var encounter = current;
            bool confined = encounter != null && !encounter.Pending && !unit.Retreating &&
                (encounter.Defenders.Contains(unit) || encounter.Attackers.Contains(unit));
            if (confined) destination = ClampToFight(encounter.Corner, destination);
            object[] args = {destination, 3f, Vector3.zero};
            if (!(bool)navPoint.Invoke(null, args)) return false;
            var point = (Vector3)args[2];
            if (confined && (FlatDistanceSquared(point, encounter.Corner) > CombatRadius * CombatRadius ||
                !OutsidePath(npc.transform.position, point, encounter.Corner))) return false;
            if (!confined && !OutsidePath(npc.transform.position, point, null)) return false;
            if (fighting && npc.Behaviour?.CombatBehaviour != null)
                npc.Behaviour.CombatBehaviour.SetDestination(point, false, 1.4f);
            else
            {
                float speed = Mathf.Max(5.4f, npc.Movement.DefaultWalkSpeed * 2.3f);
                if (npc.Movement.SpeedController != null)
                {
                    npc.Movement.SpeedController.RemoveSpeedControl("TurfWarsSprint");
                    npc.Movement.SpeedController.AddSpeedControl("TurfWarsSprint", speed, 80, SpeedControl.EType.Absolute);
                }
                npc.Movement.SetAgentSpeed(speed);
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

        private static void Direct(List<Combatant> side, List<Combatant> enemies, List<PoliceOfficer> police)
        {
            var allies = side.Where(x => go.GetValue(x.Fighter) is GameObject actor && actor != null).ToList();
            var targets = enemies.Select(x => (Unit: x, Body: go.GetValue(x.Fighter) as GameObject))
                .Where(x => x.Body != null).ToList();
            if (allies.Count == 0) return;
            Vector3 centre = Vector3.zero;
            foreach (var ally in allies) centre += ((GameObject)go.GetValue(ally.Fighter)).transform.position;
            centre /= allies.Count;
            targets = targets.OrderBy(x => !IsUp(x.Unit)).ThenBy(x => (x.Body.transform.position - centre).sqrMagnitude).ToList();

            for (int i = 0; i < allies.Count; i++)
            {
                var unit = allies[i];
                var position = ((GameObject)go.GetValue(unit.Fighter)).transform.position;
                unit.LastPosition = position;
                if (ContinueDetour(unit, position)) continue;
                var firearm = KeepEquipped(unit);
                var encounter = current;
                if (encounter != null && FlatDistanceSquared(position, encounter.Corner) > CombatRadius * CombatRadius)
                {
                    if (Time.time >= unit.NextMove)
                    {
                        unit.NextMove = Time.time + 0.7f;
                        Move(unit, ClampToFight(encounter.Corner, position), false);
                    }
                    continue;
                }
                if (!unit.AmmoSet && firearm != null)
                {
                    int capacity = Mathf.Max(1, firearm.MagazineSize);
                    firearm.currentAmmo = Random.Range(Mathf.Max(1, capacity / 2), capacity + 1);
                    firearm.HitChance_MinRange = 0.86f;
                    firearm.HitChance_MaxRange = 0.55f;
                    firearm.CanShootWhileMoving = true;
                    unit.AmmoSet = true;
                }
                if (KeepDistanceFromPlayer(unit, position, 12f)) continue;
                var officer = police.FirstOrDefault(cop => ClearShot(position, cop.transform.position));
                if (officer != null && (targets.Count == 0 || i % 2 == 0))
                {
                    if (unit.PoliceTarget != officer.Pointer)
                    {
                        unit.Target = null;
                        unit.PlayerTarget = null;
                        unit.PoliceTarget = officer.Pointer;
                        attackObject.Invoke(unit.Fighter, new object[] { officer.gameObject });
                    }
                    continue;
                }
                if (targets.Count == 0) continue;
                unit.PoliceTarget = IntPtr.Zero;
                var target = targets.FirstOrDefault(x => ClearShot(position, x.Body.transform.position));
                bool visible = target.Unit != null;
                if (visible)
                {
                    if (unit.Target != target.Unit || unit.PlayerTarget != null)
                        attack.Invoke(unit.Fighter, new[] {target.Unit.Fighter});
                    KeepFiring(unit, target.Unit, firearm, position, target.Body.transform.position);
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
                unit.NextMove = Time.time + 0.75f;
                var focus = visible ? target : targets[0];
                PursueRival(unit, position, focus.Body.transform.position);
            }
        }

        private static void Finish(Battle battle)
        {
            current = null;
            retreat = battle;
            copsRelease?.Invoke(null, null);
            foreach (var unit in battle.Attackers.Concat(battle.Defenders))
            {
                standDown.Invoke(unit.Fighter, null);
                unit.Target = null;
                unit.PlayerTarget = null;
                unit.NextMove = 0;
                unit.Retreating = IsUp(unit);
                unit.Origin = battle.Corner;
                unit.Encounter = battle;
                unit.RemoveAfter = Time.unscaledTime + 6f;
                aftermath.Add(unit);
            }
        }

        private static void UpdateAftermath()
        {
            if (Time.time < nextAftermath) return;
            nextAftermath = Time.time + 0.5f;
            for (int i = aftermath.Count - 1; i >= 0; i--)
            {
                var unit = aftermath[i];
                if (!(go.GetValue(unit.Fighter) is GameObject body) || body == null ||
                    (Time.unscaledTime >= unit.RemoveAfter && !PoliceInPursuit(unit) &&
                     SpectatorDistance(body.transform.position) > CleanupDistance &&
                     (unit.Retreating && IsUp(unit) || SpectatorDistance(unit.Origin) > CleanupDistance)))
                {
                    aftermath.RemoveAt(i);
                    Release(unit);
                    continue;
                }
                KeepParticipantVisible(unit);
                if (!unit.Retreating) continue;
                if (!IsUp(unit))
                {
                    unit.Retreating = false;
                    continue;
                }
                Vector3 position = body.transform.position;
                if (ContinueDetour(unit, position)) continue;
                KeepEquipped(unit);
                if (KeepDistanceFromPlayer(unit, position, 17f)) continue;
                if (unit.PlayerTarget != null)
                {
                    standDown.Invoke(unit.Fighter, null);
                    unit.PlayerTarget = null;
                    unit.NextMove = 0;
                }
                if (Time.time < unit.NextMove) continue;
                unit.NextMove = Time.time + 1.5f;
                var observer = nearestPlayer.Invoke(null, new object[] {position}) as Player;
                Vector3 direction = position - (observer != null ? observer.transform.position : unit.Origin);
                direction.y = 0;
                if (direction.sqrMagnitude < 0.25f) direction = Vector3.right;
                direction.Normalize();
                Vector3 lateral = Vector3.Cross(Vector3.up, direction);
                for (int attempt = 0; attempt < 9; attempt++)
                {
                    float angle = (attempt % 2 == 0 ? -1f : 1f) * ((attempt + 1) / 2) * 22.5f * Mathf.Deg2Rad;
                    Vector3 route = direction * Mathf.Cos(angle) + lateral * Mathf.Sin(angle);
                    if (Move(unit, position + route * 20f, false) ||
                        Move(unit, position + route * 8f, false)) break;
                }
            }
            if (retreat != null && !aftermath.Any(unit => unit.Encounter == retreat && unit.Retreating && IsUp(unit)))
            {
                var completed = retreat;
                retreat = null;
                if (completed.Winner != null && Equals(owner.GetValue(completed.Block), completed.Defender))
                    Claim(completed, completed.Winner);
                if (phoneMap != null) Method(map, "Fill").Invoke(phoneMap, null);
            }
        }

        private static void KeepParticipantVisible(Combatant unit)
        {
            var npc = Native(unit);
            if (npc == null) return;
            if (npc.Avatar != null)
            {
                npc.Avatar._cullingRange = Mathf.Max(npc.Avatar._cullingRange, 160f);
                npc.Avatar._visibilityRangeSqr = Mathf.Max(npc.Avatar._visibilityRangeSqr, 25600f);
            }
            if (!npc.isVisible)
                npc.SetVisible(true, (bool)Property(api, "IsHost").GetValue(null));
        }

        internal static string ResetTest()
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            Cancel();
            ResetParticipants();
            int revived = RestorePolice(true);
            return $"Teste encerrado. Corpos recolhidos. Policiais restaurados: {revived}.";
        }

        private static float SpectatorDistance(Vector3 position)
        {
            float nearest = float.MaxValue;
            var players = Player.PlayerList;
            if (players != null)
                for (int i = 0; i < players.Count; i++)
                {
                    var player = players[i];
                    if (player != null) nearest = Mathf.Min(nearest, Vector3.Distance(player.transform.position, position));
                }
            var local = Player.Local;
            if (local != null) nearest = Mathf.Min(nearest, Vector3.Distance(local.transform.position, position));
            return nearest == float.MaxValue ? 0f : nearest;
        }

        private const float CleanupDistance = 110f;

        private static bool EncounterOutOfRange(Battle battle)
        {
            if (SpectatorDistance(battle.Corner) <= CleanupDistance) return false;
            foreach (var unit in battle.Defenders.Concat(battle.Attackers))
                if (go.GetValue(unit.Fighter) is GameObject actor && actor != null &&
                    SpectatorDistance(actor.transform.position) <= CleanupDistance) return false;
            return battle.Police.Values.All(cop => cop == null ||
                SpectatorDistance(cop.transform.position) > CleanupDistance);
        }

        private static int RestorePolice(bool all)
        {
            int restored = 0;
            foreach (var entry in testPolice.ToArray())
            {
                var cop = entry.Value;
                if (cop == null || cop.Health == null)
                {
                    testPolice.Remove(entry.Key);
                    continue;
                }
                if (!all && (current != null && current.Police.ContainsKey(entry.Key) ||
                    SpectatorDistance(cop.transform.position) <= CleanupDistance)) continue;
                if (!cop.Health.IsDead && !cop.Health.IsKnockedOut)
                {
                    if (all) testPolice.Remove(entry.Key);
                    continue;
                }

                try
                {
                    copsReleaseOfficer?.Invoke(null, new object[] { cop, false });
                    cop.Health.Revive();
                    cop.Health.RestoreHealth();
                    foreach (var encounter in aftermath.Select(unit => unit.Encounter).Where(encounter => encounter != null).Distinct())
                    {
                        encounter.Police.Remove(entry.Key);
                        encounter.PursuitTargets.Remove(entry.Key);
                    }
                    testPolice.Remove(entry.Key);
                    restored++;
                }
                catch (Exception ex)
                {
                    mod.LoggerInstance.Warning("Falha ao restaurar policial: " + ex.GetBaseException().Message);
                }
            }
            return restored;
        }

        private static void UpdateDistanceCleanup()
        {
            if (Time.unscaledTime < nextDistanceCleanup) return;
            nextDistanceCleanup = Time.unscaledTime + 1f;
            var battle = current;
            if (battle != null && !battle.Pending && EncounterOutOfRange(battle))
            {
                Cancel();
                mod.LoggerInstance.Msg("Disputa recolhida porque todos os jogadores se afastaram.");
            }
            RestorePolice(false);
        }


        private static void DeathObserved(NPCHealth __instance)
        {
            if (__instance == null) return;
            try
            {
                var tracked = current != null && !current.Pending
                    ? current.Attackers.Concat(current.Defenders).Concat(aftermath)
                    : aftermath;
                foreach (var unit in tracked)
                {
                    var health = Native(unit)?.Health;
                    if (unit.HealthPointer != __instance.Pointer && (health == null || health.Pointer != __instance.Pointer)) continue;
                    unit.Dead = true;
                    break;
                }
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Falha ao registrar morte: " + ex.GetBaseException().Message);
            }
        }

        private static void UpdatePolice(Battle battle)
        {
            var combatants = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(fighter));
            foreach (var unit in battle.Attackers.Concat(battle.Defenders).Where(IsUp))
                combatants.Add(unit.Fighter);
            copsTick.Invoke(null, new object[] { combatants });
            foreach (DictionaryEntry entry in (IDictionary)copsBusy.GetValue(null))
            {
                var officer = Field(entry.Value.GetType(), "Cop").GetValue(entry.Value) as PoliceOfficer;
                if (officer == null) continue;
                battle.Police[officer.Pointer] = officer;
                testPolice[officer.Pointer] = officer;
            }
        }

        private static bool PoliceUp(PoliceOfficer cop) =>
            cop != null && cop.Health != null && !cop.Health.IsDead && !cop.Health.IsKnockedOut &&
            cop.gameObject != null && cop.isVisible;

        private static void PoliceColour(object __0, ref Color __result)
        {
            if (Convert.ToInt32(__0) == PoliceOwner) __result = new Color(0.22f, 0.66f, 0.95f);
        }

        private static void PoliceName(object __0, ref string __result)
        {
            if (Convert.ToInt32(__0) == PoliceOwner) __result = English() ? "Police" : "Polícia";
        }

        private static bool English()
        {
            var selector = turf.Assembly.GetType("FortifyTurfWars.Localization")?.GetMethod("UseEnglish", Members);
            return selector != null && (bool)selector.Invoke(null, null);
        }

        private static void Claim(Battle battle, object winner = null)
        {
            winner ??= battle.Attacker;
            setOwner.Invoke(null, new[] { battle.Block, winner });
            var name = crewName.Invoke(null, new[] { winner });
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
            copsRelease?.Invoke(null, null);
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
                    npc.Movement.SpeedController?.RemoveSpeedControl("TurfWarsSprint");
                    npc.Movement.SetAgentSpeed(npc.Movement.DefaultWalkSpeed);
                }
                object owned = own.GetValue(unit.Fighter);
                if (owned == null)
                {
                    Method(fighter, "Show").Invoke(unit.Fighter, new object[] { false });
                    if (npc != null && npc.Health != null)
                    {
                        if (npc.Health.IsDead || npc.Health.IsKnockedOut) npc.Health.Revive();
                        npc.Health.RestoreHealth();
                    }
                    despawn.Invoke(unit.Fighter, null);
                }
                else
                {
                    Method(fighter, "Show").Invoke(unit.Fighter, new object[] { false });
                    if (npc != null && npc.Health != null)
                    {
                        if (npc.Health.IsDead || npc.Health.IsKnockedOut) npc.Health.Revive();
                        npc.Health.RestoreHealth();
                    }
                    hide.Invoke(null, new[] { owned });
                }
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Falha ao liberar NPC: " + ex.GetBaseException().Message);
            }
        }


        private static bool KeepDistanceFromPlayer(Combatant unit, Vector3 position, float range)
        {
            var player = nearestPlayer.Invoke(null, new object[] { position }) as Player;
            bool followed = player != null && player.Health != null && player.Health.IsAlive &&
                (player.transform.position - position).sqrMagnitude <= range * range &&
                ClearShot(position, player.transform.position);
            if (!followed)
            {
                unit.FollowSince = -1f;
                return false;
            }
            if (unit.FollowSince < 0f) unit.FollowSince = Time.time;
            if (Time.time - unit.FollowSince >= 4f) return DetectPlayer(unit, position, range);
            if (Time.time >= unit.NextMove)
            {
                unit.NextMove = Time.time + 0.85f;
                standDown.Invoke(unit.Fighter, null);
                unit.PlayerTarget = null;
                unit.Target = null;
                SprintAway(unit, position, player.transform.position);
            }
            return true;
        }

        private static void SprintAway(Combatant unit, Vector3 position, Vector3 from)
        {
            Vector3 away = position - from;
            away.y = 0f;
            if (away.sqrMagnitude < 0.25f) away = Vector3.right;
            away.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, away);
            foreach (float offset in new[] { 0f, 7f, -7f, 12f, -12f })
                if (Move(unit, position + away * 24f + side * offset, false)) return;
        }

        private static void KeepFiring(Combatant unit, Combatant target,
            Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon firearm, Vector3 from, Vector3 to)
        {
            var actor = Native(unit);
            var rival = Native(target);
            var combat = actor?.Behaviour?.CombatBehaviour;
            if (rival == null || rival.Health == null || rival.Health.IsDead || combat == null) return;
            if ((unit.Target != target || !combat.Active) && Time.time >= unit.NextEngage && rival.NetworkObject != null)
            {
                unit.NextEngage = Time.time + 1.5f;
                if (firearm == null) ArmParticipant(unit);
                combat.SetTargetAndEnable_Server(rival.NetworkObject);
            }
            if (firearm == null) return;
            if (firearm.currentAmmo < unit.LastAmmo) unit.LastShotAt = Time.time;
            unit.LastAmmo = firearm.currentAmmo;
            if (Time.time - unit.LastShotAt >= 4f && firearm.currentAmmo <= 0 && !firearm.isReloading)
            {
                firearm.StartCoroutine(firearm.Reload());
                unit.LastShotAt = Time.time;
                return;
            }
            if (Time.time - unit.LastShotAt < 4f || (to - from).sqrMagnitude > 625f ||
                !ClearShot(from, to) || !firearm.CanShoot()) return;
            firearm.Shoot(to + Vector3.up * (IsUp(target) ? 1.2f : 0.35f));
            unit.LastAmmo = firearm.currentAmmo;
            unit.LastShotAt = Time.time;
            if (!IsUp(target) || Random.value < 0.65f)
                rival.Health.TakeDamage(Mathf.Max(1f, firearm.Damage), true);
        }

        private static bool PoliceInPursuit(Combatant unit) =>
            unit.Encounter != null && unit.Encounter.PursuitTargets.Values.Contains(unit);

        private static void UpdatePolicePursuit()
        {
            if (aftermath.Count == 0 || Time.time < nextPursuit) return;
            nextPursuit = Time.time + 0.65f;
            foreach (var encounter in aftermath.Select(unit => unit.Encounter).Where(x => x != null).Distinct())
            {
                var living = aftermath.Where(unit => unit.Encounter == encounter && unit.Retreating && IsUp(unit))
                    .Select(unit => (Unit: unit, Body: go.GetValue(unit.Fighter) as GameObject)).Where(x => x.Body != null).ToList();
                foreach (var cop in encounter.Police.Values)
                {
                    if (cop == null || cop.Health == null || cop.Health.IsDead || cop.Health.IsKnockedOut)
                    {
                        if (cop != null) encounter.PursuitTargets.Remove(cop.Pointer);
                        continue;
                    }
                    if (living.Count == 0)
                    {
                        if (encounter.PursuitTargets.Remove(cop.Pointer)) copsReleaseOfficer.Invoke(null, new object[] {cop, false});
                        continue;
                    }
                    if (encounter.PursuitTargets.TryGetValue(cop.Pointer, out var existing) &&
                        living.Any(candidate => candidate.Unit == existing) && cop.Behaviour?.CombatBehaviour?.Active == true) continue;
                    var suspect = living.OrderBy(x => (x.Body.transform.position - cop.transform.position).sqrMagnitude).First().Unit;
                    if ((bool)copsEngage.Invoke(null, new[] {(object)cop, suspect.Fighter}))
                        encounter.PursuitTargets[cop.Pointer] = suspect;
                }
            }
        }

        private static void ReleasePursuit(Battle encounter)
        {
            foreach (var cop in encounter.Police.Values)
                if (cop != null && encounter.PursuitTargets.ContainsKey(cop.Pointer))
                    copsReleaseOfficer.Invoke(null, new object[] {cop, false});
            encounter.PursuitTargets.Clear();
        }

        private static void ResetParticipants()
        {
            retreat = null;
            foreach (var encounter in aftermath.Select(unit => unit.Encounter).Where(x => x != null).Distinct())
                ReleasePursuit(encounter);
            var remaining = aftermath.ToArray();
            aftermath.Clear();
            foreach (var unit in remaining) Release(unit);
        }


        private const float CombatRadius = 42f;
        private static Il2CppScheduleOne.NPCs.NPC equipping;

        private static bool IsCombatant(Il2CppScheduleOne.NPCs.NPC npc)
        {
            var battle = current;
            return npc != null && battle != null && !battle.Pending &&
                (battle.Attackers.Any(unit => Native(unit) == npc) || battle.Defenders.Any(unit => Native(unit) == npc));
        }

        private static bool ShouldKeepWeapon(Il2CppScheduleOne.NPCs.NPC npc) =>
            npc != null && npc.Health != null && !npc.Health.IsDead && !npc.Health.IsKnockedOut &&
            (IsCombatant(npc) || aftermath.Any(unit => unit.Retreating && Native(unit) == npc));

        private static bool KeepCombatWeapon(CombatBehaviour __instance)
        {
            var npc = __instance?.Npc;
            return npc == equipping || !ShouldKeepWeapon(npc);
        }

        private static void ArmParticipant(Combatant unit)
        {
            var previous = equipping;
            equipping = Native(unit);
            try { Method(fighter, "Arm").Invoke(unit.Fighter, null); }
            finally { equipping = previous; }
        }

        private static void KeepWeaponRaised(CombatBehaviour __instance, ref bool __0)
        {
            if (ShouldKeepWeapon(__instance?.Npc)) __0 = true;
        }

        private static bool LimitNativeDestination(CombatBehaviour __instance, ref Vector3 __0)
        {
            var npc = __instance?.Npc;
            if (!IsCombatant(npc)) return true;
            var unit = TrackedGangster(npc);
            if (unit.DetourUntil > Time.time) return false;
            var centre = current.Corner;
            var requested = ClampToFight(centre, __0);
            if (!NavMesh.SamplePosition(requested, out var hit, 2f, NavMesh.AllAreas) ||
                FlatDistanceSquared(hit.position, centre) > CombatRadius * CombatRadius ||
                !OutsidePath(npc.transform.position, hit.position, centre)) return QueueDetour(unit, __0);
            __0 = hit.position;
            return true;
        }

        private static float FlatDistanceSquared(Vector3 first, Vector3 second)
        {
            Vector3 offset = first - second;
            return offset.x * offset.x + offset.z * offset.z;
        }

        private static Vector3 ClampToFight(Vector3 centre, Vector3 point)
        {
            Vector3 planar = new Vector3(point.x - centre.x, 0f, point.z - centre.z);
            float limit = CombatRadius - 3f;
            if (planar.sqrMagnitude <= limit * limit) return point;
            Vector3 clipped = centre + planar.normalized * limit;
            clipped.y = point.y;
            return clipped;
        }

        private static Combatant TrackedGangster(Il2CppScheduleOne.NPCs.NPC npc)
        {
            if (npc == null) return null;
            var battle = current;
            if (battle != null && !battle.Pending)
            {
                var active = battle.Attackers.Concat(battle.Defenders).FirstOrDefault(unit => Native(unit) == npc);
                if (active != null) return active;
            }
            return aftermath.FirstOrDefault(unit => unit.Retreating && Native(unit) == npc);
        }

        private static bool CheckWalkingPoint(NPCMovement __instance, ref Vector3 __0)
        {
            var npc = __instance?._npc;
            var unit = TrackedGangster(npc);
            if (unit == null) return true;
            Vector3? centre = unit.Retreating || current == null ? null : current.Corner;
            if (centre.HasValue) __0 = ClampToFight(centre.Value, __0);
            if (!NavMesh.SamplePosition(__0, out var candidate, 1.8f, NavMesh.AllAreas) ||
                !OutsidePath(npc.transform.position, candidate.position, centre)) return QueueDetour(unit, __0);
            __0 = candidate.position;
            return true;
        }

        private static bool CheckWalkingTransform(NPCMovement __instance, Transform __0)
        {
            var npc = __instance?._npc;
            var unit = TrackedGangster(npc);
            if (unit == null) return true;
            Vector3? centre = unit.Retreating || current == null ? null : current.Corner;
            if (__0 == null) return false;
            return OutsidePath(npc.transform.position, __0.position, centre) || QueueDetour(unit, __0.position);
        }

        private static bool BlockTransitForGangsters(NPCMovement __instance) =>
            TrackedGangster(__instance?._npc) == null;

        private static bool Outdoors(Vector3 point) => !(bool)covered.Invoke(null, new object[] {point});

        private static bool OutsidePath(Vector3 from, Vector3 to, Vector3? centre)
        {
            if (!Outdoors(to) || !NavMesh.SamplePosition(from, out var start, 2f, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(to, out var end, 2f, NavMesh.AllAreas) || !Outdoors(end.position)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete || path.corners == null || path.corners.Length == 0)
                return false;

            if (centre.HasValue && FlatDistanceSquared(end.position, centre.Value) > CombatRadius * CombatRadius) return false;
            bool returning = centre.HasValue && FlatDistanceSquared(start.position, centre.Value) > CombatRadius * CombatRadius;
            Vector3 previous = start.position;
            foreach (var cornerPoint in path.corners)
            {
                int count = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(previous, cornerPoint) / 0.85f));
                for (int i = 0; i <= count; i++)
                {
                    var point = Vector3.Lerp(previous, cornerPoint, i / (float)count);
                    if (!Outdoors(point)) return false;
                    if (centre.HasValue && FlatDistanceSquared(point, centre.Value) > CombatRadius * CombatRadius)
                    {
                        if (!returning) return false;
                    }
                    else returning = false;
                }
                previous = cornerPoint;
            }
            return true;
        }

        private static void GuardExterior()
        {
            if (Time.unscaledTime < nextExteriorCheck) return;
            nextExteriorCheck = Time.unscaledTime + 0.2f;
            var battle = current;
            var tracked = battle != null && !battle.Pending
                ? battle.Defenders.Concat(battle.Attackers).Concat(aftermath)
                : aftermath;
            foreach (var unit in tracked)
            {
                if (!IsUp(unit)) continue;
                var npc = Native(unit);
                if (npc == null) continue;
                var position = npc.transform.position;
                if (!npc.isInBuilding && Outdoors(position))
                {
                    unit.LastOutside = position;
                    continue;
                }
                npc.Movement?.Stop();
                standDown.Invoke(unit.Fighter, null);
                unit.Target = null;
                unit.PlayerTarget = null;
                unit.PoliceTarget = IntPtr.Zero;
                var safe = unit.LastOutside;
                if (!Outdoors(safe)) safe = unit.SpawnPoint;
                if (!Outdoors(safe)) continue;
                Method(fighter, "WarpTo").Invoke(unit.Fighter, new object[] { safe });
                Method(fighter, "Show").Invoke(unit.Fighter, new object[] { true });
                KeepEquipped(unit);
                unit.NextMove = 0;
                QueueDetour(unit, position);
            }
        }

        private static void PursueRival(Combatant unit, Vector3 from, Vector3 rival)
        {
            // An obstacle or indoor target may make its exact point invalid. Try the
            // closest reachable outdoor point before sending another path request.
            if (Move(unit, rival, false)) return;
            Vector3 towardUs = from - rival;
            towardUs.y = 0;
            if (towardUs.sqrMagnitude < 0.01f) towardUs = Vector3.right;
            towardUs.Normalize();
            var lateral = Vector3.Cross(Vector3.up, towardUs);
            foreach (float offset in new[] { 1.8f, 3.5f, 6f })
                foreach (Vector3 direction in new[] { towardUs, lateral, -lateral })
                    if (Move(unit, rival + direction * offset, false)) return;
            QueueDetour(unit, rival);
        }

        private static bool QueueDetour(Combatant unit, Vector3 blocked)
        {
            if (unit.DetourUntil <= Time.time && !unit.NeedsDetour)
            {
                unit.NeedsDetour = true;
                unit.BlockedDestination = blocked;
            }
            return false;
        }

        private static bool ContinueDetour(Combatant unit, Vector3 position)
        {
            if (unit.DetourUntil > Time.time) return true;
            if (!unit.NeedsDetour) return false;
            unit.NeedsDetour = false;
            Vector3 away = position - unit.BlockedDestination;
            away.y = 0;
            if (away.sqrMagnitude < 0.25f) away = position - unit.SpawnPoint;
            away.y = 0;
            if (away.sqrMagnitude < 0.25f) away = Vector3.right;
            away.Normalize();
            Vector3 lateral = Vector3.Cross(Vector3.up, away);
            foreach (var direction in new[] { away, (away + lateral).normalized,
                (away - lateral).normalized, lateral, -lateral })
            {
                foreach (float distance in new[] { 11f, 6f })
                {
                    Vector3 candidate = position + direction * distance;
                    if (current != null && !unit.Retreating)
                        candidate = ClampToFight(current.Corner, candidate);
                    if (FlatDistanceSquared(position, candidate) < 9f || !Move(unit, candidate, false)) continue;
                    unit.DetourUntil = Time.time + 2.5f;
                    return true;
                }
            }
            return false;
        }


        private static Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon KeepEquipped(Combatant unit)
        {
            var firearm = gun.GetValue(unit.Fighter) as Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon;
            var npc = Native(unit);
            var combat = npc?.Behaviour?.CombatBehaviour;
            if (firearm == null)
            {
                if (Time.time >= unit.NextArm)
                {
                    unit.NextArm = Time.time + 0.35f;
                    ArmParticipant(unit);
                }
                return gun.GetValue(unit.Fighter) as Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon;
            }
            if (!firearm.IsRaised && combat != null) combat.SetWeaponRaised(true);
            return firearm;
        }

        private static void ReconcileWeaponInventory(Combatant unit, string weaponPath)
        {
            string id = weaponPath.EndsWith("PumpShotgun", StringComparison.Ordinal) ? "pumpshotgun"
                : weaponPath.EndsWith("Revolver", StringComparison.Ordinal) ? "revolver" : "m1911";
            var inventory = Native(unit)?.Inventory;
            if (inventory == null) return;
            var slots = inventory.ItemSlots;
            bool present = false;
            if (slots != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    var slot = slots[i];
                    string carried = slot?.ItemInstance?.Definition?.ID;
                    if (string.Equals(carried, id, StringComparison.OrdinalIgnoreCase))
                    {
                        present = true;
                        continue;
                    }
                    if (string.Equals(carried, "m1911", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(carried, "revolver", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(carried, "pumpshotgun", StringComparison.OrdinalIgnoreCase))
                        slot.ClearStoredInstance(false);
                }
            }
            if (present) return;
            var item = Il2CppScheduleOne.Registry.GetItem(id)?.GetDefaultInstance();
            if (item != null && inventory.CanItemFit(item)) inventory.InsertItem(item);
        }


        private static void AfterMap(object __instance)
        {
            phoneMap = __instance;
            ApplyMapColour();
        }

        private static void ApplyMapColour()
        {
            if (phoneMap == null || !(mapRoot.GetValue(phoneMap) is GameObject root) ||
                root == null || !root.activeInHierarchy) return;
            if (current != null) PaintBattle(current);
            if (retreat != null) PaintBattle(retreat);
        }

        private static void PaintBattle(Battle encounter)
        {
            int index = ((IList)blocks.GetValue(null)).IndexOf(encounter.Block);
            var pins = (IList)markers.GetValue(phoneMap);
            if (index < 0 || index >= pins.Count) return;
            var pin = ((Image, Image, Text, Image, Text))pins[index];
            if (pin.Item1 == null || pin.Item2 == null) return;
            object crew = (int)(Time.unscaledTime * 2f) % 2 == 0 ? encounter.Defender : encounter.Attacker;
            var c = (Color)colour.Invoke(null, new[] { crew });
            pin.Item1.color = new Color(c.r, c.g, c.b, 0.38f);
            pin.Item2.color = new Color(c.r, c.g, c.b, 1f);
        }
    }
}

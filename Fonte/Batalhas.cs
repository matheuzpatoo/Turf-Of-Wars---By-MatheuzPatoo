using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using MelonLoader.Utils;
using System.Reflection;
using System.Runtime.CompilerServices;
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

[assembly: MelonInfo(typeof(TurfWars.Battles), "TurfWars - Complemento de Batalhas", "0.0.38", "MatheuzPatoo")]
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
        private static readonly object traceFileLock = new object();
        private static StreamWriter traceFile;
        private static Type turf, block, fighter, crews, crewId, info, world, api, gate, map;
        private static MethodInfo near, recruit, navPoint, covered, attack, standDown, hide, despawn, setOwner, notify, colour, crewName, endFight, nearestPlayer, attackPlayer, attackObject, copsTick, copsRelease, copsEngage, copsReleaseOfficer;
        private static FieldInfo blocks, owner, corner, blockName, phase, activeBlock, own, weapon, markers, copsBusy;
        private static PropertyInfo up, gun, go, native, mapRoot, benziesAround;
        private static Battle current, retreat;
        private static MethodInfo gameDay, gameMinute;
        private static readonly int[] warHours = { 600, 900, 1260 };
        private static readonly Queue<int> scheduledWars = new Queue<int>();
        private static int scheduleDay = -1, lastGameMinute = -1, scheduledMask;
        private static float nextScheduleCheck, nextScheduleAttempt;
        private static bool ready, initializationPending;
        private static bool waitingForPlayerLogged;
        private static float nextUpdateWarning;
        private static int nextBattleId, nextNpcId;
        private static readonly List<Combatant> aftermath = new List<Combatant>();
        private static readonly Dictionary<IntPtr, PoliceOfficer> testPolice = new Dictionary<IntPtr, PoliceOfficer>();
        private static float nextAftermath, nextPursuit, nextDistanceCleanup, nextExteriorCheck;
        private static object phoneMap;
        private static Battle flashingBattle;
        private static float nextTerritoryLog, flashStarted;
        private static readonly string[] weapons = {
            "Avatar/Equippables/M1911", "Avatar/Equippables/Revolver", "Avatar/Equippables/PumpShotgun"
        };

        private sealed class Combatant
        {
            internal object Fighter;
            internal int Id;
            internal object Crew;
            internal string LastState;
            internal float NextPositionLog;
            internal Combatant Target, PursuitTarget;
            internal Vector3 CombatWaypoint, CombatProgressPosition;
            internal float CombatProgressAt;
            internal bool HasCombatWaypoint;
            internal int CombatPass;
            internal bool AmmoSet;
            internal Vector3 SpawnPoint, Origin;
            internal Player PlayerTarget;
            internal bool Dead, Retreating;
            internal float NextMove, RemoveAfter, FollowSince = -1f, NextEngage, LastShotAt, NextArm;
            internal int LastAmmo = -1;
            internal Battle Encounter;
            internal IntPtr HealthPointer, PoliceTarget;
            internal Vector3 LastPosition, LastOutside;
            internal float RetreatLastProgress, NextBlockedLog;
            internal bool HasRetreatWaypoint;
            internal Vector3 RetreatHeading, RetreatWaypoint, RetreatLastPosition;
            internal Vector3? ExteriorHazard;
            internal readonly Queue<Vector3> RecentRetreatWaypoints = new Queue<Vector3>();
            internal readonly List<Vector3> RetreatTrail = new List<Vector3>();
            internal List<Vector3> SharedEscapeTrail;
            internal int SharedEscapeIndex = -1;
            internal readonly HashSet<List<Vector3>> FinishedEscapeTrails = new HashSet<List<Vector3>>();
        }

        private sealed class Battle
        {
            internal object Block, Defender, Attacker, Winner;
            internal int Id;
            internal float NextSummary;
            internal int LastMapPhase = -1;
            internal Vector3 Corner;
            internal float NextCheck, PendingUntil, PreviousHealth = -1f, LastProgress;
            internal readonly Dictionary<IntPtr, PoliceOfficer> Police = new Dictionary<IntPtr, PoliceOfficer>();
            internal readonly Dictionary<IntPtr, Combatant> PursuitTargets = new Dictionary<IntPtr, Combatant>();
            internal bool Pending;
            internal readonly List<Combatant> Defenders = new List<Combatant>();
            internal readonly List<Combatant> Attackers = new List<Combatant>();
            internal readonly List<List<Vector3>> EscapeTrails = new List<List<Vector3>>();
        }

        public override void OnInitializeMelon()
        {
            mod = this;
            initializationPending = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InitializeBattles()
        {
            initializationPending = false;
            Trace("mod.init.save_loaded", detail: "version=0.0.38");
            try
            {
                Bind();
                Trace("mod.init.managed_hooks");
                InstallManagedHooks();
                Trace("mod.init.native_hooks");
                InstallNativeHooks();
                ready = true;
                LoggerInstance.Msg("Proteção de visibilidade das batalhas ativa.");
            }
            catch (Exception ex)
            {
                HarmonyInstance.UnpatchSelf();
                Trace("mod.init.error", detail: ex.ToString());
                LoggerInstance.Error("Batalhas visíveis indisponíveis: " + ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InstallManagedHooks()
        {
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
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InstallNativeHooks()
        {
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
                Trace("hook.install", detail: $"{destination.DeclaringType.Name}.{destination} -> {hook}");
                HarmonyInstance.Patch(destination, prefix: new HarmonyMethod(Method(typeof(Battles), hook)));
                Trace("hook.ready", detail: $"{destination.DeclaringType.Name}.{destination} -> {hook}");
            }
            Patch(typeof(NPCHealth), "Die", nameof(DeathObserved));
            Patch(typeof(NPCHealth), "TakeDamage", nameof(DamageObserved),
                arguments: new[] { typeof(float), typeof(bool) });
            Patch(typeof(NPCHealth), "KnockOut", nameof(KnockoutObserved), arguments: Type.EmptyTypes);
            Patch(typeof(NPC), "OnDestroy", nameof(DestructionObserved), arguments: Type.EmptyTypes);
            Patch(typeof(Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon),
                "Shoot", nameof(ShotObserved), arguments: new[] { typeof(Vector3) });
            Patch(info, "Colour", nameof(PoliceColour), true);
            Patch(info, "Name", nameof(PoliceName), true);
            Patch(info, "Title", nameof(PoliceName), true);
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
            gameDay = Method(world, "Day");
            gameMinute = Method(world, "Minute");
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
            Trace("hook.install", detail: $"{type.Name}.{original} -> {patch}");
            HarmonyInstance.Patch(original, prefix: postfix ? null : hook, postfix: postfix ? hook : null);
            Trace("hook.ready", detail: $"{type.Name}.{original} -> {patch}");
        }

        private static void Trace(string action, Battle battle = null, Combatant unit = null, string detail = null, bool inferBattle = true)
        {
            if (inferBattle) battle ??= unit?.Encounter ?? current ?? retreat;
            string line = $"[TW-TRACE] t={Time.unscaledTime:F2} event={action} sim_t={Time.time:F2} time_scale={Time.timeScale:F2} " +
                $"battle={battle?.Id.ToString() ?? "-"} npc={unit?.Id.ToString() ?? "-"} {detail}";
            lock (traceFileLock)
            {
                try { traceFile?.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss.fff zzz}] {line}"); }
                catch (IOException ex) { CloseTraceFile(); mod.LoggerInstance.Warning("Falha ao gravar o log TurfWars: " + ex.Message); }
                catch (UnauthorizedAccessException ex) { CloseTraceFile(); mod.LoggerInstance.Warning("Falha ao gravar o log TurfWars: " + ex.Message); }
            }
            mod.LoggerInstance.Msg(line);
        }

        private void OpenTraceFile()
        {
            try
            {
                var directory = Path.Combine(MelonEnvironment.UserDataDirectory, "TurfWars", "Logs");
                Directory.CreateDirectory(directory);
                string sessionName = $"TurfWars-{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}-{Guid.NewGuid():N}.txt";
                string path = Path.Combine(directory, sessionName);
                lock (traceFileLock)
                {
                    traceFile = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                    traceFile.AutoFlush = true;
                }
                LoggerInstance.Msg("Log da sessão TurfWars: " + path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                CloseTraceFile();
                LoggerInstance.Warning("Falha ao abrir o log TurfWars: " + ex.Message);
            }
        }

        private static void CloseTraceFile()
        {
            lock (traceFileLock)
            {
                var writer = traceFile;
                traceFile = null;
                try { writer?.Dispose(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        public override void OnDeinitializeMelon()
        {
            Trace("mod.shutdown");
            CloseTraceFile();
        }

        private static string Point(Vector3 p) => $"({p.x:F2},{p.y:F2},{p.z:F2})";

        private static void Observe(Combatant unit, string phaseName)
        {
            var npc = Native(unit);
            var actor = go.GetValue(unit.Fighter) as GameObject;
            var health = npc != null ? npc.Health : null;
            var avatar = npc != null ? npc.Avatar : null;
            string state = $"phase={phaseName} crew={unit.Crew} object={actor != null} active={actor != null && actor.activeInHierarchy} " +
                $"native={npc != null} visible={npc != null && npc.isVisible} culled={avatar != null && avatar.IsCulled} " +
                $"indoors={npc != null && npc.isInBuilding} dead={health != null && health.IsDead} knockedOut={health != null && health.IsKnockedOut} hp={(health != null ? health.Health : -1f):F1}";
            string location = actor != null ? $"position={Point(actor.transform.position)} distance={SpectatorDistance(actor.transform.position):F1}"
                : $"position=unavailable last_known={Point(unit.LastPosition)}";
            if (actor != null) unit.LastPosition = actor.transform.position;
            if (state != unit.LastState)
            {
                unit.LastState = state;
                Trace("npc.state.changed", unit: unit, detail: $"{state} {location}");
            }
            if (Time.unscaledTime < unit.NextPositionLog) return;
            unit.NextPositionLog = Time.unscaledTime + 1f;
            Trace("npc.position", unit: unit, detail: $"{state} {location}");
        }

        private static bool AllowNormalCombat() => (current == null || current.Pending) && retreat == null;

        private static bool AllowStaging() => AllowNormalCombat() && !aftermath.Any(unit => unit.Retreating && IsUp(unit));
        private static bool AllowHide(object __0)
        {
            if (!(__0 is S1API.Entities.NPC candidate)) return true;
            return !ProtectActor(candidate.gameObject, "crew.hide_or_park");
        }


        private static bool AllowFighterHide(object __instance, bool __0) =>
            __0 || !ProtectActor(go.GetValue(__instance) as GameObject, "fighter.hide");

        private static bool AllowDespawn(object __instance) =>
            !ProtectActor(go.GetValue(__instance) as GameObject, "fighter.despawn");

        private static bool AllowNativeHide(NPC __instance, bool __0) =>
            __0 || !ProtectActor(__instance.gameObject, "native.hide");

        private static bool AllowGoonDespawn(Il2CppScheduleOne.Cartel.CartelGoon __instance) =>
            !ProtectActor(__instance.gameObject, "goon.despawn");

        private static bool ProtectActor(GameObject target, string action)
        {
            if (target == null) return false;
            var unit = aftermath.FirstOrDefault(member => target == go.GetValue(member.Fighter) as GameObject)
                ?? current?.Attackers.Concat(current.Defenders)
                    .FirstOrDefault(member => target == go.GetValue(member.Fighter) as GameObject);
            if (unit == null) return false;
            Trace("npc.removal.blocked", unit: unit, detail: $"source={action} position={Point(target.transform.position)}");
            return true;
        }

        private static bool AllowRecruit(object __0, int __1)
        {
            if (aftermath.Count == 0) return true;
            var roster = Method(crews, "Of").Invoke(null, new[] { __0 }) as Array;
            if (roster == null || __1 < 0 || __1 >= roster.Length) return true;
            bool allowed = AllowHide(roster.GetValue(__1));
            if (!allowed) Trace("npc.recruit.blocked", detail: $"crew={__0} slot={__1} reason=still_tracked");
            return allowed;
        }
        private static void BeforeReset()
        {
            Cancel("reset");
            ResetParticipants();
            RestorePolice(true);
            testPolice.Clear();
            nextDistanceCleanup = 0;
            nextAftermath = 0;
            phoneMap = null;
            scheduleDay = lastGameMinute = -1;
            scheduledMask = 0;
            nextScheduleCheck = nextScheduleAttempt = 0f;
            scheduledWars.Clear();
        }

        private static bool BeforeGangWar() => false;

        private static void UpdateWarSchedule()
        {
            if (Time.unscaledTime < nextScheduleCheck) return;
            nextScheduleCheck = Time.unscaledTime + 0.25f;
            if (CheckHost() != null) return;
            int day = (int)gameDay.Invoke(null, null);
            int minute = (int)gameMinute.Invoke(null, null);
            if (scheduleDay != day)
            {
                scheduleDay = day;
                lastGameMinute = minute - 1;
                scheduledMask = 0;
            }

            for (int i = 0; i < warHours.Length; i++)
            {
                int slot = warHours[i];
                int flag = 1 << i;
                if ((scheduledMask & flag) != 0 || lastGameMinute >= slot || minute < slot) continue;
                scheduledMask |= flag;
                scheduledWars.Enqueue(slot);
                Trace("battle.schedule.queued", detail: $"day={day} time={slot / 60:D2}:00 pending={scheduledWars.Count}");
            }
            lastGameMinute = minute;

            if (scheduledWars.Count == 0 || current != null || retreat != null ||
                Time.unscaledTime < nextScheduleAttempt) return;
            string stage = phase.GetValue(null).ToString();
            if (stage != "None" && stage != "Staged") return;
            nextScheduleAttempt = Time.unscaledTime + 5f;
            if (StartGangWar(false))
            {
                int slot = scheduledWars.Dequeue();
                Trace("battle.schedule.started", detail: $"time={slot / 60:D2}:00 pending={scheduledWars.Count}");
            }
        }

        private static bool StartGangWar(bool test)
        {
            Trace("battle.request", detail: $"manual={test}");
            if (current != null || retreat != null)
            {
                Trace("battle.request.rejected", detail: "reason=active_or_retreat");
                return false;
            }
            string stage = phase.GetValue(null).ToString();
            if (stage != "None" && stage != "Staged") return false;

            try
            {
                var owned = ((IList)blocks.GetValue(null)).Cast<object>()
                    .Where(x => Convert.ToInt32(owner.GetValue(x)) is >= 1 and <= 3).ToList();
                if (owned.Count == 0) { Trace("battle.request.rejected", detail: "reason=no_rival_territory"); return false; }
                object target = test
                    ? owned.OrderBy(x => (float)near.Invoke(null, new[] { corner.GetValue(x) })).First()
                    : owned[Random.Range(0, owned.Count)];


                object defender = owner.GetValue(target);
                var rivals = new[] { "Benzies", "LosRojos", "BlueTide" }
                    .Where(x => x != "Benzies" || (bool)benziesAround.GetValue(null))
                    .Select(x => Enum.Parse(crewId, x)).Where(x => !Equals(x, defender)).ToArray();
                if (rivals.Length == 0) { Trace("battle.request.rejected", detail: "reason=no_rival"); return false; }
                var battle = new Battle {
                    Id = ++nextBattleId, Block = target, Defender = defender, Attacker = rivals[Random.Range(0, rivals.Length)],
                    Corner = (Vector3)corner.GetValue(target)
                };
                float distance = (float)near.Invoke(null, new object[] { battle.Corner });
                Trace("battle.selected", battle, detail: $"territory={blockName.GetValue(target)} defender={defender} attacker={battle.Attacker} centre={Point(battle.Corner)} distance={distance:F1}");
                if (distance > VisibleRange)
                {
                    if (!test && !ReferenceEquals(target, activeBlock.GetValue(null)))
                    {
                        battle.Pending = true;
                        battle.PendingUntil = Time.unscaledTime + PendingSeconds;
                        current = battle;
                        Trace("battle.pending", battle, detail: $"deadline={battle.PendingUntil:F2}");
                        ApplyMapColour();
                        return true;
                    }
                    return false;
                }

                bool started = BeginCombat(battle);
                ApplyMapColour();
                return started;
            }
            catch (Exception ex)
            {
                Cancel("start_exception");
                mod.LoggerInstance.Warning("Falha ao iniciar disputa visível: " + ex);
                return false;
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
            Trace("battle.plan", battle, detail: $"wanted_defenders={defendersWanted} wanted_attackers={attackersWanted}");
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
                    Trace("spawn.layout", battle, detail: $"rival={rival} attempt={attempt + 1} defenders={left.Count} attackers={right.Count}");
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
                    Trace("battle.started", battle, detail: $"defenders={battle.Defenders.Count} attackers={battle.Attackers.Count}");
                    battle.NextCheck = Time.time;
                    battle.LastProgress = Time.time;
                    return true;
                }
                Cancel("insufficient_recruits");
                battle.Defenders.Clear();
                battle.Attackers.Clear();
                current = battle;
            }
            Cancel("no_usable_lineup");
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

        internal static string JumpToTime(int clockTime)
        {
            Trace("cheats.request", detail: $"action={System.Reflection.MethodBase.GetCurrentMethod().Name}");
            string blocked = CheckHost();
            if (blocked != null) { Trace("cheats.rejected", detail: blocked); return blocked; }
            try
            {
                S1API.GameTime.TimeManager.SetTime(clockTime);
                lastGameMinute = clockTime / 100 * 60 + clockTime % 100;
                string formatted = $"{clockTime / 100:D2}:{clockTime % 100:D2}";
                Trace("cheats.time.changed", detail: $"time={formatted}");
                return $"Hora ajustada para {formatted}.";
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Cheats: " + ex.GetBaseException().Message);
                return "Não foi possível alterar a hora agora.";
            }
        }

        internal static string TestNearby()
        {
            Trace("cheats.request", detail: $"action={System.Reflection.MethodBase.GetCurrentMethod().Name}");
            string blocked = CheckHost();
            if (blocked != null) { Trace("cheats.rejected", detail: blocked); return blocked; }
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

        internal static string MarkPosition(string kind)
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            var player = Player.Local;
            if (player == null) return "Entre no jogo para marcar uma posição.";

            var position = player.transform.position;
            object nearest = null;
            float nearestSquared = float.PositiveInfinity;
            foreach (var territory in (IList)blocks.GetValue(null))
            {
                float distance = FlatDistanceSquared(position, (Vector3)corner.GetValue(territory));
                if (distance >= nearestSquared) continue;
                nearestSquared = distance;
                nearest = territory;
            }
            if (nearest == null) return "Nenhum território foi carregado.";
            string name = Convert.ToString(blockName.GetValue(nearest));
            string marker = FormattableString.Invariant(
                $"marker={kind} territory={name} distance_m={Mathf.Sqrt(nearestSquared):F1} x={position.x:F2} y={position.y:F2} z={position.z:F2}");
            bool saved = false;
            try
            {
                var folder = Path.Combine(MelonEnvironment.UserDataDirectory, "TurfWars");
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, "Marcacoes.txt");
                File.AppendAllText(file, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {marker}{Environment.NewLine}");
                saved = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                mod.LoggerInstance.Warning("Não foi possível salvar Marcacoes.txt: " + ex.Message);
            }
            try
            {
                GUIUtility.systemCopyBuffer = marker;
                return saved ? $"Salvo e copiado. Área: {name}." : $"Copiado. Falha ao salvar. Área: {name}.";
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Não foi possível copiar a posição: " + ex.Message);
                return saved ? $"Salvo em Marcacoes.txt. Área: {name}." : "Não foi possível salvar ou copiar a posição.";
            }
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
                Trace("npc.recruit.request", detail: $"crew={crew} slot={slot} position={Point(placement)}");
                object unit = recruit.Invoke(null, new[] { crew, (object)slot });
                if (unit == null) { Trace("npc.recruit.unavailable", detail: $"crew={crew} slot={slot}"); continue; }
                var member = new Combatant { Id = ++nextNpcId, Crew = crew, Encounter = current, Fighter = unit, SpawnPoint = placement, LastPosition = placement, LastOutside = placement, LastShotAt = Time.time };
                var health = Native(member)?.Health;
                if (health != null) member.HealthPointer = health.Pointer;
                side.Add(member);
                Trace("npc.recruited", unit: member, detail: $"crew={crew} slot={slot} health_ptr={member.HealthPointer} source={(own.GetValue(unit) == null ? "goon_pool" : "roster")}");
                Method(fighter, "WarpTo").Invoke(unit, new object[] { placement });
                Method(fighter, "Show").Invoke(unit, new object[] { true });
                Trace("npc.spawned", unit: member, detail: $"requested={Point(placement)}");
                Observe(member, "spawn");
                if (!IsUp(member) || Native(member) == null)
                {
                    side.RemoveAt(side.Count - 1);
                    Release(member, "spawn_unusable");
                    continue;
                }
                string selectedWeapon = weapons[Random.Range(0, weapons.Length)];
                Trace("npc.weapon.selected", unit: member, detail: $"weapon={selectedWeapon}");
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
            if (initializationPending)
            {
                CheckInitialization();
                return;
            }
            if (ready) UpdateBattles();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CheckInitialization()
        {
            if (!waitingForPlayerLogged)
            {
                waitingForPlayerLogged = true;
                OpenTraceFile();
                Trace("mod.init.waiting_for_save", detail: "version=0.0.38");
            }

            if (Player.Local == null) return;
            InitializeBattles();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void UpdateBattles()
        {
            try { UpdateWarSchedule(); }
            catch (Exception ex) { ReportUpdateError("Falha no agendamento de guerras", ex); }
            try { UpdateTerritoryLogs(); }
            catch (Exception ex) { ReportUpdateError("Falha no rastreamento de territórios", ex); }
            try { LogParticipantPositions(); }
            catch (Exception ex) { ReportUpdateError("Falha no rastreamento de posições", ex); }
            try { UpdateDistanceCleanup(); GuardExterior(); UpdatePolicePursuit(); UpdateAftermath(); ApplyMapColour(); }
            catch (Exception ex) { ReportUpdateError("Falha na retirada", ex); }
            var battle = current;
            if (battle == null) return;
            try
            {

                if (battle.Pending)
                {
                    if (!Equals(owner.GetValue(battle.Block), battle.Defender)) Cancel("pending_owner_changed");
                    else if (Time.unscaledTime >= battle.PendingUntil)
                    {
                        Cancel("pending_expired");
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
                if (Time.unscaledTime >= battle.NextSummary)
                {
                    battle.NextSummary = Time.unscaledTime + 2f;
                    Trace("battle.snapshot", battle, detail: $"attackers_up={attackers.Count} defenders_up={defenders.Count} police_up={police.Count} attackers_eliminated={attackersEliminated} defenders_eliminated={defendersEliminated}");
                }
                var attackerCanTake = defendersEliminated && attackers.Count > 0;
                var policeCanTake = police.Count > 0 && defendersEliminated && attackersEliminated;
                if (policeCanTake || attackerCanTake || attackersEliminated ||
                    (defendersEliminated && attackersEliminated))
                {
                    battle.Winner = policeCanTake ? Enum.ToObject(crewId, PoliceOwner) :
                        attackerCanTake ? battle.Attacker : null;
                    Trace("battle.result", battle, detail: $"winner={battle.Winner ?? battle.Defender} attacker_can_take={attackerCanTake} police_can_take={policeCanTake}");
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
                    Trace("battle.retarget.stalled", battle, detail: $"health_total={healthTotal:F1}");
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

        private static void UpdateTerritoryLogs()
        {
            float now = Time.unscaledTime;
            var active = current ?? retreat;
            if (active != flashingBattle)
            {
                if (flashingBattle != null)
                    Trace("territory.flash.ended", flashingBattle,
                        detail: $"territory={blockName.GetValue(flashingBattle.Block)} duration_s={now - flashStarted:F1}");
                flashingBattle = active;
                flashStarted = now;
                if (active != null)
                    Trace("territory.flash.started", active, detail: $"territory={blockName.GetValue(active.Block)}");
            }
            if (now < nextTerritoryLog) return;
            nextTerritoryLog = now + 1f;
            if (!(bool)Property(turf, "Ready").GetValue(null) || !(blocks.GetValue(null) is IList territories)) return;

            bool mapOpen = phoneMap != null && mapRoot.GetValue(phoneMap) is GameObject root &&
                root != null && root.activeInHierarchy;
            var gangsters = ObservedParticipants()
                .Select(unit => (Unit: unit, Actor: go.GetValue(unit.Fighter) as GameObject))
                .Where(entry => entry.Actor != null)
                .Select(entry =>
                {
                    var health = Native(entry.Unit)?.Health;
                    bool dead = entry.Unit.Dead || (health != null && health.IsDead);
                    return (Position: entry.Actor.transform.position, Dead: dead,
                        Down: !dead && health != null && health.IsKnockedOut);
                }).ToArray();
            var officerBodies = testPolice.Values.Where(cop => cop != null && cop.Health != null && cop.Health.IsDead)
                .Select(cop => cop.transform.position).ToArray();
            for (int index = 0; index < territories.Count; index++)
            {
                object territory = territories[index];
                var centre = (Vector3)corner.GetValue(territory);
                bool flashing = active != null && ReferenceEquals(active.Block, territory);
                int alive = 0, down = 0, bodies = 0;
                foreach (var npc in gangsters)
                {
                    if (FlatDistanceSquared(centre, npc.Position) > CombatRadius * CombatRadius) continue;
                    if (npc.Dead) bodies++;
                    else if (npc.Down) down++;
                    else alive++;
                }
                int policeBodies = officerBodies.Count(position =>
                    FlatDistanceSquared(centre, position) <= CombatRadius * CombatRadius);
                string stage = !flashing ? "idle" : active.Pending ? "pending" : active == retreat ? "retreat" : "combat";
                Trace("territory.snapshot", flashing ? active : null, inferBattle: false,
                    detail: $"territory={blockName.GetValue(territory)} index={index} owner={owner.GetValue(territory)} " +
                        $"phase={stage} flashing={flashing} flash_s={(flashing ? now - flashStarted : 0f):F1} map_open={mapOpen} " +
                        $"tracked_gangsters={alive + down} down={down} has_bodies={bodies + policeBodies > 0} " +
                        $"bodies={bodies + policeBodies} gangster_bodies={bodies} police_bodies={policeBodies} radius_m={CombatRadius:F0}");
            }
        }

        private static void LogParticipantPositions()
        {
            if (current != null)
                foreach (var unit in current.Attackers.Concat(current.Defenders))
                    if (Time.unscaledTime >= unit.NextPositionLog) Observe(unit, "combat");
            foreach (var unit in aftermath)
                if (Time.unscaledTime >= unit.NextPositionLog) Observe(unit, unit.Retreating ? "retreat" : "body");
        }

        private static void ReportUpdateError(string context, Exception error)
        {
            if (Time.unscaledTime < nextUpdateWarning) return;
            nextUpdateWarning = Time.unscaledTime + 5f;
            Trace("update.exception", detail: $"{context}: {error}");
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

        private static bool Move(Combatant unit, Vector3 destination, bool fighting) =>
            Move(unit, destination, fighting, out _);

        private static bool Move(Combatant unit, Vector3 destination, bool fighting, out Vector3 resolved)
        {
            resolved = default;
            var npc = Native(unit);
            if (npc == null || npc.Movement == null) { Trace("move.rejected", unit: unit, detail: "reason=no_movement"); return false; }
            var encounter = current;
            bool confined = encounter != null && !encounter.Pending && !unit.Retreating &&
                (encounter.Defenders.Contains(unit) || encounter.Attackers.Contains(unit));
            if (confined) destination = ClampToFight(encounter.Corner, destination);
            object[] args = {destination, 3f, Vector3.zero};
            if (!(bool)navPoint.Invoke(null, args)) { Trace("move.rejected", unit: unit, detail: $"reason=no_navmesh destination={Point(destination)}"); return false; }
            var point = (Vector3)args[2];
            if (confined && (FlatDistanceSquared(point, encounter.Corner) > CombatRadius * CombatRadius ||
                !OutsidePath(npc.transform.position, point, encounter.Corner, unit.ExteriorHazard)))
            { Trace("move.rejected", unit: unit, detail: $"reason=confined_or_indoor_path destination={Point(point)}"); return false; }
            float maxLength = unit.Retreating ? Mathf.Max(22f, Vector3.Distance(npc.transform.position, point) * 1.9f) : float.PositiveInfinity;
            if (!confined && !OutsidePath(npc.transform.position, point, null, unit.ExteriorHazard, maxLength))
            { Trace("move.rejected", unit: unit, detail: $"reason=no_outdoor_path destination={Point(point)}"); return false; }
            resolved = point;
            Trace("move.ordered", unit: unit, detail: $"from={Point(npc.transform.position)} to={Point(point)} combat={fighting} retreat={unit.Retreating}");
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
                Trace("npc.target.player", unit: unit, detail: $"position={Point(player.transform.position)}");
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
            var standing = targets.Where(target => IsUp(target.Unit)).ToList();
            if (standing.Count > 0) targets = standing;

            for (int i = 0; i < allies.Count; i++)
            {
                var unit = allies[i];
                var position = ((GameObject)go.GetValue(unit.Fighter)).transform.position;
                unit.LastPosition = position;
                var firearm = KeepEquipped(unit);
                var encounter = current;
                if (encounter != null && FlatDistanceSquared(position, encounter.Corner) > CombatRadius * CombatRadius)
                {
                    unit.PursuitTarget = null;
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
                if (targets.Count == 0) unit.PursuitTarget = null;
                var officer = targets.Count == 0
                    ? police.FirstOrDefault(cop => ClearShot(position, cop.transform.position)) : null;
                if (officer != null)
                {
                    if (unit.PoliceTarget != officer.Pointer)
                    {
                        unit.Target = null;
                        unit.PlayerTarget = null;
                        unit.PoliceTarget = officer.Pointer;
                        Trace("npc.target.police", unit: unit, detail: $"cop={officer.Pointer}");
                        attackObject.Invoke(unit.Fighter, new object[] { officer.gameObject });
                    }
                    continue;
                }
                if (targets.Count == 0) continue;
                unit.PoliceTarget = IntPtr.Zero;
                var target = targets.OrderBy(x => FlatDistanceSquared(position, x.Body.transform.position)).First();
                if (unit.PursuitTarget != target.Unit)
                {
                    unit.NextMove = 0;
                    unit.HasCombatWaypoint = false;
                }
                unit.PursuitTarget = target.Unit;
                bool visible = ClearShot(position, target.Body.transform.position);
                if (visible)
                {
                    if (unit.Target != target.Unit || unit.PlayerTarget != null)
                    {
                        Trace("npc.target.rival", unit: unit, detail: $"target={target.Unit.Id}");
                        attack.Invoke(unit.Fighter, new[] {target.Unit.Fighter});
                    }
                    KeepFiring(unit, target.Unit, firearm, position, target.Body.transform.position);
                    unit.Target = target.Unit;
                    unit.PlayerTarget = null;
                    if (!IsUp(target.Unit) && firearm != null && firearm.CanShoot() &&
                        (target.Body.transform.position - position).sqrMagnitude <= 80f)
                    {
                        var health = Native(target.Unit)?.Health;
                        if (health != null && !health.IsDead)
                        {
                            Trace("npc.weapon.shot.finish", unit: unit, detail: $"target={target.Unit.Id} ammo={firearm.currentAmmo}");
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
                Trace("npc.pursuit.rival", unit: unit, detail: $"target={target.Unit.Id} destination={Point(target.Body.transform.position)}");
                var previous = issuingPursuitMove;
                issuingPursuitMove = unit;
                try { PursueRival(unit, position, target.Body.transform.position); }
                finally { issuingPursuitMove = previous; }
            }
        }

        private static void Finish(Battle battle)
        {
            Trace("battle.retreat.started", battle);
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
                unit.PursuitTarget = null;
                unit.FollowSince = -1f;
                if (unit.Retreating) Native(unit)?.Movement?.Stop();
                unit.Origin = battle.Corner;
                unit.Encounter = battle;
                unit.RemoveAfter = Time.unscaledTime + 6f;
                aftermath.Add(unit);
                Trace(unit.Retreating ? "npc.retreat.started" : "npc.body.retained", unit: unit,
                    detail: $"distance_limit={CleanupDistance} earliest_cleanup={unit.RemoveAfter:F2}");
            }
        }

        private static void UpdateAftermath()
        {
            if (Time.timeScale <= 0f || Time.unscaledTime < nextAftermath) return;
            nextAftermath = Time.unscaledTime + 0.5f;
            for (int i = aftermath.Count - 1; i >= 0; i--)
            {
                var unit = aftermath[i];
                var body = go.GetValue(unit.Fighter) as GameObject;
                if (body == null ||
                    (Time.unscaledTime >= unit.RemoveAfter && !PoliceInPursuit(unit) &&
                     SpectatorDistance(body.transform.position) > CleanupDistance))
                {
                    Trace("cleanup.eligible", unit: unit, detail: body == null ? "object_missing=true" :
                        $"position={Point(body.transform.position)} player_distance={SpectatorDistance(body.transform.position):F1} origin_distance={SpectatorDistance(unit.Origin):F1}");
                    if (body != null && unit.Retreating && IsUp(unit) && unit.RetreatTrail.Count > 0)
                    {
                        var trail = new List<Vector3>(unit.RetreatTrail) { body.transform.position };
                        unit.Encounter.EscapeTrails.Add(trail);
                        Trace("npc.retreat.trail.shared", unit: unit, detail: $"points={trail.Count}");
                    }
                    aftermath.RemoveAt(i);
                    Release(unit, body == null ? "object_missing" : unit.Retreating && IsUp(unit) ? "survivor_out_of_range" : "body_out_of_range");
                    continue;
                }
                KeepParticipantVisible(unit);
                if (!unit.Retreating) continue;
                if (!IsUp(unit))
                {
                    unit.Retreating = false;
                    Trace("npc.retreat.incapacitated", unit: unit);
                    continue;
                }
                Vector3 position = body.transform.position;
                KeepEquipped(unit);
                UpdateRetreatRoute(unit, position);
            }
            if (retreat != null && !aftermath.Any(unit => unit.Encounter == retreat && unit.Retreating && IsUp(unit)))
            {
                var completed = retreat;
                Trace("battle.retreat.completed", completed);
                retreat = null;
                if (completed.Winner != null && Equals(owner.GetValue(completed.Block), completed.Defender))
                    Claim(completed, completed.Winner);
                RefreshMap();
            }
        }

        private static void UpdateRetreatRoute(Combatant unit, Vector3 position)
        {
            if (unit.RetreatTrail.Count == 0 ||
                FlatDistanceSquared(position, unit.RetreatTrail[unit.RetreatTrail.Count - 1]) >= 49f)
            {
                if (unit.RetreatTrail.Count >= 64) unit.RetreatTrail.RemoveAt(0);
                unit.RetreatTrail.Add(position);
            }

            var observer = nearestPlayer.Invoke(null, new object[] { position }) as Player;
            var observerPosition = observer != null ? observer.transform.position : unit.Origin;
            bool followed = observer != null && FlatDistanceSquared(position, observerPosition) <= 17f * 17f &&
                ClearShot(position, observerPosition);
            if (followed && unit.FollowSince < 0f) unit.FollowSince = Time.time;
            if (!followed)
            {
                unit.FollowSince = -1f;
                if (unit.PlayerTarget != null)
                {
                    standDown.Invoke(unit.Fighter, null);
                    unit.PlayerTarget = null;
                    unit.HasRetreatWaypoint = false;
                }
            }
            else if (Time.time - unit.FollowSince >= 4f)
                DetectPlayer(unit, position, 17f);

            Vector3? stalledWaypoint = null;
            if (unit.HasRetreatWaypoint)
            {
                if (FlatDistanceSquared(position, unit.RetreatLastPosition) >= 0.64f)
                {
                    unit.RetreatLastPosition = position;
                    unit.RetreatLastProgress = Time.unscaledTime;
                }
                bool reached = FlatDistanceSquared(position, unit.RetreatWaypoint) <= 2.25f;
                if (!reached && Time.unscaledTime - unit.RetreatLastProgress < 3f) return;
                Trace(reached ? "npc.retreat.waypoint.reached" : "npc.retreat.waypoint.stalled", unit: unit,
                    detail: $"position={Point(position)} waypoint={Point(unit.RetreatWaypoint)}");
                if (!reached)
                {
                    stalledWaypoint = unit.RetreatWaypoint;
                    EndSharedEscape(unit);
                }
                unit.RecentRetreatWaypoints.Enqueue(unit.RetreatWaypoint);
                if (unit.RecentRetreatWaypoints.Count > 6) unit.RecentRetreatWaypoints.Dequeue();
                unit.HasRetreatWaypoint = false;
            }
            if (Time.time < unit.NextMove) return;
            unit.NextMove = Time.time + 1.5f;

            Vector3 away = position - observerPosition;
            away.y = 0;
            if (away.sqrMagnitude < 0.25f) away = position - unit.Origin;
            away.y = 0;
            if (away.sqrMagnitude < 0.25f) away = Vector3.right;
            away.Normalize();
            Vector3 heading = unit.RetreatHeading.sqrMagnitude > 0.25f
                ? (unit.RetreatHeading + away * 0.65f).normalized : away;
            var candidates = new List<Vector3>();
            foreach (float distance in new[] { 95f, 65f, 42f, 26f, 14f, 8f })
            {
                for (int angle = 0; angle < 360; angle += 30)
                {
                    Vector3 candidate = position + (Quaternion.Euler(0f, angle, 0f) * heading) * distance;
                    if (stalledWaypoint.HasValue && FlatDistanceSquared(candidate, stalledWaypoint.Value) < 36f) continue;
                    if (unit.RecentRetreatWaypoints.Any(visited => FlatDistanceSquared(candidate, visited) < 49f)) continue;
                    candidates.Add(candidate);
                }
            }
            float baseDistance = SpectatorDistance(position);
            var previous = issuingRetreatMove;
            issuingRetreatMove = unit;
            try
            {
                if (TrySharedEscape(unit, position)) return;
                foreach (var candidate in candidates.OrderByDescending(point =>
                    SpectatorDistance(point) - baseDistance +
                    Vector3.Dot((point - position).normalized, heading) * 12f))
                {
                    object[] sample = { candidate, 3f, Vector3.zero };
                    if (!(bool)navPoint.Invoke(null, sample)) continue;
                    var waypoint = (Vector3)sample[2];
                    if (FlatDistanceSquared(position, waypoint) < 16f ||
                        unit.RecentRetreatWaypoints.Any(visited => FlatDistanceSquared(waypoint, visited) < 36f) ||
                        !Move(unit, waypoint, false, out var destination)) continue;
                    RecordRetreatWaypoint(unit, position, destination, "local");
                    return;
                }
            }
            finally { issuingRetreatMove = previous; }
            Trace("npc.retreat.waypoint.unavailable", unit: unit, detail: $"position={Point(position)}");
        }

        private static bool TrySharedEscape(Combatant unit, Vector3 position)
        {
            if (unit.SharedEscapeTrail != null &&
                TryEscapeTrail(unit, position, unit.SharedEscapeTrail, unit.SharedEscapeIndex + 1))
                return true;
            EndSharedEscape(unit);
            foreach (var trail in unit.Encounter.EscapeTrails
                .Where(trail => !unit.FinishedEscapeTrails.Contains(trail) &&
                    SpectatorDistance(trail[trail.Count - 1]) > CleanupDistance)
                .OrderByDescending(trail => SpectatorDistance(trail[trail.Count - 1])))
                if (TryEscapeTrail(unit, position, trail, 0)) return true;
            return false;
        }

        private static void EndSharedEscape(Combatant unit)
        {
            if (unit.SharedEscapeTrail != null) unit.FinishedEscapeTrails.Add(unit.SharedEscapeTrail);
            unit.SharedEscapeTrail = null;
            unit.SharedEscapeIndex = -1;
        }

        private static bool TryEscapeTrail(Combatant unit, Vector3 position, List<Vector3> trail, int firstIndex)
        {
            for (int i = trail.Count - 1; i >= firstIndex; i--)
            {
                Vector3 point = trail[i];
                if (FlatDistanceSquared(position, point) < 16f ||
                    unit.RecentRetreatWaypoints.Any(visited => FlatDistanceSquared(point, visited) < 9f) ||
                    !Move(unit, point, false, out var destination)) continue;
                unit.SharedEscapeTrail = trail;
                unit.SharedEscapeIndex = i;
                RecordRetreatWaypoint(unit, position, destination, "shared");
                return true;
            }
            return false;
        }

        private static void RecordRetreatWaypoint(Combatant unit, Vector3 position, Vector3 waypoint, string source)
        {
            unit.HasRetreatWaypoint = true;
            unit.RetreatWaypoint = waypoint;
            unit.RetreatLastPosition = position;
            unit.RetreatLastProgress = Time.unscaledTime;
            unit.RetreatHeading = waypoint - position;
            unit.RetreatHeading.y = 0;
            unit.RetreatHeading.Normalize();
            Trace("npc.retreat.waypoint.ordered", unit: unit, detail: $"waypoint={Point(waypoint)} source={source}");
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
            {
                Trace("npc.visibility.restore", unit: unit, detail: $"position={Point(npc.transform.position)}");
                npc.SetVisible(true, (bool)Property(api, "IsHost").GetValue(null));
            }
        }

        internal static string ResetTest()
        {
            Trace("cheats.request", detail: $"action={System.Reflection.MethodBase.GetCurrentMethod().Name}");
            string blocked = CheckHost();
            if (blocked != null) { Trace("cheats.rejected", detail: blocked); return blocked; }
            Cancel("reset");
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
                    Trace("police.restore", detail: $"cop={cop.Pointer} manual={all} position={Point(cop.transform.position)}");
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
                Cancel("battle_out_of_range");
                mod.LoggerInstance.Msg("Disputa recolhida porque todos os jogadores se afastaram.");
            }
            RestorePolice(false);
        }


        private static IEnumerable<Combatant> ObservedParticipants() =>
            current == null ? aftermath : current.Attackers.Concat(current.Defenders).Concat(aftermath);

        private static void DamageObserved(NPCHealth __instance, float __0, bool __1) =>
            ObserveHealthEvent(__instance, "npc.damage", $"amount={__0:F1} lethal={__1}");

        private static void KnockoutObserved(NPCHealth __instance) =>
            ObserveHealthEvent(__instance, "npc.knockout");

        private static void ObserveHealthEvent(NPCHealth health, string action, string detail = null)
        {
            if (health == null || current == null && aftermath.Count == 0 && testPolice.Count == 0) return;
            try
            {
                var unit = ObservedParticipants().FirstOrDefault(member => member.HealthPointer == health.Pointer);
                if (unit != null)
                    Trace(action, unit: unit, detail: $"hp_before={health.Health:F1} {detail}");
                else
                {
                    var cop = testPolice.Values.FirstOrDefault(officer => officer != null && officer.Health == health);
                    if (cop != null)
                        Trace(action.Replace("npc.", "police."), detail: $"cop={cop.Pointer} hp_before={health.Health:F1} {detail}");
                }
            }
            catch (Exception ex) { ReportUpdateError("Falha no rastreamento de saúde", ex); }
        }

        private static void DestructionObserved(NPC __instance)
        {
            if (current == null && aftermath.Count == 0) return;
            try
            {
                var unit = ObservedParticipants().FirstOrDefault(member =>
                    go.GetValue(member.Fighter) as GameObject == __instance.gameObject);
                if (unit != null) Trace("npc.native.destroy", unit: unit, detail: $"object={__instance.Pointer}");
            }
            catch (Exception ex) { ReportUpdateError("Falha no rastreamento de destruição", ex); }
        }

        private static void ShotObserved(Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon __instance,
            Vector3 __0)
        {
            if (current == null && aftermath.Count == 0) return;
            try
            {
                var unit = ObservedParticipants().FirstOrDefault(member =>
                    gun.GetValue(member.Fighter) as Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon == __instance);
                if (unit != null)
                    Trace("npc.native.shot", unit: unit, detail: $"aim={Point(__0)} ammo_before={__instance.currentAmmo}");
            }
            catch (Exception ex) { ReportUpdateError("Falha no rastreamento de disparo", ex); }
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
                    Trace("npc.death", unit: unit, detail: $"health_ptr={__instance.Pointer}");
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
                if (!battle.Police.ContainsKey(officer.Pointer))
                    Trace("police.joined", battle, detail: $"cop={officer.Pointer} position={Point(officer.transform.position)}");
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
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var translation = assembly.GetType("TurfWarsTraducao.TraducaoMod");
                var selector = translation?.GetMethod("Traduzir", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(string), typeof(string) }, null);
                if (selector != null)
                    return Equals(selector.Invoke(null, new object[] { "English", "PTBR" }), "English");
            }
            return false;
        }

        private static void Claim(Battle battle, object winner = null)
        {
            winner ??= battle.Attacker;
            Trace("territory.claim", battle, detail: $"territory={blockName.GetValue(battle.Block)} previous={owner.GetValue(battle.Block)} winner={winner}");
            setOwner.Invoke(null, new[] { battle.Block, winner });
            var name = crewName.Invoke(null, new[] { winner });
            var territory = blockName.GetValue(battle.Block);
            bool english = English();
            notify.Invoke(null, new object[] { english ? "Gang war" : "Guerra de gangues",
                english ? $"{name} took control of {territory}." : $"{name} assumiu o controle de {territory}." });
        }

        private static void Cancel(string reason)
        {
            var battle = current;
            current = null;
            copsRelease?.Invoke(null, null);
            if (battle == null) return;
            Trace("battle.cancel", battle, detail: $"reason={reason}");
            foreach (var unit in battle.Attackers.Concat(battle.Defenders)) Release(unit, reason);
            RefreshMap();
        }

        private static void Release(Combatant unit, string reason)
        {
            Trace("npc.release", unit: unit, detail: $"reason={reason}");
            try
            {
                Observe(unit, "release.before");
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
                        bool revive = npc.Health.IsDead || npc.Health.IsKnockedOut;
                        Trace("npc.health.reset", unit: unit, detail: $"revive={revive} hp_before={npc.Health.Health:F1}");
                        if (revive) npc.Health.Revive();
                        npc.Health.RestoreHealth();
                    }
                    Trace("npc.despawn.request", unit: unit, detail: $"reason={reason}");
                    despawn.Invoke(unit.Fighter, null);
                }
                else
                {
                    Method(fighter, "Show").Invoke(unit.Fighter, new object[] { false });
                    if (npc != null && npc.Health != null)
                    {
                        bool revive = npc.Health.IsDead || npc.Health.IsKnockedOut;
                        Trace("npc.health.reset", unit: unit, detail: $"revive={revive} hp_before={npc.Health.Health:F1}");
                        if (revive) npc.Health.Revive();
                        npc.Health.RestoreHealth();
                    }
                    Trace("npc.park.request", unit: unit, detail: $"reason={reason}");
                    hide.Invoke(null, new[] { owned });
                }
                Observe(unit, "release.after");
            }
            catch (Exception ex)
            {
                Trace("npc.release.error", unit: unit, detail: ex.ToString());
                mod.LoggerInstance.Warning("Falha ao liberar NPC: " + ex.GetBaseException().Message);
            }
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
            if (firearm.currentAmmo < unit.LastAmmo)
            {
                Trace("npc.weapon.ammo.used", unit: unit, detail: $"target={target.Id} ammo={unit.LastAmmo}->{firearm.currentAmmo}");
                unit.LastShotAt = Time.time;
            }
            unit.LastAmmo = firearm.currentAmmo;
            if (Time.time - unit.LastShotAt >= 4f && firearm.currentAmmo <= 0 && !firearm.isReloading)
            {
                Trace("npc.weapon.reload", unit: unit, detail: $"ammo={firearm.currentAmmo}");
                firearm.StartCoroutine(firearm.Reload());
                unit.LastShotAt = Time.time;
                return;
            }
            if (Time.time - unit.LastShotAt < 4f || (to - from).sqrMagnitude > 625f ||
                !ClearShot(from, to) || !firearm.CanShoot()) return;
            Trace("npc.weapon.shot.fallback", unit: unit, detail: $"target={target.Id} ammo={firearm.currentAmmo}");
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
                        if (encounter.PursuitTargets.Remove(cop.Pointer))
                        {
                            Trace("police.pursuit.ended", encounter, detail: $"cop={cop.Pointer} reason=no_survivors");
                            copsReleaseOfficer.Invoke(null, new object[] {cop, false});
                        }
                        continue;
                    }
                    if (encounter.PursuitTargets.TryGetValue(cop.Pointer, out var existing) &&
                        living.Any(candidate => candidate.Unit == existing) && cop.Behaviour?.CombatBehaviour?.Active == true) continue;
                    var suspect = living.OrderBy(x => (x.Body.transform.position - cop.transform.position).sqrMagnitude).First().Unit;
                    if ((bool)copsEngage.Invoke(null, new[] {(object)cop, suspect.Fighter}))
                    {
                        Trace("police.pursuit.started", encounter, suspect, $"cop={cop.Pointer}");
                        encounter.PursuitTargets[cop.Pointer] = suspect;
                    }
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
            foreach (var unit in remaining) Release(unit, "reset_aftermath");
            RefreshMap();
        }


        private const float CombatRadius = 42f;
        private static Il2CppScheduleOne.NPCs.NPC equipping;
        private static Combatant issuingRetreatMove, issuingPursuitMove;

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
            try
            {
                Trace("npc.weapon.equip", unit: unit, detail: $"weapon={weapon.GetValue(unit.Fighter)}");
                Method(fighter, "Arm").Invoke(unit.Fighter, null);
            }
            finally { equipping = previous; }
        }

        private static void KeepWeaponRaised(CombatBehaviour __instance, ref bool __0)
        {
            if (ShouldKeepWeapon(__instance?.Npc)) __0 = true;
        }

        private static bool LimitNativeDestination(CombatBehaviour __instance, ref Vector3 __0)
        {
            var npc = __instance?.Npc;
            var unit = TrackedGangster(npc);
            if (unit == null) return true;
            if (unit.Retreating) return false;
            if (unit.PursuitTarget != null) return false;
            var centre = current.Corner;
            var requested = ClampToFight(centre, __0);
            if (!NavMesh.SamplePosition(requested, out var hit, 2f, NavMesh.AllAreas) ||
                FlatDistanceSquared(hit.position, centre) > CombatRadius * CombatRadius ||
                !OutsidePath(npc.transform.position, hit.position, centre, unit.ExteriorHazard)) return RejectNativeRoute(unit, __0);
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
            if (unit.Retreating && issuingRetreatMove != unit ||
                unit.PursuitTarget != null && issuingPursuitMove != unit) return false;
            Vector3? centre = unit.Retreating || current == null ? null : current.Corner;
            if (centre.HasValue) __0 = ClampToFight(centre.Value, __0);
            if (!NavMesh.SamplePosition(__0, out var candidate, 1.8f, NavMesh.AllAreas) ||
                !OutsidePath(npc.transform.position, candidate.position, centre, unit.ExteriorHazard)) return RejectNativeRoute(unit, __0);
            __0 = candidate.position;
            return true;
        }

        private static bool CheckWalkingTransform(NPCMovement __instance, Transform __0)
        {
            var npc = __instance?._npc;
            var unit = TrackedGangster(npc);
            if (unit == null) return true;
            if (unit.Retreating && issuingRetreatMove != unit ||
                unit.PursuitTarget != null && issuingPursuitMove != unit) return false;
            Vector3? centre = unit.Retreating || current == null ? null : current.Corner;
            if (__0 == null) return false;
            return OutsidePath(npc.transform.position, __0.position, centre, unit.ExteriorHazard) || RejectNativeRoute(unit, __0.position);
        }

        private static bool BlockTransitForGangsters(NPCMovement __instance) =>
            TrackedGangster(__instance?._npc) == null;

        private static bool Outdoors(Vector3 point) => !(bool)covered.Invoke(null, new object[] {point});

        private static bool OutsidePath(Vector3 from, Vector3 to, Vector3? centre, Vector3? hazard = null, float maxLength = float.PositiveInfinity)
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
            bool leavingHazard = hazard.HasValue && FlatDistanceSquared(start.position, hazard.Value) < 4f;
            float hazardDistance = leavingHazard ? FlatDistanceSquared(start.position, hazard.Value) : 0f;
            var corners = path.corners;
            float length = 0f;
            for (int i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
            if (length > maxLength) return false;
            foreach (var cornerPoint in corners)
            {
                int count = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(previous, cornerPoint) / 0.45f));
                for (int i = 0; i <= count; i++)
                {
                    var point = Vector3.Lerp(previous, cornerPoint, i / (float)count);
                    if (!Outdoors(point)) return false;
                    if (hazard.HasValue)
                    {
                        float distance = FlatDistanceSquared(point, hazard.Value);
                        if (distance >= 4f) leavingHazard = false;
                        else if (!leavingHazard || distance + 0.04f < hazardDistance) return false;
                        hazardDistance = distance;
                    }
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
                Trace("npc.exterior.correct", unit: unit, detail: $"position={Point(position)} indoors={npc.isInBuilding} last_outside={Point(unit.LastOutside)}");
                npc.Movement?.Stop();
                standDown.Invoke(unit.Fighter, null);
                unit.Target = null;
                unit.PlayerTarget = null;
                unit.PoliceTarget = IntPtr.Zero;
                unit.ExteriorHazard = position;
                if (!FindExteriorRecovery(unit, position, out var safe)) continue;
                Trace("npc.exterior.recovery", unit: unit, detail: $"destination={Point(safe)}");
                if (npc.Movement != null) npc.Movement.Warp(safe);
                else Method(fighter, "WarpTo").Invoke(unit.Fighter, new object[] { safe });
                unit.LastOutside = safe;
                Method(fighter, "Show").Invoke(unit.Fighter, new object[] { true });
                KeepEquipped(unit);
                unit.NextMove = 0;
                unit.HasRetreatWaypoint = false;
                unit.HasCombatWaypoint = false;
            }
        }

        private static bool FindExteriorRecovery(Combatant unit, Vector3 blocked, out Vector3 point)
        {
            Vector3 away = unit.LastOutside - blocked;
            away.y = 0;
            if (away.sqrMagnitude < 0.04f) away = unit.SpawnPoint - blocked;
            away.y = 0;
            if (away.sqrMagnitude < 0.04f) away = Vector3.right;
            away.Normalize();
            foreach (float angle in new[] { 0f, 45f, -45f, 90f, -90f })
            {
                var candidate = blocked + Quaternion.Euler(0f, angle, 0f) * away * 3f;
                if (!NavMesh.SamplePosition(candidate, out var hit, 1.25f, NavMesh.AllAreas) ||
                    FlatDistanceSquared(blocked, hit.position) < 4f || !Outdoors(hit.position)) continue;
                if (!unit.Retreating && current != null &&
                    FlatDistanceSquared(current.Corner, hit.position) > CombatRadius * CombatRadius) continue;
                point = hit.position;
                return true;
            }

            point = unit.SpawnPoint;
            return Outdoors(point);
        }

        private static void PursueRival(Combatant unit, Vector3 from, Vector3 rival)
        {
            Vector3? stalled = null;
            if (unit.HasCombatWaypoint)
            {
                if (FlatDistanceSquared(from, unit.CombatProgressPosition) >= 0.36f)
                {
                    unit.CombatProgressAt = Time.time;
                    unit.CombatProgressPosition = from;
                }
                if (FlatDistanceSquared(from, unit.CombatWaypoint) > 1.44f)
                {
                    if (Time.time - unit.CombatProgressAt < 2.5f) return;
                    stalled = unit.CombatWaypoint;
                    Trace("npc.pursuit.stalled", unit: unit, detail: $"waypoint={Point(unit.CombatWaypoint)}");
                }
                unit.HasCombatWaypoint = false;
            }

            Vector3 away = from - rival;
            away.y = 0;
            if (away.sqrMagnitude < 0.01f) away = Vector3.right;
            away.Normalize();
            bool close = FlatDistanceSquared(from, rival) < 16f;
            var candidates = new List<Vector3>();
            if (!close) candidates.Add(rival);
            float side = (unit.Id + unit.CombatPass) % 2 == 0 ? 1f : -1f;
            var angles = close ? new[] { 70f, -70f, 110f, -110f, 0f }
                               : new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
            foreach (float offset in close ? new[] { 4.5f, 7f } : new[] { 3f, 6f, 10f, 15f })
                foreach (float angle in angles)
                    candidates.Add(rival + Quaternion.Euler(0f, side * angle, 0f) * away * offset);

            foreach (var candidate in candidates)
            {
                if (!NavMesh.SamplePosition(candidate, out var hit, 1.5f, NavMesh.AllAreas) ||
                    FlatDistanceSquared(from, hit.position) < 4f ||
                    (stalled.HasValue && FlatDistanceSquared(stalled.Value, hit.position) < 4f) ||
                    !Move(unit, hit.position, false, out var resolved)) continue;
                unit.CombatWaypoint = resolved;
                unit.HasCombatWaypoint = true;
                unit.CombatProgressPosition = from;
                unit.CombatProgressAt = Time.time;
                unit.CombatPass++;
                Trace("npc.pursuit.waypoint", unit: unit, detail: $"close={close} position={Point(resolved)}");
                return;
            }
            Trace("npc.pursuit.blocked", unit: unit, detail: $"target_position={Point(rival)}");
        }
        private static bool RejectNativeRoute(Combatant unit, Vector3 destination)
        {
            if (Time.unscaledTime >= unit.NextBlockedLog)
            {
                unit.NextBlockedLog = Time.unscaledTime + 1f;
                Trace("npc.route.rejected", unit: unit, detail: $"destination={Point(destination)}");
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
            if (item != null && inventory.CanItemFit(item))
            {
                inventory.InsertItem(item);
                Trace("npc.inventory.weapon.added", unit: unit, detail: $"item={id}");
            }
            else Trace("npc.inventory.weapon.unavailable", unit: unit, detail: $"item={id}");
        }


        private static void RefreshMap()
        {
            if (phoneMap == null || !(mapRoot.GetValue(phoneMap) is GameObject root) || root == null) return;
            Method(map, "Fill").Invoke(phoneMap, null);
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
            int mapPhase = (int)(Time.unscaledTime * 2f) % 2;
            object crew = mapPhase == 0 ? encounter.Defender : encounter.Attacker;
            if (encounter.LastMapPhase != mapPhase)
            {
                encounter.LastMapPhase = mapPhase;
                Trace("map.flash", encounter, detail: $"territory_index={index} crew={crew}");
            }
            var c = (Color)colour.Invoke(null, new[] { crew });
            pin.Item1.color = new Color(c.r, c.g, c.b, 0.38f);
            pin.Item2.color = new Color(c.r, c.g, c.b, 1f);
        }
    }
}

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
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.Police;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Map;
using Il2CppScheduleOne.Vehicles;
using Il2CppScheduleOne.Vehicles.AI;
using Il2CppScheduleOne.Vehicles.Modification;
using UnityEngine.AI;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.NPCs.Behaviour;
using Random = UnityEngine.Random;

[assembly: MelonInfo(typeof(TurfWars.Battles), "TurfWars - Batalhas Vis�veis", "0.0.14", "MatheuzPatoo")]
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
        private static readonly Dictionary<IntPtr, PoliceOfficer> testPolice = new Dictionary<IntPtr, PoliceOfficer>();
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static Battles mod;
        private static Type turf, block, fighter, crews, crewId, info, world, api, gate, map;
        private static MethodInfo near, recruit, navPoint, covered, attack, standDown, hide, despawn, setOwner, notify, colour, crewName, endFight, nearestPlayer, attackPlayer, attackObject, copsTick, copsRelease;
        private static FieldInfo blocks, owner, corner, blockName, phase, activeBlock, own, weapon, markers, copsBusy;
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
            internal int Slot = -1;
            internal Vector3 SpawnPoint, Origin;
            internal Player PlayerTarget;
            internal bool Dead, Retreating;
            internal float NextMove, RemoveAfter;
            internal IntPtr HealthPointer, PoliceTarget;
            internal int LastAmmo = -1;
            internal float NextEngage, LastShotAt;
            internal Vector3 LastPosition;
            internal GameObject WeaponDrop;
            internal bool Dropped, Collected;
            internal ArrivalCar Ride;
        }

        private enum Arrival { Combat, WaitingForDefenders, WaitingForCars, Driving, WaitingForFoot, Rallying }
        private static readonly List<LandVehicle> parkedCars = new List<LandVehicle>();
        private static readonly List<ArrivalCar> escapeCars = new List<ArrivalCar>();
        private static float nextCivilianCheck;
        private static readonly HashSet<IntPtr> rosterMembers = new HashSet<IntPtr>();

        private sealed class ArrivalCar
        {
            internal LandVehicle Vehicle;
            internal Vector3 Destination, StartPoint;
            internal bool Departed, Parked, DismountRequested, Escaping;
            internal float EscapeUntil, LastCarProgress, DismountAt;
            internal Vector3 LastCarPosition;
            internal bool RouteComplete, RouteFailed;
            internal VehicleAgent.NavigationCallback RouteCallback;
            internal readonly List<Combatant> Passengers = new List<Combatant>();
        }

        private sealed class Battle
        {
            internal object Block, Defender, Attacker;
            internal Vector3 Corner;
            internal float NextCheck, PendingUntil, PreviousHealth = -1f, LastProgress;
            internal readonly Dictionary<IntPtr, PoliceOfficer> Police = new Dictionary<IntPtr, PoliceOfficer>();
            internal bool Pending;
            internal Arrival Arrival;
            internal float ArrivalDeadline, ArrivalCheck, RoadSearchUntil;
            internal int DefenderCount, AttackerCount;
            internal Vector3 MeetingPoint;
            internal bool DefendersCalled, AttackersCalled, DefendersReinforced, AttackersReinforced;
            internal float NextReinforcement;
            internal readonly List<ArrivalCar> Cars = new List<ArrivalCar>();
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
                Patch(map, "Fill", nameof(AfterMap), true);
                Patch(typeof(NPCHealth), "Die", nameof(DeathObserved));
                Patch(info, "Colour", nameof(PoliceColour), true);
                Patch(info, "Name", nameof(PoliceName), true);
                Patch(info, "Title", nameof(PoliceName), true);
                Patch(typeof(CallPoliceBehaviour), "FinalizeCall", nameof(ReplacePoliceCall));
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
            var cops = T("FortifyTurfWars.Cops");
            copsTick = Method(cops, "Tick"); copsRelease = Method(cops, "ReleaseAll"); copsBusy = Field(cops, "Busy");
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

        private void Patch(Type type, string target, string patch, bool postfix = false)
        {
            var hook = new HarmonyMethod(Method(typeof(Battles), patch));
            HarmonyInstance.Patch(Method(type, target), prefix: postfix ? null : hook, postfix: postfix ? hook : null);
        }

        private static bool AllowNormalCombat() => current == null || current.Pending;

        private static bool AllowStaging() => AllowNormalCombat() && !aftermath.Any(unit => unit.Retreating && IsUp(unit));
        private static bool AllowHide(object __0)
        {
            if (!(__0 is S1API.Entities.NPC candidate)) return true;
            var target = candidate.gameObject;
            return !aftermath.Any(unit =>
            {
                var actor = go.GetValue(unit.Fighter) as GameObject;
                return actor != null && target != null && actor == target;
            });
        }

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
            testPolice.Clear();
            foreach (var unit in remaining) Release(unit);
            foreach (var drop in drops) if (drop != null) UnityEngine.Object.Destroy(drop);
            drops.Clear();
            ClearRearmostCars();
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
            battle.Arrival = Arrival.WaitingForDefenders;
            battle.ArrivalDeadline = Time.unscaledTime + 55f;
            battle.ArrivalCheck = Time.unscaledTime;
            battle.DefenderCount = Random.Range(2, 7);
            battle.AttackerCount = Random.Range(2, 7);
            return true;
        }

        private static void UpdateArrival(Battle battle)
        {
            if (Time.unscaledTime >= battle.ArrivalDeadline)
            {
                if (battle.Arrival == Arrival.Driving || battle.Arrival == Arrival.WaitingForCars)
                {
                    mod.LoggerInstance.Warning($"Comboio de {blockName.GetValue(battle.Block)} excedeu o tempo. Tentando a p�.");
                    StartOnFoot(battle);
                    return;
                }
                var failedStage = battle.Arrival;
                var district = blockName.GetValue(battle.Block);
                Cancel();
                mod.LoggerInstance.Warning($"Chegada cancelada em {district}, etapa {failedStage}: n�o houve posi��o livre ou caminho utiliz�vel.");
                notify.Invoke(null, new object[] { "TurfWars", English() ? "The gangs could not reach the territory." : "As gangues n�o conseguiram chegar ao territ�rio." });
                return;
            }
            if (Time.unscaledTime < battle.ArrivalCheck) return;
            battle.ArrivalCheck = Time.unscaledTime + 0.35f;

            if (battle.Arrival == Arrival.WaitingForDefenders)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                var axis = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var occupied = battle.Defenders.Select(unit => unit.SpawnPoint).ToList();
                Spawn(battle.Defenders, battle.Defender, battle.Corner, -axis, occupied, battle.DefenderCount);
                if (battle.Defenders.Count < 2) return;
                battle.MeetingPoint = battle.Defenders[0].SpawnPoint;
                battle.Arrival = Arrival.WaitingForCars;
                battle.RoadSearchUntil = Time.unscaledTime + 16f;
                battle.ArrivalCheck = Time.unscaledTime + 1.25f;
                return;
            }

            if (battle.Arrival == Arrival.WaitingForFoot)
            {
                UpdateFootArrival(battle);
                return;
            }

            if (battle.Arrival == Arrival.Rallying)
            {
                UpdateRally(battle);
                return;
            }

            if (battle.Arrival == Arrival.WaitingForCars)
            {
                if (!PrepareConvoy(battle))
                {
                    if (current == battle && Time.unscaledTime >= battle.RoadSearchUntil) StartOnFoot(battle);
                    return;
                }
                battle.Arrival = Arrival.Driving;
                battle.ArrivalCheck = Time.unscaledTime + 0.8f;
                return;
            }

            foreach (var car in battle.Cars)
            {
                if (car.Vehicle == null) { Cancel(); return; }
                if (car.Parked) continue;
                var agent = car.Vehicle.Agent;
                if (agent == null) { Cancel(); return; }
                if (!car.Departed)
                {
                    var settings = new NavigationSettings
                    {
                        endAtRoad = true,
                        ensureProximityToGraph = true,
                        teleportToGraphIfCalculationFails = false
                    };
                    car.Vehicle.StartVehicle();
                    car.LastCarPosition = car.Vehicle.transform.position;
                    car.LastCarProgress = Time.unscaledTime;
                    car.RouteCallback = (Action<VehicleAgent.ENavigationResult>)(result =>
                    {
                        car.RouteComplete = result == VehicleAgent.ENavigationResult.Complete;
                        car.RouteFailed = result == VehicleAgent.ENavigationResult.Failed;
                    });
                    agent.Navigate(car.Destination, settings, car.RouteCallback);
                    car.Departed = true;
                    continue;
                }
                if (!car.DismountRequested)
                {
                    if ((car.Vehicle.transform.position - car.LastCarPosition).sqrMagnitude >= 1f)
                    {
                        car.LastCarPosition = car.Vehicle.transform.position;
                        car.LastCarProgress = Time.unscaledTime;
                    }
                    if (!ShouldPark(car, battle))
                    {
                        if (car.RouteFailed || Time.unscaledTime - car.LastCarProgress >= 14f)
                        {
                            StartOnFoot(battle);
                            return;
                        }
                        continue;
                    }
                    StopAtCar(car);
                    car.DismountAt = Time.unscaledTime;
                    continue;
                }
                if (!RevealPassengers(car))
                {
                    foreach (var unit in car.Passengers)
                    {
                        var npc = Native(unit);
                        if (npc != null && npc.CurrentVehicle == car.Vehicle) npc.ExitVehicle();
                    }
                    if (Time.unscaledTime - car.DismountAt >= 7f)
                    {
                        StartOnFoot(battle);
                        return;
                    }
                    continue;
                }
                car.Parked = true;
            }
            if (battle.Cars.All(car => car.Parked)) StartRally(battle);
        }

        private static bool PrepareConvoy(Battle battle)
        {
            var manager = NetworkSingleton<VehicleManager>.Instance;
            if (manager == null || manager.VehiclePrefabs == null) return false;
            var prefab = manager.VehiclePrefabs.ToArray()
                .Where(car => car != null && car.Agent != null && car.Seats != null && car.Seats.Length >= 2)
                .OrderBy(car => car.Seats.Length > 4).ThenByDescending(car => car.Seats.Length).FirstOrDefault();
            if (prefab == null) return false;

            var places = UnityEngine.Object.FindObjectsByType<ParkingSpot>(FindObjectsSortMode.None)
                .Where(spot => spot != null && spot.AlignmentPoint != null && spot.OccupantVehicle == null)
                .Select(spot => spot.AlignmentPoint).ToList();
            var destinations = places.Where(spot => (spot.position - battle.MeetingPoint).sqrMagnitude <= 8100f && OpenRoad(spot, false) && WalkPath(spot.position + spot.right * 2.8f, battle.MeetingPoint, out _))
                .OrderBy(spot => (spot.position - battle.Corner).sqrMagnitude).ToList();
            var starts = places.Where(spot =>
            {
                float distance = (spot.position - battle.Corner).sqrMagnitude;
                return distance >= 900f && distance <= 90000f && OpenRoad(spot, true);
            }).OrderBy(spot => (spot.position - battle.Corner).sqrMagnitude).ToList();
            if (destinations.Count == 0 || starts.Count == 0) return false;
            mod.LoggerInstance.Msg($"Comboio em {blockName.GetValue(battle.Block)}: {starts.Count} partidas e {destinations.Count} desembarques poss�veis.");
            int availableCars = Mathf.Min(destinations.Count, starts.Count);
            int desiredCars = Mathf.CeilToInt((float)battle.AttackerCount / prefab.Seats.Length);
            int carsNeeded = Mathf.Min(availableCars, desiredCars);

            var slots = Enumerable.Range(0, 6).OrderBy(_ => Random.value).ToList();
            for (int i = 0; i < carsNeeded; i++)
            {
                var start = starts[i];
                var destination = destinations[i];
                var vehicle = manager.SpawnAndReturnVehicle(prefab.VehicleCode, start.position, start.rotation, false);
                if (vehicle == null || vehicle.Agent == null)
                {
                    if (vehicle != null) vehicle.DestroyVehicle();
                    ClearFailedConvoy(battle);
                    return false;
                }
                SetGangPaint(vehicle, battle.Attacker);
                var car = new ArrivalCar { Vehicle = vehicle, Destination = destination.position, StartPoint = start.position };
                battle.Cars.Add(car);
                int seats = Mathf.Min(prefab.Seats.Length, battle.AttackerCount - battle.Attackers.Count);
                while (car.Passengers.Count < seats && slots.Count > 0)
                {
                    int slot = slots[0];
                    slots.RemoveAt(0);
                    object unit = recruit.Invoke(null, new[] { battle.Attacker, (object)slot });
                    if (unit == null) continue;
                    var member = new Combatant { Fighter = unit, SpawnPoint = start.position, LastPosition = start.position, Slot = slot };
                    battle.Attackers.Add(member);
                    var npc = Native(member);
                    if (npc == null) { ClearFailedConvoy(battle); return false; }
                    if (npc.Health != null) member.HealthPointer = npc.Health.Pointer;
                    RestoreParticipant(member);
                    Method(fighter, "Show").Invoke(unit, new object[] { false });
                    weapon.SetValue(unit, weapons[Random.Range(0, weapons.Length)]);
                    npc.EnterVehicle(null, vehicle);
                    car.Passengers.Add(member);
                }
                if (car.Passengers.Count == 0) { ClearFailedConvoy(battle); return false; }
            }
            if (battle.Attackers.Count >= 2) return true;
            ClearFailedConvoy(battle);
            return false;
        }

        private static void ReleaseArrivalCars(Battle battle, bool park)
        {
            foreach (var car in battle.Cars)
            {
                if (car.Vehicle == null) continue;
                foreach (var unit in car.Passengers)
                {
                    var npc = Native(unit);
                    if (npc != null && npc.CurrentVehicle == car.Vehicle) npc.ExitVehicle();
                }
                car.Vehicle.Agent?.StopNavigating();
                car.Vehicle.StopVehicle();
                if (park && car.Parked) parkedCars.Add(car.Vehicle);
                else car.Vehicle.DestroyVehicle();
            }
            battle.Cars.Clear();
        }

        private static void RemoveParkedCars(bool all)
        {
            for (int i = parkedCars.Count - 1; i >= 0; i--)
            {
                var car = parkedCars[i];
                if (!all && car != null && SpectatorDistance(car.transform.position) <= 110f) continue;
                if (car != null) car.DestroyVehicle();
                parkedCars.RemoveAt(i);
            }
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
            return current != null && !current.Pending ? "Chegada marcada. Feche o celular para acompanhar os defensores e o comboio."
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
            var owned = ((IList)blocks.GetValue(null)).Cast<object>().Where(x => Convert.ToInt32(owner.GetValue(x)) is >= 1 and <= 3).ToList();
            return owned.Count >= 2 && owned.Any(x => (float)near.Invoke(null, new[] { corner.GetValue(x) }) <= VisibleRange);
        }
        private static void Spawn(List<Combatant> side, object crew, Vector3 centre, Vector3 sideDirection, List<Vector3> occupied, int count)
        {
            int[] slots = { 0, 1, 2, 3, 4, 5 };
            for (int i = slots.Length - 1; i > 0; i--)
            {
                int other = Random.Range(0, i + 1);
                (slots[i], slots[other]) = (slots[other], slots[i]);
            }
            foreach (int slot in slots)
            {
                if (side.Count == count) break;
                if (side.Any(unit => unit.Slot == slot)) continue;
                if (!TrySpawnPoint(centre, sideDirection, occupied, out var placement)) break;
                object unit = recruit.Invoke(null, new[] { crew, (object)slot });
                if (unit == null) continue;
                var member = new Combatant { Fighter = unit, SpawnPoint = placement, LastPosition = placement, Slot = slot };
                var health = Native(member)?.Health;
                if (health != null) member.HealthPointer = health.Pointer;
                occupied.Add(placement);
                side.Add(member);
                RestoreParticipant(member);
                Method(fighter, "WarpTo").Invoke(unit, new object[] { placement });
                Method(fighter, "Show").Invoke(unit, new object[] { true });
                weapon.SetValue(unit, weapons[Random.Range(0, weapons.Length)]);
                Method(fighter, "Arm").Invoke(unit, null);
            }
        }

        private static bool TrySpawnPoint(Vector3 centre, Vector3 side, List<Vector3> occupied,
            out Vector3 point)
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
                        0.33f, ~0, QueryTriggerInteraction.Ignore).Any(IsWorldObstacle)) continue;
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
            try { UpdateEscapes(); UpdateAftermath(); UpdateDrops(); RemoveParkedCars(false); UpdateCivilians(); }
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
                if (battle.Arrival != Arrival.Combat)
                {
                    UpdateArrival(battle);
                    return;
                }
                if (Time.time < battle.NextCheck) return;
                battle.NextCheck = Time.time + 0.5f;
                var participants = battle.Defenders.Concat(battle.Attackers).ToArray();
                foreach (var unit in participants)
                    if (IsDead(unit)) ShowDrop(unit);
                UpdatePolice(battle);
                var defenders = battle.Defenders.Where(IsUp).ToList();
                var attackers = battle.Attackers.Where(IsUp).ToList();
                bool defendersEliminated = battle.Defenders.All(IsDead);
                bool attackersEliminated = battle.Attackers.All(IsDead);
                var police = battle.Police.Values.Where(PoliceUp).ToList();
                var attackerCanTake = defendersEliminated && attackers.Count > 0 && police.Count == 0;
                var policeCanTake = police.Count > 0 && defenders.Count == 0 && attackers.Count == 0;
                if (Equals(owner.GetValue(battle.Block), battle.Defender))
                {
                    if (policeCanTake)
                        Claim(battle, Enum.ToObject(crewId, PoliceOwner));
                    else if (attackerCanTake)
                        Claim(battle);
                }
                if (policeCanTake || attackerCanTake || (attackersEliminated && police.Count == 0) ||
                    (defenders.Count == 0 && attackers.Count == 0))
                {
                    Finish(battle, attackerCanTake);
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
                    Finish(battle);
                    return;
                }

                BringReinforcements(battle);
                Direct(defenders, battle.Attackers.Where(unit => !IsDead(unit)).ToList(), police);
                Direct(attackers, battle.Defenders.Where(unit => !IsDead(unit)).ToList(), police);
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

        private static bool Move(Combatant unit, Vector3 destination, bool fighting, bool sprint = false)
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
                float speed = sprint ? Mathf.Max(5.2f, npc.Movement.DefaultWalkSpeed * 2.4f) : npc.Movement.DefaultWalkSpeed * 1.65f;
                if (sprint && npc.Movement.SpeedController != null)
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
                EnsureVisible(unit);
                unit.LastPosition = position;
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
                CaptureWeapon(unit, firearm);
                if (DetectPlayer(unit, position, 9f))
                {
                    var active = current;
                    if (active != null)
                    {
                        if (active.Defenders.Contains(unit)) active.DefendersCalled = true;
                        else if (active.Attackers.Contains(unit)) active.AttackersCalled = true;
                    }
                    continue;
                }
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
                    KeepNpcCombat(unit, target.Unit, firearm, position, target.Body.transform.position);
                    unit.Target = target.Unit;
                    unit.PlayerTarget = null;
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
                if (!Move(unit, destination, visible))
                {
                    Move(unit, position + forward * 6f + flank * 0.35f, visible);
                }
            }
        }

        private static void Finish(Battle battle, bool attackersWon = false)
        {
            if (attackersWon) QueueWinningCars(battle);
            ReleaseArrivalCars(battle, true);
            current = null;
            copsRelease?.Invoke(null, null);
            foreach (var unit in battle.Attackers.Concat(battle.Defenders))
            {
                standDown.Invoke(unit.Fighter, null);
                unit.Target = null;
                unit.PlayerTarget = null;
                unit.NextMove = 0;
                unit.Retreating = IsUp(unit);
                unit.Origin = battle.Corner;
                unit.RemoveAfter = Time.unscaledTime + 6f;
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
                    (Time.unscaledTime >= unit.RemoveAfter && SpectatorDistance(body.transform.position) > 110f))
                {
                    aftermath.RemoveAt(i);
                    Release(unit);
                    continue;
                }
                if (unit.Ride != null || !unit.Retreating || !IsUp(unit)) continue;
                Vector3 position = body.transform.position;
                EnsureVisible(unit);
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
                    if (Move(unit, position + direction * (22f - attempt * 4f) + lateral * offset, false, true)) break;
                }
            }
        }


        internal static string ResetTest()
        {
            string blocked = CheckHost();
            if (blocked != null) return blocked;
            ClearTestObjects();
            int revived = 0;
            foreach (var cop in testPolice.Values)
            {
                if (cop == null || cop.Health == null || (!cop.Health.IsDead && !cop.Health.IsKnockedOut)) continue;
                try
                {
                    cop.Health.Revive();
                    cop.Health.RestoreHealth();
                    revived++;
                }
                catch (Exception ex) { mod.LoggerInstance.Warning("Falha ao restaurar policial: " + ex.GetBaseException().Message); }
            }
            testPolice.Clear();
            return $"Teste encerrado. Policiais restaurados: {revived}.";
        }

        private static float SpectatorDistance(Vector3 position)
        {
            float distance = (float)near.Invoke(null, new object[] { position });
            var local = Player.Local;
            return local == null ? distance : Mathf.Min(distance, Vector3.Distance(local.transform.position, position));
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
                    ShowDrop(unit);
                    break;
                }
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Falha ao registrar morte: " + ex.GetBaseException().Message);
            }
        }

        private static void CaptureWeapon(Combatant unit, Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon firearm)
        {
            if (unit.WeaponDrop != null || firearm == null || unit.Dead || unit.Dropped) return;
            var mesh = firearm.GetComponentsInChildren<MeshFilter>(false)
                .FirstOrDefault(part => part != null && part.sharedMesh != null && part.GetComponent<MeshRenderer>() != null);
            if (mesh == null) return;
            var model = new GameObject("TurfWars_DroppedWeapon");
            model.SetActive(false);
            model.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            model.AddComponent<MeshRenderer>().sharedMaterials = mesh.GetComponent<MeshRenderer>().sharedMaterials;
            Vector3 size = mesh.sharedMesh.bounds.size;
            float longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (longest > 0.001f) model.transform.localScale = Vector3.one * Mathf.Clamp(0.48f / longest, 0.025f, 4f);
            unit.WeaponDrop = model;
        }

        private static void ShowDrop(Combatant unit)
        {
            if (unit.Dropped || unit.WeaponDrop == null) return;
            var position = unit.LastPosition;
            if (go.GetValue(unit.Fighter) is GameObject body && body != null) position = body.transform.position;
            object[] sample = { position, 2f, Vector3.zero };
            if ((bool)navPoint.Invoke(null, sample)) position = (Vector3)sample[2];
            unit.Dropped = true;
            unit.WeaponDrop.transform.position = position + Vector3.up * 0.14f;
            unit.WeaponDrop.transform.rotation = Quaternion.Euler(0, Random.Range(0f, 360f), 90);
            unit.WeaponDrop.SetActive(true);
            drops.Add(unit.WeaponDrop);
            BindPickup(unit);
        }

        private static void UpdateDrops()
        {
            for (int i = drops.Count - 1; i >= 0; i--)
            {
                var model = drops[i];
                if (model != null && SpectatorDistance(model.transform.position) <= 110f) continue;
                if (model != null) UnityEngine.Object.Destroy(model);
                drops.RemoveAt(i);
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
                if (officer != null)
                {
                    battle.Police[officer.Pointer] = officer;
                    testPolice[officer.Pointer] = officer;
                }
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
            if (Convert.ToInt32(__0) == PoliceOwner) __result = English() ? "Police" : "Pol�cia";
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
            ReleaseArrivalCars(battle, false);
            foreach (var unit in battle.Attackers.Concat(battle.Defenders)) Release(unit);
        }

        private static void Release(Combatant unit)
        {
            try
            {
                standDown.Invoke(unit.Fighter, null);
                if (!unit.Dropped && unit.WeaponDrop != null) UnityEngine.Object.Destroy(unit.WeaponDrop);
                var npc = Native(unit);
                if (npc != null && npc.Movement != null)
                {
                    npc.Movement.Stop();
                    npc.Movement.SpeedController?.RemoveSpeedControl("TurfWarsSprint");
                    npc.Movement.SetAgentSpeed(npc.Movement.DefaultWalkSpeed);
                }
                object owned = own.GetValue(unit.Fighter);
                if (owned != null)
                {
                    Method(fighter, "Show").Invoke(unit.Fighter, new object[] { false });
                    RestoreParticipant(unit);
                }
                if (owned == null) despawn.Invoke(unit.Fighter, null);
                else hide.Invoke(null, new[] { owned });
            }
            catch (Exception ex)
            {
                mod.LoggerInstance.Warning("Falha ao liberar NPC: " + ex.GetBaseException().Message);
            }
        }


        private static void EnsureVisible(Combatant unit)
        {
            var npc = Native(unit);
            if (npc != null && !npc.IsInVehicle && !npc.isVisible && SpectatorDistance(npc.transform.position) <= 85f)
                Method(fighter, "Show").Invoke(unit.Fighter, new object[] { true });
        }

        private static void StopAtCar(ArrivalCar car)
        {
            car.Vehicle.Agent.StopNavigating();
            car.Vehicle.StopVehicle();
            car.Vehicle.SetIsBraking(true);
            car.DismountRequested = true;
            foreach (var unit in car.Passengers)
            {
                var npc = Native(unit);
                if (npc == null) continue;
                if (npc.CurrentVehicle == car.Vehicle) npc.ExitVehicle();
                var actor = npc.gameObject;
                if (actor == null) continue;
                foreach (var a in actor.GetComponentsInChildren<Collider>(true))
                    foreach (var b in car.Vehicle.GetComponentsInChildren<Collider>(true))
                        if (a != null && b != null) Physics.IgnoreCollision(a, b, true);
            }
        }

        private static bool RevealPassengers(ArrivalCar car)
        {
            foreach (var unit in car.Passengers)
            {
                var npc = Native(unit);
                if (npc == null || npc.IsInVehicle || npc.CurrentVehicle == car.Vehicle) return false;
            }
            foreach (var unit in car.Passengers)
            {
                var npc = Native(unit);
                if (npc == null) continue;
                Method(fighter, "Show").Invoke(unit.Fighter, new object[] { true });
                Method(fighter, "Arm").Invoke(unit.Fighter, null);
            }
            return true;
        }

        private static void UpdateEscapes()
        {
            for (int i = escapeCars.Count - 1; i >= 0; i--)
            {
                var car = escapeCars[i];
                bool tooFar = car.Vehicle != null && SpectatorDistance(car.Vehicle.transform.position) > 110f;
                bool expired = Time.unscaledTime >= car.EscapeUntil;
                if (car.Vehicle == null || tooFar || expired)
                {
                    foreach (var unit in car.Passengers)
                    {
                        var npc = Native(unit);
                        if (npc != null && car.Vehicle != null && npc.CurrentVehicle == car.Vehicle) npc.ExitVehicle();
                        unit.Ride = null;
                        if (tooFar)
                        {
                            aftermath.Remove(unit);
                            Release(unit);
                        }
                    }
                    if (car.Vehicle != null) car.Vehicle.DestroyVehicle();
                    escapeCars.RemoveAt(i);
                    continue;
                }
                if (car.Escaping) continue;
                var riders = car.Passengers.Where(IsUp).ToList();
                if (riders.Count == 0) { car.EscapeUntil = Time.unscaledTime; continue; }
                bool allAboard = true;
                for (int index = 0; index < riders.Count; index++)
                {
                    var unit = riders[index];
                    var npc = Native(unit);
                    if (npc == null) { allAboard = false; continue; }
                    if (npc.CurrentVehicle == car.Vehicle) continue;
                    allAboard = false;
                    if (DetectPlayer(unit, npc.transform.position, 17f)) continue;
                    if (unit.PlayerTarget != null) { standDown.Invoke(unit.Fighter, null); unit.PlayerTarget = null; }
                    Vector3 door = car.Vehicle.transform.position + car.Vehicle.transform.right * (index % 2 == 0 ? 2.4f : -2.4f);
                    if (Time.time < unit.NextMove) continue;
                    unit.NextMove = Time.time + 0.9f;
                    if ((door - npc.transform.position).sqrMagnitude < 9f) npc.EnterVehicle(null, car.Vehicle);
                    else Move(unit, door, false, true);
                }
                if (!allAboard) continue;
                car.Vehicle.SetIsBraking(false);
                car.Vehicle.StartVehicle();
                car.Vehicle.Agent?.Navigate(car.StartPoint, new NavigationSettings {
                    endAtRoad = true, ensureProximityToGraph = true, teleportToGraphIfCalculationFails = false
                }, null);
                car.Escaping = true;
            }
        }

        private static void QueueWinningCars(Battle battle)
        {
            foreach (var car in battle.Cars.ToArray())
            {
                if (!car.Parked || car.Vehicle == null || !car.Passengers.Any(IsUp)) continue;
                car.EscapeUntil = Time.unscaledTime + 35f;
                foreach (var unit in car.Passengers.Where(IsUp)) unit.Ride = car;
                battle.Cars.Remove(car);
                escapeCars.Add(car);
            }
        }

        private static void ClearRearmostCars()
        {
            foreach (var car in escapeCars)
            {
                foreach (var unit in car.Passengers)
                {
                    var npc = Native(unit);
                    if (npc != null && car.Vehicle != null && npc.CurrentVehicle == car.Vehicle) npc.ExitVehicle();
                    unit.Ride = null;
                }
                if (car.Vehicle != null) car.Vehicle.DestroyVehicle();
            }
            escapeCars.Clear();
            RemoveParkedCars(true);
        }

        private static void ClearTestObjects()
        {
            Cancel();
            ClearRearmostCars();
            var units = aftermath.ToArray();
            aftermath.Clear();
            foreach (var unit in units) Release(unit);
            foreach (var drop in drops) if (drop != null) UnityEngine.Object.Destroy(drop);
            drops.Clear();
        }

        private static string WeaponItemId(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path.EndsWith("/M1911", StringComparison.OrdinalIgnoreCase)) return "m1911";
            if (path.EndsWith("/Revolver", StringComparison.OrdinalIgnoreCase)) return "revolver";
            if (path.EndsWith("/PumpShotgun", StringComparison.OrdinalIgnoreCase)) return "pumpshotgun";
            return null;
        }

        private static void BindPickup(Combatant unit)
        {
            string id = WeaponItemId(weapon.GetValue(unit.Fighter) as string);
            var definition = id == null ? null : Il2CppScheduleOne.Registry.GetItem(id);
            if (definition == null) return;
            var model = unit.WeaponDrop;
            var capsule = model.AddComponent<SphereCollider>();
            capsule.radius = 0.32f / Mathf.Max(0.025f, model.transform.lossyScale.x);
            capsule.isTrigger = true;
            var layer = LayerMask.NameToLayer("Interactable");
            if (layer >= 0) model.layer = layer;
            var interact = model.AddComponent<InteractableObject>();
            interact.MaxInteractionRange = 2.5f;
            interact.SetMessage(English() ? "Pick up weapon" : "Pegar arma");
            interact.SetInteractableState(InteractableObject.EInteractableState.Default);
            interact.onInteractStart ??= new UnityEngine.Events.UnityEvent();
            Action pickup = () =>
            {
                var inventory = PlayerInventory.Instance;
                var player = Player.Local;
                if (unit.Collected || model == null || player == null || inventory == null ||
                    (player.transform.position - model.transform.position).sqrMagnitude > 10f) return;
                var item = definition.GetDefaultInstance();
                if (item == null || !inventory.CanItemFitInInventory(item, 1)) return;
                unit.Collected = true;
                try { inventory.AddItemToInventory(item); }
                catch { unit.Collected = false; throw; }
                try { RemoveCorpseWeapon(unit, id); }
                catch (Exception ex) { mod.LoggerInstance.Warning("Falha ao atualizar invent�rio do corpo: " + ex.GetBaseException().Message); }
                drops.Remove(model);
                UnityEngine.Object.Destroy(model);
            };
            interact.onInteractStart.AddListener(pickup);
        }

        private static void RemoveCorpseWeapon(Combatant unit, string id)
        {
            var slots = Native(unit)?.Inventory?.ItemSlots;
            if (slots == null) return;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot?.ItemInstance?.Definition?.ID != id) continue;
                slot.ChangeQuantity(-1, false);
                return;
            }
        }

        private static bool IsArmed(Player player)
        {
            if (player == null) return false;
            if (player == Player.Local)
            {
                var equipped = PlayerInventory.Instance?.Equippable;
                if (equipped != null)
                {
                    string name = equipped.name.ToLowerInvariant();
                    if (name.Contains("pistol") || name.Contains("revolver") || name.Contains("shotgun") ||
                        name.Contains("m1911") || name.Contains("rifle") || name.Contains("gun")) return true;
                }
            }
            var firearm = player.Avatar?.GetComponentInChildren<Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon>();
            return firearm != null && firearm.gameObject.activeInHierarchy;
        }

        private static bool IsGangMember(NPC npc)
        {
            if (npc == null) return false;
            if (current != null && current.Attackers.Concat(current.Defenders).Any(unit => Native(unit) == npc)) return true;
            if (rosterMembers.Contains(npc.Pointer) || aftermath.Any(unit => Native(unit) == npc)) return true;
            string id = npc.ID ?? "";
            return id.StartsWith("htf_", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("turf_", StringComparison.OrdinalIgnoreCase) ||
                id.IndexOf("benzies", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void UpdateCivilians()
        {
            if (mod == null || api == null || Time.unscaledTime < nextCivilianCheck || Player.Local == null ||
                (bool)Property(api, "IsGuest").GetValue(null)) return;
            nextCivilianCheck = Time.unscaledTime + 1.25f;
            var local = Player.Local;
            Vector3 player = local.transform.position;
            bool armed = IsArmed(local);
            var battle = current;
            bool shots = battle != null && !battle.Pending && battle.Arrival == Arrival.Combat;
            if (!armed && !shots) return;
            rosterMembers.Clear();
            foreach (string name in new[] { "LosRojos", "BlueTide" })
            {
                var roster = Method(crews, "Of").Invoke(null, new[] { Enum.Parse(crewId, name) }) as Array;
                if (roster == null) continue;
                foreach (var member in roster)
                    if (member is S1API.Entities.NPC wrapper && wrapper.gameObject != null)
                    {
                        var nativeNpc = wrapper.gameObject.GetComponent<NPC>();
                        if (nativeNpc != null) rosterMembers.Add(nativeNpc.Pointer);
                    }
            }
            foreach (var npc in UnityEngine.Object.FindObjectsByType<NPC>(FindObjectsSortMode.None))
            {
                if (npc == null || npc.TryCast<PoliceOfficer>() != null || npc.isInBuilding || npc.IsInVehicle ||
                    npc.Health == null || npc.Health.IsDead || npc.Health.IsKnockedOut) continue;
                Vector3 position = npc.transform.position;
                bool nearBattle = shots && (position - battle.Corner).sqrMagnitude <= 784f;
                bool nearWeapon = armed && (position - player).sqrMagnitude <= 100f && ClearShot(position, player);
                if ((!nearBattle && !nearWeapon) || IsGangMember(npc)) continue;
                var flee = npc.Behaviour?.FleeBehaviour;
                if (flee == null || flee.Active) continue;
                flee.SetPointToFlee(nearBattle ? battle.Corner : player);
                flee.Enable();
            }
        }

        private static bool ReplacePoliceCall(CallPoliceBehaviour __instance)
        {
            var npc = __instance?.GetComponentInParent<NPC>();
            if (!IsGangMember(npc)) return true;
            var battle = current;
            if (battle != null && !battle.Pending && battle.Arrival == Arrival.Combat)
            {
                var defenders = battle.Defenders.Any(unit => Native(unit) == npc);
                if (defenders || battle.Attackers.Any(unit => Native(unit) == npc))
                {
                    if (defenders) battle.DefendersCalled = true;
                    else battle.AttackersCalled = true;
                }
            }
            __instance.Disable();
            return false;
        }

        private static void BringReinforcements(Battle battle)
        {
            if (Time.time < battle.NextReinforcement) return;
            battle.NextReinforcement = Time.time + 5f;
            foreach (bool defenders in new[] { true, false })
            {
                bool called = defenders ? battle.DefendersCalled : battle.AttackersCalled;
                bool used = defenders ? battle.DefendersReinforced : battle.AttackersReinforced;
                if (!called || used) continue;
                var side = defenders ? battle.Defenders : battle.Attackers;
                if (!side.Any(IsUp)) continue;
                var occupied = battle.Attackers.Concat(battle.Defenders).Select(x => x.LastPosition).ToList();
                Vector3 direction = -Vector3.forward;
                var local = Player.Local;
                if (local != null)
                {
                    direction = battle.Corner - local.transform.position;
                    direction.y = 0f;
                    if (direction.sqrMagnitude < 1f) direction = -Vector3.forward;
                    else direction.Normalize();
                }
                int before = side.Count;
                Spawn(side, defenders ? battle.Defender : battle.Attacker, battle.Corner + direction * 7f,
                    direction, occupied, before + 2);
                if (side.Count == before) continue;
                if (defenders) battle.DefendersReinforced = true;
                else battle.AttackersReinforced = true;
                notify.Invoke(null, new object[] { "TurfWars", English() ? "Gang reinforcements are arriving." : "Mais membros da gangue chegaram." });
            }
        }


        private static bool WalkPath(Vector3 from, Vector3 to, out Vector3 destination)
        {
            destination = to;
            if (!NavMesh.SamplePosition(from, out var start, 3f, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(to, out var end, 3f, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path) ||
                path.status != NavMeshPathStatus.PathComplete) return false;
            destination = end.position;
            return true;
        }

        private static bool OpenRoad(Transform marker, bool staging)
        {
            Vector3 forward = marker.forward;
            forward.y = 0;
            if (forward.sqrMagnitude < 0.1f) return false;
            forward.Normalize();
            Vector3 point = marker.position + Vector3.up * 0.9f;
            var rotation = Quaternion.LookRotation(forward);
            var bounds = new Vector3(0.94f, 0.57f, staging ? 2.25f : 2.3f);
            if (Physics.OverlapBox(point, bounds, rotation, ~0, QueryTriggerInteraction.Ignore).Any(IsWorldObstacle))
                return false;
            if (!staging) return true;
            var sweep = new Vector3(1.02f, 0.55f, 0.25f);
            return !Physics.BoxCast(point + forward * 2.7f, sweep, forward, rotation, 6f, ~0, QueryTriggerInteraction.Ignore)
                || !Physics.BoxCast(point - forward * 2.7f, sweep, -forward, rotation, 6f, ~0, QueryTriggerInteraction.Ignore);
        }

        private static void SetGangPaint(LandVehicle vehicle, object crew)
        {
            EVehicleColor paint = crew.ToString() switch
            {
                "Benzies" => EVehicleColor.DarkGreen,
                "LosRojos" => EVehicleColor.Red,
                "BlueTide" => EVehicleColor.DarkBlue,
                _ => EVehicleColor.DarkGrey
            };
            vehicle.ApplyColor(paint);
        }

        private static void ClearFailedConvoy(Battle battle)
        {
            ReleaseArrivalCars(battle, false);
            foreach (var unit in battle.Attackers) Release(unit);
            battle.Attackers.Clear();
        }

        private static void StartOnFoot(Battle battle)
        {
            ClearFailedConvoy(battle);
            battle.Arrival = Arrival.WaitingForFoot;
            battle.ArrivalCheck = Time.unscaledTime;
            battle.ArrivalDeadline = Time.unscaledTime + 14f;
        }

        private static void UpdateFootArrival(Battle battle)
        {
            var occupied = battle.Defenders.Concat(battle.Attackers).Select(unit => unit.SpawnPoint).ToList();
            Vector3 direction = Vector3.forward;
            var player = Player.Local;
            if (player != null)
            {
                direction = battle.Corner - player.transform.position;
                direction.y = 0;
                if (direction.sqrMagnitude < 1f) direction = Vector3.forward;
                direction.Normalize();
            }
            Spawn(battle.Attackers, battle.Attacker, battle.Corner + direction * 9f, direction, occupied, battle.AttackerCount);
            if (battle.Attackers.Count >= 2) StartRally(battle);
        }

        private static void StartRally(Battle battle)
        {
            battle.Arrival = Arrival.Rallying;
            battle.ArrivalCheck = Time.unscaledTime;
            battle.ArrivalDeadline = Time.unscaledTime + 30f;
        }

        private static void UpdateRally(Battle battle)
        {
            var standing = battle.Attackers.Where(IsUp).ToList();
            if (standing.Count == 0) { Cancel(); return; }
            var defenders = battle.Defenders.Where(IsUp)
                .Select(unit => go.GetValue(unit.Fighter) as GameObject)
                .Where(body => body != null).ToList();
            if (defenders.Count == 0) { Cancel(); return; }
            int arrived = 0;
            foreach (var unit in standing)
            {
                var npc = Native(unit);
                if (npc == null || npc.IsInVehicle) continue;
                EnsureVisible(unit);
                Vector3 currentPosition = npc.transform.position;
                var nearest = defenders.OrderBy(body => (body.transform.position - currentPosition).sqrMagnitude).First();
                Vector3 target = nearest.transform.position;
                if ((target - currentPosition).sqrMagnitude <= 625f && ClearShot(currentPosition, target))
                {
                    arrived++;
                    continue;
                }
                if (Time.time < unit.NextMove) continue;
                unit.NextMove = Time.time + 0.85f;
                if (WalkPath(currentPosition, target, out var point) && Move(unit, point, false, true)) continue;
                Move(unit, battle.MeetingPoint, false, true);
            }
            if (arrived > 0) BeginFirefight(battle);
        }

        private static bool ShouldPark(ArrivalCar car, Battle battle)
        {
            Vector3 position = car.Vehicle.transform.position;
            if (car.Vehicle.Speed_Kmh > 7f) return false;
            bool nearStop = (position - car.Destination).sqrMagnitude <= 225f;
            bool ended = car.RouteComplete || car.RouteFailed || Time.unscaledTime - car.LastCarProgress >= 7f;
            if (!nearStop && !ended) return false;
            return (position - battle.MeetingPoint).sqrMagnitude <= 8100f &&
                WalkPath(position + car.Vehicle.transform.right * 2.8f, battle.MeetingPoint, out _);
        }


        private static void RestoreParticipant(Combatant unit)
        {
            var health = Native(unit)?.Health;
            if (health == null) return;
            if (health.IsDead || health.IsKnockedOut) health.Revive();
            health.RestoreHealth();
        }

        private static void BeginFirefight(Battle battle)
        {
            battle.Arrival = Arrival.Combat;
            battle.NextCheck = Time.time;
            battle.LastProgress = Time.time;
            foreach (var unit in battle.Attackers.Concat(battle.Defenders))
            {
                unit.NextMove = 0;
                unit.LastShotAt = Time.time;
                EnsureVisible(unit);
            }
        }

        private static void KeepNpcCombat(Combatant unit, Combatant target,
            Il2CppScheduleOne.AvatarFramework.Equipping.AvatarRangedWeapon gunModel, Vector3 position, Vector3 targetPosition)
        {
            var npc = Native(unit);
            var combat = npc?.Behaviour?.CombatBehaviour;
            var targetNpc = Native(target);
            if (combat == null || targetNpc == null || targetNpc.Health == null || targetNpc.Health.IsDead) return;
            if (Time.time >= unit.NextEngage && (unit.Target != target || !combat.Active))
            {
                unit.NextEngage = Time.time + 2f;
                if (targetNpc.NetworkObject != null)
                {
                    if (gunModel == null) Method(fighter, "Arm").Invoke(unit.Fighter, null);
                    combat.SetTargetAndEnable_Server(targetNpc.NetworkObject);
                }
            }
            if (gunModel == null) return;
            if (gunModel.currentAmmo < unit.LastAmmo) unit.LastShotAt = Time.time;
            unit.LastAmmo = gunModel.currentAmmo;
            if (Time.time - unit.LastShotAt < 4f || (targetPosition - position).sqrMagnitude > 625f ||
                !gunModel.CanShoot() || !ClearShot(position, targetPosition)) return;
            gunModel.Shoot(targetPosition + Vector3.up * (IsUp(target) ? 1.2f : 0.35f));
            unit.LastShotAt = Time.time;
            unit.LastAmmo = gunModel.currentAmmo;
            if (!IsUp(target) || Random.value < 0.66f)
                targetNpc.Health.TakeDamage(Mathf.Max(1f, gunModel.Damage), true);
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


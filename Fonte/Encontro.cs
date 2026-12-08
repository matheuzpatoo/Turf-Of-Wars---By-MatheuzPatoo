using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppPathfinding;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Vehicles;
using UnityEngine;
using Random = UnityEngine.Random;

namespace TurfWars
{
    public sealed partial class Battles
    {
        private static bool BeginCombat(Battle battle)
        {
            string stage = phase.GetValue(null).ToString();
            if (stage != "None" && stage != "Staged") return false;
            if (stage == "Staged") endFight.Invoke(null, new object[] { false });

            current = battle;
            battle.Pending = false;
            battle.Arrival = Arrival.Defenders;
            battle.ArrivalDeadline = Time.unscaledTime + 18f;
            battle.ArrivalCheck = Time.unscaledTime;
            battle.DefenderCount = Random.Range(2, 7);
            battle.AttackerCount = Random.Range(2, 7);
            return true;
        }

        private static void UpdateArrival(Battle battle)
        {
            if (Time.unscaledTime >= battle.ArrivalDeadline)
            {
                AbortArrival(battle, "tempo esgotado");
                return;
            }

            if (battle.Arrival == Arrival.Driving)
            {
                DriveArrival(battle);
                return;
            }

            if (Time.unscaledTime < battle.ArrivalCheck) return;
            battle.ArrivalCheck = Time.unscaledTime + 0.35f;
            switch (battle.Arrival)
            {
                case Arrival.Defenders:
                    PlaceDefenders(battle);
                    break;
                case Arrival.Car:
                    CreateArrivalCar(battle);
                    break;
                case Arrival.Disembarking:
                    PlaceAttackers(battle);
                    break;
            }
        }

        private static void PlaceDefenders(Battle battle)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var occupied = battle.Defenders.Select(unit => unit.SpawnPoint).ToList();
            if (battle.Defenders.Count == 0)
                Spawn(battle.Defenders, battle.Defender, battle.Corner, direction, occupied, 1);
            if (battle.Defenders.Count == 0) return;
            battle.MeetingPoint = battle.Defenders[0].SpawnPoint;
            Spawn(battle.Defenders, battle.Defender, battle.Corner, direction, occupied, battle.DefenderCount, battle.MeetingPoint);
            if (battle.Defenders.Count < 2) return;
            battle.Arrival = Arrival.Car;
            battle.ArrivalCheck = Time.unscaledTime + 1.25f;
            mod.LoggerInstance.Msg($"Encontro em {blockName.GetValue(battle.Block)}: {battle.Defenders.Count} defensores posicionados.");
        }

        private static void CreateArrivalCar(Battle battle)
        {
            var manager = NetworkSingleton<VehicleManager>.Instance;
            var roadSystem = AstarPath.active;
            if (manager == null || manager.VehiclePrefabs == null || roadSystem == null) return;

            var prefab = manager.VehiclePrefabs.ToArray().Where(car =>
                car != null && car.Agent != null && car.Seats != null && car.Seats.Length >= 2)
                .OrderByDescending(car => car.Seats.Length >= battle.AttackerCount)
                .ThenByDescending(car => car.Seats.Length)
                .FirstOrDefault();
            if (prefab == null || !TryRoadRoute(roadSystem, battle.MeetingPoint, out var route))
            {
                AbortArrival(battle, "nenhuma rota de carro com desembarque acess�vel");
                return;
            }

            Vector3 heading = route[1] - route[0];
            heading.y = 0;
            var spawnRotation = Quaternion.LookRotation(heading.normalized);
            if (!SampleStreet(route[0], null, out var street))
            {
                AbortArrival(battle, "n�o encontrou o piso da rua na partida");
                return;
            }
            Vector3 start = street + Vector3.up * 0.75f;
            var vehicle = manager.SpawnAndReturnVehicle(prefab.VehicleCode, start, spawnRotation, false);
            if (vehicle == null)
            {
                AbortArrival(battle, "o jogo n�o criou o ve�culo");
                return;
            }

            var car = new ArrivalCar { Vehicle = vehicle, StartPoint = start };
            battle.Cars.Add(car);
            battle.VehicleRoute = route;
            battle.Waypoint = 1;
            battle.VehiclePosition = route[0];
            battle.AttackerCount = Mathf.Min(battle.AttackerCount, prefab.Seats.Length);
            if (vehicle.Rb != null)
            {
                car.ControlledArrival = true;
                if (!vehicle.Rb.isKinematic)
                {
                    vehicle.Rb.velocity = Vector3.zero;
                    vehicle.Rb.angularVelocity = Vector3.zero;
                }
                vehicle.Rb.isKinematic = true;
            }
            vehicle.Agent?.StopNavigating();
            if (vehicle.Agent != null)
            {
                car.AgentWasEnabled = vehicle.Agent.enabled;
                vehicle.Agent.enabled = false;
            }
            vehicle.StopVehicle();
            vehicle.SetIsBraking(true);
            car.Clearance = RoadClearance(vehicle);
            HoldRoadVehicle(car, street + Vector3.up * car.Clearance, spawnRotation);
            SetGangPaint(vehicle, battle.Attacker);
            battle.Arrival = Arrival.Driving;
            battle.ArrivalDeadline = Time.unscaledTime + 65f;
            mod.LoggerInstance.Msg($"Encontro em {blockName.GetValue(battle.Block)}: carro iniciado, {route.Count} pontos na rota.");
        }

        private static bool TryRoadRoute(AstarPath roads, Vector3 meetingPoint, out List<Vector3> route)
        {
            route = null;
            var graphs = roads.graphs;
            if (graphs == null) return false;
            string driveGraph = Il2CppScheduleOne.Vehicles.AI.VehicleAgent.VehicleGraphName;
            string roadGraph = Il2CppScheduleOne.Vehicles.AI.VehicleAgent.RoadNodesGraphName;
            foreach (var graph in graphs.ToArray().Where(graph => graph != null &&
                (graph.name == driveGraph || graph.name == roadGraph ||
                 (!string.IsNullOrEmpty(graph.name) && (graph.name.IndexOf("road", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    graph.name.IndexOf("vehicle", StringComparison.OrdinalIgnoreCase) >= 0))))
                .OrderByDescending(graph => graph.name == driveGraph))
            {
                var mask = GraphMask.FromGraph(graph);
                var constraint = NNConstraint.Default;
                constraint.graphMask = mask;
                var starts = new List<Vector3>();
                var destinations = new List<Vector3>();
                for (int i = 0; i < 16; i++)
                {
                    float angle = i * Mathf.PI / 8f;
                    Vector3 outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    var from = roads.GetNearest(meetingPoint + outward * 64f, constraint);
                    if (from.node != null && (from.position - meetingPoint).sqrMagnitude >= 1024f &&
                        (from.position - meetingPoint).sqrMagnitude <= 14400f)
                        AddDistinct(starts, from.position);

                    foreach (float radius in new[] { 8f, 20f, 42f })
                    {
                        var to = roads.GetNearest(meetingPoint + outward * radius, constraint);
                        if (to.node == null || (to.position - meetingPoint).sqrMagnitude > 4225f) continue;
                        if (TryUnloadingPoint(to.position, outward, meetingPoint, out _))
                            AddDistinct(destinations, to.position);
                    }
                }
                foreach (Vector3 end in destinations.OrderBy(x => (x - meetingPoint).sqrMagnitude).Take(4))
                {
                    foreach (Vector3 start in starts.OrderBy(x => (x - end).sqrMagnitude).Where(x => (x - end).sqrMagnitude >= 625f).Take(4))
                    {
                        var path = ABPath.Construct(start, end, null);
                        path.nnConstraint.graphMask = mask;
                        AstarPath.StartPath(path, false);
                        path.BlockUntilCalculated();
                        if (path.error || path.vectorPath == null || path.vectorPath.Count < 2) continue;
                        var points = new List<Vector3>();
                        foreach (Vector3 point in path.vectorPath)
                            if (points.Count == 0 || (point - points[points.Count - 1]).sqrMagnitude > 0.36f) points.Add(point);
                        if (points.Count < 2 || !TryUnloadingPoint(points[points.Count - 1],
                            points[points.Count - 1] - points[points.Count - 2], meetingPoint, out _)) continue;
                        float distance = 0f;
                        for (int i = 1; i < points.Count; i++) distance += Vector3.Distance(points[i - 1], points[i]);
                        Vector3 heading = points[1] - points[0];
                        heading.y = 0;
                        if (distance < 24f || distance > 170f || heading.sqrMagnitude < 0.01f) continue;
                        if (Physics.OverlapBox(points[0] + Vector3.up, new Vector3(1.0f, 0.65f, 2.3f),
                            Quaternion.LookRotation(heading.normalized), ~0, QueryTriggerInteraction.Ignore).Any(hit => hit != null))
                            continue;
                        route = points;
                        return true;
                    }
                }
            }
            return false;
        }

        private static void AddDistinct(List<Vector3> points, Vector3 point)
        {
            if (points.All(other => (other - point).sqrMagnitude > 9f)) points.Add(point);
        }

        private static bool TryUnloadingPoint(Vector3 car, Vector3 forward, Vector3 meeting, out Vector3 result)
        {
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.1f) forward = Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, forward.normalized);
            foreach (float sideOffset in new[] { 3f, -3f, 4.5f, -4.5f })
            {
                Vector3 door = car + side * sideOffset;
                if (!WalkOutside(meeting, door, out var point) || (point - car).sqrMagnitude < 5f ||
                    (point - door).sqrMagnitude > 6.25f) continue;
                result = point;
                return true;
            }
            result = default;
            return false;
        }

        private static void DriveArrival(Battle battle)
        {
            var car = battle.Cars[0];
            if (car.Vehicle == null)
            {
                AbortArrival(battle, "ve�culo removido");
                return;
            }
            var route = battle.VehicleRoute;
            Vector3 next = route[battle.Waypoint];
            Vector3 delta = next - battle.VehiclePosition;
            if (delta.sqrMagnitude <= 0.18f)
            {
                if (++battle.Waypoint < route.Count) return;
                ParkForDisembark(battle, car);
                return;
            }

            Vector3 direction = delta.normalized;
            float step = Mathf.Min(delta.magnitude, Mathf.Min(Time.unscaledDeltaTime, 0.04f) * 3.5f);
            var carRoot = car.Vehicle.transform;
            if (Physics.SphereCastAll(carRoot.position + Vector3.up * 0.65f, 0.53f, direction,
                    Mathf.Max(1.9f, step), ~0, QueryTriggerInteraction.Ignore)
                .Any(hit => hit.collider != null && !hit.collider.transform.IsChildOf(carRoot) && hit.collider.transform != carRoot))
            {
                if (battle.Waypoint >= 2 && (battle.VehiclePosition - battle.MeetingPoint).sqrMagnitude <= 2500f &&
                    TryUnloadingPoint(battle.VehiclePosition, carRoot.forward, battle.MeetingPoint, out _))
                    ParkForDisembark(battle, car);
                return;
            }

            Vector3 proposed = battle.VehiclePosition + direction * step;
            if (!SampleStreet(proposed, carRoot, out var street)) return;
            Vector3 grounded = street + Vector3.up * car.Clearance;
            if (Mathf.Abs(grounded.y - carRoot.position.y) > 0.8f) return;
            battle.VehiclePosition = proposed;
            direction.y = 0f;
            var rotation = direction.sqrMagnitude > 0.01f
                ? Quaternion.RotateTowards(carRoot.rotation, Quaternion.LookRotation(direction.normalized), 65f * Time.unscaledDeltaTime)
                : carRoot.rotation;
            HoldRoadVehicle(car, grounded, rotation);
        }

        private static void ParkForDisembark(Battle battle, ArrivalCar car)
        {
            car.Vehicle.StopVehicle();
            car.Vehicle.SetIsBraking(true);
            car.Parked = true;
            battle.Arrival = Arrival.Disembarking;
            battle.ArrivalCheck = Time.unscaledTime + 0.4f;
            battle.ArrivalDeadline = Time.unscaledTime + 8f;
        }

        private static void PlaceAttackers(Battle battle)
        {
            var car = battle.Cars[0];
            if (car.Vehicle == null || !TryUnloadingPoint(car.Vehicle.transform.position,
                car.Vehicle.transform.forward, battle.MeetingPoint, out var door))
            {
                AbortArrival(battle, "desembarque bloqueado");
                return;
            }

            var occupied = battle.Defenders.Concat(battle.Attackers).Select(unit => unit.SpawnPoint).ToList();
            Vector3 fromCar = door - car.Vehicle.transform.position;
            fromCar.y = 0f;
            if (fromCar.sqrMagnitude < 0.1f) fromCar = car.Vehicle.transform.right;
            Spawn(battle.Attackers, battle.Attacker, door, fromCar.normalized, occupied, battle.AttackerCount,
                battle.MeetingPoint, 0.5f, 5.5f);
            if (battle.Attackers.Count < 2) return;
            car.Passengers.AddRange(battle.Attackers);
            BeginFirefight(battle);
            mod.LoggerInstance.Msg($"Encontro em {blockName.GetValue(battle.Block)}: {battle.Attackers.Count} atacantes desembarcaram.");
        }

        private static void RestoreCarPhysics(ArrivalCar car)
        {
            if (!car.ControlledArrival || car.Vehicle == null) return;
            if (car.Vehicle.Agent != null) car.Vehicle.Agent.enabled = car.AgentWasEnabled;
            if (car.Vehicle.Rb != null)
            {
                car.Vehicle.Rb.isKinematic = false;
                car.Vehicle.Rb.velocity = Vector3.zero;
                car.Vehicle.Rb.angularVelocity = Vector3.zero;
            }
            car.ControlledArrival = false;
        }

        private static bool SampleStreet(Vector3 reference, Transform ignored, out Vector3 street)
        {
            street = reference;
            float heightError = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(reference + Vector3.up * 2.5f, Vector3.down, 6f,
                ~0, QueryTriggerInteraction.Ignore))
            {
                var collider = hit.collider;
                if (collider == null || hit.normal.y < 0.75f ||
                    (ignored != null && (collider.transform == ignored || collider.transform.IsChildOf(ignored))) ||
                    collider.attachedRigidbody != null) continue;
                float error = Mathf.Abs(hit.point.y - reference.y);
                if (error >= heightError || error > 1.8f) continue;
                heightError = error;
                street = hit.point;
            }
            return !float.IsPositiveInfinity(heightError);
        }

        private static float RoadClearance(LandVehicle vehicle)
        {
            float bottom = vehicle.transform.position.y;
            foreach (var collider in vehicle.GetComponentsInChildren<Collider>(false))
            {
                if (collider == null || collider.isTrigger || !collider.enabled) continue;
                Bounds bounds = collider.bounds;
                if (bounds.size.y < 0.06f || bounds.size.y > 4f) continue;
                bottom = Mathf.Min(bottom, bounds.min.y);
            }
            return Mathf.Clamp(vehicle.transform.position.y - bottom + 0.12f, 0.22f, 1.25f);
        }

        private static void HoldRoadVehicle(ArrivalCar car, Vector3 position, Quaternion rotation)
        {
            if (car.Vehicle == null) return;
            var rigidbody = car.Vehicle.Rb;
            if (rigidbody != null)
            {
                if (!rigidbody.isKinematic)
                {
                    rigidbody.velocity = Vector3.zero;
                    rigidbody.angularVelocity = Vector3.zero;
                    rigidbody.isKinematic = true;
                }
                rigidbody.position = position;
                rigidbody.rotation = rotation;
            }
            car.Vehicle.transform.SetPositionAndRotation(position, rotation);
        }


        private static void AbortArrival(Battle battle, string reason)
        {
            string district = blockName.GetValue(battle.Block) as string;
            mod.LoggerInstance.Warning($"Encontro em {district} cancelado na etapa {battle.Arrival}: {reason}.");
            Cancel();
            notify.Invoke(null, new object[] { "TurfWars", English() ? "The encounter could not start." : "O encontro n�o p�de come�ar." });
        }
    }
}


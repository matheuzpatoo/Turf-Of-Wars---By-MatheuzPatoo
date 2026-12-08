using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppScheduleOne.Combat;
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
            battle.Arrival = Arrival.Preparing;
            battle.ArrivalDeadline = Time.unscaledTime + 9f;
            battle.ArrivalCheck = Time.unscaledTime;
            battle.DefenderCount = Random.Range(2, 7);
            battle.AttackerCount = Random.Range(2, 7);
            return true;
        }

        private static void UpdateArrival(Battle battle)
        {
            if (Time.unscaledTime >= battle.ArrivalDeadline)
            {
                string district = blockName.GetValue(battle.Block) as string;
                mod.LoggerInstance.Warning($"Encontro em {district} cancelado em {battle.Arrival}: posi��es externas insuficientes ou inacess�veis.");
                Cancel();
                return;
            }
            if (Time.unscaledTime < battle.ArrivalCheck) return;
            battle.ArrivalCheck = Time.unscaledTime + 0.5f;
            if (battle.Arrival == Arrival.Preparing)
            {
                PrepareFootGroups(battle);
                return;
            }

            bool defendersReady = AdvanceGroup(battle.Defenders);
            bool attackersReady = AdvanceGroup(battle.Attackers);
            if (!defendersReady || !attackersReady) return;
            BeginFirefight(battle);
            mod.LoggerInstance.Msg($"Encontro em {blockName.GetValue(battle.Block)}: os dois lados est�o em posi��o.");
        }

        private static void PrepareFootGroups(Battle battle)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                float angle = Random.Range(0f, Mathf.PI * 2f);
                Vector3 side = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var occupied = new List<Vector3>();
                if (!TrySpawnPoint(battle.Corner, -side, occupied, null, 5f, 10f, out var defense)) continue;
                occupied.Add(defense);
                if (!TrySpawnPoint(battle.Corner, side, occupied, defense, 5f, 10f, out var attackPoint) ||
                    !ClearShot(defense, attackPoint)) continue;
                occupied.Add(attackPoint);

                var defenderStations = CollectStations(defense, -side, attackPoint, occupied, battle.DefenderCount);
                var attackerStations = CollectStations(attackPoint, side, defense, occupied, battle.AttackerCount);
                if (defenderStations.Count < 2 || attackerStations.Count < 2) continue;

                Spawn(battle.Defenders, battle.Defender, defense, -side, occupied, defenderStations.Count, defense, 13f, 26f);
                Spawn(battle.Attackers, battle.Attacker, attackPoint, side, occupied, attackerStations.Count, attackPoint, 13f, 26f);
                if (!AssignStations(battle.Defenders, defenderStations) || !AssignStations(battle.Attackers, attackerStations))
                {
                    foreach (var unit in battle.Defenders.Concat(battle.Attackers)) Release(unit);
                    battle.Defenders.Clear();
                    battle.Attackers.Clear();
                    continue;
                }
                battle.Arrival = Arrival.Approaching;
                battle.ArrivalDeadline = Time.unscaledTime + 35f;
                battle.ArrivalCheck = Time.unscaledTime;
                mod.LoggerInstance.Msg($"Encontro em {blockName.GetValue(battle.Block)}: dois grupos a caminho das posi��es externas.");
                return;
            }
        }

        private static List<Vector3> CollectStations(Vector3 anchor, Vector3 side, Vector3 opponent,
            List<Vector3> occupied, int count)
        {
            var positions = new List<Vector3> { anchor };
            for (int i = 0; i < count * 3 && positions.Count < count; i++)
            {
                if (!TrySpawnPoint(anchor, side, occupied, anchor, 1.5f, 5.5f, out var point) ||
                    !ClearShot(point, opponent)) continue;
                occupied.Add(point);
                positions.Add(point);
            }
            return positions;
        }

        private static bool AssignStations(List<Combatant> members, List<Vector3> stations)
        {
            foreach (var unit in members.ToArray())
            {
                int index = stations.FindIndex(station => WalkOutside(unit.SpawnPoint, station, out _));
                if (index < 0)
                {
                    members.Remove(unit);
                    Release(unit);
                    continue;
                }
                unit.Station = stations[index];
                unit.HasStation = true;
                stations.RemoveAt(index);
            }
            return members.Count >= 2;
        }

        private static bool AdvanceGroup(List<Combatant> members)
        {
            bool ready = true;
            foreach (var unit in members)
            {
                if (!IsUp(unit)) continue;
                if (!HoldStation(unit)) ready = false;
            }
            return ready && members.Any(IsUp);
        }

        private static bool HoldStation(Combatant unit)
        {
            var npc = Native(unit);
            if (!unit.HasStation || npc == null || npc.Movement == null) return false;
            var position = npc.transform.position;
            if (!npc.isInBuilding && !(bool)covered.Invoke(null, new object[] { position }) &&
                (position - unit.Station).sqrMagnitude <= 2.25f)
            {
                if (!unit.AtStation)
                {
                    npc.Movement.Stop();
                    npc.Movement.SpeedController?.RemoveSpeedControl("TurfWarsSprint");
                }
                unit.AtStation = true;
                return true;
            }

            unit.AtStation = false;
            if (Time.time < unit.NextMove) return false;
            unit.NextMove = Time.time + 0.8f;
            standDown.Invoke(unit.Fighter, null);
            unit.Target = null;
            unit.PlayerTarget = null;
            unit.PoliceTarget = IntPtr.Zero;
            if (WalkOutside(position, unit.Station, out var destination))
                Move(unit, destination, false, true);
            else if (npc.isInBuilding || (bool)covered.Invoke(null, new object[] { position }))
                npc.Movement.SetDestination(unit.Station);
            return false;
        }

        private static bool AllowCombatReposition(CombatBehaviour __instance)
        {
            var battle = current;
            var npc = __instance?.Npc;
            if (battle == null || battle.Pending || npc == null) return true;
            return !battle.Defenders.Concat(battle.Attackers).Any(unit => unit.HasStation && Native(unit) == npc);
        }
    }
}


using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class MatchSession
    {
        readonly Dictionary<BattleActor, UnitRuntime> units = new Dictionary<BattleActor, UnitRuntime>();
        readonly List<CampRuntime> camps = new List<CampRuntime>();
        readonly List<UnitRuntime> placedTowers = new List<UnitRuntime>();
        float nextWave = float.PositiveInfinity;
        int waveNumber;

        internal bool HasSpawnedWave { get; private set; }

        public MatchUnit UnitFor(BattleActor actor) => TryGetUnit(actor, out var unit) ? unit : null;
        public float PlacementYaw(BattleActor actor) =>
            actor != null && units.TryGetValue(actor, out var unit) ? unit.Yaw : 0;
        public float PlacementWidth(BattleActor actor) =>
            actor != null && units.TryGetValue(actor, out var unit) ? unit.Tower?.VisualWidth ?? 0 : 0;

        void PrepareWorld(Func<Vector2, Vector2, bool> canReach)
        {
            AddCrystal(0, Map.TeamACrystal, Map.Match.TeamACrystalUnit ?? Map.Match.CrystalUnit);
            AddCrystal(1, Map.TeamBCrystal, Map.Match.TeamBCrystalUnit ?? Map.Match.CrystalUnit);
            foreach (var tower in Map.Match.Towers)
            {
                var spec = FindUnit(tower.Unit);
                if (spec == null) continue;
                var runtime = Spawn(spec, BattleUnitKind.Tower, tower.Team, PackPoint(tower.Position), tower.Yaw, tower.Id);
                runtime.Tower = tower;
                runtime.Lane = FindLane(tower.Lane);
                placedTowers.Add(runtime);
            }
            foreach (var camp in Map.Match.Camps)
            {
                if (camp.Members.Count == 0) continue;
                camps.Add(new CampRuntime(camp));
                if (canReach != null && !canReach(bases[0], PackPoint(camp.Position)) &&
                    !canReach(bases[1], PackPoint(camp.Position)))
                    Report($"营地 {camp.Id} 从两队出生点均不可达");
            }
            nextWave = Map.Match.Wave?.First ?? float.PositiveInfinity;
            AdvanceWaves(0);
            AdvanceCamps(0);
        }

        void AddCrystal(int team, Vector3 position, string id)
        {
            MatchUnit spec = FindUnit(id);
            Spawn(spec, BattleUnitKind.Crystal, team, PackPoint(position), 0, team == 0 ? "己方水晶" : "对方水晶");
        }

        UnitRuntime Spawn(MatchUnit spec, BattleUnitKind kind, int team, Vector2 point, float yaw, string fallbackName)
        {
            var stats = new Dictionary<string, float>(BattleActor.Names);
            var book = spec?.Battle;
            if (book != null)
                foreach (var stat in book.Stats) stats[stat.Key] = stat.Value;
            if (kind == BattleUnitKind.Crystal && !stats.ContainsKey("maxHealth")) stats["maxHealth"] = Map.CrystalHealth;
            if (spec != null) stats["attackRange"] = Mathf.Max(0, spec.AttackRange * 100);

            float minutes = TimeSeconds / 60;
            if (book != null)
            {
                foreach (var growth in book.Growth)
                {
                    if (!stats.TryGetValue(growth.Key, out float first)) first = BattleActor.Default(growth.Key);
                    float value = BattleSession.Number(first + growth.Value * minutes);
                    if (spec.GrowthCaps.TryGetValue(growth.Key, out float limit)) value = Mathf.Min(value, limit);
                    stats[growth.Key] = value;
                }
            }

            var actor = Battle.AddMapUnit(spec?.Name ?? fallbackName, kind, team, point, stats, book, spec?.ModelPath, Map.PackageRoot);
            float radians = yaw * Mathf.Deg2Rad;
            actor.Facing = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));
            var runtime = new UnitRuntime(actor, spec, point, yaw, minutes);
            units.Add(actor, runtime);
            return runtime;
        }

        void AdvanceWaves(float now)
        {
            var wave = Map.Match.Wave;
            if (wave == null || now < nextWave) return;
            waveNumber++;
            nextWave = wave.Interval > 0 ? nextWave + wave.Interval : float.PositiveInfinity;

            foreach (string laneId in wave.Lanes)
            {
                MatchLane lane = FindLane(laneId);
                if (lane == null || lane.Path.Count < 2) continue;
                for (int team = 0; team < 2; team++)
                {
                    var formation = WaveUnits(wave, lane, team).Select(FindUnit).Where(spec => spec != null).ToArray();
                    int normalCount = formation.Count(spec => spec.WaveAdvance <= 0);
                    int normalIndex = 0;
                    foreach (var spec in formation)
                    {
                        bool ownAdvance = spec.WaveAdvance > 0;
                        float ahead = (ownAdvance ? spec.WaveAdvance : wave.SpawnDistance) * 100;
                        float side = ownAdvance ? 0 : (normalIndex++ - (normalCount - 1) * .5f) * wave.Spacing * 100;
                        Vector2 start = LaneSpawn(lane, team, ahead, side, out int waypoint, out Vector2 facing);
                        var unit = Spawn(spec, BattleUnitKind.Minion, team, start, 0, spec.Id);
                        HasSpawnedWave = true;
                        unit.Lane = lane;
                        unit.LaneIndex = waypoint;
                        unit.Actor.Facing = facing;
                    }
                }
            }
        }

        static Vector2 LaneSpawn(MatchLane lane, int team, float ahead, float side,
            out int waypoint, out Vector2 facing)
        {
            var path = lane.Path;
            int direction = team == 0 ? 1 : -1;
            int first = team == 0 ? 0 : path.Count - 1;
            int last = team == 0 ? path.Count - 1 : 0;
            Vector2 point = PackPoint(path[first]);
            facing = team == 0 ? Vector2.right : Vector2.left;
            waypoint = first + direction;
            ahead = Mathf.Max(0, ahead);
            while (first != last)
            {
                waypoint = first + direction;
                Vector2 next = PackPoint(path[waypoint]);
                Vector2 segment = next - point;
                float length = segment.magnitude;
                if (length > .01f)
                {
                    facing = segment / length;
                    if (ahead <= length)
                    {
                        point += facing * ahead;
                        break;
                    }
                    ahead -= length;
                }
                point = next;
                first = waypoint;
            }
            return point + new Vector2(facing.y, -facing.x) * side;
        }

        IReadOnlyList<string> WaveUnits(MatchWave wave, MatchLane lane, int team)
        {
            IReadOnlyList<string> selection = wave.Units;
            foreach (var variant in wave.Variants)
            {
                if (variant.Every > 1 && waveNumber % variant.Every != 0) continue;
                if (variant.EnemyStructureDestroyed && !placedTowers.Any(unit => unit.Tower.WaveDefense &&
                    unit.Actor.Team != team && !unit.Actor.Alive && BattleActor.Names.Equals(unit.Tower.Lane, lane.Id)))
                    continue;
                if (variant.When != null && variant.When.Evaluate(name =>
                {
                    if (BattleActor.Names.Equals(name, "wave")) return waveNumber;
                    if (BattleActor.Names.Equals(name, "minutes")) return Mathf.Floor(TimeSeconds / 60);
                    return BattleActor.Names.Equals(name, "time") ? TimeSeconds : 0;
                }, () => Report("兵线条件结果不是有限数字，已忽略该条件")) == 0) continue;
                var entries = team == 0 ? variant.TeamAUnits : variant.TeamBUnits;
                if (entries != null && entries.Count > 0) selection = entries;
            }
            return selection;
        }

        void AdvanceCamps(float now)
        {
            foreach (var camp in camps)
            {
                if (now < camp.SpawnAt) continue;
                camp.SpawnAt = float.PositiveInfinity;
                camp.Members.Clear();
                foreach (var member in camp.Spec.Members)
                {
                    MatchUnit spec = FindUnit(member.Unit);
                    if (spec == null) continue;
                    var unit = Spawn(spec, BattleUnitKind.Monster, -1, PackPoint(member.Position), member.Yaw, member.Unit);
                    unit.Camp = camp;
                    camp.Members.Add(unit);
                }
            }
        }

        void UpdateUnit(UnitRuntime unit, float now)
        {
            switch (unit.Actor.Kind)
            {
                case BattleUnitKind.Tower:
                    UpdateTower(unit, now);
                    break;
                case BattleUnitKind.Minion:
                    UpdateMinion(unit, now);
                    break;
                case BattleUnitKind.Monster:
                    UpdateMonster(unit, now);
                    break;
            }
        }

        void UpdateTower(UnitRuntime unit, float now)
        {
            BattleActor source = unit.Actor;
            if (unit.Spec == null || unit.Spec.AttackRange <= 0) return;
            float range = unit.Spec.AttackRange * 100;
            // Lane minions absorb fire before heroes, as in the former tower target loop.
            BattleActor target = FindTarget(unit, range, candidate => candidate.Kind == BattleUnitKind.Minion) ??
                FindTarget(unit, range, candidate => candidate.Kind == BattleUnitKind.Hero || candidate.Kind == BattleUnitKind.Summon);
            if (target != null && SightLine(source.Position, target.Position))
                Attack(unit, target, now);
            source.Facing = new Vector2(Mathf.Sin(unit.Yaw * Mathf.Deg2Rad), Mathf.Cos(unit.Yaw * Mathf.Deg2Rad));
        }

        void UpdateMinion(UnitRuntime unit, float now)
        {
            BattleActor source = unit.Actor;
            float range = Mathf.Max(source.AttackRange, Sight(source));
            if (unit.Target != null && !CanEngage(unit, unit.Target, range)) unit.Target = null;
            if (Battle.Tick >= unit.NextScan)
            {
                unit.Target = FindTarget(unit, range);
                unit.NextScan = Battle.Tick + 6;
            }
            if (unit.Target != null)
            {
                if (Within(source.Position, unit.Target.Position, source.AttackRange) && SightLine(source.Position, unit.Target.Position))
                {
                    Battle.QueueMove(source, Vector2.zero);
                    Attack(unit, unit.Target, now);
                }
                else Walk(source, unit.Target.Position);
                return;
            }

            if (unit.Lane == null || unit.Lane.Path.Count < 2) return;
            if (unit.LaneFinished)
            {
                Walk(source, MapCrystal(1 - source.Team));
                return;
            }
            var path = unit.Lane.Path;
            Vector2 goal = PackPoint(path[unit.LaneIndex]);
            if (Within(source.Position, goal, 35))
            {
                unit.LaneIndex += source.Team == 0 ? 1 : -1;
                if (unit.LaneIndex < 0 || unit.LaneIndex >= path.Count)
                {
                    unit.LaneFinished = true;
                    Walk(source, MapCrystal(1 - source.Team));
                    return;
                }
                goal = PackPoint(path[unit.LaneIndex]);
            }
            Walk(source, goal);
        }

        Vector2 MapCrystal(int team) => PackPoint(team == 0 ? Map.TeamACrystal : Map.TeamBCrystal);

        void UpdateMonster(UnitRuntime unit, float now)
        {
            var source = unit.Actor;
            if (!unit.Returning && (!Within(source.Position, unit.Home, Leash(unit)) ||
                unit.Target != null && !MonsterTarget(unit, unit.Target)))
                ReturnHome(unit);
            if (unit.Returning)
            {
                if (Within(source.Position, unit.Home, 35) || source.Stat("moveSpeed") <= 0)
                {
                    Battle.ResetUnit(source, unit.Home, unit.Spec.ReturnHeal);
                    source.Facing = new Vector2(Mathf.Sin(unit.Yaw * Mathf.Deg2Rad), Mathf.Cos(unit.Yaw * Mathf.Deg2Rad));
                    unit.Returning = false;
                }
                else Walk(source, unit.Home);
                return;
            }

            if (unit.Spec.Target == MatchUnitTarget.Attacker && !source.IsCasting && MonsterTarget(unit, unit.Aggressor))
                unit.Target = unit.Aggressor;
            if (unit.Target == null && unit.Spec.Mode == MatchUnitMode.Aggressive && Battle.Tick >= unit.NextScan)
            {
                unit.Target = FindTarget(unit, Sight(source), candidate => MonsterTarget(unit, candidate));
                unit.NextScan = Battle.Tick + 6;
            }
            if (unit.Target == null)
            {
                Battle.QueueMove(source, Vector2.zero);
                return;
            }
            if (Within(source.Position, unit.Target.Position, source.AttackRange) && SightLine(source.Position, unit.Target.Position))
            {
                unit.Stuck = 0;
                Battle.QueueMove(source, Vector2.zero);
                Attack(unit, unit.Target, now);
            }
            else if (source.Stat("moveSpeed") > 0)
            {
                bool moving = source.MoveDirection.sqrMagnitude > .01f;
                bool blocked = moving && !source.HasStatus("root") && !source.HasStatus("stun") &&
                    (unit.LastPosition - source.Position).sqrMagnitude < .01f;
                unit.Stuck = blocked ? unit.Stuck + 1 : 0;
                if (unit.Stuck >= 60) ReturnHome(unit);
                else Walk(source, unit.Target.Position);
            }
            unit.LastPosition = source.Position;
        }

        void Provoke(UnitRuntime monster, BattleActor attacker)
        {
            if (monster.Returning || !MonsterTarget(monster, attacker)) return;
            SetProvocation(monster, attacker);
            if (!monster.Spec.HelpCamp) return;
            foreach (var other in monster.Camp.Members)
                if (other != monster && other.Actor.Alive && !other.Returning && other.Spec.HelpCamp &&
                    MonsterTarget(other, attacker))
                    SetProvocation(other, attacker);
        }

        void SetProvocation(UnitRuntime unit, BattleActor attacker)
        {
            unit.Aggressor = attacker;
            if (unit.Actor.IsCasting) return;
            if (unit.Spec.Target == MatchUnitTarget.Attacker)
            {
                unit.Target = attacker;
                return;
            }
            var chosen = FindTarget(unit, Mathf.Max(Sight(unit.Actor), unit.Actor.AttackRange),
                candidate => MonsterTarget(unit, candidate));
            unit.Target = chosen ?? attacker;
        }

        bool MonsterTarget(UnitRuntime unit, BattleActor target)
        {
            return target != null && target.Alive && target.Team >= 0 && !target.IsStructure &&
                !target.HasStatus("invisible") && !target.HasStatus("untargetable") &&
                Within(target.Position, unit.Home, Leash(unit));
        }

        static float Leash(UnitRuntime unit) => Mathf.Max(0, unit.Spec.Leash * 100);

        void ReturnHome(UnitRuntime unit)
        {
            unit.Returning = true;
            unit.Target = null;
            unit.Aggressor = null;
            unit.Stuck = 0;
            Battle.ResetUnit(unit.Actor, unit.Actor.Position, unit.Spec.ReturnHeal);
        }

        void Attack(UnitRuntime unit, BattleActor target, float now)
        {
            BattleActor source = unit.Actor;
            if (source.IsCasting || source.HasStatus("stun")) return;
            foreach (var option in unit.Spec.Skills)
            {
                var skill = option.Skill;
                if (skill == null || source.HasStatus("silence") || source.Cooldown(option.Id) > 0 ||
                    unit.StrikeReady.TryGetValue(option.Id, out float ready) && now < ready) continue;
                float range = skill.Range > 0 ? skill.Range : source.AttackRange;
                if (!Within(source.Position, target.Position, range)) continue;
                if (option.Trigger != null && option.Trigger.Evaluate(name => UnitValue(name, source, target),
                    () => Report($"单位 {unit.Spec.Id} 的技能条件不是有限数字")) == 0) continue;
                if (option.Damage.HasValue)
                {
                    unit.StrikeReady[option.Id] = now + Mathf.Max(BattleSession.TickSeconds, skill.CooldownAt(1));
                    Battle.QueueWorldStrike(source, target, option.Damage.Value);
                }
                else Battle.QueueSkill(source, option.Id, target.Position, target);
                return;
            }
            if (Within(source.Position, target.Position, source.AttackRange))
                Battle.QueueAttack(source, target.Position, target);
        }

        static float UnitValue(string name, BattleActor source, BattleActor target)
        {
            if (BattleActor.Names.Equals(name, "distance")) return Vector2.Distance(source.Position, target.Position);
            bool readTarget = name.StartsWith("target.", StringComparison.OrdinalIgnoreCase);
            BattleActor actor = readTarget ? target : source;
            string key = readTarget ? name.Substring(7) : name.StartsWith("self.", StringComparison.OrdinalIgnoreCase) ? name.Substring(5) : name;
            if (BattleActor.Names.Equals(key, "health")) return actor.Health;
            if (BattleActor.Names.Equals(key, "healthPercent")) return actor.MaxHealth > 0 ? 100 * actor.Health / actor.MaxHealth : 0;
            return actor.Variables.TryGetValue(key, out float variable) ? variable : actor.Stat(key);
        }

        BattleActor FindTarget(UnitRuntime unit, float range, Func<BattleActor, bool> additional = null)
        {
            if (range <= 0) return null;
            BattleActor selected = null;
            float best = float.PositiveInfinity;
            foreach (var candidate in Battle.Actors)
            {
                if (!CanEngage(unit, candidate, range) || additional != null && !additional(candidate)) continue;
                float key = unit.Spec.Target == MatchUnitTarget.LowestHealth
                    ? candidate.Health : (candidate.Position - unit.Actor.Position).sqrMagnitude;
                if (key >= best) continue;
                best = key;
                selected = candidate;
            }
            return selected;
        }

        bool CanEngage(UnitRuntime unit, BattleActor target, float range)
        {
            BattleActor source = unit.Actor;
            return target != null && target != source && target.Team >= 0 && target.Team != source.Team &&
                target.Alive && Within(source.Position, target.Position, range) &&
                !target.HasStatus("untargetable") && !target.HasStatus("invisible") && AllowsTarget(source, target) &&
                (source.Team < 0 ? HasLocalSight(source.Position, target.Position) : IsVisible(source.Team, target));
        }

        void Walk(BattleActor actor, Vector2 goal)
        {
            Vector2 step = NextPath(actor.Position, goal) - actor.Position;
            float travel = Mathf.Max(1, actor.Stat("moveSpeed") * BattleSession.TickSeconds);
            Battle.QueueMove(actor, Vector2.ClampMagnitude(step / travel, 1));
        }

        float Sight(BattleActor actor)
        {
            if (units.TryGetValue(actor, out var unit) && unit.Spec != null &&
                (unit.Spec.Sight > 0 || actor.Kind != BattleUnitKind.Crystal))
                return unit.Spec.Sight * 100;
            return actor.Kind == BattleUnitKind.Crystal || participants.ContainsKey(actor) ? rules.HeroSight * 100 : 0;
        }

        bool AllowsTarget(BattleActor source, BattleActor target)
        {
            if (target?.Kind == BattleUnitKind.Ward) return source?.Kind == BattleUnitKind.Hero && source.Team != target.Team;
            if (source == null || target == null || source.Team == target.Team) return true;
            if (target.Kind == BattleUnitKind.Crystal &&
                placedTowers.Any(unit => unit.Tower.GuardsCrystal && unit.Actor.Team == target.Team && unit.Actor.Alive)) return false;
            return !units.TryGetValue(target, out var runtime) || !runtime.Returning;
        }

        bool AllowsDamage(BattleActor source, BattleActor target)
        {
            if (source == null || target == null || !units.TryGetValue(target, out var unit) || unit.Camp == null)
                return true;
            return MonsterTarget(unit, source) && Within(target.Position, unit.Home, Leash(unit));
        }

        void RemoveDeadFieldUnits()
        {
            var dead = units.Values.Where(unit =>
                (unit.Actor.Kind == BattleUnitKind.Minion || unit.Actor.Kind == BattleUnitKind.Monster) &&
                !unit.Actor.Alive && unit.Actor.DeadAt < Battle.Tick - 1).ToArray();
            foreach (var unit in dead)
            {
                Battle.RemoveMapUnit(unit.Actor);
                units.Remove(unit.Actor);
            }
        }

        sealed class UnitRuntime
        {
            internal readonly BattleActor Actor;
            internal readonly MatchUnit Spec;
            internal readonly Vector2 Home;
            internal readonly float Yaw, Gold, TeamGold;
            internal readonly Dictionary<string, float> StrikeReady = new Dictionary<string, float>(BattleActor.Names);
            internal MatchTower Tower;
            internal MatchLane Lane;
            internal CampRuntime Camp;
            internal BattleActor Target, Aggressor;
            internal Vector2 LastPosition;
            internal int LaneIndex, Stuck;
            internal long NextScan;
            internal bool Returning, LaneFinished;

            internal UnitRuntime(BattleActor actor, MatchUnit spec, Vector2 home, float yaw, float minutes)
            {
                Actor = actor;
                Spec = spec;
                Home = home;
                Yaw = yaw;
                LastPosition = home;
                if (spec == null) return;
                Gold = CappedGold(spec.Gold + spec.GoldGrowth * minutes, spec.GoldCap);
                TeamGold = CappedGold(spec.TeamGold + spec.TeamGoldGrowth * minutes, spec.TeamGoldCap);
            }

            static float CappedGold(float amount, float cap) => cap > 0 ? Mathf.Min(amount, cap) : amount;
        }

        sealed class CampRuntime
        {
            internal readonly MatchCamp Spec;
            internal readonly List<UnitRuntime> Members = new List<UnitRuntime>();
            internal float SpawnAt;

            internal CampRuntime(MatchCamp spec)
            {
                Spec = spec;
                SpawnAt = spec.FirstSpawn;
            }
        }
    }
}

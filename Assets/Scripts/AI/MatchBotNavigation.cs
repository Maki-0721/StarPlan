using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class MatchBot
    {
        readonly Dictionary<int, bool> dodgeRolls = new Dictionary<int, bool>();
        readonly List<int> expiredProjectiles = new List<int>();
        Vector2? dodgeGoal;

        bool WorkCamps(MatchSession match, MatchPlayer player, float radius, long now)
        {
            BattleActor actor = player.Actor;
            var camps = match.Map.Match.Camps;
            var candidates = camps.Where(camp => now * BattleSession.TickSeconds >= camp.FirstSpawn &&
                    (!nextCampSearch.TryGetValue(camp.Id, out long search) || now >= search) &&
                    !UnsafeTower(match, actor, Point(camp.Position)) && ((jungler && farm) ||
                        objective && camp.Members.Any(member => match.Map.Match.Units.TryGetValue(member.Unit, out var unit) &&
                            !string.IsNullOrWhiteSpace(unit.TeamEffect))))
                .OrderBy(camp => (Point(camp.Position) - actor.Position).sqrMagnitude);
            foreach (var camp in candidates)
            {
                Vector2 point = Point(camp.Position);
                if (!jungler && (!InReach(actor.Position, point, profile.HelpRange ?? radius) ||
                    !match.Battle.Actors.Any(ally => ally != actor && ally.Alive && ally.Team == actor.Team &&
                        ally.Kind == BattleUnitKind.Hero && InReach(ally.Position, point, radius)))) continue;
                var monster = match.Battle.Actors.Where(unit => unit.Kind == BattleUnitKind.Monster &&
                        Selectable(match, actor, unit) && InReach(unit.Position, point, radius) &&
                        !camps.Any(other => other != camp &&
                            (Point(other.Position) - unit.Position).sqrMagnitude < (point - unit.Position).sqrMagnitude))
                    .OrderBy(unit => unit.Health).FirstOrDefault();
                if (monster != null)
                {
                    Fight(match, player, monster, now, true);
                    return true;
                }
                if (!jungler) continue;
                if (!InReach(actor.Position, point, Mathf.Max(1, actor.AttackRange)))
                {
                    focus = null;
                    Travel(match, actor, point);
                    return true;
                }
                nextCampSearch[camp.Id] = Delayed(now, Mathf.Max(1, camp.Respawn));
            }
            return false;
        }

        bool TryFinishSiege(MatchSession match, MatchPlayer player, BattleActor opponent, float sight, long now)
        {
            if (match.Mode != null && match.Mode.Win != ModeWin.Crystal) return false;

            var actor = player.Actor;
            float reach = actor.AttackRange;
            float advanceRange = Mathf.Max(sight, profile.HelpRange ?? sight * 2);
            if (!InReach(actor.Position, EnemyBase(match.Map, actor.Team), advanceRange)) return false;

            foreach (var crystal in match.Battle.Actors)
            {
                // Preserve the opening fight. Once an exposed crystal is damaged, finish a siege the team started.
                if (crystal.Kind != BattleUnitKind.Crystal || crystal.Team == actor.Team || crystal.Health >= crystal.MaxHealth ||
                    !InReach(actor.Position, crystal.Position, advanceRange) || !Selectable(match, actor, crystal)) continue;
                if (QueueAttack(match, player, crystal))
                {
                    focus = crystal;
                    return true;
                }

                if (focus == crystal && actor.Cooldown(BattleActor.AttackSlot) > 0 &&
                    InReach(actor.Position, crystal.Position, reach) && ClearPurpose(match, actor.Position, crystal.Position))
                {
                    Hold(match, actor);
                    return true;
                }

                if ((!push && focus != crystal) || HealthPercent(actor) <= profile.RetreatHealth ||
                    opponent != null && InReach(actor.Position, opponent.Position, Mathf.Max(reach, opponent.AttackRange)) ||
                    UnsafeTower(match, actor, crystal.Position) || UnsafeTower(match, actor, (actor.Position + crystal.Position) * .5f))
                    return false;
                Fight(match, player, crystal, now, false);
                return true;
            }
            return false;
        }

        void PushLane(MatchSession match, MatchPlayer player)
        {
            BattleActor actor = player.Actor;
            Vector2 goal;
            if (lane == null || lane.Path.Count < 2)
            {
                goal = EnemyBase(match.Map, actor.Team);
            }
            else
            {
                float progress = LaneProgress(lane, actor.Position, actor.Team, out _);
                int step = Mathf.Min(lane.Path.Count - 1, Mathf.FloorToInt(progress) + 1);
                goal = Waypoint(lane, step, actor.Team);
                float escort = match.Battle.Actors.Where(unit => unit.Team == actor.Team && unit.Alive &&
                        unit.Kind == BattleUnitKind.Minion && OnLane(match, unit))
                    .Select(unit => LaneProgress(lane, unit.Position, actor.Team, out _)).DefaultIfEmpty(-1).Max();
                if (escort >= 0 && progress >= escort && UnsafeTower(match, actor, goal))
                {
                    Hold(match, actor);
                    return;
                }
                if (step >= lane.Path.Count - 1 && InReach(actor.Position, goal, Mathf.Max(1, actor.Stat("moveSpeed") * BattleSession.TickSeconds * 2)))
                    goal = EnemyBase(match.Map, actor.Team);
            }
            if (UnsafeTower(match, actor, goal))
            {
                // Advance to the edge of the danger zone without leaving a friendly wave behind.
                Vector2 safe = actor.Position, unsafePoint = goal;
                for (int i = 0; i < 10; i++)
                {
                    Vector2 point = (safe + unsafePoint) * .5f;
                    if (UnsafeTower(match, actor, point)) unsafePoint = point;
                    else safe = point;
                }
                goal = safe;
            }
            Travel(match, actor, goal);
        }

        bool TryDodge(MatchSession match, BattleActor actor)
        {
            if (actor.IsCasting || actor.HasStatus("stun") || actor.HasStatus("root")) return false;
            if (dodgeGoal.HasValue)
            {
                Vector2 destination = dodgeGoal.Value;
                if (!InReach(actor.Position, destination, Mathf.Max(1, actor.Stat("moveSpeed") * BattleSession.TickSeconds)) &&
                    !UnsafeTower(match, actor, destination))
                {
                    Travel(match, actor, destination);
                    return true;
                }
                dodgeGoal = null;
            }

            float speed = Mathf.Max(0, actor.Stat("moveSpeed"));
            if (speed <= 0 || match.Battle.Projectiles.Count == 0) return false;
            float body = Mathf.Max(0, actor.Stat("collisionRadius"));
            BattleProjectile danger = null;
            float contact = float.PositiveInfinity;
            foreach (var shot in match.Battle.Projectiles)
            {
                if (!ThreatTo(actor, shot) || !TimeToContact(actor.Position, actor.MoveDirection * speed, shot, body, out float seconds) ||
                    seconds >= contact || !match.CanSeePoint(actor.Team, shot.Position)) continue;
                if (!dodgeRolls.TryGetValue(shot.Id, out bool accepts))
                    dodgeRolls[shot.Id] = accepts = Roll(profile.Dodge * (100 - settings.Mistake) / 100);
                if (!accepts) continue;
                danger = shot;
                contact = seconds;
            }
            if (danger == null) return false;

            // Predict the intersecting sweep and test both perpendicular escapes, as in the old dodge.
            Vector2 side = new Vector2(-danger.Direction.y, danger.Direction.x);
            if (Vector2.Dot(side, actor.MoveDirection) < 0) side = -side;
            foreach (var direction in new[] { side, -side })
            {
                float radius = danger.Width * .5f + body;
                Vector2 goal = actor.Position + direction * (radius + speed * Mathf.Max(contact, BattleSession.TickSeconds));
                if (!ClearPurpose(match, actor.Position, goal) || UnsafeTower(match, actor, goal) ||
                    match.Battle.Projectiles.Any(shot => ThreatTo(actor, shot) &&
                        TimeToContact(actor.Position, direction * speed, shot, body, out _) &&
                        match.CanSeePoint(actor.Team, shot.Position))) continue;
                dodgeGoal = goal;
                Travel(match, actor, goal);
                return true;
            }
            return false;
        }

        static bool ThreatTo(BattleActor actor, BattleProjectile shot) => shot.Owner != null &&
            shot.Owner.Team != actor.Team && !shot.Hit.Contains(actor.Id) && shot.Speed > 0 &&
            (shot.Homing == null || shot.Pierce || shot.Homing == actor) &&
            Fits(shot.Owner, actor, shot.Target, shot.UnitTypes);

        static bool TimeToContact(Vector2 position, Vector2 velocity, BattleProjectile shot, float body, out float seconds)
        {
            seconds = 0;
            Vector2 offset = position - shot.Position;
            if (Vector2.Dot(offset, shot.Direction) < 0) return false;
            Vector2 relative = velocity - shot.Direction * shot.Speed;
            float a = relative.sqrMagnitude;
            float b = 2 * Vector2.Dot(offset, relative);
            float radius = shot.Width * .5f + body;
            float c = offset.sqrMagnitude - radius * radius;
            if (c <= 0) return true;
            float determinant = b * b - 4 * a * c;
            if (a <= 0 || b >= 0 || determinant < 0) return false;
            seconds = (-b - Mathf.Sqrt(determinant)) / (2 * a);
            float horizon = Mathf.Min(shot.Remaining / shot.Speed, .65f);
            return seconds >= 0 && seconds <= horizon;
        }

        void PruneDodgeRolls(IReadOnlyList<BattleProjectile> active)
        {
            expiredProjectiles.Clear();
            foreach (int id in dodgeRolls.Keys)
                if (!active.Any(shot => shot.Id == id)) expiredProjectiles.Add(id);
            foreach (int id in expiredProjectiles) dodgeRolls.Remove(id);
        }

        bool UnsafeTower(MatchSession match, BattleActor actor, Vector2 point) =>
            match.Battle.Actors.Any(tower => tower.Kind == BattleUnitKind.Tower && tower.Team != actor.Team &&
                InReach(tower.Position, point, tower.AttackRange) && match.TowerThreatKnown(actor.Team, tower) &&
                (HealthPercent(actor) <= profile.RetreatHealth ||
                    match.Map.Match.Wave != null && !match.Battle.Actors.Any(ally => ally.Alive &&
                        ally.Kind == BattleUnitKind.Minion && ally.Team == actor.Team && InReach(tower.Position, ally.Position, tower.AttackRange))));

        static Vector2 FriendlyCover(MatchSession match, BattleActor actor)
        {
            Vector2 home = Point(actor.Team == 0 ? match.Map.TeamASpawn : match.Map.TeamBSpawn);
            var tower = match.Battle.Actors.Where(unit => unit.Alive && unit.Kind == BattleUnitKind.Tower && unit.Team == actor.Team &&
                    (unit.Position - home).sqrMagnitude < (actor.Position - home).sqrMagnitude &&
                    (unit.Position - actor.Position).sqrMagnitude < (actor.Position - home).sqrMagnitude)
                .OrderBy(unit => (unit.Position - actor.Position).sqrMagnitude).FirstOrDefault();
            return tower == null ? home : Vector2.MoveTowards(tower.Position, home, actor.AttackRange * .45f);
        }

        bool OnLane(MatchSession match, BattleActor actor)
        {
            if (lane == null) return false;
            var mapped = actor.Kind == BattleUnitKind.Hero ? null : match.LaneOf(actor);
            if (mapped != null) return Names.Equals(mapped.Id, lane.Id);
            LaneProgress(lane, actor.Position, 0, out float distance);
            foreach (var other in match.Map.Match.Lanes)
            {
                if (other == lane) continue;
                LaneProgress(other, actor.Position, 0, out float alternative);
                if (alternative < distance) return false;
            }
            return true;
        }

        static float LaneProgress(MatchLane route, Vector2 point, int team, out float nearest)
        {
            nearest = float.PositiveInfinity;
            float position = 0;
            for (int index = 0; index < route.Path.Count - 1; index++)
            {
                Vector2 start = Waypoint(route, index, team);
                Vector2 segment = Waypoint(route, index + 1, team) - start;
                float fraction = segment.sqrMagnitude <= 0 ? 0 :
                    Mathf.Clamp01(Vector2.Dot(point - start, segment) / segment.sqrMagnitude);
                float distance = (point - start - segment * fraction).sqrMagnitude;
                if (distance >= nearest) continue;
                nearest = distance;
                position = index + fraction;
            }
            return position;
        }

        static Vector2 Waypoint(MatchLane route, int index, int team) => Point(route.Path[team == 0 ? index : route.Path.Count - 1 - index]);
        static Vector2 EnemyBase(MapPack map, int team) => Point(team == 0 ? map.TeamBCrystal : map.TeamACrystal);
        static Vector2 Point(Vector3 metres) => new Vector2(metres.x * 100, metres.z * 100);
        static float HealthPercent(BattleActor actor) => actor.MaxHealth > 0 ? Mathf.Clamp01(actor.Health / actor.MaxHealth) * 100 : 0;
        static float Sense(MatchSession match, BattleActor actor) => Mathf.Max(actor.AttackRange, match.Rules.HeroSight * 100);
        static bool InReach(Vector2 source, Vector2 target, float range) => (target - source).sqrMagnitude <= range * range;
        static bool ClearPurpose(MatchSession match, Vector2 from, Vector2 goal) => InReach(match.NextPath(from, goal), goal, 1);
        static void Hold(MatchSession match, BattleActor actor) => match.Battle.QueueMove(actor, Vector2.zero);
        static void Travel(MatchSession match, BattleActor actor, Vector2 goal)
        {
            Vector2 delta = match.NextPath(actor.Position, goal) - actor.Position;
            float step = Mathf.Max(1, actor.Stat("moveSpeed") * BattleSession.TickSeconds);
            match.Battle.QueueMove(actor, Vector2.ClampMagnitude(delta / step, 1));
        }
    }
}


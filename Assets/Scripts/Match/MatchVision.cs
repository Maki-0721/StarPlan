using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    internal readonly struct MatchSightSource
    {
        internal readonly Vector2 Position;
        internal readonly float Radius;
        internal readonly int Brush;
        internal readonly bool RevealsBrush;

        internal MatchSightSource(Vector2 position, float radius, int brush, bool revealsBrush = false)
        {
            Position = position;
            Radius = radius;
            Brush = brush;
            RevealsBrush = revealsBrush;
        }
    }

    // Circular building footprints and endpoint exceptions follow the old arena vision.
    internal readonly struct MatchSightFootprint
    {
        internal readonly Vector2 Position;
        internal readonly float Radius;
        readonly float radiusSquared;

        internal MatchSightFootprint(Vector2 position, float radius)
        {
            Position = position;
            Radius = radius;
            radiusSquared = radius * radius;
        }

        internal bool Blocks(Vector2 from, Vector2 to, Vector2 direction, float directionSquared)
        {
            if (Mathf.Max(from.x, to.x) < Position.x - Radius || Mathf.Min(from.x, to.x) > Position.x + Radius ||
                Mathf.Max(from.y, to.y) < Position.y - Radius || Mathf.Min(from.y, to.y) > Position.y + Radius)
                return false;
            Vector2 start = from - Position;
            if (start.sqrMagnitude <= radiusSquared || (to - Position).sqrMagnitude <= radiusSquared) return false;
            float progress = Mathf.Clamp01(-Vector2.Dot(start, direction) / directionSquared);
            return (start + direction * progress).sqrMagnitude <= radiusSquared;
        }

        internal static bool Clear(IReadOnlyList<MatchSightFootprint> blockers, Vector2 from, Vector2 to)
        {
            Vector2 direction = to - from;
            float length = direction.sqrMagnitude;
            if (length <= .0001f) return true;
            for (int i = 0; i < blockers.Count; i++)
                if (blockers[i].Blocks(from, to, direction, length)) return false;
            return true;
        }
    }

    public sealed partial class MatchSession
    {
        readonly List<MatchSightSource>[] sightSources =
            { new List<MatchSightSource>(48), new List<MatchSightSource>(48) };
        readonly List<MatchSightFootprint> sightFootprints = new List<MatchSightFootprint>(32);
        readonly Dictionary<(int team, int actor), bool> structureSight = new Dictionary<(int, int), bool>();
        readonly Dictionary<(int team, int actor), bool> knownStructures = new Dictionary<(int, int), bool>();
        bool sightDirty = true;

        internal int BrushAt(Vector2 point)
        {
            var brushes = Map.Match.Brushes;
            for (int i = 0; i < brushes.Count; i++)
            {
                var brush = brushes[i];
                if (!brush.Bounds.Contains(point)) continue;
                foreach (var rect in brush.Rectangles)
                    if (rect.Contains(point)) return i + 1;
            }
            return 0;
        }

        void RefreshSight()
        {
            if (!sightDirty) return;
            sightDirty = false;
            foreach (var list in sightSources) list.Clear();
            sightFootprints.Clear();
            foreach (var actor in Battle.Actors)
            {
                int team = actor.Team;
                if (!actor.Alive || team < 0 || team >= sightSources.Length) continue;
                if (actor.IsStructure)
                {
                    float radius = Mathf.Max(actor.Stat("collisionRadius"), PlacementWidth(actor) * 50f);
                    if (radius > 0) sightFootprints.Add(new MatchSightFootprint(actor.Position, radius));
                }

                bool ward = actor.Kind == BattleUnitKind.Ward;
                float sight = ward ? WardSight : Sight(actor);
                if (sight > 0) sightSources[team].Add(new MatchSightSource(actor.Position, sight, BrushAt(actor.Position), ward));
            }
        }

        void InvalidateSight()
        {
            visibility.Clear();
            structureSight.Clear();
            sightDirty = true;
        }

        internal IReadOnlyList<MatchSightSource> SightSources(int team)
        {
            RefreshSight();
            return sightSources[team];
        }

        internal IReadOnlyList<MatchSightFootprint> SightFootprints
        {
            get { RefreshSight(); return sightFootprints; }
        }

        internal bool CanSeePoint(int team, Vector2 point) => HasSight(team, point, BrushAt(point));

        bool HasSight(int team, Vector2 point, int brush)
        {
            if (team < 0) return true;
            if (team >= sightSources.Length) return false;
            RefreshSight();
            foreach (var source in sightSources[team])
            {
                if (brush != 0 && source.Brush != brush && !source.RevealsBrush || !Within(source.Position, point, source.Radius)) continue;
                if (MatchSightFootprint.Clear(sightFootprints, source.Position, point) &&
                    SightLine(source.Position, point)) return true;
            }
            return false;
        }

        bool HasLocalSight(Vector2 source, Vector2 target)
        {
            int brush = BrushAt(target);
            if (brush != 0 && BrushAt(source) != brush) return false;
            RefreshSight();
            return MatchSightFootprint.Clear(sightFootprints, source, target) && SightLine(source, target);
        }

        public bool IsVisible(int viewerTeam, BattleActor target)
        {
            if (target == null || !target.Alive) return false;
            if (viewerTeam < 0 || target.Team == viewerTeam) return true;
            if (target.HasStatus("invisible")) return false;

            var key = (viewerTeam, target.Id);
            if (visibility.TryGetValue(key, out bool cached)) return cached;
            return visibility[key] = target.IsStructure ? ObserveStructure(viewerTeam, target) :
                CanSeePoint(viewerTeam, target.Position);
        }

        bool ObserveStructure(int team, BattleActor structure)
        {
            var key = (team, structure.Id);
            if (structureSight.TryGetValue(key, out bool cached)) return cached;
            bool visible = HasSight(team, structure.Position, 0);
            structureSight[key] = visible;
            if (visible) knownStructures[key] = structure.Alive;
            return visible;
        }

        internal bool PresentStructure(int team, BattleActor structure, out bool remembered)
        {
            remembered = false;
            if (structure.Team == team) return structure.Alive;
            if (structure.Alive && structure.HasStatus("invisible")) return false;
            if (ObserveStructure(team, structure)) return structure.Alive;
            // An unseen demolition keeps the last observed model and marker until sight is gained.
            remembered = knownStructures.TryGetValue((team, structure.Id), out bool alive) && alive;
            return remembered;
        }

        internal bool TowerThreatKnown(int team, BattleActor tower)
        {
            if (ObserveStructure(team, tower)) return tower.Alive;
            // The fixed map layout is known at the start, while a hidden demolition is not.
            return !knownStructures.TryGetValue((team, tower.Id), out bool alive) || alive;
        }
    }
}

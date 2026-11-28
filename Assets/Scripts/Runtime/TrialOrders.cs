using System;
using UnityEngine;

namespace StarPlan
{
    internal sealed class TrialOrders
    {
        Vector2? destination;
        BattleActor target;
        internal BattleActor Target => target;

        internal void Ground(Vector2 point)
        {
            target = null;
            destination = point;
        }

        internal void Enemy(BattleActor enemy)
        {
            destination = null;
            target = enemy;
        }

        internal void Clear()
        {
            target = null;
            destination = null;
        }

        internal Vector2 Movement(BattleTrial trial, Vector2 manual, Func<Vector2, Vector2, Vector2> path = null)
        {
            var actor = trial.Player;
            if (!actor.Alive)
            {
                Clear();
                return Vector2.zero;
            }
            if (manual.sqrMagnitude > .0001f)
            {
                Clear();
                return manual;
            }

            if (target != null)
            {
                if (!trial.Visible(target) || !trial.Session.CanAttackTarget(actor, target))
                {
                    Clear();
                    return Vector2.zero;
                }
                Vector2 delta = target.Position - actor.Position;
                float range = actor.AttackRange;
                if (delta.sqrMagnitude <= range * range)
                {
                    trial.Session.QueueAttack(actor, target.Position, target);
                    return Vector2.zero;
                }
                Vector2 waypoint = path == null ? target.Position : path(actor.Position, target.Position);
                return Approach(actor, waypoint - actor.Position,
                    waypoint == target.Position ? Mathf.Max(0, range - 1f) : 0);
            }

            if (!destination.HasValue) return Vector2.zero;
            Vector2 offset = destination.Value - actor.Position;
            if (offset.sqrMagnitude <= 2f * 2f)
            {
                Clear();
                return Vector2.zero;
            }
            return Approach(actor, path == null ? offset : path(actor.Position, destination.Value) - actor.Position, 0);
        }

        static Vector2 Approach(BattleActor actor, Vector2 offset, float stopDistance)
        {
            float reach = Mathf.Max(.001f, actor.Stat("moveSpeed") * TrainingWorld.Step);
            return offset.normalized * Mathf.Clamp01((offset.magnitude - stopDistance) / reach);
        }
    }
}

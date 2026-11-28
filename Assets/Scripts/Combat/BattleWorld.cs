using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class BattleSession
    {
        internal Func<BattleActor, BattleActor, bool> TargetAllowed { get; set; }
        internal Func<BattleActor, BattleActor, bool> DamageAllowed { get; set; }
        internal Func<BattleActor, BattleActor, bool> SelectionAllowed { get; set; }
        internal bool CrystalVictory { get; set; } = true;

        readonly List<WorldStrike> worldStrikes = new List<WorldStrike>();
        readonly List<WorldEffect> worldEffects = new List<WorldEffect>();
        static readonly BattleState ExternalState = new BattleState("$map-effect", 0, null, null, null,
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<BattleEffect>(), null);

        bool AllowsTarget(BattleActor source, BattleActor target) => TargetAllowed?.Invoke(source, target) ?? true;
        bool AllowsSelection(BattleActor source, BattleActor target) => SelectionAllowed?.Invoke(source, target) ?? true;
        bool AllowsDamage(BattleActor source, BattleActor target) =>
            AllowsTarget(source, target) && (DamageAllowed?.Invoke(source, target) ?? true);

        internal BattleActor AddMapUnit(string name, BattleUnitKind kind, int team, Vector2 position,
            IReadOnlyDictionary<string, float> stats, BattleBook book, string modelPath, string packageRoot)
        {
            var actor = Add(name, kind, team, position, null, stats, null, null, modelPath, packageRoot, book);
            if (TryState(actor, book?.StartState, out var idle))
            {
                actor.Passive = Run(actor, idle, null, null, position, actor.Facing, 1, idle.Time <= 0);
                initialStates.Add(actor.Passive);
            }
            return actor;
        }

        internal void RemoveMapUnit(BattleActor actor) => actors.Remove(actor);

        internal void ResetUnit(BattleActor actor, Vector2 position, bool restore)
        {
            actor.Position = position;
            actor.Facing = actor.Team == 1 ? Vector2.left : Vector2.right;
            actor.MoveIntent = Vector2.zero;
            actor.CancelDash();
            actor.AirborneHeight = 0;
            actor.Action = null;
            actor.Statuses.Clear();
            actor.Shields.Clear();
            if (restore)
            {
                actor.SetHealth(actor.MaxHealth);
                actor.Mana = Mathf.Max(0, actor.Stat("maxMana"));
            }
        }

        internal void QueueWorldStrike(BattleActor source, BattleActor target, float amount)
        {
            worldStrikes.Add(new WorldStrike(source, target, amount));
        }

        internal void QueueWorldEffect(BattleActor source, BattleActor target, BattleBook book, BattleEffect effect)
        {
            worldEffects.Add(new WorldEffect(source, target, book, effect));
        }

        void ApplyWorldCommands()
        {
            foreach (var strike in worldStrikes)
            {
                var owner = Frame(strike.Source);
                var target = Frame(strike.Target);
                if (owner == null || owner.Health <= 0 || owner.Has("stun") || owner.Has("silence") || owner.Has("airborne") ||
                    target == null || target.Health <= 0 || target.Has("untargetable") ||
                    !AllowsDamage(strike.Source, strike.Target)) continue;
                EmitHit(strike.Source, strike.Target, null, target.Position);
                AddPacket(strike.Source, strike.Target, null, strike.Amount, "physical", false);
                Play(strike.Source, strike.Target, owner.Position, "attack", null, AttackWindupSound(strike.Source));
            }
            worldStrikes.Clear();

            foreach (var command in worldEffects)
            {
                var source = Frame(command.Source);
                var target = Frame(command.Target);
                if (source == null || target == null) continue;
                var run = Run(command.Source, ExternalState, null, command.Target, target.Position,
                    Facing(target.Position - source.Position, source.Facing), 1, false, definitions: command.Book);
                Prepare(command.Effect, run, new Signal(command.Effect.TriggerKind, command.Source,
                    command.Target, run, target.Position, notifyRuns: false), true);
            }
            worldEffects.Clear();
        }

        readonly struct WorldStrike
        {
            internal readonly BattleActor Source, Target;
            internal readonly float Amount;

            internal WorldStrike(BattleActor source, BattleActor target, float amount)
            {
                Source = source;
                Target = target;
                Amount = amount;
            }
        }

        readonly struct WorldEffect
        {
            internal readonly BattleActor Source, Target;
            internal readonly BattleBook Book;
            internal readonly BattleEffect Effect;

            internal WorldEffect(BattleActor source, BattleActor target, BattleBook book, BattleEffect effect)
            {
                Source = source;
                Target = target;
                Book = book;
                Effect = effect;
            }
        }
    }
}

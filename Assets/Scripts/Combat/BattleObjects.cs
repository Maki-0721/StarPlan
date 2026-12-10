using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public sealed class BattleProjectile
    {
        public int Id { get; internal set; }
        public BattleActor Owner { get; internal set; }
        public Vector2 Position { get; internal set; }
        public Vector2 Direction { get; internal set; }
        public float Width { get; internal set; }
        public BattleVfxSpec Visual { get; internal set; }
        internal BattleRun Run;
        internal BattleActor Homing;
        internal BattleTarget Target;
        internal BattleUnitType UnitTypes;
        internal float Speed, Remaining;
        internal bool Pierce;
        internal IReadOnlyList<string> OnHit;
        internal readonly HashSet<int> Hit = new HashSet<int>();
    }

    public sealed class BattleArea
    {
        public int Id { get; internal set; }
        public BattleActor Owner { get; internal set; }
        public Vector2 Position { get; internal set; }
        public Vector2 Direction { get; internal set; }
        public float Radius { get; internal set; }
        public float Length { get; internal set; }
        public float Width { get; internal set; }
        public BattleVfxSpec Visual { get; internal set; }
        public string Shape { get; internal set; }
        public bool Global => string.Equals(Shape, "global", System.StringComparison.OrdinalIgnoreCase);
        internal BattleRun Run;
        internal BattleTarget Target;
        internal BattleUnitType UnitTypes;
        internal long Ends, NextPulse, Interval;
        internal bool Follow;
        internal IReadOnlyList<string> OnEnter, OnExit, Inside;
        internal readonly HashSet<int> Occupants = new HashSet<int>();
    }

    public enum BattleFeedbackKind { Physical, Magic, True, Heal }

    public sealed class BattleHealthFeedback
    {
        public BattleActor Source { get; }
        public BattleActor Recipient { get; }
        public BattleFeedbackKind Kind { get; }
        public float Amount { get; }
        public Vector2 Position { get; }
        public bool Critical { get; }
        public ShopItem Equipment { get; }
        internal BattleRun Attribution { get; }

        internal BattleHealthFeedback(BattleActor source, BattleActor recipient, BattleFeedbackKind kind,
            float amount, Vector2 position, BattleRun attribution = null, bool critical = false, ShopItem equipment = null)
        {
            Source = source;
            Recipient = recipient;
            Kind = kind;
            Amount = amount;
            Position = position;
            Attribution = attribution;
            Critical = critical;
            Equipment = equipment;
        }
    }

    public sealed class BattleDeathEvent
    {
        public BattleActor Victim { get; }
        public BattleActor Killer { get; }
        internal IReadOnlyList<BattleActor> Assistants { get; set; } = System.Array.Empty<BattleActor>();

        internal BattleDeathEvent(BattleActor victim, BattleActor killer)
        {
            Victim = victim;
            Killer = killer;
        }
    }

    public sealed class BattlePlayEvent
    {
        public BattleActor Actor { get; }
        public BattleActor Target { get; }
        public Vector2 Position { get; }
        public string Anim { get; }
        public string Vfx { get; }
        public string Sound { get; }
        public string SoundFallback { get; }
        public float SoundVolume { get; }
        public float SoundPitch { get; }
        public string SoundAssetRoot { get; }
        public float Radius { get; }
        public BattleVfxSpec Visual { get; }
        public Vector2 Direction { get; }
        public bool PropOnly { get; }

        internal BattlePlayEvent(BattleActor actor, BattleActor target, Vector2 position, string anim, string vfx,
            string soundFallback, float radius, BattleVfxSpec visual, Vector2 direction, bool propOnly = false, BattleEffect soundEffect = null)
        {
            Actor = actor;
            Target = target;
            Position = position;
            Anim = anim;
            Vfx = vfx;
            Sound = soundEffect?.Sound ?? soundFallback;
            SoundFallback = soundFallback;
            SoundVolume = soundEffect?.SoundVolume ?? 1f;
            SoundPitch = soundEffect?.SoundPitch ?? 1f;
            SoundAssetRoot = soundEffect?.VisualAssetRoot ?? actor?.PackageRoot;
            Radius = radius;
            Visual = visual;
            Direction = direction;
            PropOnly = propOnly;
        }
    }
}

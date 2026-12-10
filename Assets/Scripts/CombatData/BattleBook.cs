using System;
using System.Collections.Generic;
using System.Linq;

namespace StarPlan
{
    public enum BattleAim { None, Direction, Point, Unit }

    public enum BattleTarget { Enemy, Ally, Self, Any }

    [Flags]
    public enum BattleUnitType
    {
        None = 0, Hero = 1, Minion = 2, Monster = 4, Summon = 8, Structure = 16, Ward = 32,
        Combatants = Hero | Minion | Monster | Summon, All = Combatants | Structure
    }

    public enum BattleTriggerKind
    {
        Condition, Key, OnHit, OnDamage, OnKill, OnDeath, OnEnter, OnExit, OnEnd
    }

    public enum BattleEffectType
    {
        Damage, Heal, Shield, InstantKill, Projectile, Area, Summon, Dash, AddStatus, Cleanse, Stat,
        SetVar, SetState, SetAttack, SetSkill, Cooldown, Play
    }

    public enum BattleSummonAi { AttackNearest, Follow, Still }

    public sealed class BattleBook
    {
        public IReadOnlyDictionary<string, BattleSkill> Skills { get; }
        public IReadOnlyDictionary<string, BattleSkill> Attacks { get; }
        public IReadOnlyDictionary<string, BattleState> States { get; }
        public IReadOnlyDictionary<string, BattleEffect> Effects { get; }
        public IReadOnlyDictionary<string, BattleSummon> Summons { get; }
        public IReadOnlyDictionary<string, float> Stats { get; }
        public IReadOnlyDictionary<string, float> Growth { get; }
        public IReadOnlyDictionary<string, float> Variables { get; }
        public BattleDefense Defense { get; }
        public string StartAttack { get; }
        public string StartState { get; }
        public IReadOnlyDictionary<string, string> StartSkills { get; }

        internal BattleBook(IReadOnlyDictionary<string, BattleSkill> skills, IReadOnlyDictionary<string, BattleSkill> attacks,
            IReadOnlyDictionary<string, BattleState> states, IReadOnlyDictionary<string, BattleEffect> effects,
            IReadOnlyDictionary<string, BattleSummon> summons, IReadOnlyDictionary<string, float> stats,
            IReadOnlyDictionary<string, float> growth, IReadOnlyDictionary<string, float> variables, BattleDefense defense,
            string startAttack, string startState, IReadOnlyDictionary<string, string> startSkills)
        {
            Skills = skills;
            Attacks = attacks;
            States = states;
            Effects = effects;
            Summons = summons;
            Stats = stats;
            Growth = growth;
            Variables = variables;
            Defense = defense;
            StartAttack = startAttack;
            StartState = startState;
            StartSkills = startSkills;
        }
    }

    public sealed class BattleSkill
    {
        public string Name { get; }
        public string State { get; }
        public string IconPath { get; internal set; }
        public string DisplayName { get; internal set; }
        public string Description { get; internal set; }
        public BattleAim Aim { get; }
        public float Range { get; }
        public float Width { get; }
        public float Radius { get; }
        public BattleTarget Target { get; }
        public BattleUnitType UnitTypes { get; }
        public IReadOnlyList<float> Cooldown { get; }
        public IReadOnlyList<float> Cost { get; }
        public BattleExpression Condition { get; }
        public bool CastWhileControlled { get; }

        internal BattleSkill(string name, string state, BattleAim aim, float range, float width, float radius,
            BattleTarget target, BattleUnitType unitTypes, IReadOnlyList<float> cooldown, IReadOnlyList<float> cost,
            BattleExpression condition, bool castWhileControlled)
        {
            Name = name;
            State = state;
            Aim = aim;
            Range = range;
            Width = width;
            Radius = radius;
            Target = target;
            UnitTypes = unitTypes;
            Cooldown = cooldown;
            Cost = cost;
            Condition = condition;
            CastWhileControlled = castWhileControlled;
        }

        public float CooldownAt(int rank) => Cooldown.Count == 0 ? 0 : Cooldown[BattleRanks.Index(rank, Cooldown.Count)];
        public float CostAt(int rank) => Cost.Count == 0 ? 0 : Cost[BattleRanks.Index(rank, Cost.Count)];
    }

    public sealed class BattleState
    {
        public string Name { get; }
        public string IconPath { get; internal set; }
        public string DisplayName { get; internal set; }
        public string Description { get; internal set; }
        public float Time { get; }
        public string Anim { get; }
        public string Idle { get; }
        public string Run { get; }
        public IReadOnlyList<string> ShownModelNodes { get; }
        public IReadOnlyList<string> HiddenModelNodes { get; }
        public IReadOnlyList<BattleEffect> Effects { get; }
        public BattleDefense Defense { get; }

        internal BattleState(string name, float time, string anim, string idle, string run,
            IReadOnlyList<string> shownModelNodes, IReadOnlyList<string> hiddenModelNodes,
            IReadOnlyList<BattleEffect> effects, BattleDefense defense)
        {
            Name = name;
            Time = time;
            Anim = anim;
            Idle = idle;
            Run = run;
            ShownModelNodes = shownModelNodes;
            HiddenModelNodes = hiddenModelNodes;
            Effects = effects;
            Defense = defense;
        }
    }

    public sealed class BattleEffect
    {
        readonly IReadOnlyDictionary<string, string> fields;
        readonly IReadOnlyDictionary<string, IReadOnlyList<BattleExpression>> expressions;
        readonly IReadOnlyDictionary<string, IReadOnlyList<string>> references;

        public string Name { get; }
        public string File { get; }
        public int Line { get; }
        public int Order { get; }
        public BattleEffectType Type { get; }
        public BattleTriggerKind TriggerKind { get; }
        public BattleExpression Condition { get; }
        public float Chance { get; }
        public float Delay { get; }
        public float Repeat { get; }
        public BattleTarget? Target { get; }
        public BattleUnitType? UnitTypes { get; }

        internal bool HasVisual { get; }
        internal string VisualColor { get; set; }
        internal string VisualAttach { get; set; }
        internal string VisualTexture { get; set; }
        internal string VisualProp { get; set; }
        internal string VisualAssetRoot { get; set; }
        internal string VisualPropAnim { get; set; }
        internal string Sound { get; }
        internal float SoundVolume { get; set; } = 1f;
        internal float SoundPitch { get; set; } = 1f;

        internal BattleEffect(string name, string file, int line, int order, BattleEffectType type, BattleTriggerKind triggerKind,
            BattleExpression condition, float chance, float delay, float repeat, BattleTarget? target, BattleUnitType? unitTypes,
            IReadOnlyDictionary<string, string> fields, IReadOnlyDictionary<string, IReadOnlyList<BattleExpression>> expressions,
            IReadOnlyDictionary<string, IReadOnlyList<string>> references)
        {
            Name = name;
            File = file;
            Line = line;
            Order = order;
            Type = type;
            TriggerKind = triggerKind;
            Condition = condition;
            Chance = chance;
            Delay = delay;
            Repeat = repeat;
            Target = target;
            UnitTypes = unitTypes;
            this.fields = fields;
            HasVisual = fields.Keys.Any(key => key.StartsWith("vfx", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("prop", StringComparison.OrdinalIgnoreCase));
            Sound = Text("sound");
            this.expressions = expressions;
            this.references = references;
        }

        public string Text(string key, string fallback = null) => fields.TryGetValue(key, out string value) ? value : fallback;

        public BattleExpression Value(string key, int rank = 1) =>
            expressions.TryGetValue(key, out var levels) ? levels[BattleRanks.Index(rank, levels.Count)] : null;

        public float Evaluate(string key, Func<string, float> resolve, float fallback = 0, int rank = 1, Action invalid = null) =>
            Value(key, rank)?.Evaluate(resolve, invalid) ?? fallback;

        public IReadOnlyList<string> References(string key) =>
            references.TryGetValue(key, out var value) ? value : Array.Empty<string>();

        public bool Flag(string key, bool fallback = false) => bool.TryParse(Text(key), out bool value) ? value : fallback;
    }

    public sealed class BattleDefense
    {
        readonly IReadOnlyDictionary<string, float> values;
        public bool HasImmune { get; }
        public IReadOnlyList<string> Immune { get; }

        internal BattleDefense(IReadOnlyDictionary<string, float> values, bool hasImmune, IReadOnlyList<string> immune)
        {
            this.values = values;
            HasImmune = hasImmune;
            Immune = immune;
        }

        public bool TryGet(string key, out float value) => values.TryGetValue(key, out value);
    }

    public sealed class BattleSummon
    {
        public string Name { get; }
        public string SourceFile { get; }
        public string ModelPath { get; }
        public float MaxHealth { get; }
        public float PhysicalAttack { get; }
        public float MoveSpeed { get; }
        public BattleSummonAi Ai { get; }
        public IReadOnlyDictionary<string, float> Stats { get; }

        internal BattleSummon(string name, string sourceFile, string modelPath, float maxHealth, float physicalAttack,
            float moveSpeed, BattleSummonAi ai, IReadOnlyDictionary<string, float> stats)
        {
            Name = name;
            SourceFile = sourceFile;
            ModelPath = modelPath;
            MaxHealth = maxHealth;
            PhysicalAttack = physicalAttack;
            MoveSpeed = moveSpeed;
            Ai = ai;
            Stats = stats;
        }
    }

    internal static class BattleRanks
    {
        internal static int Index(int rank, int count) => rank <= 1 ? 0 : Math.Min(rank - 1, count - 1);
    }
}


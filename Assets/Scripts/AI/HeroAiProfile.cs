using System;
using System.Collections.Generic;
using System.Linq;

namespace StarPlan
{
    public sealed class HeroAiLevel
    {
        public string Name { get; }
        public float Reaction { get; }
        public float Mistake { get; }

        internal HeroAiLevel(string name, float reaction, float mistake)
        {
            Name = name;
            Reaction = reaction;
            Mistake = mistake;
        }
    }

    public sealed class HeroAiCombo
    {
        public string Name { get; }
        public BattleExpression Trigger { get; }
        public IReadOnlyList<string> Steps { get; }
        internal string FlankStatus { get; }
        internal float FlankSeconds { get; }

        internal HeroAiCombo(string name, BattleExpression trigger, IReadOnlyList<string> steps,
            string flankStatus, float flankSeconds)
        {
            Name = name;
            Trigger = trigger;
            Steps = steps;
            FlankStatus = flankStatus;
            FlankSeconds = flankSeconds;
        }
    }

    internal sealed class HeroAiSupport
    {
        internal string Slot { get; }
        internal float HealthPercent { get; }
        internal float MinInjured { get; }
        internal float UrgentPercent { get; }

        internal HeroAiSupport(string slot, float healthPercent, float minInjured, float urgentPercent)
        {
            Slot = slot;
            HealthPercent = healthPercent;
            MinInjured = minInjured;
            UrgentPercent = urgentPercent;
        }
    }

    public sealed class HeroAiProfile
    {
        internal static readonly HeroAiLevel DefaultLevel = new HeroAiLevel("normal", .2f, 12);
        public static HeroAiProfile Default { get; } = new HeroAiProfile(
            Array.AsReadOnly(new[] { new HeroAiLevel("easy", .42f, 35), DefaultLevel, new HeroAiLevel("hard", .08f, 0) }),
            null, 25, 65, 60, null, 55, 60, 65, false, Array.Empty<string>(),
            Array.Empty<string>(), Array.Empty<HeroAiCombo>(), null,
            new Dictionary<string, BattleExpression>(PackFiles.NameComparer));

        public IReadOnlyList<HeroAiLevel> Levels { get; }
        public float? KeepDistance { get; }
        public float RetreatHealth { get; }
        public float Dodge { get; }
        public bool FullVision => false;
        public float HelpLane { get; }
        public float? HelpRange { get; }
        public float Farm { get; }
        public float Push { get; }
        public float Objective { get; }
        public bool HasBuild { get; }
        public IReadOnlyList<string> BuildItemIds { get; }
        public IReadOnlyList<string> SkillOrder { get; }
        public IReadOnlyList<HeroAiCombo> Combos { get; }
        public IReadOnlyDictionary<string, BattleExpression> UseWhen { get; }
        internal HeroAiSupport Support { get; }
        internal IReadOnlyList<string> FlankOpeners { get; }

        internal HeroAiProfile(IReadOnlyList<HeroAiLevel> levels, float? keepDistance, float retreatHealth, float dodge,
            float helpLane, float? helpRange, float farm, float push, float objective, bool hasBuild,
            IReadOnlyList<string> buildItemIds, IReadOnlyList<string> skillOrder, IReadOnlyList<HeroAiCombo> combos,
            HeroAiSupport support, IReadOnlyDictionary<string, BattleExpression> useWhen)
        {
            Levels = levels;
            KeepDistance = keepDistance;
            RetreatHealth = retreatHealth;
            Dodge = dodge;
            HelpLane = helpLane;
            HelpRange = helpRange;
            Farm = farm;
            Push = push;
            Objective = objective;
            HasBuild = hasBuild;
            BuildItemIds = buildItemIds;
            SkillOrder = skillOrder;
            Combos = combos;
            UseWhen = useWhen;
            Support = support;
            FlankOpeners = Array.AsReadOnly(combos.Where(combo => combo.FlankStatus != null)
                .Select(combo => combo.Steps[0]).Distinct().ToArray());
        }

        public HeroAiLevel For(MatchDifficulty difficulty)
        {
            int index = difficulty == MatchDifficulty.Easy ? 0 :
                difficulty == MatchDifficulty.Hard ? Levels.Count - 1 : (Levels.Count - 1) / 2;
            return Levels[index];
        }
    }
}


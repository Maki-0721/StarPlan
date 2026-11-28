using System;
using System.Collections.Generic;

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

        internal HeroAiCombo(string name, BattleExpression trigger, IReadOnlyList<string> steps)
        {
            Name = name;
            Trigger = trigger;
            Steps = steps;
        }
    }

    public sealed class HeroAiProfile
    {
        internal static readonly HeroAiLevel DefaultLevel = new HeroAiLevel("normal", .2f, 12);
        public static HeroAiProfile Default { get; } = new HeroAiProfile(
            Array.AsReadOnly(new[] { new HeroAiLevel("easy", .42f, 35), DefaultLevel, new HeroAiLevel("hard", .08f, 0) }),
            null, 25, 65, false, 60, null, 55, 60, 65, false, Array.Empty<string>(),
            Array.Empty<string>(), Array.Empty<HeroAiCombo>());

        public IReadOnlyList<HeroAiLevel> Levels { get; }
        public float? KeepDistance { get; }
        public float RetreatHealth { get; }
        public float Dodge { get; }
        public bool FullVision { get; }
        public float HelpLane { get; }
        public float? HelpRange { get; }
        public float Farm { get; }
        public float Push { get; }
        public float Objective { get; }
        public bool HasBuild { get; }
        public IReadOnlyList<string> BuildItemIds { get; }
        public IReadOnlyList<string> SkillOrder { get; }
        public IReadOnlyList<HeroAiCombo> Combos { get; }

        internal HeroAiProfile(IReadOnlyList<HeroAiLevel> levels, float? keepDistance, float retreatHealth, float dodge,
            bool fullVision, float helpLane, float? helpRange, float farm, float push, float objective, bool hasBuild,
            IReadOnlyList<string> buildItemIds, IReadOnlyList<string> skillOrder, IReadOnlyList<HeroAiCombo> combos)
        {
            Levels = levels;
            KeepDistance = keepDistance;
            RetreatHealth = retreatHealth;
            Dodge = dodge;
            FullVision = fullVision;
            HelpLane = helpLane;
            HelpRange = helpRange;
            Farm = farm;
            Push = push;
            Objective = objective;
            HasBuild = hasBuild;
            BuildItemIds = buildItemIds;
            SkillOrder = skillOrder;
            Combos = combos;
        }

        public HeroAiLevel For(MatchDifficulty difficulty)
        {
            int index = difficulty == MatchDifficulty.Easy ? 0 :
                difficulty == MatchDifficulty.Hard ? Levels.Count - 1 : (Levels.Count - 1) / 2;
            return Levels[index];
        }
    }
}


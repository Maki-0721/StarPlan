using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StarPlan
{
    internal static class HeroAiReader
    {
        static readonly StringComparer Names = PackFiles.NameComparer;
        static readonly HashSet<string> Slots = new HashSet<string>(new[] { "Q", "W", "E", "R" }, Names);

        internal static HeroAiProfile Read(CnsDocument document, Action<CnsDocument, int, string> warn)
        {
            if (document == null) return HeroAiProfile.Default;

            var levels = new List<HeroAiLevel>();
            var names = new HashSet<string>(Names);
            var levelField = document.Get("Difficulty", "levels");
            foreach (string name in List(levelField))
            {
                if (!names.Add(name))
                {
                    warn(document, levelField.Line, "难度档名称重复，已忽略：" + name);
                    continue;
                }
                levels.Add(new HeroAiLevel(name,
                    Number("Difficulty", name + ".reaction") ?? HeroAiProfile.DefaultLevel.Reaction,
                    Number("Difficulty", name + ".mistake", 100) ?? HeroAiProfile.DefaultLevel.Mistake));
            }
            if (levels.Count == 0) levels.Add(HeroAiProfile.DefaultLevel);

            var vision = document.Get("Behavior", "vision");
            if (!string.IsNullOrWhiteSpace(vision.Value) && !Names.Equals(vision.Value, "normal"))
                warn(document, vision.Line, "人机与玩家使用相同队伍视野，已忽略 vision 设置");

            var skills = Actions(document.Get("SkillOrder", "order"), false);
            var combos = new List<HeroAiCombo>();
            var useWhen = new Dictionary<string, BattleExpression>(Names);
            foreach (string slot in Slots)
            {
                var field = document.Get("UseWhen", slot);
                if (ReadCondition(field, "技能使用条件无效，已忽略该条件：", out var condition) && condition != null)
                    useWhen.Add(slot, condition);
            }
            HeroAiSupport support = null;
            var supportSlot = document.Get("Support", "slot");
            if (Slots.Contains(supportSlot.Value ?? ""))
                support = new HeroAiSupport(supportSlot.Value.ToUpperInvariant(),
                    Number("Support", "healthPercent", 100) ?? 75,
                    Number("Support", "minInjured") ?? 2,
                    Number("Support", "urgentPercent", 100) ?? 40);
            else if (!string.IsNullOrWhiteSpace(supportSlot.Value))
                warn(document, supportSlot.Line, "支援技能槽须为 Q、W、E 或 R，已忽略该支援设置");
            foreach (var section in document.Sections)
            {
                if (!section.Name.StartsWith("Combo ", StringComparison.OrdinalIgnoreCase)) continue;
                var steps = Actions(document.Get(section.Name, "use"), true);
                if (steps.Count == 0) continue;
                var condition = document.Get(section.Name, "trigger");
                if (!ReadCondition(condition, "连招条件无效，已忽略该连招：", out var trigger)) continue;
                var flank = document.Get(section.Name, "flankStatus");
                string flankStatus = null;
                if (steps.Contains("flank"))
                {
                    if (steps.Count < 3 || !Slots.Contains(steps[0]) || steps[1] != "flank" ||
                        !Slots.Contains(steps[2]) || steps.Count(step => step == "flank") != 1 ||
                        string.IsNullOrWhiteSpace(flank.Value))
                    {
                        warn(document, flank.Line, "绕后连招须以技能、flank、技能开头，并设置 flankStatus，已忽略该连招");
                        continue;
                    }
                    flankStatus = flank.Value;
                }
                combos.Add(new HeroAiCombo(section.Name.Substring(6).Trim(), trigger, steps, flankStatus,
                    flankStatus == null ? 0 : Number(section.Name, "flankSeconds") ?? 1.8f));
            }

            var defaults = HeroAiProfile.Default;
            return new HeroAiProfile(levels.AsReadOnly(),
                Number("Behavior", "keepDistance"), Number("Behavior", "retreatHealth", 100) ?? defaults.RetreatHealth,
                Number("Behavior", "dodge", 100) ?? defaults.Dodge,
                Number("Strategy", "helpLane", 100) ?? defaults.HelpLane, Number("Strategy", "helpRange"),
                Number("Strategy", "farm", 100) ?? defaults.Farm, Number("Strategy", "push", 100) ?? defaults.Push,
                Number("Strategy", "objective", 100) ?? defaults.Objective, document.Find("Build") != null,
                ShopReader.Recommendations(document), skills, combos.AsReadOnly(), support, useWhen);

            bool ReadCondition(CnsDocument.Field field, string message, out BattleExpression expression)
            {
                expression = null;
                if (string.IsNullOrWhiteSpace(field.Value)) return true;
                try { expression = BattleExpression.Parse(field.Value); }
                catch (FormatException error)
                {
                    warn(document, field.Line, message + error.Message);
                    return false;
                }
                return true;
            }

            float? Number(string group, string key, float limit = float.PositiveInfinity)
            {
                var field = document.Get(group, key);
                if (string.IsNullOrWhiteSpace(field.Value)) return null;
                if (float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) &&
                    !float.IsNaN(result) && !float.IsInfinity(result) && result >= 0 && result <= limit)
                    return result;
                warn(document, field.Line, key + (limit == 100 ? " 须为 0–100 的百分比，已回退" : " 须为非负数，已回退"));
                return null;
            }

            IReadOnlyList<string> Actions(CnsDocument.Field field, bool attack)
            {
                var result = new List<string>();
                foreach (string action in List(field))
                {
                    if (Slots.Contains(action)) result.Add(action.ToUpperInvariant());
                    else if (attack && Names.Equals(action, "attack")) result.Add("attack");
                    else if (attack && Names.Equals(action, "flank")) result.Add("flank");
                    else warn(document, field.Line, "未识别的 AI 动作，已忽略：" + action);
                }
                return result.AsReadOnly();
            }
        }

        static IEnumerable<string> List(CnsDocument.Field field) => string.IsNullOrWhiteSpace(field.Value)
            ? Array.Empty<string>()
            : field.Value.Split(',').Select(value => value.Trim()).Where(value => value.Length != 0);
    }
}


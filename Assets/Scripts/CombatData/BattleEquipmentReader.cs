using System;
using System.Collections.Generic;
using System.Linq;

namespace StarPlan
{
    internal static partial class BattleReader
    {
        const string ItemActive = "Active";
        const string ItemActiveState = "$item-active";
        const string ItemPassiveState = "$item-passive";

        internal static BattleBook ReadEquipment(CnsDocument main, CnsDocument effects, CnsDocument.Section active,
            CnsDocument.Section passive, Func<CnsDocument, CnsDocument.Field, string> modelPath = null,
            Action<CnsDocument, int, string> warn = null,
            Func<CnsDocument, CnsDocument.Field, string> imagePath = null, string assetRoot = null)
        {
            if (main == null) throw new ArgumentNullException(nameof(main));
            var core = Read(effects ?? main, null, modelPath ?? MissingModelResolver, warn, imagePath, assetRoot);
            var items = core.Effects.ToDictionary(pair => pair.Key, pair => pair.Value, Names);
            var states = core.States.ToDictionary(pair => pair.Key, pair => pair.Value, Names);
            var skills = core.Skills.ToDictionary(pair => pair.Key, pair => pair.Value, Names);

            if (active != null)
            {
                var entry = new NamedSection(main, active, ItemActive);
                string state = Text(entry, "type") == null ? Text(entry, "state") : null;
                if (state == null)
                {
                    var members = ReadItemMembers(entry, ItemActiveState, items, states, core, modelPath, imagePath, warn, assetRoot);
                    if (members.Count == 0)
                        throw main.Error(active.Line, "主动装备缺少效果或状态");
                    state = ItemActiveState;
                    states.Add(state, ItemState(state, members));
                }
                else RequireReference(main, entry.Get("state"), state, states, "找不到主动装备状态：");

                skills[ItemActive] = ReadSkill(entry, state, false);
            }

            string start = null;
            if (passive != null)
            {
                var entry = new NamedSection(main, passive, "Passive");
                var members = ReadItemMembers(entry, ItemPassiveState, items, states, core, modelPath, imagePath, warn, assetRoot);
                if (members.Count == 0)
                    throw main.Error(passive.Line, "被动装备缺少效果");
                start = ItemPassiveState;
                states.Add(start, ItemState(start, members));
            }

            return new BattleBook(ReadOnly(skills), core.Attacks, ReadOnly(states), ReadOnly(items), core.Summons,
                core.Stats, core.Growth, core.Variables, core.Defense, null, start, core.StartSkills);
        }

        static IReadOnlyList<BattleEffect> ReadItemMembers(NamedSection entry, string id,
            Dictionary<string, BattleEffect> effects, Dictionary<string, BattleState> states, BattleBook book,
            Func<CnsDocument, CnsDocument.Field, string> modelPath, Func<CnsDocument, CnsDocument.Field, string> imagePath,
            Action<CnsDocument, int, string> warn, string assetRoot)
        {
            var result = new List<BattleEffect>();
            if (Text(entry, "type") != null)
            {
                var effectEntry = new NamedSection(entry.Document, entry.Section, id + ".inline");
                var effect = ReadEffect(effectEntry, effects.Count, modelPath, imagePath, warn, assetRoot);
                foreach (string key in LinkKeys)
                    foreach (string name in effect.References(key))
                        RequireReference(entry.Document, entry.Get(key), name, effects, "装备引用的效果不存在：");
                switch (effect.Type)
                {
                    case BattleEffectType.Summon:
                        RequireItemDefinition(entry, "unit", book.Summons, "找不到召唤物：");
                        break;
                    case BattleEffectType.SetState:
                        RequireItemDefinition(entry, "state", states, "找不到状态：");
                        break;
                    case BattleEffectType.SetAttack:
                        RequireItemDefinition(entry, "attack", book.Attacks, "找不到普攻：");
                        break;
                    case BattleEffectType.SetSkill:
                        RequireItemDefinition(entry, "skill", book.Skills, "找不到技能：");
                        break;
                }
                effects.Add(effect.Name, effect);
                result.Add(effect);
            }

            var links = entry.Get("effects");
            foreach (string name in List(links))
            {
                RequireReference(entry.Document, links, name, effects, "装备引用的效果不存在：");
                if (!result.Contains(effects[name])) result.Add(effects[name]);
            }
            return result.OrderBy(effect => effect.Line).ToArray();
        }

        static BattleState ItemState(string name, IReadOnlyList<BattleEffect> members) =>
            new BattleState(name, 0, null, null, null, Array.Empty<string>(), Array.Empty<string>(), members, null);

        static void RequireItemDefinition<T>(NamedSection entry, string key, IReadOnlyDictionary<string, T> items, string message)
        {
            var field = entry.Get(key);
            if (!string.IsNullOrWhiteSpace(field.Value) && !items.ContainsKey(field.Value))
                throw entry.Document.Error(field.Line, message + field.Value);
        }

        static string MissingModelResolver(CnsDocument document, CnsDocument.Field field)
        {
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            throw document.Error(field.Line, "找不到装备包内召唤模型：" + field.Value);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StarPlan
{
    internal static partial class BattleReader
    {
        static readonly StringComparer Names = PackFiles.NameComparer;
        static readonly string[] Slots = { "Q", "W", "E", "R" };
        static readonly string[] LinkKeys = { "onHit", "onDamage", "onKill", "onDeath", "onEnter", "onExit", "onEnd", "inside" };
        static readonly string[] DefenseKeys =
        {
            "armor", "magicResist", "damageTaken", "physicalDamageTaken", "magicDamageTaken", "minHealth"
        };
        static readonly HashSet<string> Stats = new HashSet<string>(Names)
        {
            "maxHealth", "maxMana", "physicalAttack", "magicAttack", "moveSpeed", "attackSpeed", "attackRange",
            "armor", "magicResist", "healthRegen", "manaRegen", "physicalPenetration", "magicPenetration",
            "armorPen", "armorPenPercent", "magicPen", "magicPenPercent", "criticalChance", "criticalDamage",
            "cooldownReduction", "lifeSteal", "spellVamp", "damageTaken", "outgoingDamage", "physicalDamageTaken", "magicDamageTaken", "minHealth"
        };
        static readonly HashSet<string> Statuses = new HashSet<string>(Names)
        {
            "stun", "root", "silence", "slow", "haste", "invisible", "untargetable", "instantKill", "taunt", "airborne"
        };
        static readonly HashSet<string> ExpressionKeys = new HashSet<string>(Names)
        {
            "amount", "scale", "multiplier", "damage", "time", "speed", "range", "width", "radius", "length",
            "interval", "count", "distance", "arc", "add", "set", "mul"
        };

        static readonly string[] VisualAttachments = { "weapon", "hand_r", "hand_l", "chest", "ground" };
        static readonly string[] PropAnimations = { "spin", "drop", "rise", "pulse", "orbit" };
        static readonly string[] VisualImages = { ".png", ".jpg", ".jpeg" };
        static readonly string[] PropModels = { ".glb" };

        internal static bool IsStat(string name) => Stats.Contains(name);

        internal static BattleBook Read(CnsDocument hero, CnsDocument skills,
            Func<CnsDocument, CnsDocument.Field, string> modelPath, Action<CnsDocument, int, string> warn,
            Func<CnsDocument, CnsDocument.Field, string> iconPath = null, string assetRoot = null)
        {
            var source = skills == null ? new[] { hero } : new[] { hero, skills };
            var effects = new Dictionary<string, BattleEffect>(Names);
            var effectLocations = new Dictionary<string, NamedSection>(Names);
            foreach (var entry in Named(source, "Effect"))
            {
                if (string.IsNullOrWhiteSpace(entry.Get("type").Value) && entry.Section.Fields.Values.All(field => string.IsNullOrWhiteSpace(field.Value)))
                    continue;
                Add(effectLocations, entry, entry);
                effects.Add(entry.Name, ReadEffect(entry, effects.Count, modelPath, iconPath, warn, assetRoot));
            }

            var linked = new HashSet<string>(Names);
            foreach (var entry in effectLocations.Values)
            {
                foreach (string key in LinkKeys)
                {
                    var field = entry.Get(key);
                    foreach (string name in effects[entry.Name].References(key))
                    {
                        RequireReference(entry.Document, field, name, effects, "技能引用的状态或效果不存在：");
                        linked.Add(name);
                    }
                }
            }

            var stateSections = Named(source, "State").ToArray();
            var members = new Dictionary<string, List<BattleEffect>>(Names);
            foreach (var entry in stateSections) Add(members, entry, new List<BattleEffect>());
            foreach (var effect in effects.Values)
            {
                if (linked.Contains(effect.Name)) continue;
                NamedSection parent = stateSections.Where(item => effect.Name.StartsWith(item.Name + ".", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(item => item.Name.Length).FirstOrDefault();
                if (parent.Document != null) members[parent.Name].Add(effect);
            }

            var states = new Dictionary<string, BattleState>(Names);
            foreach (var entry in stateSections)
            {
                var ordered = members[entry.Name];
                var explicitEffects = entry.Get("effects");
                foreach (string name in List(explicitEffects))
                {
                    RequireReference(entry.Document, explicitEffects, name, effects, "技能引用的状态或效果不存在：");
                    if (!ordered.Contains(effects[name])) ordered.Add(effects[name]);
                }

                ordered.Sort((first, later) => first.Order.CompareTo(later.Order));
                Add(states, entry, new BattleState(entry.Name, Number(entry, "time", 0), Text(entry, "anim"),
                    Text(entry, "idle"), Text(entry, "run"), Array.AsReadOnly(List(entry.Get("show"))),
                    Array.AsReadOnly(List(entry.Get("hide"))), ordered.AsReadOnly(), ReadDefense(entry.Document, entry.Section.Name))
                {
                    DisplayName = Text(entry, "name"),
                    Description = Text(entry, "desc"),
                    IconPath = ReadSkillIcon(entry, iconPath, warn)
                });
            }

            var spellBook = ReadSkills(source, states, "Skill", false, iconPath, warn);
            var attacks = ReadSkills(source, states, "Attack", true, iconPath, warn);
            var summons = new Dictionary<string, BattleSummon>(Names);
            foreach (var entry in Named(source, "Summon"))
            {
                var model = entry.Get("model");
                string path = Names.Equals(model.Value, "cube") ? null : modelPath(entry.Document, model);
                var stats = ReadNumbers(entry.Document, entry.Section.Name, false, null, IsStat);
                var summon = new BattleSummon(entry.Name, entry.Document.File, path, Number(entry, "maxHealth", 400),
                    Number(entry, "physicalAttack", 30), Number(entry, "moveSpeed", 360),
                    EnumValue(entry, "ai", BattleSummonAi.AttackNearest), ReadOnly(stats));
                Add(summons, entry, summon);
            }

            foreach (var entry in effectLocations.Values)
            {
                switch (effects[entry.Name].Type)
                {
                    case BattleEffectType.Summon: Validate(entry, "unit", summons, "找不到召唤物："); break;
                    case BattleEffectType.SetState: Validate(entry, "state", states, "找不到状态："); break;
                    case BattleEffectType.SetAttack: Validate(entry, "attack", attacks, "找不到普攻："); break;
                    case BattleEffectType.SetSkill: Validate(entry, "skill", spellBook, "找不到技能："); break;
                }
            }

            var info = hero.Find("Info");
            string startAttack = Text(hero, "Info", "attack");
            string startState = Text(hero, "Info", "state");
            if (info != null)
            {
                var entry = new NamedSection(hero, info, "Info");
                Validate(entry, "attack", attacks, "找不到默认普攻：");
                Validate(entry, "state", states, "找不到初始状态：");
            }

            var statsBlock = ReadNumbers(hero, "Stats", true, warn, IsStat);
            var growth = ReadNumbers(hero, "Growth", true, warn, IsStat);
            var variables = ReadNumbers(hero, "Var", false);
            if (skills != null)
                foreach (var pair in ReadNumbers(skills, "Var", false)) variables[pair.Key] = pair.Value;

            var startSkills = new Dictionary<string, string>(Names);
            foreach (string slot in Slots)
                if (spellBook.TryGetValue(slot, out var spell)) startSkills.Add(slot, spell.Name);

            return new BattleBook(ReadOnly(spellBook), ReadOnly(attacks), ReadOnly(states), ReadOnly(effects), ReadOnly(summons),
                ReadOnly(statsBlock), ReadOnly(growth), ReadOnly(variables), ReadDefense(hero, "Defense"),
                startAttack, startState, ReadOnly(startSkills));
        }

        static Dictionary<string, BattleSkill> ReadSkills(IEnumerable<CnsDocument> documents,
            Dictionary<string, BattleState> states, string category, bool isAttack,
            Func<CnsDocument, CnsDocument.Field, string> asset, Action<CnsDocument, int, string> warn)
        {
            var result = new Dictionary<string, BattleSkill>(Names);
            foreach (var entry in Named(documents, category))
            {
                Validate(entry, "state", states, "技能引用的状态或效果不存在：");
                var item = ReadSkill(entry, Text(entry, "state"), isAttack);
                item.IconPath = ReadSkillIcon(entry, asset, warn);
                Add(result, entry, item);
            }
            return result;
        }

        static string ReadSkillIcon(NamedSection entry, Func<CnsDocument, CnsDocument.Field, string> asset,
            Action<CnsDocument, int, string> warn)
        {
            var icon = entry.Get("icon");
            if (asset == null || string.IsNullOrWhiteSpace(icon.Value)) return null;
            try { return asset(entry.Document, icon); }
            catch (PackReadException error)
            {
                warn?.Invoke(entry.Document, icon.Line, error.Message + "，使用技能字母");
                return null;
            }
        }

        static BattleSkill ReadSkill(NamedSection entry, string state, bool isAttack)
        {
            var unitTypes = UnitTypes(entry, "unitType") ?? (isAttack ? BattleUnitType.All : BattleUnitType.Combatants);
            return new BattleSkill(entry.Name, state, EnumValue(entry, "aim", isAttack ? BattleAim.Unit : BattleAim.None),
                Number(entry, "range", 0), Number(entry, "width", 0), Number(entry, "radius", 0),
                EnumValue(entry, "target", BattleTarget.Enemy), unitTypes, Numbers(entry, "cooldown"),
                Numbers(entry, "cost"), Compile(entry.Document, entry.Get("condition"), "condition"),
                Boolean(entry, "castWhileControlled"))
            {
                DisplayName = Text(entry, "name"),
                Description = Text(entry, "desc")
            };
        }

        static BattleEffect ReadEffect(NamedSection entry, int order,
            Func<CnsDocument, CnsDocument.Field, string> modelPath, Func<CnsDocument, CnsDocument.Field, string> imagePath,
            Action<CnsDocument, int, string> warn, string assetRoot)
        {
            var typeField = entry.Get("type");
            if (!TryEnum(typeField.Value, out BattleEffectType type))
                throw entry.Document.Error(typeField.Line, "无效的效果类型");
            var trigger = ReadTrigger(entry);
            ValidateKeywords(entry, type);

            var fields = new Dictionary<string, string>(Names);
            var expressions = new Dictionary<string, IReadOnlyList<BattleExpression>>(Names);
            var references = new Dictionary<string, IReadOnlyList<string>>(Names);
            foreach (var pair in entry.Section.Fields)
            {
                var field = pair.Value;
                if (string.IsNullOrWhiteSpace(field.Value)) continue;
                fields.Add(pair.Key, field.Value);
                if (ExpressionKeys.Contains(pair.Key) || BattleVfxSpec.Numbers.Contains(pair.Key, Names))
                {
                    var ranked = field.Value.Split(',').Select(item => Compile(entry.Document,
                        new CnsDocument.Field(item, field.Line), pair.Key, true)).ToArray();
                    expressions.Add(pair.Key, Array.AsReadOnly(ranked));
                }
            }
            foreach (string key in LinkKeys)
            {
                var items = List(entry.Get(key));
                if (items.Length != 0) references.Add(key, Array.AsReadOnly(items));
            }

            BattleTarget? target = Text(entry, "target") == null ? (BattleTarget?)null : EnumValue(entry, "target", BattleTarget.Enemy);
            var effect = new BattleEffect(entry.Name, entry.Document.File, entry.Section.Line, order, type, trigger.Kind,
                trigger.Condition, Number(entry, "chance", 100), Number(entry, "delay", 0), Number(entry, "repeat", 0),
                target, UnitTypes(entry, "unitType"), ReadOnly(fields), ReadOnly(expressions), ReadOnly(references))
            {
                VisualAssetRoot = assetRoot,
                SoundVolume = SoundNumber(entry, "soundVolume", true, warn),
                SoundPitch = SoundNumber(entry, "soundPitch", false, warn)
            };
            if (effect.HasVisual)
            {
                var color = entry.Get("vfxColor");
                if (!string.IsNullOrWhiteSpace(color.Value))
                {
                    if (Names.Equals(color.Value, "team")) effect.VisualColor = "team";
                    else if ((color.Value.Length == 7 || color.Value.Length == 9) && color.Value[0] == '#' &&
                        color.Value.Skip(1).All(Uri.IsHexDigit)) effect.VisualColor = color.Value;
                    else warn?.Invoke(entry.Document, color.Line, "vfxColor 需写 team、#RRGGBB 或 #RRGGBBAA，使用默认颜色");
                }
                effect.VisualAttach = ReadVisualOption(entry, "vfxAttach", VisualAttachments, warn);
                effect.VisualPropAnim = ReadVisualOption(entry, "propAnim", PropAnimations, warn);
                effect.VisualTexture = ReadVisualAsset(entry, "vfxTexture", imagePath, VisualImages, warn);
                effect.VisualProp = ReadVisualAsset(entry, "prop", modelPath, PropModels, warn);
            }
            return effect;
        }

        static float SoundNumber(NamedSection entry, string key, bool volume, Action<CnsDocument, int, string> warn)
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return 1f;
            if (float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                !float.IsNaN(value) && !float.IsInfinity(value) && (volume ? value >= 0 && value <= 1 : value > 0))
                return value;
            warn?.Invoke(entry.Document, field.Line, key + (volume ? " 须为 0–1 的数字，已使用 1" : " 须为正数，已使用 1"));
            return 1f;
        }

        static string ReadVisualOption(NamedSection entry, string key, string[] choices, Action<CnsDocument, int, string> warn)
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            string value = choices.FirstOrDefault(choice => Names.Equals(choice, field.Value));
            if (value == null) warn?.Invoke(entry.Document, field.Line, key + " 无法识别，使用默认设置");
            return value;
        }

        static string ReadVisualAsset(NamedSection entry, string key,
            Func<CnsDocument, CnsDocument.Field, string> resolve, string[] extensions,
            Action<CnsDocument, int, string> warn)
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            if (resolve == null || !extensions.Contains(Path.GetExtension(field.Value), Names))
            {
                warn?.Invoke(entry.Document, field.Line, key + " 无法读取指定格式，使用默认特效");
                return null;
            }
            try { return resolve(entry.Document, field); }
            catch (PackReadException error)
            {
                warn?.Invoke(entry.Document, field.Line, error.Message + "，使用默认特效");
                return null;
            }
        }

        static (BattleTriggerKind Kind, BattleExpression Condition) ReadTrigger(NamedSection entry)
        {
            var field = entry.Get("trigger");
            if (string.IsNullOrWhiteSpace(field.Value)) return (BattleTriggerKind.Condition, null);
            if (field.Value.Length > BattleExpression.MaxLength)
                throw entry.Document.Error(field.Line, "trigger 表达式最多 256 字");
            int join = field.Value.IndexOf("&&", StringComparison.Ordinal);
            string first = (join < 0 ? field.Value : field.Value.Substring(0, join)).Trim();
            if (!TryEnum(first, out BattleTriggerKind kind) || kind == BattleTriggerKind.Condition)
                return (BattleTriggerKind.Condition, Compile(entry.Document, field, "trigger"));
            if (join < 0) return (kind, null);
            var condition = new CnsDocument.Field(field.Value.Substring(join + 2), field.Line);
            return (kind, Compile(entry.Document, condition, "trigger", true));
        }

        static void ValidateKeywords(NamedSection entry, BattleEffectType type)
        {
            switch (type)
            {
                case BattleEffectType.Damage:
                    OneOf(entry, "kind", "physical", "magic", "true");
                    break;
                case BattleEffectType.Projectile:
                    OneOf(entry, "pierce", "true", "false");
                    OneOf(entry, "homing", "true", "false");
                    break;
                case BattleEffectType.Area:
                    OneOf(entry, "shape", "circle", "rect", "global");
                    OneOf(entry, "follow", "self", "none");
                    break;
                case BattleEffectType.Summon:
                    OneOf(entry, "position", "self", "point", "front");
                    break;
                case BattleEffectType.Dash:
                    OneOf(entry, "direction", "aim", "back", "target");
                    break;
                case BattleEffectType.AddStatus:
                    var status = entry.Get("status");
                    if (!string.IsNullOrWhiteSpace(status.Value) && !Statuses.Contains(status.Value))
                        throw entry.Document.Error(status.Line, "无法识别的状态");
                    break;
                case BattleEffectType.SetVar:
                    OneOf(entry, "on", "self", "target");
                    break;
                case BattleEffectType.SetSkill:
                case BattleEffectType.Cooldown:
                    OneOf(entry, "slot", Slots);
                    break;
            }
        }

        static BattleDefense ReadDefense(CnsDocument document, string section)
        {
            var values = new Dictionary<string, float>(Names);
            foreach (string key in DefenseKeys)
            {
                var field = document.Get(section, key);
                if (!string.IsNullOrWhiteSpace(field.Value)) values[key] = Number(document, field, key);
            }

            var immune = document.Get(section, "immune");
            string[] tags = List(immune);
            foreach (string tag in tags)
                if (!Statuses.Contains(tag)) throw document.Error(immune.Line, "immune 包含无法识别的状态");
            return new BattleDefense(ReadOnly(values), immune.Value != null, Array.AsReadOnly(tags));
        }

        static Dictionary<string, float> ReadNumbers(CnsDocument document, string section, bool warnUnknown,
            Action<CnsDocument, int, string> warn = null, Func<string, bool> accept = null)
        {
            var result = new Dictionary<string, float>(Names);
            var group = document.Find(section);
            if (group == null) return result;
            foreach (var pair in group.Fields)
            {
                if (string.IsNullOrWhiteSpace(pair.Value.Value)) continue;
                if (accept == null || accept(pair.Key)) result.Add(pair.Key, Number(document, pair.Value, pair.Key));
                else if (warnUnknown) warn?.Invoke(document, pair.Value.Line, "未识别的属性，已忽略：" + pair.Key);
            }
            return result;
        }

        static bool Boolean(NamedSection entry, string key)
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return false;
            if (bool.TryParse(field.Value, out bool result)) return result;
            throw entry.Document.Error(field.Line, key + " 须写 true 或 false");
        }

        static void OneOf(NamedSection entry, string fieldName, params string[] allowed)
        {
            var field = entry.Get(fieldName);
            if (!string.IsNullOrWhiteSpace(field.Value) && !allowed.Contains(field.Value, Names))
                throw entry.Document.Error(field.Line, fieldName + " 仅支持 " + string.Join("、", allowed));
        }

        static BattleUnitType? UnitTypes(NamedSection entry, string key)
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return null;
            BattleUnitType result = BattleUnitType.None;
            foreach (string name in List(field))
            {
                if (!TryEnum(name, out BattleUnitType type) || type == BattleUnitType.None ||
                    type == BattleUnitType.Combatants || type == BattleUnitType.All)
                    throw entry.Document.Error(field.Line, "无法识别的 unitType");
                result |= type;
            }
            return result;
        }

        static T EnumValue<T>(NamedSection entry, string key, T fallback) where T : struct
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return fallback;
            if (TryEnum(field.Value, out T result)) return result;
            throw entry.Document.Error(field.Line, "无法识别的 " + key);
        }

        static bool TryEnum<T>(string text, out T result) where T : struct =>
            Enum.TryParse(text, true, out result) && Names.Equals(result.ToString(), text);

        static string[] List(CnsDocument.Field field) => string.IsNullOrWhiteSpace(field.Value) ? Array.Empty<string>() :
            field.Value.Split(',').Select(item => item.Trim()).Where(item => item.Length != 0).ToArray();

        static string Text(NamedSection entry, string key)
        {
            string value = entry.Get(key).Value;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        static string Text(CnsDocument document, string section, string key)
        {
            string value = document.Get(section, key).Value;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        static IReadOnlyList<float> Numbers(NamedSection entry, string key)
        {
            var field = entry.Get(key);
            if (string.IsNullOrWhiteSpace(field.Value)) return Array.Empty<float>();
            var values = field.Value.Split(',').Select(item => Number(entry.Document, new CnsDocument.Field(item, field.Line), key)).ToArray();
            return Array.AsReadOnly(values);
        }

        static float Number(NamedSection entry, string key, float fallback)
        {
            var field = entry.Get(key);
            return string.IsNullOrWhiteSpace(field.Value) ? fallback : Number(entry.Document, field, key);
        }

        static float Number(CnsDocument document, CnsDocument.Field field, string key)
        {
            if (!float.TryParse(field.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                float.IsNaN(value) || float.IsInfinity(value))
                throw document.Error(field.Line, key + " 须为可计算的数字");
            return value;
        }

        static BattleExpression Compile(CnsDocument document, CnsDocument.Field field, string key, bool required = false)
        {
            if (!required && string.IsNullOrWhiteSpace(field.Value)) return null;
            try { return BattleExpression.Parse(field.Value); }
            catch (FormatException problem) { throw document.Error(field.Line, key + "：" + problem.Message); }
        }

        static void Validate<T>(NamedSection entry, string key, Dictionary<string, T> items, string message)
        {
            var field = entry.Get(key);
            if (!string.IsNullOrWhiteSpace(field.Value)) RequireReference(entry.Document, field, field.Value, items, message);
        }

        static void RequireReference<T>(CnsDocument document, CnsDocument.Field field, string reference, Dictionary<string, T> items, string message)
        {
            if (!items.ContainsKey(reference)) throw document.Error(field.Line, message + reference);
        }

        static void Add<T>(Dictionary<string, T> table, NamedSection entry, T value)
        {
            if (table.ContainsKey(entry.Name)) throw entry.Document.Error(entry.Section.Line, "段名重复：" + entry.Section.Name);
            table.Add(entry.Name, value);
        }

        static IReadOnlyDictionary<string, T> ReadOnly<T>(Dictionary<string, T> source) => new ReadOnlyDictionary<string, T>(source);

        static IEnumerable<NamedSection> Named(IEnumerable<CnsDocument> documents, string prefix)
        {
            foreach (var document in documents)
                foreach (var section in document.Sections)
                    if (section.Name.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase))
                        yield return new NamedSection(document, section, section.Name.Substring(prefix.Length + 1).Trim());
        }

        readonly struct NamedSection
        {
            internal readonly CnsDocument Document;
            internal readonly CnsDocument.Section Section;
            internal readonly string Name;

            internal NamedSection(CnsDocument document, CnsDocument.Section section, string name)
            {
                Document = document;
                Section = section;
                Name = name;
            }

            internal CnsDocument.Field Get(string key) => Section.Fields.TryGetValue(key, out var value) ? value : new CnsDocument.Field(null, Section.Line);
        }
    }
}


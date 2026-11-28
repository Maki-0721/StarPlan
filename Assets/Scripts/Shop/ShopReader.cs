using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace StarPlan
{
    internal static class ShopReader
    {
        static readonly StringComparer Names = PackFiles.NameComparer;
        static readonly string[] EffectSections = { "State ", "Effect ", "Summon " };

        internal static ShopItem ReadPublic(CnsDocument document, string id, string name, string packageRoot,
            Func<CnsDocument, CnsDocument.Field, string> modelPath, Action<CnsDocument, int, string> warn,
            Func<CnsDocument, CnsDocument.Field, string> imagePath = null)
        {
            var stats = document.Find("Stats");
            if (stats != null && !ReferenceEquals(stats, document.Sections[0]))
                warn?.Invoke(document, stats.Line, "[Stats] 应写在装备文件最上面");
            return ReadItem(document, document.Find("Info"), stats, id, name, null, packageRoot,
                document.Find("Active"), document.Find("Passive"), document.SelectSections(IsEffectSection),
                modelPath, warn, imagePath);
        }

        internal static IReadOnlyList<ShopItem> ReadOwned(CnsDocument hero, CnsDocument equipment, string ownerId,
            string packageRoot, Func<CnsDocument, CnsDocument.Field, string> modelPath,
            Action<CnsDocument, int, string> warn, List<PackDiagnostic> diagnostics,
            Func<CnsDocument, CnsDocument.Field, string> imagePath = null)
        {
            var items = new List<ShopItem>();
            ReadFile(hero);
            if (equipment != null) ReadFile(equipment);
            return items.AsReadOnly();

            void ReadFile(CnsDocument document)
            {
                foreach (var section in document.Sections)
                {
                    if (!section.Name.StartsWith("Item ", StringComparison.OrdinalIgnoreCase)) continue;
                    string itemName = section.Name.Substring(5).Trim();
                    try
                    {
                        // Each owned item gets its own skill document so an error cannot invalidate a sibling.
                        var scoped = document.SelectSections(candidate => EffectSections.Any(prefix =>
                            candidate.Name.StartsWith(prefix + itemName + ".", StringComparison.OrdinalIgnoreCase)));
                        items.Add(ReadItem(document, section, section, itemName, itemName, ownerId, packageRoot,
                            document.Find("Active " + itemName), document.Find("Passive " + itemName),
                            scoped, modelPath, warn, imagePath));
                    }
                    catch (PackReadException exception)
                    {
                        diagnostics.Add(new PackDiagnostic(PackSeverity.Error, exception.File, exception.Line,
                            ownerId + ":" + itemName + "：" + exception.Message));
                    }
                }
            }
        }

        internal static IReadOnlyList<string> Recommendations(CnsDocument ai) =>
            ai == null ? Array.Empty<string>() : List(ai.Get("Build", "items").Value);

        static ShopItem ReadItem(CnsDocument document, CnsDocument.Section info, CnsDocument.Section statSection,
            string defaultId, string defaultName, string owner, string packageRoot, CnsDocument.Section active,
            CnsDocument.Section passive, CnsDocument effects, Func<CnsDocument, CnsDocument.Field, string> modelPath,
            Action<CnsDocument, int, string> warn, Func<CnsDocument, CnsDocument.Field, string> imagePath)
        {
            var idField = Get(info, "id");
            string id = WithDefault(idField, defaultId);
            if (string.IsNullOrWhiteSpace(id) || id.Contains(":") || id.Contains(","))
                throw document.Error(idField.Line, "装备 ID 不能为空或包含冒号、逗号");
            string name = WithDefault(Get(info, "name"), Names.Equals(defaultId, defaultName) ? id : defaultName);
            int price = Int(document, Get(info, "price"), "price", 0, 0);
            int stack = Int(document, Get(info, "stack"), "stack", 1, 1);
            var recipe = Get(info, "recipe");
            var stats = new Dictionary<string, float>(Names);
            if (statSection != null)
                foreach (var pair in statSection.Fields)
                {
                    if (string.IsNullOrWhiteSpace(pair.Value.Value)) continue;
                    if (!BattleReader.IsStat(pair.Key))
                    {
                        if (!ReferenceEquals(statSection, info)) warn?.Invoke(document, pair.Value.Line, "未识别的装备属性，已忽略：" + pair.Key);
                        continue;
                    }
                    if (!float.TryParse(pair.Value.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                        float.IsNaN(value) || float.IsInfinity(value))
                        throw document.Error(pair.Value.Line, pair.Key + " 须为可计算的数字");
                    stats.Add(pair.Key, value);
                }

            BattleBook battle = active != null || passive != null
                ? BattleReader.ReadEquipment(document, effects, active, passive, modelPath, warn, imagePath, packageRoot)
                : null;
            BattleSkill itemActive = null;
            if (battle != null) battle.Skills.TryGetValue("Active", out itemActive);
            var passives = battle != null && battle.StartState != null ? battle.States[battle.StartState].Effects : Array.Empty<BattleEffect>();
            var icon = Get(info, "icon");
            if (string.IsNullOrWhiteSpace(icon.Value)) icon = Get(active, "icon");
            return new ShopItem(id, name, owner, document.File, packageRoot,
                !string.IsNullOrWhiteSpace(recipe.Value) ? recipe.Line : idField.Line, price, stack,
                new ReadOnlyDictionary<string, float>(stats), List(recipe.Value), battle, itemActive, passives,
                ReadIcon(document, icon, imagePath, warn));
        }

        static string ReadIcon(CnsDocument document, CnsDocument.Field icon,
            Func<CnsDocument, CnsDocument.Field, string> resolve, Action<CnsDocument, int, string> warn)
        {
            if (resolve == null || string.IsNullOrWhiteSpace(icon.Value)) return null;
            try { return resolve(document, icon); }
            catch (PackReadException error)
            {
                warn?.Invoke(document, icon.Line, error.Message + "，使用装备首字");
                return null;
            }
        }

        static bool IsEffectSection(CnsDocument.Section section) =>
            EffectSections.Any(prefix => section.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

        static CnsDocument.Field Get(CnsDocument.Section section, string field) =>
            section != null && section.Fields.TryGetValue(field, out var value) ? value : new CnsDocument.Field(null, section?.Line ?? 1);

        static string WithDefault(CnsDocument.Field field, string fallback) =>
            string.IsNullOrWhiteSpace(field.Value) ? fallback : field.Value;

        static IReadOnlyList<string> List(string text) => string.IsNullOrWhiteSpace(text)
            ? Array.Empty<string>()
            : Array.AsReadOnly(text.Split(',').Select(value => value.Trim()).Where(value => value.Length != 0).ToArray());

        static int Int(CnsDocument document, CnsDocument.Field field, string key, int fallback, int minimum)
        {
            if (string.IsNullOrWhiteSpace(field.Value)) return fallback;
            if (int.TryParse(field.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) && result >= minimum)
                return result;
            throw document.Error(field.Line, key + (minimum == 1 ? " 须为正整数" : " 须为非负整数"));
        }
    }
}


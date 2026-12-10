using System;
using System.Collections.Generic;
using System.Linq;

namespace StarPlan
{
    public sealed class ShopCatalog
    {
        static readonly ShopCategory[] Categories =
        {
            new ShopCategory("maxHealth", "生命"), new ShopCategory("physicalAttack", "物理攻击"),
            new ShopCategory("magicAttack", "法术强度"), new ShopCategory("armor", "护甲"),
            new ShopCategory("magicResist", "法术抗性"), new ShopCategory("moveSpeed", "移速"),
            new ShopCategory("attackSpeed", "攻速"), new ShopCategory("attackRange", "攻击距离"),
            new ShopCategory("maxMana", "法力"), new ShopCategory("manaRegen", "回蓝"),
            new ShopCategory("healthRegen", "生命回复"), new ShopCategory("criticalChance", "暴击率"),
            new ShopCategory("criticalDamage", "暴击伤害"), new ShopCategory("cooldownReduction", "冷却缩减"),
            new ShopCategory("lifeSteal", "生命偷取"), new ShopCategory("spellVamp", "法术吸血"), new ShopCategory("armorPen", "固定护甲穿透"),
            new ShopCategory("armorPenPercent", "百分比护甲穿透"), new ShopCategory("magicPen", "固定法术穿透"),
            new ShopCategory("magicPenPercent", "百分比法术穿透"), new ShopCategory("physicalPenetration", "物理穿透"),
            new ShopCategory("magicPenetration", "法术穿透"), new ShopCategory("damageTaken", "受到伤害"),
            new ShopCategory("physicalDamageTaken", "受到物理伤害"), new ShopCategory("magicDamageTaken", "受到法术伤害"),
            new ShopCategory("minHealth", "最低生命")
        };

        static readonly StringComparer Names = PackFiles.NameComparer;
        readonly IReadOnlyList<ShopItem> items;
        readonly Dictionary<string, ShopItem> byKey;
        public static ShopCatalog Empty { get; } = new ShopCatalog(Array.Empty<ShopItem>());
        internal int Count => items.Count;

        ShopCatalog(IReadOnlyList<ShopItem> items)
        {
            this.items = items;
            byKey = items.ToDictionary(item => item.Key, Names);
        }

        public static string StatName(string key) =>
            Categories.FirstOrDefault(category => Names.Equals(category.Key, key))?.Name ?? key;

        public static bool IsPercentStat(string key) => key?.ToLowerInvariant() is
            "criticalchance" or "criticaldamage" or "cooldownreduction" or "lifesteal" or "spellvamp" or
            "armorpenpercent" or "magicpenpercent";

        public IReadOnlyList<ShopItem> VisibleFor(string heroId) =>
            Array.AsReadOnly(items.Where(item => item.VisibleTo(heroId)).ToArray());

        public ShopItem Find(string idOrKey, string heroId)
        {
            if (string.IsNullOrWhiteSpace(idOrKey)) return null;
            if (byKey.TryGetValue(idOrKey, out var exact)) return exact.VisibleTo(heroId) ? exact : null;
            return heroId != null && !idOrKey.Contains(":") && byKey.TryGetValue(heroId + ":" + idOrKey, out var owned) ?
                owned : null;
        }

        public IReadOnlyList<ShopItem> Recommended(HeroPack hero)
        {
            if (hero == null) return Array.Empty<ShopItem>();
            var seen = new HashSet<string>(Names);
            var result = new List<ShopItem>();
            foreach (string reference in hero.RecommendedItemIds)
            {
                ShopItem item = !reference.Contains(":") && byKey.TryGetValue(hero.Id + ":" + reference, out var preferred) ?
                    preferred : Find(reference, hero.Id);
                if (item != null && seen.Add(item.Key)) result.Add(item);
            }
            return result.AsReadOnly();
        }

        public IReadOnlyList<ShopCategory> CategoriesFor(string heroId)
        {
            var keys = new HashSet<string>(Names);
            foreach (var item in items)
                if (item.VisibleTo(heroId)) keys.UnionWith(item.Stats.Keys);
            return Array.AsReadOnly(Categories.Where(category => keys.Contains(category.Key)).ToArray());
        }

        internal static ShopCatalog Build(IEnumerable<ShopItem> candidates, List<PackDiagnostic> diagnostics, out int failures)
        {
            var nodes = new Dictionary<string, Node>(Names);
            var ordered = new List<Node>();
            int rejected = 0;
            foreach (var item in candidates)
            {
                if (nodes.TryGetValue(item.Key, out var earlier))
                {
                    Report(item, "重复装备 ID " + item.Id + "，先读取的装备在 " + earlier.Item.SourceFile);
                    continue;
                }
                var node = new Node(item);
                nodes.Add(item.Key, node);
                ordered.Add(node);
            }

            var knownPrivateIds = new HashSet<string>(ordered.Where(node => node.Item.OwnerId != null)
                .Select(node => node.Item.Id), Names);
            foreach (var node in ordered)
            {
                foreach (string reference in node.Item.Recipe)
                {
                    var ingredient = ResolveRecipe(reference, node.Item.OwnerId, nodes);
                    if (ingredient == null)
                    {
                        bool privateReference = nodes.TryGetValue(reference, out var target) && target.Item.OwnerId != null ||
                            knownPrivateIds.Contains(reference);
                        string failure = privateReference
                            ? (node.Item.OwnerId == null ? "通用装备不能引用专属材料 " : "不能引用其他人物的专属材料 ") + reference
                            : "缺少合成材料 " + reference;
                        Invalidate(node, failure);
                        continue;
                    }
                    node.Ingredients.Add(ingredient);
                    ingredient.Users.Add(node);
                }
            }

            var active = new List<Node>();
            foreach (var node in ordered)
            {
                if (node.Completed) continue;
                Begin(node);
                while (active.Count != 0)
                {
                    Node current = active[active.Count - 1];
                    if (current.Next == current.Ingredients.Count)
                    {
                        current.Tier = current.Item.DeclaredTier ?? (current.Ingredients.Count == 0 ? ShopTier.Basic :
                            current.Ingredients.Any(ingredient => ingredient.Tier != ShopTier.Basic) ? ShopTier.Complete : ShopTier.Component);
                        current.Completed = true;
                        current.StackIndex = -1;
                        active.RemoveAt(active.Count - 1);
                        continue;
                    }
                    Node ingredient = current.Ingredients[current.Next++];
                    if (ingredient.Completed) continue;
                    if (ingredient.StackIndex < 0)
                    {
                        Begin(ingredient);
                        continue;
                    }

                    int start = ingredient.StackIndex;
                    string route = string.Join(" → ", active.Skip(start).Select(value => value.Item.Key).Concat(new[] { ingredient.Item.Key }));
                    for (int i = start; i < active.Count; i++) Invalidate(active[i], "合成配方循环：" + route);
                }
            }

            var invalid = new Queue<Node>(ordered.Where(node => node.Invalid));
            while (invalid.Count != 0)
            {
                Node ingredient = invalid.Dequeue();
                foreach (Node user in ingredient.Users)
                {
                    if (user.Invalid) continue;
                    Invalidate(user, "合成材料 " + ingredient.Item.Key + " 的配方不可用");
                    invalid.Enqueue(user);
                }
            }

            failures = rejected;
            return new ShopCatalog(Array.AsReadOnly(ordered.Where(node => !node.Invalid)
                .Select(node => node.Item.WithRecipe(
                    Array.AsReadOnly(node.Ingredients.Select(ingredient => ingredient.Item.Key).ToArray()), node.Tier))
                .ToArray()));

            void Begin(Node value)
            {
                value.StackIndex = active.Count;
                active.Add(value);
            }

            void Invalidate(Node value, string cause)
            {
                if (value.Invalid) return;
                value.Invalid = true;
                Report(value.Item, cause);
            }

            void Report(ShopItem item, string cause)
            {
                rejected++;
                diagnostics?.Add(new PackDiagnostic(PackSeverity.Error, item.SourceFile, item.SourceLine, item.Key + "：" + cause));
            }
        }

        static Node ResolveRecipe(string reference, string owner, Dictionary<string, Node> nodes)
        {
            if (owner != null && !reference.Contains(":") && nodes.TryGetValue(owner + ":" + reference, out var owned))
                return owned;
            return nodes.TryGetValue(reference, out var value) && value.Item.VisibleTo(owner) ? value : null;
        }

        sealed class Node
        {
            internal readonly ShopItem Item;
            internal ShopTier Tier;
            internal readonly List<Node> Ingredients = new List<Node>();
            internal readonly List<Node> Users = new List<Node>();
            internal int Next;
            internal int StackIndex = -1;
            internal bool Invalid;
            internal bool Completed;

            internal Node(ShopItem item) => Item = item;
        }
    }
}


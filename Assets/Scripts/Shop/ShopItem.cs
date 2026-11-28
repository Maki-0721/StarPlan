using System;
using System.Collections.Generic;

namespace StarPlan
{
    public sealed class ShopItem
    {
        public string Id { get; }
        public string Key { get; }
        public string Name { get; }
        public string IconPath { get; }
        public string OwnerId { get; }
        public string SourceFile { get; }
        public string PackageRoot { get; }
        public int SourceLine { get; }
        public int Price { get; }
        public int Stack { get; }
        public bool Consumable => Stack > 1;
        public int SellPrice => (int)((long)Price * 70 / 100);
        public IReadOnlyDictionary<string, float> Stats { get; }
        public IReadOnlyList<string> Recipe { get; }
        public BattleBook Battle { get; }
        public BattleSkill Active { get; }
        public IReadOnlyList<BattleEffect> Passives { get; }

        internal ShopItem(string id, string name, string ownerId, string file, string packageRoot, int line, int price, int stack,
            IReadOnlyDictionary<string, float> stats, IReadOnlyList<string> recipe, BattleBook battle,
            BattleSkill active, IReadOnlyList<BattleEffect> passives, string iconPath = null)
        {
            Id = id;
            Key = ownerId == null ? id : ownerId + ":" + id;
            Name = name;
            IconPath = iconPath;
            OwnerId = ownerId;
            SourceFile = file;
            PackageRoot = packageRoot;
            SourceLine = line;
            Price = price;
            Stack = stack;
            Stats = stats;
            Recipe = recipe;
            Battle = battle;
            Active = active;
            Passives = passives ?? Array.Empty<BattleEffect>();
        }

        internal ShopItem WithRecipe(IReadOnlyList<string> keys) =>
            new ShopItem(Id, Name, OwnerId, SourceFile, PackageRoot, SourceLine, Price, Stack, Stats, keys, Battle, Active, Passives, IconPath);

        internal bool VisibleTo(string heroId) => OwnerId == null || PackFiles.NameComparer.Equals(heroId, OwnerId);
    }

    public sealed class ShopCategory
    {
        public string Key { get; }
        public string Name { get; }

        internal ShopCategory(string key, string name)
        {
            Key = key;
            Name = name;
        }
    }
}


using System;
using System.Collections.Generic;

namespace StarPlan
{
    public enum ShopTier { Basic, Component, Complete }

    internal enum GearProcKind { OnAttack, Spellblade }

    internal sealed class GearProc
    {
        internal GearProcKind Kind { get; }
        internal string Damage { get; }
        internal BattleExpression Amount { get; }
        internal float Cooldown { get; }
        internal float Window { get; }
        internal string Group { get; }

        internal GearProc(GearProcKind kind, string damage, BattleExpression amount, float cooldown, float window, string group)
        {
            Kind = kind;
            Damage = damage;
            Amount = amount;
            Cooldown = cooldown;
            Window = window;
            Group = group;
        }
    }

    internal readonly struct GearManaGuard
    {
        internal readonly float Absorb, Reserve, Conversion, ReturnRate;
        internal GearManaGuard(float absorb, float reserve, float conversion, float returnRate)
        {
            Absorb = absorb / 100;
            Reserve = reserve / 100;
            Conversion = conversion;
            ReturnRate = returnRate / 100;
        }
    }

    public sealed class ShopItem
    {
        public string Id { get; }
        public string Key { get; }
        public string Name { get; }
        public string Description { get; }
        public ShopTier Tier { get; }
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
        internal ShopTier? DeclaredTier { get; }
        internal GearProc Proc { get; }
        internal GearManaGuard? ManaGuard { get; }

        internal ShopItem(string id, string name, string ownerId, string file, string packageRoot, int line, int price, int stack,
            IReadOnlyDictionary<string, float> stats, IReadOnlyList<string> recipe, BattleBook battle,
            BattleSkill active, IReadOnlyList<BattleEffect> passives, string iconPath = null, string description = null,
            ShopTier? declaredTier = null, GearProc proc = null, GearManaGuard? manaGuard = null, ShopTier tier = ShopTier.Basic)
        {
            Id = id;
            Key = ownerId == null ? id : ownerId + ":" + id;
            Name = name;
            Description = description;
            DeclaredTier = declaredTier;
            Tier = declaredTier ?? tier;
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
            Proc = proc;
            ManaGuard = manaGuard;
        }

        internal ShopItem WithRecipe(IReadOnlyList<string> keys, ShopTier tier) =>
            new ShopItem(Id, Name, OwnerId, SourceFile, PackageRoot, SourceLine, Price, Stack, Stats, keys, Battle, Active,
                Passives, IconPath, Description, DeclaredTier, Proc, ManaGuard, tier);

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


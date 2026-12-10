using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public enum BattleUnitKind { Hero, Minion, Monster, Summon, Tower, Crystal, Ward }
    public enum BattleResult { None, Win, Draw }

    public sealed class BattleActor
    {
        internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        internal const string AttackSlot = "$attack";
        internal const int EquipmentSlots = 6;
        readonly Dictionary<string, float> baseStats = new Dictionary<string, float>(Names);
        internal IReadOnlyDictionary<string, float> BaseStats => baseStats;
        internal int BaseStatRevision { get; private set; }
        internal readonly Dictionary<string, float> Variables = new Dictionary<string, float>(Names);
        internal readonly Dictionary<int, Dictionary<string, float>> Marks = new Dictionary<int, Dictionary<string, float>>();
        internal readonly Dictionary<string, string> Slots = new Dictionary<string, string>(Names);
        internal readonly Dictionary<string, BattleBook> SlotBooks = new Dictionary<string, BattleBook>(Names);
        internal readonly Dictionary<string, long> ItemCooldowns = new Dictionary<string, long>(Names);
        internal readonly BattleGear[] Inventory = new BattleGear[EquipmentSlots];
        internal readonly Dictionary<string, long> Cooldowns = new Dictionary<string, long>(Names);
        internal readonly Dictionary<string, int> Ranks = new Dictionary<string, int>(Names);
        internal readonly List<BattleShield> Shields = new List<BattleShield>();
        internal readonly List<BattleStatus> Statuses = new List<BattleStatus>();
        internal readonly List<BattleModifier> Modifiers = new List<BattleModifier>();
        internal readonly List<BattleRun> TimedRuns = new List<BattleRun>();
        internal readonly HashSet<string> BaseImmune = new HashSet<string>(Names);
        internal string AttackName;
        internal BattleBook AttackBook;
        internal BattleRun Passive, Stance, Action;
        internal Vector2 MoveIntent, DashDirection;
        internal float DashDistance, DashSpeed, DashLength, DashArc, DashHeight, AirborneHeight;
        internal long Now, Despawn = long.MaxValue, DeadAt = long.MaxValue;
        internal BattleSummonAi SummonAi;
        internal System.Action InvalidNumber;
        BattleFrame snapshot;

        public int Id { get; }
        public int Team { get; }
        public BattleUnitKind Kind { get; }
        public string Name { get; }
        public HeroPack Hero { get; }
        public string PackageRoot { get; }
        public string ModelPath { get; }
        public BattleActor Owner { get; }
        public BattleBook Book { get; }
        public BattleState Form => Stance?.State ?? Passive?.State;
        public IEnumerable<BattleState> ModelStates => Runs().Select(run => run.State);
        public Vector2 Position { get; internal set; }
        public Vector2 Facing { get; internal set; }
        public float Health { get; internal set; }
        public float Mana { get; internal set; }
        public float MaxHealth => Mathf.Max(0, Stat("maxHealth"));
        public float Shield => Sanitize(Shields.Sum(item => item.Amount));
        public bool Alive => Health > 0;
        public bool IsCasting => Action != null;
        public Vector2 MoveDirection => MoveIntent;
        public float VisualHeight => Alive ? Mathf.Max(DashHeight, AirborneHeight) : 0;
        public bool IsStructure => Kind == BattleUnitKind.Crystal || Kind == BattleUnitKind.Tower;

        internal BattleActor(int id, string name, BattleUnitKind kind, int team, Vector2 position, HeroPack hero,
            IReadOnlyDictionary<string, float> stats, IEnumerable<string> immunities, BattleActor owner, string modelPath, string packageRoot,
            BattleBook unitBook)
        {
            Id = id;
            Name = name;
            Kind = kind;
            Team = team;
            Position = position;
            Facing = team == 0 ? Vector2.right : Vector2.left;
            Owner = owner;
            Hero = hero;
            Book = hero?.Battle ?? unitBook;
            PackageRoot = packageRoot ?? hero?.PackageRoot ?? owner?.PackageRoot;
            ModelPath = modelPath ?? hero?.ModelPath;
            if (Book != null)
            {
                foreach (var stat in Book.Stats) baseStats[stat.Key] = stat.Value;
                foreach (var variable in Book.Variables) Variables[variable.Key] = variable.Value;
                foreach (var slot in Book.StartSkills) Slots[slot.Key] = slot.Value;
                if (hero == null)
                    foreach (string skill in Book.Skills.Keys) Slots[skill] = skill;
                if (Book.Defense != null) BaseImmune.UnionWith(Book.Defense.Immune);
                AttackName = Book.StartAttack;
            }
            if (stats != null)
            {
                foreach (var stat in stats) baseStats[stat.Key] = stat.Value;
            }
            if (immunities != null) BaseImmune.UnionWith(immunities);
            Health = MaxHealth;
            Mana = Mathf.Max(0, Stat("maxMana"));
        }

        internal BattleBook SkillBook(string slot) => slot != null && SlotBooks.TryGetValue(slot, out var book) ? book : Book;

        public BattleSkill Skill(string slot)
        {
            var book = SkillBook(slot);
            return book != null && slot != null && Slots.TryGetValue(slot, out string id) &&
                book.Skills.TryGetValue(id, out var skill) ? skill : null;
        }

        public BattleSkill Attack => (AttackBook ?? Book) != null && AttackName != null &&
            (AttackBook ?? Book).Attacks.TryGetValue(AttackName, out var attack) ? attack : null;

        public float AttackRange
        {
            get
            {
                var attack = Attack;
                return Mathf.Max(0, attack == null || Hero == null && attack.Range <= 0 ? Stat("attackRange") : attack.Range);
            }
        }

        internal BattleGear Gear(int slot) => slot >= 1 && slot <= EquipmentSlots ? Inventory[slot - 1] : null;
        public BattleSkill ItemSkill(int slot) => Gear(slot)?.Item.Active;
        public float ItemCooldown(int slot) => ItemCooldown(Gear(slot));
        internal readonly Dictionary<string, long> GearCooldowns = new Dictionary<string, long>(Names);
        internal float ItemCooldown(BattleGear gear) => gear != null && ItemCooldowns.TryGetValue(gear.Item.Key, out long until)
            ? Math.Max(0, until - Now) * BattleSession.TickSeconds : 0;

        public float Cooldown(string slot) => slot != null && Cooldowns.TryGetValue(slot, out long until)
            ? Math.Max(0, until - Now) * BattleSession.TickSeconds : 0;

        public float SkillCooldown(float seconds) => ReduceSkillCooldown(seconds, Stat("cooldownReduction"));

        internal static float ReduceSkillCooldown(float seconds, float reduction) =>
            seconds * (1 - Mathf.Clamp(reduction, 0, 40) / 100);

        public int SkillRank(string slot) => slot != null && Ranks.TryGetValue(slot, out int rank) ? rank : 1;
        // 0 = 还没学（正式对局开局时 QWER 都是 0）；从没设过的槽位仍按 1 级算，试验场和召唤物不受影响。
        public void SetSkillRank(string slot, int rank) => Ranks[slot] = Math.Max(0, rank);
        public bool HasStatus(string status)
        {
            foreach (var item in Statuses)
                if (Names.Equals(item.Name, status)) return true;
            return false;
        }

        internal void CancelDash()
        {
            DashDistance = DashLength = DashArc = DashHeight = 0;
        }

        internal void UpdateAirborneHeight()
        {
            AirborneHeight = 0;
            foreach (var status in Statuses)
                if (Names.Equals(status.Name, "airborne"))
                    AirborneHeight = Mathf.Max(AirborneHeight, ArcHeight(status.Amount,
                        (Now - status.Started) / (float)(status.Ends - status.Started)));
        }

        internal static float ArcHeight(float apex, float progress) =>
            (4 * progress * (1 - progress)) * apex;

        public void SetStat(string stat, float amount)
        {
            baseStats[stat] = BattleSession.Number(amount);
            BaseStatRevision++;
        }

        public void SetHealth(float health)
        {
            Health = Mathf.Clamp(BattleSession.Number(health), 0, MaxHealth);
            if (Alive) DeadAt = long.MaxValue;
        }

        public float Variable(string name)
        {
            if (Names.Equals(name, "mana")) return Mana;
            return Variables.TryGetValue(name, out float value) ? value : 0;
        }

        public float Stat(string name) => ReadStat(name, null);

        internal float BaseStat(string name)
        {
            if (!baseStats.TryGetValue(name, out float value)) value = Default(name);
            if (Book?.Defense != null && Book.Defense.TryGet(name, out float defense)) value = defense;
            if (Hero != null && Book != null && Book.Growth.TryGetValue(name, out float growth) &&
                baseStats.TryGetValue("level", out float level)) value += growth * Mathf.Max(0, level - 1);
            return value;
        }

        internal float ReadStat(string name, List<BattleRun> snapshotRuns)
        {
            float value = BaseStat(name);
            if (snapshotRuns == null)
            {
                foreach (var run in Runs()) value = ReadRunDefense(run, name, value);
            }
            else
            {
                foreach (var run in snapshotRuns) value = ReadRunDefense(run, name, value);
            }

            float add = 0;
            foreach (var gear in Inventory)
                if (gear?.Item.Stats != null && gear.Item.Stats.TryGetValue(name, out float bonus)) add += bonus;
            float scale = 1;
            foreach (var modifier in Modifiers)
            {
                if (!Names.Equals(modifier.Name, name)) continue;
                add += modifier.Add;
                scale *= modifier.Multiply;
            }
            if (Names.Equals(name, "moveSpeed"))
            {
                foreach (var status in Statuses)
                {
                    if (Names.Equals(status.Name, "slow")) scale *= Mathf.Max(0, 1 - status.Amount / 100);
                    if (Names.Equals(status.Name, "haste")) scale *= 1 + status.Amount / 100;
                }
            }
            return Sanitize((value + add) * scale);
        }

        static float ReadRunDefense(BattleRun run, string name, float fallback) =>
            run.State.Defense != null && run.State.Defense.TryGet(name, out float part) ? part : fallback;

        internal float Sanitize(float value)
        {
            if (float.IsInfinity(value) || float.IsNaN(value)) InvalidNumber?.Invoke();
            return BattleSession.Number(value);
        }

        internal BattleFrame CaptureFrame()
        {
            if (snapshot == null) snapshot = new BattleFrame(this);
            else snapshot.Refresh();
            return snapshot;
        }

        internal IEnumerable<BattleRun> Runs()
        {
            if (Passive != null) yield return Passive;
            foreach (var gear in Inventory)
                if (gear?.Passive != null) yield return gear.Passive;
            if (Stance != null) yield return Stance;
            foreach (var run in TimedRuns) yield return run;
            if (Action != null) yield return Action;
        }

        internal static float Default(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "maxhealth": return 620;
                case "physicalattack": return 58;
                case "movespeed": return 340;
                case "damagetaken":
                case "physicaldamagetaken":
                case "magicdamagetaken":
                case "outgoingdamage": return 1;
                case "attackrange": return 150;
                case "attackspeed": return 1;
                case "collisionradius": return 37;
                case "criticaldamage": return 175;
                case "level": return 1;
                default: return 0;
            }
        }
    }

    internal sealed class BattleFrame
    {
        internal static readonly string[] CombatStats =
        {
            "maxHealth", "health", "physicalAttack", "magicAttack", "moveSpeed", "level", "maxMana", "manaRegen", "healthRegen",
            "outgoingDamage", "damageTaken", "physicalDamageTaken", "magicDamageTaken", "armor", "magicResist", "minHealth", "armorPen", "armorPenPercent",
            "magicPen", "magicPenPercent", "attackSpeed", "attackRange", "collisionRadius",
            "criticalChance", "criticalDamage", "cooldownReduction", "lifeSteal", "spellVamp"
        };
        static readonly HashSet<string> CanonicalCombatStats = new HashSet<string>(CombatStats, StringComparer.Ordinal);

        readonly BattleActor actor;
        readonly Dictionary<string, float> stats = new Dictionary<string, float>(BattleActor.Names);
        readonly HashSet<string> statuses = new HashSet<string>(BattleActor.Names);
        readonly Dictionary<string, float> variables = new Dictionary<string, float>(BattleActor.Names);
        readonly Dictionary<string, long> cooldowns = new Dictionary<string, long>(BattleActor.Names);
        readonly Dictionary<string, int> ranks = new Dictionary<string, int>(BattleActor.Names);
        readonly Dictionary<int, Dictionary<string, float>> marks = new Dictionary<int, Dictionary<string, float>>();
        long tick;
        int baseStatRevision;
        bool moving, stableStats;
        internal Vector2 Position { get; private set; }
        internal Vector2 Facing { get; private set; }
        internal float Health { get; private set; }
        internal float MaxHealth { get; private set; }
        internal float Mana { get; private set; }
        internal readonly HashSet<string> Immune = new HashSet<string>(BattleActor.Names);
        internal readonly List<BattleRun> Runs = new List<BattleRun>();
        internal readonly List<(BattleActor Source, long Ends)> Taunts = new List<(BattleActor, long)>();
        internal BattleRun Action { get; private set; }

        internal BattleFrame(BattleActor actor)
        {
            this.actor = actor;
            Refresh();
        }

        internal void Refresh()
        {
            Position = actor.Position;
            Facing = actor.Facing;
            Health = actor.Health;
            Mana = actor.Mana;
            Runs.Clear();
            Runs.AddRange(actor.Runs());
            Action = actor.Action;
            tick = actor.Now;
            moving = actor.MoveIntent.sqrMagnitude > 0.0001f;
            Copy(actor.Cooldowns, cooldowns);
            Copy(actor.Ranks, ranks);
            Copy(actor.Variables, variables);
            Immune.Clear();
            Immune.UnionWith(actor.BaseImmune);
            foreach (var run in Runs)
                if (run.State.Defense?.HasImmune == true) Immune.UnionWith(run.State.Defense.Immune);
            marks.Clear();
            foreach (var mark in actor.Marks)
                marks.Add(mark.Key, new Dictionary<string, float>(mark.Value, BattleActor.Names));
            statuses.Clear();
            Taunts.Clear();
            foreach (var status in actor.Statuses)
            {
                statuses.Add(status.Name);
                if (BattleActor.Names.Equals(status.Name, "taunt")) Taunts.Add((status.Source, status.Ends));
            }
            RefreshStats();
        }

        void RefreshStats()
        {
            // Most field units have static stats. Their position, health and other frame data still refresh every tick.
            bool stable = Runs.Count == 0 && actor.Modifiers.Count == 0 && actor.Statuses.Count == 0;
            if (stable)
                foreach (var gear in actor.Inventory)
                {
                    if (gear == null) continue;
                    stable = false;
                    break;
                }
            if (stable && stableStats && baseStatRevision == actor.BaseStatRevision) return;
            stableStats = stable;
            baseStatRevision = actor.BaseStatRevision;
            stats.Clear();
            foreach (string stat in CombatStats) stats[stat] = actor.ReadStat(stat, Runs);
            foreach (string stat in actor.BaseStats.Keys)
                if (!CanonicalCombatStats.Contains(stat)) stats[stat] = actor.ReadStat(stat, Runs);
            foreach (var gear in actor.Inventory)
            {
                if (gear?.Item.Stats == null) continue;
                foreach (string stat in gear.Item.Stats.Keys) stats[stat] = actor.ReadStat(stat, Runs);
            }
            foreach (var stat in actor.Modifiers) stats[stat.Name] = actor.ReadStat(stat.Name, Runs);
            MaxHealth = Mathf.Max(0, stats["maxHealth"]);
        }

        static void Copy<T>(Dictionary<string, T> source, Dictionary<string, T> destination)
        {
            destination.Clear();
            foreach (var entry in source) destination.Add(entry.Key, entry.Value);
        }

        internal bool Has(string status) => statuses.Contains(status);
        internal float Cooldown(string slot) => cooldowns.TryGetValue(slot, out long expiry)
            ? Math.Max(0, expiry - tick) * BattleSession.TickSeconds : 0;
        internal int SkillRank(string slot) => ranks.TryGetValue(slot, out int rank) ? rank : 1;
        internal float Stat(string key) => stats.TryGetValue(key, out float value) ? value : BattleActor.Default(key);

        internal float Read(string key, int marker)
        {
            if (BattleActor.Names.Equals(key, "health")) return Health;
            if (BattleActor.Names.Equals(key, "healthPercent")) return MaxHealth > 0 ? 100 * (Health / MaxHealth) : 0;
            if (BattleActor.Names.Equals(key, "mana")) return Mana;
            if (BattleActor.Names.Equals(key, "moving")) return moving ? 1 : 0;
            if (BattleActor.Names.Equals(key, "team")) return actor.Team;
            if (BattleActor.Names.Equals(key, "isHero")) return actor.Kind == BattleUnitKind.Hero ? 1 : 0;
            if (BattleActor.Names.Equals(key, "isMinion")) return actor.Kind == BattleUnitKind.Minion ? 1 : 0;
            if (BattleActor.Names.Equals(key, "isMonster")) return actor.Kind == BattleUnitKind.Monster ? 1 : 0;
            if (BattleActor.Names.Equals(key, "isSummon")) return actor.Kind == BattleUnitKind.Summon ? 1 : 0;
            if (BattleActor.Names.Equals(key, "isStructure")) return actor.IsStructure ? 1 : 0;
            if (marker != actor.Id && marks.TryGetValue(marker, out var bySource) && bySource.TryGetValue(key, out float marked)) return marked;
            return variables.TryGetValue(key, out float own) ? own : Stat(key);
        }
    }

    internal sealed class BattleRun
    {
        internal bool WardAttack, WardHit;
        internal bool? BasicCritical;
        internal HashSet<int> GearHitTargets;
        internal string ActionSlot;
        internal readonly BattleActor Source;
        internal readonly BattleState State;
        internal readonly BattleSkill Skill;
        internal readonly BattleBook Definitions;
        internal readonly BattleGear Gear;
        internal readonly bool GearPassive;
        internal readonly BattleActor Target;
        internal readonly Vector2 Point, Direction;
        internal readonly Dictionary<(string, int), long> NextEffect = new Dictionary<(string, int), long>();
        internal readonly long Started;
        internal readonly int Rank;
        internal long Ends;

        internal BattleRun(BattleActor source, BattleState state, BattleSkill skill, BattleActor target, Vector2 point,
            Vector2 direction, long started, long ends, int rank, BattleBook definitions, BattleGear gear, bool gearPassive)
        {
            Source = source;
            State = state;
            Skill = skill;
            Definitions = definitions;
            Gear = gear;
            GearPassive = gearPassive;
            Target = target;
            Point = point;
            Direction = direction;
            Started = started;
            Ends = ends;
            Rank = rank;
        }
    }

    internal sealed class BattleShield
    {
        internal float Amount;
        internal long Ends;
    }

    internal sealed class BattleStatus
    {
        internal BattleActor Source;
        internal string Name;
        internal float Amount;
        internal long Started, Ends;
    }

    internal sealed class BattleModifier
    {
        internal BattleActor Source;
        internal string Effect;
        internal BattleBook Definitions;
        internal BattleGear Gear;
        internal bool GearPassive;
        internal string Name;
        internal float Add, Multiply;
        internal long Ends;
    }
}

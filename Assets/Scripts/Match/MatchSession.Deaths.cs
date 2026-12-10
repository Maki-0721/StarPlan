using System;
using System.Collections.Generic;
using System.Linq;

namespace StarPlan
{
    internal sealed class DeathRecapLine
    {
        internal int SourceId { get; }
        internal string SourceName { get; }
        internal string Category { get; }
        internal string ActionName { get; }
        internal string IconPath { get; }
        internal BattleFeedbackKind Kind { get; }
        internal float Amount { get; }
        internal long FirstTick { get; }
        internal long LastTick { get; }
        internal int Hits { get; }

        internal DeathRecapLine(int sourceId, string sourceName, string category, string actionName, string iconPath,
            BattleFeedbackKind kind, float amount, long firstTick, long lastTick, int hits)
        {
            SourceId = sourceId;
            SourceName = sourceName;
            Category = category;
            ActionName = actionName;
            IconPath = iconPath;
            Kind = kind;
            Amount = amount;
            FirstTick = firstTick;
            LastTick = lastTick;
            Hits = hits;
        }
    }

    internal sealed class MatchDeathRecap
    {
        internal long DeathTick { get; }
        internal int KillerId { get; }
        internal string KillerName { get; }
        internal float TotalDamage { get; }
        internal IReadOnlyList<DeathRecapLine> Lines { get; }

        internal MatchDeathRecap(long tick, int killerId, string killerName, DeathRecapLine[] lines)
        {
            DeathTick = tick;
            KillerId = killerId;
            KillerName = killerName;
            TotalDamage = lines.Sum(line => line.Amount);
            Lines = Array.AsReadOnly(lines);
        }
    }

    public sealed partial class MatchSession
    {
        internal const int DeathRecapWindowSeconds = 10;
        const long DeathRecapWindowTicks = DeathRecapWindowSeconds * 30;
        readonly Queue<(long Tick, BattleHealthFeedback Hit)> deathRecapDamage = new Queue<(long, BattleHealthFeedback)>();
        internal MatchDeathRecap LastDeathRecap { get; private set; }

        void CaptureDeathRecap()
        {
            var actor = Player?.Actor;
            if (actor == null) return;
            long tick = Battle.Tick;
            while (deathRecapDamage.Count > 0 && deathRecapDamage.Peek().Tick < tick - DeathRecapWindowTicks)
                deathRecapDamage.Dequeue();
            foreach (var hit in Battle.HealthFeedback)
                if (hit.Recipient == actor && hit.Kind != BattleFeedbackKind.Heal && hit.Amount > 0)
                    deathRecapDamage.Enqueue((tick, hit));

            foreach (var death in Battle.DeathEvents)
            {
                if (death.Victim != actor) continue;
                int killerId = death.Killer?.Id ?? 0;
                var lines = deathRecapDamage.Select(contact => (contact.Tick, contact.Hit, Origin: DeathOrigin(contact.Hit)))
                    .GroupBy(contact => (SourceId: contact.Hit.Source?.Id ?? 0, SourceName: DeathSourceName(contact.Hit.Source),
                        contact.Origin, contact.Hit.Kind))
                    .Select(group => new DeathRecapLine(group.Key.SourceId, group.Key.SourceName, group.Key.Origin.Category,
                        group.Key.Origin.Name, group.Key.Origin.Icon, group.Key.Kind,
                        group.Sum(contact => contact.Hit.Amount), group.Min(contact => contact.Tick),
                        group.Max(contact => contact.Tick), group.Count()))
                    .OrderByDescending(line => line.SourceId == killerId).ThenByDescending(line => line.Amount).ToArray();
                LastDeathRecap = new MatchDeathRecap(tick, killerId, DeathSourceName(death.Killer), lines);
                deathRecapDamage.Clear();
            }
        }

        static string DeathSourceName(BattleActor source) => source?.Name ?? "环境";

        static (string Category, string Key, string Name, string Icon) DeathOrigin(BattleHealthFeedback hit)
        {
            var run = hit.Attribution;
            if ((hit.Equipment ?? run?.Gear?.Item) is ShopItem item) return ("装备", item.Key, item.Name, item.IconPath);
            switch (hit.Source?.Kind)
            {
                case BattleUnitKind.Tower: return ("防御塔", "tower", "防御塔攻击", null);
                case BattleUnitKind.Crystal: return ("水晶", "crystal", "水晶攻击", null);
                case BattleUnitKind.Minion: return ("小兵", "minion", "小兵攻击", null);
                case BattleUnitKind.Monster: return ("野怪", "monster", "野怪攻击", null);
                case BattleUnitKind.Summon: return ("召唤物", "summon", "召唤物攻击", null);
                case null: return ("环境", "environment", "环境伤害", null);
            }

            var skill = run?.Skill;
            if (run?.ActionSlot is SummonerSpells.FirstSlot or SummonerSpells.SecondSlot && skill != null)
                return ("召唤师技能", skill.Name, DamageActionName(skill.DisplayName, skill.Name), skill.IconPath);
            if (run?.ActionSlot == BattleActor.AttackSlot || run == null)
                return ("普攻", skill?.Name ?? BattleActor.AttackSlot, DamageActionName(skill?.DisplayName, "普通攻击"), skill?.IconPath);
            if (skill != null) return ("技能", skill.Name, DamageActionName(skill.DisplayName, skill.Name), skill.IconPath);
            var state = run.State;
            return ("被动", state.Name, DamageActionName(state.DisplayName, "被动伤害"), state.IconPath);
        }

        static string DamageActionName(string authored, string fallback) => string.IsNullOrWhiteSpace(authored) ? fallback : authored;
    }
}

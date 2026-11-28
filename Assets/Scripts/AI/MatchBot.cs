using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace StarPlan
{
    // BattleSession owns the rules. Bots submit the same move, attack, skill and shop commands as the player.
    public sealed partial class MatchBot
    {
        static int seed = Environment.TickCount;
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        static readonly string[] CastPriority = { "Q", "E", "W", "R" };
        static readonly string[] RankPriority = { "R", "Q", "E", "W" };
        readonly MatchDifficulty difficulty;
        readonly System.Random random;
        readonly Dictionary<string, long> nextCampSearch = new Dictionary<string, long>(Names);

        HeroAiProfile profile;
        HeroAiLevel settings;
        MatchLane lane;
        bool jungler;
        string role;
        BattleActor focus, comboEnemy;
        HeroAiCombo combo;
        int nextComboStep, nextBuildItem, nextRank;
        long nextThink, nextShop, nextPlan, reactAt, comboUntil;
        float flankSide;
        bool farm, push, support, objective;

        public MatchBot(MatchDifficulty difficulty, System.Random random = null)
        {
            this.difficulty = difficulty;
            this.random = random ?? new System.Random(Interlocked.Increment(ref seed));
        }

        public void Tick(MatchSession match, MatchPlayer player)
        {
            BattleActor actor = player.Actor;
            if (actor == null || !actor.Alive || match.Battle.Result != BattleResult.None) return;
            long now = match.Battle.Tick;
            if (profile == null)
            {
                profile = player.Hero.Ai;
                settings = profile.For(difficulty);
                var seat = match.Map.Match.Seats.FirstOrDefault(item => Names.Equals(item.Id, player.SeatId));
                role = seat == null ? player.Hero.Roles[0] :
                    player.Hero.Roles.FirstOrDefault(item => seat.Roles.Contains(item, Names)) ?? seat.Roles.FirstOrDefault();
                jungler = Names.Equals(role, "jungle") || Names.Equals(player.Route, "jungle");
                lane = match.Map.Match.Lanes.FirstOrDefault(item => Names.Equals(item.Id, player.Route));
                nextThink = Delayed(now, settings.Reaction);
            }

            if (now >= nextPlan)
            {
                nextPlan = Delayed(now, Mathf.Max(1, settings.Reaction));
                farm = Roll(profile.Farm);
                push = Roll(profile.Push);
                support = Roll(profile.HelpLane);
                objective = Roll(profile.Objective);
                PruneDodgeRolls(match.Battle.Projectiles);
            }

            if (TryDodge(match, actor) || StepCombo(match, player, now)) return;
            if (actor.IsCasting)
            {
                Hold(match, actor);
                return;
            }
            if (now < nextThink) return;
            nextThink = Delayed(now, Mathf.Max(BattleSession.TickSeconds, settings.Reaction));

            LevelSkills(match, player);
            if (now >= nextShop)
            {
                nextShop = Delayed(now, 1);
                if (match.CanShop(player)) Shop(match, player);
            }

            float radius = Sense(match, actor);
            var nearby = FindOpponent(match, actor, radius, true);
            bool certainThreat = nearby != null || profile.FullVision && match.Battle.Actors.Any(enemy =>
                enemy.Kind == BattleUnitKind.Hero && enemy.Team != actor.Team && enemy.Alive &&
                InReach(actor.Position, enemy.Position, radius));
            if (UnsafeTower(match, actor, actor.Position) || HealthPercent(actor) < profile.RetreatHealth && certainThreat)
            {
                focus = null;
                Travel(match, actor, FriendlyCover(match, actor));
                return;
            }

            if (profile.Support != null && QueueSkill(match, player, profile.Support.Slot, actor, false)) return;
            if (TryFinishSiege(match, player, nearby, radius, now)) return;

            var opponent = nearby ?? (support ? FindOpponent(match, actor, profile.HelpRange ?? radius * 2, false) : null);
            if (opponent != null)
            {
                Fight(match, player, opponent, now, true);
                return;
            }

            if ((jungler && farm || objective) && WorkCamps(match, player, radius, now)) return;
            if (farm)
            {
                var minion = match.Battle.Actors.Where(unit => unit.Kind == BattleUnitKind.Minion &&
                        unit.Team >= 0 && unit.Team != actor.Team && Selectable(match, actor, unit) &&
                        InReach(actor.Position, unit.Position, radius) && (lane == null || OnLane(match, unit)) &&
                        !UnsafeTower(match, actor, unit.Position))
                    .OrderBy(unit => unit.Health <= actor.Stat("physicalAttack") ? 0 : 1).ThenBy(unit => unit.Health)
                    .ThenBy(unit => (unit.Position - actor.Position).sqrMagnitude).FirstOrDefault();
                if (minion != null)
                {
                    Fight(match, player, minion, now, false);
                    return;
                }
            }

            var structure = match.Battle.Actors.Where(unit => unit.IsStructure && unit.Team != actor.Team &&
                    Selectable(match, actor, unit) && InReach(actor.Position, unit.Position, radius) && !UnsafeTower(match, actor, unit.Position))
                .OrderBy(unit => unit.Kind == BattleUnitKind.Tower ? 0 : 1)
                .ThenBy(unit => (unit.Position - actor.Position).sqrMagnitude).FirstOrDefault();
            if (structure != null)
            {
                Fight(match, player, structure, now, false);
                return;
            }

            focus = null;
            if (push) PushLane(match, player);
            else Hold(match, actor);
        }

        void LevelSkills(MatchSession match, MatchPlayer player)
        {
            if (player.SkillPoints <= 0) return;
            while (nextRank < profile.SkillOrder.Count)
            {
                string slot = profile.SkillOrder[nextRank++];
                if (match.TryLevelSkill(player, slot)) return;
            }
            foreach (string slot in RankPriority)
                if (match.TryLevelSkill(player, slot)) return;
        }

        void Shop(MatchSession match, MatchPlayer player)
        {
            if (profile.HasBuild)
            {
                while (nextBuildItem < profile.BuildItemIds.Count)
                {
                    string key = profile.BuildItemIds[nextBuildItem];
                    string owned = player.Hero.Id + ":" + key;
                    var item = key.IndexOf(':') < 0 ? match.Shop.Find(owned, player.Hero.Id) : null;
                    item ??= match.Shop.Find(key, player.Hero.Id);
                    if (item == null)
                    {
                        nextBuildItem++;
                        continue;
                    }
                    if (match.TryBuy(player, item.Key, out _)) nextBuildItem++;
                    return;
                }
                return;
            }

            // The old bot shop chose equipment goals by role and used the ordinary inventory transaction.
            string[] wanted;
            switch (role?.ToLowerInvariant())
            {
                case "marksman": wanted = new[] { "physicalAttack", "attackSpeed", "criticalChance", "attackRange", "lifeSteal" }; break;
                case "mage": wanted = new[] { "magicAttack", "cooldownReduction", "magicPen", "maxMana", "manaRegen" }; break;
                case "tank": wanted = new[] { "maxHealth", "armor", "magicResist", "healthRegen", "moveSpeed" }; break;
                case "support": wanted = new[] { "cooldownReduction", "maxMana", "healthRegen", "maxHealth", "moveSpeed" }; break;
                case "assassin": wanted = new[] { "physicalAttack", "armorPen", "magicAttack", "moveSpeed", "cooldownReduction" }; break;
                default: wanted = new[] { "physicalAttack", "maxHealth", "armor", "attackSpeed", "moveSpeed" }; break;
            }

            var held = new HashSet<string>(player.Inventory.Slots.Where(slot => slot != null).Select(slot => slot.Item.Key), Names);
            var choices = match.Shop.VisibleFor(player.Hero.Id).Where(item => !held.Contains(item.Key))
                .Select(item => (Item: item, Rank: Array.FindIndex(wanted, stat =>
                    item.Stats.TryGetValue(stat, out float benefit) && benefit > 0), Quote: player.Inventory.Quote(item)))
                .Where(entry => entry.Rank >= 0 && entry.Quote.CanBuy).OrderBy(entry => entry.Rank)
                .ThenByDescending(entry => entry.Quote.Credit > 0).ThenByDescending(entry => entry.Item.Price);
            foreach (var choice in choices)
                if (match.TryBuy(player, choice.Item.Key, out _)) return;
        }

        BattleActor FindOpponent(MatchSession match, BattleActor actor, float distance, bool nearby)
        {
            BattleActor best = null;
            float score = float.PositiveInfinity;
            float rangeSquared = distance * distance;
            foreach (var other in match.Battle.Actors)
            {
                if (other.Kind != BattleUnitKind.Hero || other.Team == actor.Team) continue;
                float separation = (other.Position - actor.Position).sqrMagnitude;
                if (separation > rangeSquared || !Selectable(match, actor, other) || UnsafeTower(match, actor, other.Position)) continue;
                if (!nearby && (!CanAssist(match, actor, other) || OnLane(match, other))) continue;
                if (nearby && lane != null && !OnLane(match, other) && separation > actor.AttackRange * actor.AttackRange) continue;
                float priority = separation * (1 + HealthPercent(other) / 100);
                if (match.Battle.Actors.Any(ally => ally.Team == actor.Team && ally != actor && ally.Action?.Target == other))
                    priority *= .6f;
                if (other.Health <= actor.Stat("physicalAttack") * 2) priority *= .65f;
                if (priority >= score) continue;
                best = other;
                score = priority;
            }
            return best;
        }

        bool CanAssist(MatchSession match, BattleActor actor, BattleActor target)
        {
            float range = Sense(match, actor);
            float friends = 0, foes = 0;
            foreach (var unit in match.Battle.Actors)
            {
                if (unit.Kind != BattleUnitKind.Hero || !unit.Alive || unit == actor ||
                    !InReach(unit.Position, target.Position, range)) continue;
                float power = 1 + HealthPercent(unit) / 100;
                if (unit.Team == actor.Team) friends += power;
                else if (Known(match, actor, unit)) foes += power;
            }
            return friends > 0 && friends + 1 + HealthPercent(actor) / 100 >= foes;
        }

        bool Roll(float percent) => percent >= 100 || percent > 0 && random.NextDouble() * 100 < percent;

        static long Delayed(long now, float seconds)
        {
            double frames = Math.Ceiling(seconds / (double)BattleSession.TickSeconds - 1e-5);
            return frames >= long.MaxValue - now ? long.MaxValue : now + (long)Math.Max(0, frames);
        }
    }
}


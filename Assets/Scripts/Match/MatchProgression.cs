using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    public sealed partial class MatchSession
    {
        readonly Dictionary<BattleActor, Dictionary<MatchPlayer, float>> damageHistory =
            new Dictionary<BattleActor, Dictionary<MatchPlayer, float>>();
        readonly Dictionary<BattleActor, Dictionary<MatchPlayer, float>> supportHistory =
            new Dictionary<BattleActor, Dictionary<MatchPlayer, float>>();
        float nextTimedExperience;

        void AdvancePlayers(float now)
        {
            bool timed = rules.TimedExp > 0 && rules.TimedExpInterval > 0;
            if (timed && nextTimedExperience <= 0) nextTimedExperience = rules.TimedExpInterval;
            bool grantTimed = timed && now >= nextTimedExperience;
            if (grantTimed) nextTimedExperience += rules.TimedExpInterval;

            foreach (var player in roster)
            {
                player.GoldCarry += Math.Max(0, rules.GoldPerSecond) * BattleSession.TickSeconds;
                int amount = WholeGold(player.GoldCarry);
                if (amount > 0)
                {
                    player.GoldCarry -= amount;
                    GiveGold(player, amount);
                }

                if (grantTimed && player.Actor.Alive) GiveExp(player, rules.TimedExp);
                if (!player.Actor.Alive && now >= player.RespawnAt)
                {
                    Battle.ResetUnit(player.Actor, player.Spawn, true);
                    player.RespawnAt = float.PositiveInfinity;
                }
                RecoverAtFountain(player);
            }
        }

        void RecoverAtFountain(MatchPlayer player)
        {
            BattleActor actor = player.Actor;
            if (!actor.Alive) return;

            float authored = player.Team == 0 ? rules.FountainRadiusA : rules.FountainRadiusB;
            float radius = authored > 0 ? authored * 100 : Mathf.Max(0, Map.ShopRadius);
            if (!Within(actor.Position, bases[player.Team], radius)) return;

            float health = Mathf.Max(0, rules.FountainHealPerSecond + actor.MaxHealth * (rules.FountainHealPercent / 100));
            float manaLimit = Mathf.Max(0, actor.Stat("maxMana"));
            float mana = Mathf.Max(0, rules.FountainManaPerSecond + manaLimit * (rules.FountainManaPercent / 100));
            actor.SetHealth(actor.Health + health * BattleSession.TickSeconds);
            actor.Mana = Mathf.Min(manaLimit, actor.Mana + mana * BattleSession.TickSeconds);
        }

        void RecordDamage()
        {
            foreach (var eventInfo in Battle.HealthFeedback)
            {
                var source = Credit(eventInfo.Source);
                if (eventInfo.Kind == BattleFeedbackKind.Heal)
                {
                    if (source != null && source.Actor != eventInfo.Recipient && source.Team == eventInfo.Recipient.Team &&
                        participants.ContainsKey(eventInfo.Recipient))
                        Remember(supportHistory, eventInfo.Recipient, source);
                    continue;
                }

                if (source != null && source.Team != eventInfo.Recipient.Team)
                {
                    source.DamageDealt += eventInfo.Amount;
                    if (participants.ContainsKey(eventInfo.Recipient))
                    {
                        Remember(damageHistory, eventInfo.Recipient, source);
                        MarkHeroClash(source, eventInfo.Recipient);
                    }
                }

                if (units.TryGetValue(eventInfo.Recipient, out var monster) && monster.Camp != null && monster.Actor.Alive)
                    Provoke(monster, eventInfo.Source);
            }
        }

        void Remember(Dictionary<BattleActor, Dictionary<MatchPlayer, float>> history, BattleActor target, MatchPlayer source)
        {
            if (!history.TryGetValue(target, out var contacts))
            {
                contacts = new Dictionary<MatchPlayer, float>();
                history.Add(target, contacts);
            }
            contacts[source] = TimeSeconds;
        }

        void RecordDeaths()
        {
            foreach (var death in Battle.DeathEvents)
            {
                MatchPlayer killer = Credit(death.Killer);
                if (participants.TryGetValue(death.Victim, out var victim))
                {
                    HeroDeath(victim, killer, death);
                    continue;
                }
                if (!units.TryGetValue(death.Victim, out var unit)) continue;
                UnitDeath(unit, killer, death.Killer);
                if (unit.Camp != null && unit.Camp.Members.All(member => !member.Actor.Alive))
                    unit.Camp.SpawnAt = TimeSeconds + Mathf.Max(BattleSession.TickSeconds, unit.Camp.Spec.Respawn);
            }
        }

        void HeroDeath(MatchPlayer victim, MatchPlayer killer, BattleDeathEvent death)
        {
            victim.Deaths++;
            if (killer?.Team == victim.Team) killer = null;
            var assists = new HashSet<MatchPlayer>();
            if (damageHistory.TryGetValue(victim.Actor, out var hits))
            {
                foreach (var hit in hits)
                    if (hit.Key != killer && hit.Key.Team != victim.Team &&
                        TimeSeconds - hit.Value <= Mathf.Max(0, rules.AssistWindow))
                        assists.Add(hit.Key);
            }

            if (killer != null)
            {
                killer.Kills++;
                teamKills[killer.Team]++;
                GiveGold(killer, rules.HeroKillGold);
                GiveExp(killer, rules.HeroKillExp);
                AddSupportingPlayers(killer, killer, assists);
            }
            foreach (var participant in assists.ToArray())
                AddSupportingPlayers(participant, killer, assists);
            if (assists.Count != 0) death.Assistants = assists.Select(player => player.Actor).ToArray();
            foreach (var player in assists)
            {
                player.Assists++;
                GiveExp(player, rules.HeroKillExp * .5f);
            }
            damageHistory.Remove(victim.Actor);
            supportHistory.Remove(victim.Actor);
            float respawn = rules.Respawn?.Evaluate(name =>
            {
                if (BattleActor.Names.Equals(name, "level")) return victim.Level;
                if (BattleActor.Names.Equals(name, "minutes")) return Mathf.Floor(TimeSeconds / 60);
                return BattleActor.Names.Equals(name, "time") ? TimeSeconds : 0;
            }, () => Report("复活表达式的结果不是有限数字，已按 0 处理")) ?? 0;
            victim.RespawnAt = TimeSeconds + Mathf.Max(BattleSession.TickSeconds * 2, respawn);
        }

        void AddSupportingPlayers(MatchPlayer beneficiary, MatchPlayer killer, HashSet<MatchPlayer> assists)
        {
            if (!supportHistory.TryGetValue(beneficiary.Actor, out var support)) return;
            foreach (var entry in support)
                if (entry.Key != killer && entry.Key.Team == beneficiary.Team &&
                    TimeSeconds - entry.Value <= Mathf.Max(0, rules.AssistWindow))
                    assists.Add(entry.Key);
        }

        void UnitDeath(UnitRuntime unit, MatchPlayer killer, BattleActor finalSource)
        {
            MatchUnit spec = unit.Spec;
            if (spec == null) return;
            if (killer != null && killer.Team != unit.Actor.Team)
            {
                GiveGold(killer, unit.Gold);
                if (spec.Kind != MatchUnitKind.Minion) GiveExp(killer, spec.Exp);
                ApplyReward(killer, spec);
            }

            if (spec.Kind == MatchUnitKind.Minion && spec.Exp > 0)
            {
                float range = Mathf.Max(0, rules.LaneExperienceRange) * 100;
                var nearby = roster.Where(player => player.Team != unit.Actor.Team && player.Actor.Alive &&
                    (player == killer || Within(player.Actor.Position, unit.Actor.Position, range))).ToArray();
                if (nearby.Length > 0)
                {
                    var table = rules.LaneExpShare;
                    float perHero = table?.Count > 0
                        ? spec.Exp * table[Math.Min(nearby.Length, table.Count) - 1] / 100
                        : spec.Exp / nearby.Length;
                    foreach (var player in nearby) GiveExp(player, perHero);
                }
            }

            int winningTeam = killer?.Team ?? finalSource?.Team ?? -1;
            if (winningTeam >= 0 && winningTeam != unit.Actor.Team)
            {
                foreach (var player in roster)
                {
                    if (player.Team != winningTeam) continue;
                    GiveGold(player, unit.TeamGold);
                    GiveExp(player, spec.TeamExp);
                }
            }
        }

        void ApplyReward(MatchPlayer killer, MatchUnit spec)
        {
            if (spec.Battle == null) return;
            if (spec.KillerEffect != null && spec.Battle.Effects.TryGetValue(spec.KillerEffect, out var own))
                Battle.QueueWorldEffect(killer.Actor, killer.Actor, spec.Battle, own);
            foreach (string effect in spec.TeamEffects)
            {
                var reward = spec.Battle.Effects[effect];
                if (reward.Target == BattleTarget.Ally)
                {
                    foreach (var player in roster)
                        if (player.Team == killer.Team) Battle.QueueWorldEffect(killer.Actor, player.Actor, spec.Battle, reward);
                }
                else Battle.QueueWorldEffect(killer.Actor, killer.Actor, spec.Battle, reward);
            }
        }

        MatchPlayer Credit(BattleActor actor)
        {
            for (BattleActor owner = actor; owner != null; owner = owner.Owner)
                if (participants.TryGetValue(owner, out var player)) return player;
            return null;
        }

        static void GiveGold(MatchPlayer player, double amount)
        {
            int credit = WholeGold(amount);
            if (credit <= 0) return;
            int before = player.Inventory.Gold;
            player.Inventory.AddGold(credit);
            player.GoldEarned += player.Inventory.Gold - before;
        }

        void GiveExp(MatchPlayer player, float amount)
        {
            if (amount <= 0) return;
            player.Exp = Mathf.Min(float.MaxValue, player.Exp + amount);
            while (player.Level < rules.MaxLevel && player.Level - 1 < rules.ExpTable.Count &&
                player.Exp >= rules.ExpTable[player.Level - 1])
            {
                player.Level++;
                player.SkillPoints++;
                player.Actor.SetStat("level", player.Level);
            }
        }
    }
}

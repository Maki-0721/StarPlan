using UnityEngine;

namespace StarPlan
{
    // 团战判定：多人混战时切团战音乐。
    // 双方各有过半队英雄（7 对 7 要 4 名，5 对 5 要 3 名，最少 2 名）在最近几秒内和敌方英雄交过手，
    // 并且聚在同一片区域，就算团战；7 对 7 下路三人对线互殴不算。条件消失后再保持几秒才结束，免得音乐来回切。
    public sealed partial class MatchSession
    {
        const float TeamFightContact = 4f, TeamFightRadius = 1400f, TeamFightLinger = 10f;
        float teamFightUntil = float.NegativeInfinity;

        int TeamFightHeroes => Mathf.Max(2, (roster.Count / 2 + 1) / 2);

        public bool TeamFight => Result == BattleResult.None && TimeSeconds < teamFightUntil;

        void MarkHeroClash(MatchPlayer source, BattleActor recipient)
        {
            if (!participants.TryGetValue(recipient, out var target)) return;
            source.LastHeroClash = target.LastHeroClash = TimeSeconds;
        }

        void UpdateTeamFight()
        {
            int needed = TeamFightHeroes;
            foreach (var anchor in roster)
            {
                if (!Engaged(anchor)) continue;
                int allies = 0, enemies = 0;
                foreach (var player in roster)
                {
                    if (!Engaged(player) || !Within(anchor.Actor.Position, player.Actor.Position, TeamFightRadius)) continue;
                    if (player.Team == anchor.Team) allies++;
                    else enemies++;
                }
                if (allies < needed || enemies < needed) continue;
                teamFightUntil = TimeSeconds + TeamFightLinger;
                return;
            }
        }

        bool Engaged(MatchPlayer player) => player.Actor.Alive && TimeSeconds - player.LastHeroClash <= TeamFightContact;
    }
}

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class MatchView
    {
        const int FeedRows = 4;
        const float FeedSeconds = 5f;
        const float AnnouncementSeconds = 2.5f;
        const float WaveWarningSeconds = 10f;
        static readonly int RapidKillTicks = Mathf.RoundToInt(5 / BattleSession.TickSeconds);
        static readonly string[] RapidTitles = { "双杀", "三杀", "四杀", "五杀", "六杀", "七杀" };

        enum CalloutPriority { Schedule, Kill, Objective, Personal, Streak, Wipe, FirstBlood, PlayerDeath }

        sealed class Callout
        {
            internal string Title, Detail;
            internal int Team;
            internal CalloutPriority Priority;
            internal BattleActor RapidKiller;
            internal bool Sound;
            internal float Expires;
        }

        sealed class KillNotice
        {
            internal BattleActor Killer, Victim;
            internal float Expires;
        }

        sealed class FeedRow
        {
            internal RectTransform Root, KillerIcon, VictimIcon;
            internal Image Fill, Edge;
            internal Text Killer, Victim;
            internal HeroPortraitBadge KillerPortrait, VictimPortrait;
            internal KillNotice Entry;
        }

        readonly FeedRow[] feedRows = new FeedRow[FeedRows];
        readonly List<KillNotice> notices = new List<KillNotice>(FeedRows);
        readonly List<Callout> announcements = new List<Callout>(FeedRows);
        readonly Dictionary<BattleActor, (long Tick, int Rapid, int Unbroken)> killStreaks =
            new Dictionary<BattleActor, (long, int, int)>();
        readonly HashSet<BattleActor> announcedDeaths = new HashSet<BattleActor>();
        float announcementUntil;
        CalloutPriority activeCalloutPriority;
        long lastEventTick = -1;
        bool firstBlood, waveWarned, firstWave;

        void BuildKillFeed()
        {
            for (int i = 0; i < feedRows.Length; i++)
            {
                var capsule = Fixed(feed, "Kill notice", 1, 1, 382, 43, -209, -108 - 50 * i);
                // 不透明底，按击杀方阵营着色：镜像对局里同名英雄只能靠颜色分敌我，也挡住后面的世界血条。
                var fill = StarTheme.PanelImage(capsule, StarTheme.SolidPanel, 21);
                var edge = Fixed(capsule, "Kill team edge", 0, .5f, 4, 22, 7, 0).gameObject.AddComponent<Image>();
                edge.raycastTarget = false;
                StarTheme.Star(Fixed(capsule, "Kill star", .5f, .5f, 25, 25));
                var left = Fixed(capsule, "Killer portrait", .075f, .5f, 37, 37);
                var right = Fixed(capsule, "Victim portrait", .925f, .5f, 37, 37);
                feedRows[i] = new FeedRow
                {
                    Root = capsule, KillerIcon = left, VictimIcon = right, Fill = fill, Edge = edge,
                    KillerPortrait = new HeroPortraitBadge(left, 18),
                    VictimPortrait = new HeroPortraitBadge(right, 18),
                    Killer = Label(capsule, "", 18, .134f, 0, .45f, 1, TextAnchor.MiddleRight),
                    Victim = Label(capsule, "", 18, .55f, 0, .866f, 1, TextAnchor.MiddleLeft)
                };
                capsule.gameObject.SetActive(false);
            }
        }

        void Welcome()
        {
            QueueCallout(match.Map.Name, "准备迎战", -1, CalloutPriority.Schedule, sound: false);
        }

        void ResetAnnouncements()
        {
            notices.Clear();
            announcements.Clear();
            killStreaks.Clear();
            announcedDeaths.Clear();
            announcementUntil = 0;
            activeCalloutPriority = CalloutPriority.Schedule;
            lastEventTick = -1;
            firstBlood = waveWarned = firstWave = false;
            announcement.gameObject.SetActive(false);
            DrawFeed();
        }

        internal void CollectEvents()
        {
            if (match == null || lastEventTick == match.Battle.Tick) return;
            lastEventTick = match.Battle.Tick;
            AnnounceWave();
            announcedDeaths.Clear();
            int heroDeaths = 0;
            bool feedChanged = false;
            foreach (var death in match.Battle.DeathEvents)
            {
                var victim = death.Victim;
                if (!announcedDeaths.Add(victim)) continue;
                if (victim.Kind == BattleUnitKind.Tower)
                {
                    AnnounceTower(victim);
                    continue;
                }
                if (victim.Kind != BattleUnitKind.Hero || !match.Roster.Any(player => player.Actor == victim)) continue;
                heroDeaths |= 1 << victim.Team;
                var killer = death.Killer;
                while (killer?.Owner != null) killer = killer.Owner;
                if (killer == victim || killer?.Team == victim.Team) killer = null;
                var heroKiller = match.Roster.FirstOrDefault(player => player.Actor == killer)?.Actor;
                if (heroKiller != null) AnnounceHeroKill(heroKiller, victim, death.Assistants);
                else if (victim == match.Player.Actor)
                    QueueCallout("你已阵亡", killer == null ? "" : Tinted(killer) + " 击败 " + Tinted(victim),
                        1 - victim.Team, CalloutPriority.PlayerDeath);
                notices.Insert(0, new KillNotice { Killer = killer, Victim = victim, Expires = Time.unscaledTime + FeedSeconds });
                if (notices.Count > FeedRows) notices.RemoveAt(FeedRows);
                feedChanged = true;
            }
            foreach (var victim in announcedDeaths)
                killStreaks.Remove(victim);
            for (int team = 0; team < 2; team++)
                if ((heroDeaths & (1 << team)) != 0 && !match.Roster.Any(player => player.Team == team && player.Actor.Alive))
                    QueueCallout("团灭", TeamName(team) + "英雄全部阵亡", 1 - team, CalloutPriority.Wipe);
            if (feedChanged) DrawFeed();
            AdvanceAnnouncement();
        }

        void AnnounceWave()
        {
            var wave = match.Map.Match.Wave;
            if (wave == null || firstWave) return;
            float untilWave = wave.First - match.TimeSeconds;
            if (!waveWarned && untilWave > 0 && untilWave <= WaveWarningSeconds)
            {
                waveWarned = true;
                QueueCallout("即将出兵", "双方兵线即将从基地出发", -1, CalloutPriority.Schedule);
            }
            if (untilWave > BattleSession.TickSeconds ||
                !match.Battle.Actors.Any(actor => actor.Kind == BattleUnitKind.Minion && match.UnitFor(actor) != null)) return;
            firstWave = true;
            announcements.RemoveAll(notice => notice.Title == "即将出兵");
            QueueCallout("双方已出兵", "兵线正在向战场推进", -1, CalloutPriority.Schedule);
        }

        void AnnounceTower(BattleActor victim)
        {
            var tower = match.Map.Match.Towers.FirstOrDefault(placement => placement.Team == victim.Team &&
                MatchSession.PackPoint(placement.Position) == victim.Position);
            string kind = tower?.WaveDefense == true ? "兵营" : tower?.GuardsCrystal == true ? "高地塔" : "防御塔";
            QueueCallout(TeamName(victim.Team) + kind + "已被摧毁", victim.Name, 1 - victim.Team, CalloutPriority.Objective);
        }

        void AnnounceHeroKill(BattleActor killer, BattleActor victim, IReadOnlyList<BattleActor> assistants)
        {
            killStreaks.TryGetValue(killer, out var before);
            int rapid = before.Rapid != 0 && lastEventTick - before.Tick <= RapidKillTicks ? before.Rapid + 1 : 1;
            int streak = before.Unbroken + 1;
            killStreaks[killer] = (lastEventTick, rapid, streak);
            // 名字按阵营上色：镜像对局里「流影 击败 流影」只靠文字分不清敌我。
            string detail = Tinted(killer) + " 击败 " + Tinted(victim);
            if (assistants.Count > 0) detail += " · 助攻 " + string.Join("、", assistants.Select(Tinted));
            var player = match.Player.Actor;
            string headline = null;
            var priority = CalloutPriority.Streak;
            BattleActor rapidKiller = null;
            if (!firstBlood)
            {
                firstBlood = true;
                headline = "第一滴血";
                priority = CalloutPriority.FirstBlood;
            }
            else if (rapid >= 2)
            {
                headline = rapid <= RapidTitles.Length + 1 ? RapidTitles[rapid - 2] : rapid + " 连杀";
                rapidKiller = killer;
            }
            else if (killStreaks.TryGetValue(victim, out var ended) && ended.Unbroken >= 3)
                headline = "连杀终结";
            else if (streak == 3 || streak == 5 || streak == 7)
                headline = streak + " 连杀";

            // 自己阵亡永远优先：连杀/一血只并进副标题，不再把「你已阵亡」挤掉。
            if (victim == player)
                QueueCallout("你已阵亡", headline == null ? detail : headline + " · " + detail,
                    killer.Team, CalloutPriority.PlayerDeath, rapidKiller);
            else if (headline != null)
                QueueCallout(headline, detail, killer.Team, priority, rapidKiller);
            else if (killer == player || assistants.Contains(player))
                QueueCallout(killer == player ? "你击败了敌方英雄" : "你获得助攻",
                    detail, killer.Team, CalloutPriority.Personal);
            else
                QueueCallout(killer.Team == player.Team ? "我方击败敌方英雄" : "我方英雄阵亡",
                    detail, killer.Team, CalloutPriority.Kill);
        }

        string TeamName(int team) => team == match.Player.Team ? "我方" : "敌方";
        Color NoticeColor(int team) => team < 0 ? Muted : team == match.Player.Team ? Primary : Enemy;
        string Tinted(BattleActor actor) =>
            "<color=#" + ColorUtility.ToHtmlStringRGB(NoticeColor(actor.Team)) + ">" + actor.Name + "</color>";

        void QueueCallout(string title, string detail, int team, CalloutPriority priority,
            BattleActor rapidKiller = null, bool sound = true)
        {
            if (rapidKiller != null) announcements.RemoveAll(notice =>
                notice.RapidKiller == rapidKiller && notice.Priority != CalloutPriority.PlayerDeath);
            int at = announcements.FindIndex(notice => notice.Priority < priority);
            if (at < 0) at = announcements.Count;
            if (at >= FeedRows) return;
            announcements.Insert(at, new Callout
            {
                Title = title, Detail = detail, Team = team, Priority = priority, RapidKiller = rapidKiller,
                Sound = sound, Expires = Time.unscaledTime + FeedSeconds + AnnouncementSeconds
            });
            if (announcements.Count > FeedRows) announcements.RemoveAt(FeedRows);
        }

        void AdvanceAnnouncement()
        {
            float now = Time.unscaledTime;
            if (now < announcementUntil && (activeCalloutPriority == CalloutPriority.PlayerDeath ||
                announcements.Count == 0 || announcements[0].Priority != CalloutPriority.PlayerDeath ||
                now >= announcements[0].Expires)) return;
            announcements.RemoveAll(notice => now >= notice.Expires);
            if (announcements.Count == 0)
            {
                if (announcement.gameObject.activeSelf) announcement.gameObject.SetActive(false);
                return;
            }
            var next = announcements[0];
            announcements.RemoveAt(0);
            announcementTitle.text = next.Title;
            announcementDetail.text = next.Detail;
            announcementTitle.color = next.Team < 0 ? TitleColor : NoticeColor(next.Team);
            announcement.gameObject.SetActive(true);
            activeCalloutPriority = next.Priority;
            announcementUntil = now + AnnouncementSeconds;
            if (next.Sound) StarAudio.PlayUi("announcement");
        }

        void RefreshCallouts()
        {
            AdvanceAnnouncement();
            if (notices.RemoveAll(notice => Time.unscaledTime >= notice.Expires) > 0) DrawFeed();
        }

        void DrawFeed()
        {
            for (int i = 0; i < feedRows.Length; i++)
            {
                var row = feedRows[i];
                var notice = i < notices.Count ? notices[i] : null;
                if (row.Entry == notice) continue;
                row.Entry = notice;
                row.Root.gameObject.SetActive(notice != null);
                ShowFeedPortrait(row.KillerIcon, row.KillerPortrait, notice?.Killer);
                ShowFeedPortrait(row.VictimIcon, row.VictimPortrait, notice?.Victim);
                if (notice == null) continue;
                row.Killer.text = notice.Killer?.Name ?? "阵亡";
                row.Killer.color = NoticeColor(notice.Killer?.Team ?? -1);
                row.Victim.text = notice.Victim.Name;
                row.Victim.color = NoticeColor(notice.Victim.Team);
                // 击杀方是我方：深蓝底 + 蓝边；敌方：深红底 + 红边；无主击杀按受害方的对面算。
                int side = notice.Killer?.Team ?? 1 - notice.Victim.Team;
                bool ours = side == match.Player.Team;
                row.Fill.color = ours ? new Color32(18, 34, 78, 238) : new Color32(66, 20, 42, 238);
                row.Edge.color = ours ? Primary : Enemy;
            }
        }

        void ShowFeedPortrait(RectTransform slot, HeroPortraitBadge badge, BattleActor actor)
        {
            badge.Clear();
            bool show = actor?.Hero != null;
            slot.gameObject.SetActive(show);
            if (show) badge.Set(portraits, actor.Hero, match.Roster.FirstOrDefault(player => player.Actor == actor)?.Skin);
        }
    }
}

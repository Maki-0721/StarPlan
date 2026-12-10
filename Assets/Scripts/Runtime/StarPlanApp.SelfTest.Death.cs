using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestDeathAndScore(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var session = match;
            var player = session.Player;
            var actor = player.Actor;
            var allies = session.Roster.Where(candidate => candidate.Team == player.Team && !candidate.IsPlayer).ToArray();
            var opponents = session.Roster.Where(candidate => candidate.Team != player.Team).ToArray();
            var mirrorAlly = allies.FirstOrDefault(candidate => opponents.Any(enemy => enemy.Hero.Id == candidate.Hero.Id));
            var mirrorEnemy = opponents.FirstOrDefault(enemy => enemy.Hero.Id == mirrorAlly?.Hero.Id);
            var killer = opponents.FirstOrDefault(enemy => enemy != mirrorEnemy && enemy.Hero.Id == player.Hero.Id) ??
                opponents.FirstOrDefault(enemy => enemy != mirrorEnemy);
            var secondSource = opponents.FirstOrDefault(enemy => enemy != killer);
            run.Require(mirrorAlly != null && mirrorEnemy != null && killer != null && secondSource != null && allies.Length >= 3,
                "双方有同一人物可互相击杀，且玩家阵亡可由两个不同的敌方席位提供伤害。");

            var feed = SelfTestField<RectTransform>(matchView, "feed");
            var banner = SelfTestField<RectTransform>(matchView, "announcement");
            var headline = SelfTestField<Text>(matchView, "announcementTitle");
            var detail = SelfTestField<Text>(matchView, "announcementDetail");
            var hudPortrait = run.FindUi("Player HUD portrait art")?.GetComponent<RawImage>();
            var hudRespawn = run.FindUi("HUD respawn countdown")?.GetComponent<Text>();
            run.Require(hudPortrait && hudPortrait.texture && hudRespawn && !hudRespawn.enabled, "存活时 HUD 头像为彩色，复活秒数隐藏。");
            var normalPortrait = hudPortrait.material;
            var personal = run.FindUi("Personal KDA");
            var personalKills = personal?.Find("Personal kills")?.GetComponent<Text>();
            var personalDeaths = personal?.Find("Personal deaths")?.GetComponent<Text>();
            var personalAssists = personal?.Find("Personal assists")?.GetComponent<Text>();
            run.Require(personal && personalKills && personalDeaths && personalAssists, "对局 HUD 有独立的个人击杀、阵亡和助攻。");
            Vector2 personalCenter = SelfTestRun.ScreenCenter(personal);
            run.Require(personalCenter.x > Screen.width * .72f && personalCenter.y > Screen.height * .86f,
                "个人战绩位于屏幕右上。");
            int kills = player.Kills, deaths = player.Deaths, assists = player.Assists;
            yield return run.Wait(() => PersonalScore(kills, deaths, assists), "存活时显示真实个人战绩。", 1);

            // Keep the real session and HUD. Only the staged impacts run simulation ticks while it is paused.
            float previousSpeed = Time.timeScale;
            Time.timeScale = 0;
            try
            {
                foreach (var participant in session.Roster)
                    session.Battle.ResetUnit(participant.Actor, participant.Spawn, true);
                SelfTestMapMethod(matchView, "ResetAnnouncements").Invoke(matchView, null);
                world.FocusCameraView(player.Spawn, true);

                Kill(mirrorAlly.Actor, mirrorEnemy.Actor);
                session.Battle.ResetUnit(mirrorEnemy.Actor, mirrorEnemy.Spawn, true);
                Kill(mirrorEnemy.Actor, mirrorAlly.Actor);
                var feedRows = ActiveFeedRows();
                run.Require(feedRows.Length == 2 &&
                    MirrorRow(feedRows[0], mirrorAlly.Hero.Name, StarTheme.Red, warm: true) &&
                    MirrorRow(feedRows[1], mirrorAlly.Hero.Name, StarTheme.Blue, warm: false),
                    "同名英雄的两条反向击杀都有阵营底色、左边条和正确的人名颜色。");
                var corners = new Vector3[4];
                personal.GetWorldCorners(corners);
                float personalBottom = corners[0].y;
                foreach (var row in feedRows)
                {
                    row.GetWorldCorners(corners);
                    run.Require(corners[1].y < personalBottom, "击杀记录位于个人战绩下方，两者互不遮挡。");
                }
                yield return run.Shot(scope + " · 镜像双方击杀记录", "真实击杀各一条，敌方深红底，我方深蓝底。");

                yield return run.Wait(() => banner.gameObject.activeInHierarchy && headline.text == "我方英雄阵亡",
                    "先显示一条普通阵亡播报作为抢占对照。", 6);
                var streakTargets = allies.Where(ally => ally != mirrorAlly).Take(2).ToArray();
                foreach (var target in streakTargets) Kill(killer.Actor, target.Actor);
                run.Require(PendingRapidKill() && headline.text == "我方英雄阵亡", "敌人双杀已排队，原有普通播报仍在显示。");

                session.Battle.ResetUnit(actor, player.Spawn, true);
                session.Battle.ResetUnit(secondSource.Actor, secondSource.Spawn, true);
                SelfTestField<System.Collections.Generic.Queue<(long Tick, BattleHealthFeedback Hit)>>(session, "deathRecapDamage").Clear();
                session.Battle.QueueWorldStrike(secondSource.Actor, actor, actor.MaxHealth * .19f);
                StepMatch();
                long chipTick = session.Battle.Tick;
                var chip = session.Battle.HealthFeedback.SingleOrDefault(hit => hit.Source == secondSource.Actor && hit.Recipient == actor);
                run.Require(chip != null && chip.Amount > 0 && actor.Alive, "第二伤害来源实际打掉一部分生命。");
                for (int i = 0; i < 12; i++) StepMatch();

                yield return new WaitForEndOfFrame();
                int before = SelfTestWorldChroma();
                kills = player.Kills;
                deaths = player.Deaths;
                assists = player.Assists;
                run.Require(banner.gameObject.activeInHierarchy && headline.text == "我方英雄阵亡" &&
                    SelfTestField<float>(matchView, "announcementUntil") > Time.unscaledTime,
                    "致命伤害前低优先级播报仍有剩余显示时间。");
                Kill(killer.Actor, actor);
                run.Require(player.Deaths == deaths + 1 && deathView.enabled && session.LastDeathRecap != null,
                    "实际伤害造成玩家阵亡并记录死亡回顾。");
                run.Require(PersonalScore(kills, deaths + 1, assists), "阵亡时右上仍显示战绩，个人阵亡立即加一。");
                var recap = session.LastDeathRecap;
                var finalLine = recap.Lines.FirstOrDefault(line => line.SourceId == killer.Actor.Id);
                var chipLine = recap.Lines.FirstOrDefault(line => line.SourceId == secondSource.Actor.Id);
                run.Require(recap.KillerId == killer.Actor.Id && recap.KillerName == killer.Actor.Name &&
                    recap.Lines.Count == 2 && finalLine != null && chipLine != null && finalLine.Amount > 0 &&
                    Mathf.Abs(chipLine.Amount - chip.Amount) < .001f && chipLine.LastTick == chipTick &&
                    finalLine.LastTick == recap.DeathTick && recap.DeathTick > chipTick &&
                    recap.Lines.All(line => line.Hits == 1 && line.Kind == BattleFeedbackKind.Physical && line.ActionName == "普通攻击"),
                    "死亡回顾只有两条真实物理普攻，来源、扣血和致命拍与结算一致。");

                run.Require(banner.gameObject.activeInHierarchy && headline.text == "你已阵亡" && headline.color == StarTheme.Red &&
                    detail.supportRichText && detail.text.StartsWith("三杀 · ") &&
                    detail.text.Contains(TintedName(killer.Actor, StarTheme.Red)) &&
                    detail.text.Contains(TintedName(actor, StarTheme.Blue)) && !PendingRapidKill(),
                    "玩家阵亡立即抢占普通播报，副标题保留三杀和双方颜色，过时双杀从待播中移除。");
                run.Require(SelfTestField<Text>(matchView, "healthText").text.StartsWith("0 /"),
                    "灰屏第一拍同步清空生命条。");
                run.Require(hudPortrait.material && hudPortrait.material.shader.name == "StarPlan/UI/FallenPortrait" &&
                    hudRespawn.isActiveAndEnabled && hudRespawn.text.EndsWith("秒") &&
                    int.TryParse(hudRespawn.text.TrimEnd('秒').Trim(), out int seconds) && seconds > 0,
                    "阵亡时 HUD 头像变灰并叠加大号复活整秒。");
                yield return run.Shot(scope + " · 被三杀时的你已阵亡", "本地玩家阵亡抢占原播报，副标题保留三杀与队伍颜色。");

                yield return new WaitForEndOfFrame();
                int after = SelfTestWorldChroma();
                run.Require(before > 30 && after < before * .35f, "阵亡后的场景像素已转为灰阶。");
                yield return run.Shot(scope + " · 阵亡灰屏", "战场灰阶，HUD 保持原配色，头像显示复活倒计时。");

                run.Require(ActiveFeedRows().Any(node => node.GetComponentsInChildren<Text>().Any(text => text.text == actor.Name)),
                    "右上播报显示阵亡英雄。");
                yield return run.Hold(KeyCode.Tab, InspectScore());
                var scoreRows = matchView.ScoreboardRows;
                var recapEntry = run.FindUi("Death recap entry");
                run.Require(recapEntry, "阵亡后死亡回顾入口可见。");
                recapEntry.GetWorldCorners(corners);
                run.Require(corners[1].y < personalBottom, "死亡回顾入口与右上个人战绩互不遮挡。");
                yield return run.Click(SelfTestRun.ScreenCenter(recapEntry));
                yield return run.Wait(() => matchView.DeathRecapOpen && run.FindUi("Death recap overlay"), "死亡回顾按钮打开面板。");
                var recapPanel = run.FindUi("Death recap panel");
                var recapRows = recapPanel.GetComponentsInChildren<RectTransform>()
                    .Where(node => node.name == "Damage recap line" && node.gameObject.activeInHierarchy).ToArray();
                var labels = recapRows.SelectMany(row => row.GetComponentsInChildren<Text>()).Select(text => text.text).ToArray();
                run.Require(recapRows.Length == 2 && Mathf.Approximately(recapPanel.sizeDelta.y, 298) &&
                    labels.Count(text => text == "普通攻击") == 2 && labels.Contains("0.0 秒") &&
                    !labels.Contains("当拍") && !labels.Contains("普攻"),
                    "面板高度贴合两行，致命攻击显示 0.0 秒且无重复普攻分类。");
                yield return run.Shot(scope + " · 两行伤害死亡回顾", "两个真实来源及致命伤害时间，面板缩到两行。");
                yield return run.Key(SelfTestBinding(GameplayBinding.Menu));
                yield return run.Wait(() => !matchView.DeathRecapOpen && !matchView.EscapeOpen, "Esc 关闭回顾并留在对局。");

                player.RespawnAt = session.TimeSeconds;
                StepMatch();
                yield return run.Wait(() => actor.Alive && !deathView.enabled && !hudRespawn.enabled &&
                    hudPortrait.material == normalPortrait, "复活后相机与 HUD 头像恢复彩色，秒数隐藏。");
                run.Require(ReferenceEquals(recap, session.LastDeathRecap), "最近一份死亡记录在复活后仍保留。");
                yield return run.Click(run.Ui("Death recap entry"));
                yield return run.Wait(() => matchView.DeathRecapOpen, "复活后可以重开最近死亡回顾。");
                yield return run.Key(SelfTestBinding(GameplayBinding.Menu));

                session.Battle.ResetUnit(mirrorEnemy.Actor, mirrorEnemy.Spawn, true);
                Kill(actor, mirrorEnemy.Actor);
                run.Require(player.Kills == kills + 1, "本人的真实击杀计入个人击杀。");
                yield return run.Wait(() => PersonalScore(kills + 1, deaths + 1, assists),
                    "右上个人击杀加一，保留已有阵亡。", 1);
                session.Battle.ResetUnit(mirrorAlly.Actor, mirrorAlly.Spawn, true);
                session.Battle.ResetUnit(mirrorEnemy.Actor, mirrorEnemy.Spawn, true);
                session.Battle.QueueWorldStrike(actor, mirrorEnemy.Actor, mirrorEnemy.Actor.MaxHealth * .19f);
                StepMatch();
                run.Require(mirrorEnemy.Actor.Alive && session.Battle.HealthFeedback.Any(hit =>
                    hit.Source == actor && hit.Recipient == mirrorEnemy.Actor && hit.Amount > 0), "助攻来自本人实际造成的伤害。");
                Kill(mirrorAlly.Actor, mirrorEnemy.Actor);
                run.Require(player.Assists == assists + 1, "队友完成击杀后，本人的真实助攻计入。");
                yield return run.Wait(() => PersonalScore(kills + 1, deaths + 1, assists + 1),
                    "个人击杀、阵亡和助攻与引擎本场实绩一致。", 1);
                yield return run.Shot(scope + " · 右上个人战绩", "实际击杀、阵亡和助攻各增加一次，战绩与下方击杀记录同屏。");

                yield return run.Key(SelfTestBinding(GameplayBinding.Menu));
                yield return run.Click(run.Ui("投降"));
                yield return run.Click(run.Ui("确认投降"));
                yield return run.Wait(() => matchView.IsResult, "投降后显示本队失败的结算。");
                run.Require(scoreRows == matchView.ScoreboardRows, "结算沿用对局双栏和本场实绩。");
                yield return run.Shot(scope + " · 结算", "败方标题与双方 K/D/A 和装备。");
            }
            finally { Time.timeScale = previousSpeed; }

            void Kill(BattleActor source, BattleActor victim)
            {
                session.Battle.QueueWorldStrike(source, victim, victim.MaxHealth * 40);
                StepMatch();
                run.Require(session.Battle.DeathEvents.Any(item => item.Killer == source && item.Victim == victim),
                    source.Name + " 的伤害必须由引擎判定击败 " + victim.Name + "。");
            }

            bool PendingRapidKill() => SelfTestField<IEnumerable>(matchView, "announcements").Cast<object>()
                .Any(item => SelfTestField<BattleActor>(item, "RapidKiller") == killer.Actor);

            RectTransform[] ActiveFeedRows() => feed.GetComponentsInChildren<RectTransform>()
                .Where(node => node.name == "Kill notice" && node.gameObject.activeInHierarchy).ToArray();

            bool PersonalScore(int k, int d, int a) => personal.gameObject.activeInHierarchy &&
                personalKills.text == k.ToString() && personalDeaths.text == d.ToString() && personalAssists.text == a.ToString();

            IEnumerator InspectScore()
            {
                yield return run.Wait(() => matchView.ScoreOpen &&
                    run.FindUi("Scoreboard allies") && run.FindUi("Scoreboard enemies"), "Tab 打开左右计分板。");
                var board = matchView.ScoreboardRows;
                run.Require(board.GetComponentsInChildren<RawImage>().Any(widget =>
                    widget.name == "Score portrait" && widget.texture && widget.material &&
                    widget.material.shader.name == "StarPlan/UI/FallenPortrait"),
                    "阵亡英雄头像为灰阶，有实际人物纹理。");
                run.Require(board.GetComponentsInChildren<Text>().Any(item => item.name == "Score respawn" &&
                    item.isActiveAndEnabled && item.text.EndsWith("秒")), "计分板显示复活倒计时。");
                yield return run.Shot(scope + " · 双栏计分板", "左我方右对方，阵亡头像与复活秒数。");
            }
        }

        static bool MirrorRow(RectTransform row, string name, Color edge, bool warm)
        {
            Color32 fill = row.GetComponent<Image>().color;
            var names = row.GetComponentsInChildren<Text>().Where(text => text.isActiveAndEnabled && text.text == name).ToArray();
            var marker = row.Find("Kill team edge")?.GetComponent<Image>();
            return marker && marker.color == edge && fill.a >= 230 && (warm ? fill.r > fill.b : fill.b > fill.r) &&
                names.Any(text => text.color == StarTheme.Blue) && names.Any(text => text.color == StarTheme.Red);
        }

        static string TintedName(BattleActor actor, Color color) =>
            "<color=#" + ColorUtility.ToHtmlStringRGB(color) + ">" + actor.Name + "</color>";

        static int SelfTestWorldChroma()
        {
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                int count = 0;
                var pixels = texture.GetPixels32();
                for (int y = texture.height * 40 / 100; y < texture.height * 63 / 100; y += 6)
                    for (int x = texture.width * 29 / 100; x < texture.width * 71 / 100; x += 6)
                    {
                        Color32 p = pixels[y * texture.width + x];
                        if (Mathf.Max(p.r, Mathf.Max(p.g, p.b)) - Mathf.Min(p.r, Mathf.Min(p.g, p.b)) > 17) count++;
                    }
                return count;
            }
            finally { Destroy(texture); }
        }
    }
}

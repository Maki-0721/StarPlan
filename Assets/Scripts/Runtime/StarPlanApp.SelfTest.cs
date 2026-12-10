using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator RunSelfTest()
        {
            yield return null; // Let Start kick off the same pack read used by a normal launch.
            var config = SelfTestConfig.Current;
            using var run = new SelfTestRun(config);
            yield return SelfTestRun.Guard(SelfTestFlow(run, config), error => run.RecordFailure("自检流程", error));
            try
            {
                if (!working && Directory.Exists(config.StateDirectory))
                    Directory.Delete(config.StateDirectory, recursive: true);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                run.RecordFailure("自检缓存清理", error);
            }

            int exit = run.Failures == 0 ? 0 : 1;
            try { run.Finish(); }
            catch (Exception error)
            {
                exit = 2;
                Debug.LogError("[SelfTest] 无法保存验收结果：" + error);
            }
            Application.Quit(exit);
        }

        IEnumerator SelfTestFlow(SelfTestRun run, SelfTestConfig config)
        {
            yield return run.Wait(() => run.Focused, "游戏窗口需要获得前台焦点才可发送真实输入。", 12);
            yield return run.Wait(() => !working, "公开包读取超时。", 90);
            var publicHeroes = catalog.Current.Heroes.ToArray();
            var publicMap = catalog.Current.Maps.FirstOrDefault(item => item.Match?.Seats.Count == 7);
            var splash = publicHeroes.FirstOrDefault(item => item.SplashFor(null) != null);
            run.Require(publicHeroes.Length > 0 && publicMap != null, "找不到附带的人物和每队七席的公开地图。");
            if (config.SkinAudit)
            {
                yield return SelfTestSkins(run, publicHeroes);
                yield break;
            }
            if (config.MotionAudit)
            {
                yield return SelfTestPublicMatchMotion(run, publicMap, publicHeroes);
                yield break;
            }
            yield return run.Case("内置装备 · 空包与同 ID 外部装备", SelfTestBuiltInShop(run, config));
            yield return run.Case("装备 · 战斗结算", SelfTestGearCombat(run));
            yield return run.Case("动画 · 施法走路与位移恢复", SelfTestLocomotion(run));
            yield return run.Case("主菜单 · 随机竞技场", SelfTestBundledMode(run, config, publicMap));
            yield return run.Case("召唤师技能 · 战斗结算", SelfTestSummonerEffects(run, publicMap, publicHeroes[0]));
            if (splash != null)
                yield return run.Case("主菜单 · 立绘背景", SelfTestSplash(run, splash));
            else
                run.Skip("主菜单 · 立绘背景", "当前公开人物没有立绘。");
            yield return run.Case("对局音乐 · 开场、首波和结算", SelfTestBattleMusic(run, publicMap, splash ?? publicHeroes[0]));
            yield return SelfTestEnterLobby(run);
            yield return SelfTestMatch(run, publicMap, splash ?? publicHeroes[0]);
            yield return SelfTestHeroes(run, "公开", publicHeroes);
            if (!Directory.Exists(config.LocalPacks) && !File.Exists(config.LocalPacks))
            {
                run.Skip("本地对局", "未安装本地包。");
                yield break;
            }

            yield return SelfTestEnterLobby(run);
            lobby.PathText = config.LocalPacks; // Supply the fixture's path. Loading still starts on a genuine button click.
            yield return run.Click(run.Ui("readButton"));
            yield return run.Wait(() => !working && heroSourcePath == config.LocalPacks,
                "本地包未通过大厅的读取按钮完成加载。", 120);
            run.Require(catalog.Current.Shop.Find("core_health_tonic", null) != null &&
                catalog.Current.Shop.Find("core_mana_tonic", null) != null, "外部本地包保有内置商店补给。");
            run.Require(catalog.Current.Modes.Count(mode => mode.Id == "random_arena") == 1,
                "切换到本地包后仍有一张随包随机竞技场卡片。");
            var localMap = catalog.Current.Maps.Where(item =>
                    item.Match?.Seats.Count == 7 && item.ScenePath != null && item.Id != publicMap.Id)
                .OrderByDescending(item => item.Match.Brushes.Count).FirstOrDefault();
            var localHeroes = catalog.Current.Heroes.Where(item =>
                !publicHeroes.Any(character => PackFiles.NameComparer.Equals(item.Id, character.Id))).ToArray();
            if (localMap == null || localHeroes.Length == 0)
            {
                run.Skip("本地对局", "本地包尚未同时装入七席模型地图和本地人物。");
                yield break;
            }
            yield return SelfTestMatch(run, localMap, localHeroes[0], auditPlayerSkills: true);
        }

        IEnumerator SelfTestBundledMode(SelfTestRun run, SelfTestConfig config, MapPack publicMap)
        {
            const string id = "random_arena";
            string emptyPacks = Path.Combine(config.StateDirectory, "empty-mode-packs");
            Directory.CreateDirectory(emptyPacks);
            var isolated = new PackCatalog(Path.Combine(config.StateDirectory, "mode-catalog"),
                bundledModeRoot: Path.Combine(DesktopDiagnostics.ApplicationDirectory, "packs"));
            run.Require(isolated.Current.Modes.Count(mode => mode.Id == id) == 1 &&
                isolated.Refresh(emptyPacks).Snapshot.Modes.Count(mode => mode.Id == id) == 1,
                "启动及读取无模式的包根时都可使用随包随机竞技场。");
            var modes = catalog.Current.Modes.Where(mode => mode.Id == id).ToArray();
            run.Require(modes.Length == 1 && modes[0].CanUseMap(publicMap) && modes[0].Pick == ModePick.Random &&
                modes[0].Win == ModeWin.Kills && modes[0].KillLimit == 3, "正式目录只显示一张卡，沿用随机选人与三次英雄击杀规则。");
            var card = modes[0];
            yield return run.Shot("主菜单 · 随机竞技场", card.Name);
            try
            {
                yield return run.Click(run.Ui(card.Name));
                yield return run.Wait(() => !mainMenu.Visible && activeMode == card && RandomPick,
                    "点击随机竞技场打开随机选人大厅。");
            }
            finally { ReturnToMain(); }
        }

        static IEnumerator SelfTestBuiltInShop(SelfTestRun run, SelfTestConfig config)
        {
            const string attack = "core_attack";
            string root = Path.Combine(config.StateDirectory, "built-in-shop");
            var isolated = new PackCatalog(Path.Combine(root, "cache"),
                Path.Combine(Application.streamingAssetsPath, "default-packs"));
            var baseAttack = isolated.Current.Shop.Find(attack, null);
            const int bundledCount = 36;
            run.Require(isolated.Current.Equipment.Count == bundledCount && baseAttack != null,
                "启动时不依赖外部装备包即可读取 36 件内置装备。");
            var icons = isolated.Current.Shop.VisibleFor(null).Select(item => item.IconPath).ToArray();
            run.Require(icons.Length == bundledCount && icons.All(File.Exists) && icons.Distinct().Count() == bundledCount,
                "36 件内置装备各自读取包内图标。");

            string external = Path.Combine(root, "external");
            string equipment = Path.Combine(external, "Equipment");
            Directory.CreateDirectory(equipment);
            string file = Path.Combine(equipment, attack + ".cns");
            File.WriteAllText(file, "[Stats]\nphysicalAttack = 19\n[Info]\nid = core_attack\nprice = 123\n");
            var merged = isolated.Refresh(external);
            run.Require(merged.SourceAvailable && merged.Failed == 0 && isolated.Current.Equipment.Count == bundledCount &&
                isolated.Current.Shop.Find(attack, null)?.Price == 123,
                "外部同 ID 装备替换默认项，其他内置装备保留。");
            File.Delete(file);
            var cleared = isolated.Refresh(external);
            run.Require(cleared.SourceAvailable && cleared.Failed == 0 && isolated.Current.Equipment.Count == bundledCount &&
                isolated.Current.Shop.Find(attack, null)?.Price == baseAttack.Price,
                "移除外部配置后恢复内置默认项。");
            yield break;
        }

        IEnumerator SelfTestSplash(SelfTestRun run, HeroPack artwork)
        {
            yield return run.Wait(() => mainMenu.Visible && menuBackground.UseSplash && menuBackground.HeroId == null &&
                !mainMenu.Background.HasCharacter && ObjectWithSplash(), "首屏没有直接显示默认立绘。", 30);
            yield return run.Shot("主菜单 · 默认立绘", artwork.Name);

            yield return run.Click(run.Ui("更换背景"));
            yield return run.Wait(() => codex.IsOpen, "背景选择页没有打开。");
            yield return SelfTestSelectCard(run, artwork.Name);
            yield return run.Click(run.Ui("立绘铺满"));
            yield return run.Wait(() => mainMenu.Visible && menuBackground.UseSplash &&
                PackFiles.NameComparer.Equals(menuBackground.HeroId, artwork.Id) &&
                ObjectWithSplash(), "所选原画没有成为主菜单背景。", 30);
            yield return run.Shot("主菜单 · 立绘背景", artwork.Name);

            string state = SelfTestConfig.Current.StateDirectory;
            run.Require(PackFiles.NameComparer.Equals(Path.GetDirectoryName(backgroundPreference), state),
                "自检背景文件必须位于本轮会话目录。");
            string saved = File.ReadAllText(backgroundPreference);
            var remembered = StarBackgroundChoice.Load(backgroundPreference);
            run.Require(remembered.UseSplash && remembered.TryResolve(catalog.Current, out var restored, out _) &&
                restored == artwork, "会话文件没有保留手选的原画。");
            try
            {
                RefreshMenuBackground(PackSnapshot.Empty);
                run.Require(!ObjectWithSplash() && File.ReadAllText(backgroundPreference) == saved,
                    "人物包暂时离开时应显示临时背景，并保留原选择。");
            }
            finally { RefreshMenuBackground(catalog.Current); }
            yield return run.Wait(() => ObjectWithSplash() && menuBackground.HeroId == artwork.Id,
                "人物包重新出现后没有恢复原画。", 30);

            string fixture = Path.Combine(state, "background-format-fixture.txt");
            var legacySkin = artwork.Skins.FirstOrDefault();
            File.WriteAllLines(fixture, new[] { artwork.Id, legacySkin?.Id ?? "" });
            var legacy = StarBackgroundChoice.Load(fixture);
            run.Require(!legacy.UseSplash && legacy.TryResolve(catalog.Current, out var legacyHero, out var skin) &&
                legacyHero == artwork && skin == legacySkin, "旧版两行 3D 背景没有保留人物和皮肤。");
            File.WriteAllLines(fixture, new[] { "", "" });
            var nebula = StarBackgroundChoice.Load(fixture);
            run.Require(!nebula.UseSplash && !nebula.TryResolve(catalog.Current, out _, out _),
                "旧版明确选择的星云应继续生效。");
            File.WriteAllText(fixture, "");
            var invalid = StarBackgroundChoice.Load(fixture);
            run.Require(invalid.UseSplash && invalid.TryResolve(catalog.Current, out var defaultHero, out var defaultSkin) &&
                invalid.UsesSplashFor(defaultHero, defaultSkin), "空设置文件应回到自动立绘。");

            bool ObjectWithSplash() => UnityEngine.Object.FindObjectsOfType<RawImage>().Any(item =>
                item.name == "Background illustration" && item.isActiveAndEnabled && item.texture is Texture2D);
        }

        IEnumerator SelfTestEnterLobby(SelfTestRun run)
        {
            if (mainMenu.Visible) yield return run.Click(run.Ui("竞技场"));
            else if (codex.IsOpen)
            {
                yield return run.Key(KeyCode.Escape);
                yield return run.Wait(() => mainMenu.Visible, "英雄图鉴未退回主菜单。");
                yield return run.Click(run.Ui("竞技场"));
            }
            yield return run.Wait(() => !mainMenu.Visible && !codex.IsOpen && run.FindUi("startButton") != null,
                "竞技大厅没有打开。");
        }

        IEnumerator SelfTestMatch(SelfTestRun run, MapPack stage, HeroPack player, bool auditPlayerSkills = false)
        {
            yield return run.Case(stage.Name + " · 14 人开局", SelfTestStartMatch(run, stage, player));
            if (match == null || working || match.Map != stage)
            {
                run.Skip(stage.Name + " · 对局场景", "开局未完成。");
                if (!working && matchView.IsDraft) ReturnFromMatch();
                yield break;
            }

            yield return run.Case(stage.Name + " · 7 对 7 帧率", SelfTestMatchPerformance(run, stage));
            yield return SelfTestInteraction(run, stage.Name);
            yield return SelfTestMap(run, stage.Name);
            if (auditPlayerSkills && match != null) yield return SelfTestMatchHero(run, stage.Name);
            yield return run.Case(stage.Name + " · 击杀播报、计分板与死亡回顾", SelfTestDeathAndScore(run, stage.Name));

            // Restore the fixture between suites. The checks themselves never call the UI callbacks.
            if (match != null) Surrender();
            ReturnFromMatch();
            DesktopOptions.Save(new DesktopSettings());
            yield return null;
        }

        IEnumerator SelfTestMatchPerformance(SelfTestRun run, MapPack stage)
        {
            const float settleSeconds = 2, sampleSeconds = 10;
            var session = match;
            var wave = stage.Match.Wave;
            var lane = stage.Match.Lanes.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, "mid"));
            run.Require(wave != null && lane != null && lane.Path.Count >= 2, "地图提供中路及首波兵线。");
            yield return run.Move(new Vector2(Screen.width * .5f, Screen.height * .55f));

            int previousLimit = Application.targetFrameRate;
            int previousSync = QualitySettings.vSyncCount;
            bool following = world.CameraLocked;
            Vector2 previousCamera = world.CameraCenter;
            try
            {
                Application.targetFrameRate = -1;
                QualitySettings.vSyncCount = 0;
                float firstSettled = wave.First + settleSeconds;
                var start = MatchSession.PackPoint(lane.Path[0]);
                var travel = MatchSession.PackPoint(lane.Path[1]) - start;
                world.FocusCameraView(start + travel.normalized * Mathf.Min(travel.magnitude, wave.SpawnDistance * 100 + 650), true);
                yield return run.Wait(() => match != session || session.TimeSeconds >= firstSettled,
                    "等待对局自然刷出第一波兵线。", firstSettled + 20);
                run.Require(match == session && session.Battle.Actors.Any(actor =>
                    actor.Kind == BattleUnitKind.Minion && actor.Team == session.Player.Team && actor.Alive),
                    "正式对局已自然刷出己方首波兵线。");
                yield return run.MeasureMatchFrames(session, difficulty, sampleSeconds, () =>
                    match == session && CanIssueCommands() && session.Result == BattleResult.None);
            }
            finally
            {
                Application.targetFrameRate = previousLimit;
                QualitySettings.vSyncCount = previousSync;
                if (match == session && world != null)
                {
                    if (following) world.FollowPlayer();
                    else world.FocusCamera(previousCamera, true);
                }
            }
        }

        IEnumerator SelfTestStartMatch(SelfTestRun run, MapPack stage, HeroPack player)
        {
            yield return SelfTestSelectCard(run, player.Name);
            run.Require(hero == player, "大厅没有选中预期人物。");
            yield return SelfTestSelectCard(run, stage.Name);
            run.Require(map == stage, "大厅没有选中预期地图。");
            yield return run.Click(run.Ui("startButton"));
            yield return run.Wait(() => matchView.IsDraft && draft != null, "席位界面没有打开。");
            run.Require(draft.TeamA.Count == 7 && draft.TeamB.Count == 7, "席位不是 7 对 7。");
            yield return run.Click(run.Ui("简单"));
            yield return run.Shot(stage.Name + " · 7 对 7 席位", player.Name);
            yield return run.Case(stage.Name + " · 召唤师技能选择", SelfTestSummonerChoices(run, stage.Name));
            yield return run.Click(run.Ui("进入"));
            yield return run.Wait(() => !working && match != null && match.Battle.Tick > 0, "对局未启动。", 150);
            run.Require(match.Map == stage && match.Player.Hero == player && match.Roster.Count == 14,
                "入场的对局地图、人物或人数与席位不一致。");
            yield return run.Pause(.7f);
            yield return run.Shot(stage.Name + " · 14 人对局", player.Name);
        }

        IEnumerator SelfTestSelectCard(SelfTestRun run, string name)
        {
            var card = run.FindUi(name);
            run.Require(card, "没有找到卡片：" + name);
            yield return run.ScrollTo(card);
            yield return run.Click(SelfTestRun.ScreenCenter(card));
        }
    }
}

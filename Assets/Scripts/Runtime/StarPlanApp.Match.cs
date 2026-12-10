using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        MatchView matchView;
        MatchShopView matchShop;
        MatchDraft draft;
        MatchSession match;
        MatchDifficulty difficulty = MatchDifficulty.Normal;
        readonly System.Random draftRandom = new System.Random();

        void InitializeMatch()
        {
            matchView = new MatchView(transform, lobby.UiFont, () => { matchView.CloseMenu(); }, Surrender, LevelSkill,
                portraits, SaveDesktopSettings, ToggleMatchShop);
            matchShop = new MatchShopView(matchView.ShopRoot, () => matchShop.Close(),
                BuyMatchItem, SellMatchItem, () => match?.CanShop(match.Player) == true);
        }

        void OpenDraft(string seat = null)
        {
            if (working || map?.Match == null || (!RandomPick && hero == null)) return;
            try
            {
                if (RandomPick)
                {
                    draft = MatchDraft.BuildRandom(map, catalog.Current.Heroes, draftRandom);
                    if (draft == null) return;
                    hero = draft.TeamA.Single(pick => pick.IsPlayer).Hero;
                    skin = null;
                }
                else draft = MatchDraft.Build(map, catalog.Current.Heroes, hero, seat, draftRandom);
                lobby.HideHome();
                DrawDraft();
            }
            catch (Exception error)
            {
                ReturnFromMatch();
                ShowProblem(error, "无法安排本图席位。");
            }
        }

        void DrawDraft() => matchView.ShowDraft(map, draft, difficulty, RandomPick ? Array.Empty<string>() : MatchDraft.EligibleSeats(map, hero),
            OpenDraft, option => { difficulty = option; DrawDraft(); }, () => _ = OpenMatchAsync(), ReturnFromMatch, skin,
            (slot, id) => { DesktopOptions.ChooseSummoner(slot, id); DrawDraft(); });

        async Task OpenMatchAsync()
        {
            if (working || match != null || draft == null) return;
            SetWorking(true);
            matchView.ShowLoadingRoster(draft, skin);
            matchView.Loading("正在载入 " + map.Name, .12f);
            await Task.Yield();
            try
            {
                try { world = await TrainingWorld.LoadAsync(view, map, hero, skin, true); }
                catch (InvalidDataException error) when (skin != null &&
                    error.Message.StartsWith(skin.SourceFile, StringComparison.Ordinal))
                {
                    AddNote(PackSeverity.Warning, error.Message + "，已使用默认皮肤。");
                    skin = null;
                    world = await TrainingWorld.LoadAsync(view, map, hero, null, true);
                }
                matchView.Loading("正在生成寻路", .58f);
                await Task.Yield();
                var nav = new MatchNavigation(world);
                if (!await nav.WarmEdgesAsync() || !this) return;
                Vector2 first = TrainingWorld.PackPoint(map.TeamASpawn);
                Vector2 last = TrainingWorld.PackPoint(map.TeamBSpawn);
                if (!nav.CanReach(first, last))
                    throw new InvalidDataException(map.SourceFile + " — 两队出生点之间无法通行。");
                foreach (var camp in map.Match.Camps)
                    if (!nav.CanReach(first, TrainingWorld.PackPoint(camp.Position)) || camp.Members.Any(member =>
                        !nav.CanReach(first, TrainingWorld.PackPoint(member.Position))))
                        AddNote(PackSeverity.Warning, map.SourceFile + " — 营地 " + camp.Id + " 有位置无法到达。");

                matchView.Loading("正在准备两队", .86f);
                await Task.Yield();
                var lineup = draft.TeamA.Concat(draft.TeamB)
                    .Select(pick => new MatchPlayerSelection(pick.Team, pick.Seat.Id, pick.Hero,
                        pick.IsPlayer ? skin : null, pick.IsPlayer)).ToArray();
                match = new MatchSession(map, catalog.Current.Shop, lineup, difficulty,
                    world.MoveActor, nav.Next, world.ClearSight, message => Debug.LogWarning("[StarPlan] " + message), mode: activeMode);
                match.EquipSummoners(DesktopOptions.SummonerAt(0), DesktopOptions.SummonerAt(1));
                trial = new BattleTrial(world, match, sceneAudio, view);
                matchView.Loading("正在准备兵线和野怪模型", .93f);
                await trial.PreloadMatchModelsAsync();
                matchView.Loading("正在预热技能和声音", .97f);
                await Task.WhenAll(trial.PrewarmEffectsAsync(), trial.PrewarmSoundsAsync(catalog.Current.Shop));
                readouts = new BattleReadouts(matchView.Marks, view, lobby.UiFont, world, trial);
                orders.Clear();
                move = Vector2.zero;
                ResetCameraInput();
                matchView.Loading("载入完成", 1f);
                await Task.Yield();
                matchView.StartBattle(match, world, FocusFromMinimap,
                    point => { if (CanIssueCommands()) { match.CancelTravel(); orders.Ground(point); } });
                sceneAudio.BeginBattleMusic(map.Match.Wave != null, map.MusicPath);
                for (int seconds = 3; seconds > 0; seconds--)
                {
                    matchView.ShowCountdown(seconds);
                    await WaitForCountdown(1);
                    if (!this) return;
                }
                matchView.ShowCountdown(0);
                if (match.HasSpawnedWave) sceneAudio.PlayFirstWaveMusic();
                _ = HideStartCueAsync(match);
                Debug.Log($"[StarPlan] Match started, map={map.Id}, seats={lineup.Length}, difficulty={difficulty}");
            }
            catch (Exception error)
            {
                match = null;
                if (world != null) DisposeTrial();
                ReturnFromMatch();
                ShowProblem(error, error is InvalidDataException ? error.Message : "无法载入对局。");
            }
            finally { if (this) SetWorking(false); }
        }

        async Task WaitForCountdown(float seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (this && Time.realtimeSinceStartupAsDouble < until) await Task.Yield();
        }

        async Task HideStartCueAsync(MatchSession started)
        {
            await WaitForCountdown(.65f);
            if (this && match == started) matchView.HideCountdown();
        }

        bool CanIssueCommands() => match != null && !working && !matchView.EscapeOpen &&
            !matchView.ScoreOpen && !matchView.DeathRecapOpen && !matchShop.IsOpen;

        void UpdateMatch()
        {
            matchView.Tick();
            RefreshWardHud();
            if (matchView.HandleSettingsCapture()) return;
            if (DesktopOptions.Pressed(GameplayBinding.Menu))
            {
                if (matchView.CloseDeathRecap()) return;
                if (CancelWardPlacement()) return;
                CancelPendingCast();
                matchCameraEdge.Stop();
                if (matchShop.IsOpen) matchShop.Close();
                else if (matchView.EscapeOpen) matchView.CloseMenu();
                else if (matchView.StatsOpen) matchView.HideStats();
                else
                {
                    orders.Clear();
                    move = Vector2.zero;
                    matchView.OpenMenu();
                }
                return;
            }

            matchView.ShowScore(Input.GetKey(KeyCode.Tab) && !matchView.EscapeOpen &&
                !matchView.DeathRecapOpen && !matchShop.IsOpen);
            if (matchView.EscapeOpen || matchView.ScoreOpen || matchView.DeathRecapOpen)
            {
                CancelWardPlacement();
                CancelPendingCast();
                matchCameraEdge.Stop();
                return;
            }
            if (DesktopOptions.Pressed(GameplayBinding.Shop) && !matchShop.Searching)
            {
                ToggleMatchShop();
                return;
            }
            if (matchShop.IsOpen)
            {
                matchCameraEdge.Stop();
                return;
            }

            UpdateBattleCamera(matchView.MinimapDragging);
            if (DesktopOptions.Pressed(GameplayBinding.Stats)) matchView.ToggleStats();
            move = world.ScreenToGround(new Vector2(
                Direction(KeyCode.RightArrow) - Direction(KeyCode.LeftArrow),
                Direction(KeyCode.UpArrow) - Direction(KeyCode.DownArrow)));
            bool pointerOnUi = EventSystem.current && EventSystem.current.IsPointerOverGameObject();
            if (!pointerOnUi && Input.mouseScrollDelta.y != 0) world.Zoom(Input.mouseScrollDelta.y);
            if (move.sqrMagnitude > .0001f || !pointerOnUi && Input.GetMouseButtonDown(1)) match.CancelTravel();
            if (DesktopOptions.Pressed(GameplayBinding.Recall))
            {
                CancelPendingCast();
                CancelWardPlacement();
                if (match.BeginRecall())
                {
                    orders.Clear();
                    move = Vector2.zero;
                    rightGesture = false;
                }
            }
            if (UpdateWardInput(pointerOnUi)) return;
            if (!UpdateAbilities(match.Battle, match.Player.Actor, pointerOnUi)) HandleRightButton(pointerOnUi);
        }

        void StepMatch()
        {
            var player = match.Player.Actor;
            bool wasAlive = player.Alive;
            string summonerResult = match.ApplySummoner(world.IsStandable);
            if (summonerResult != null) matchView.ShowSummonerFeedback(summonerResult);
            match.Battle.QueueMove(player, CanIssueCommands() && !match.Traveling ?
                orders.Movement(trial, move, match.NextPath) : Vector2.zero);
            int level = match.Player.Level;
            bool hadWave = match.HasSpawnedWave;
            match.Step();
            if (!hadWave && match.HasSpawnedWave && match.Result == BattleResult.None)
                sceneAudio.PlayFirstWaveMusic();
            if (match.Result == BattleResult.None) sceneAudio.SetTeamFight(match.TeamFight);
            deathView.SetDead(!player.Alive);
            if (match.AdvanceTravel(world.IsStandable))
            {
                RefollowCamera();
                trial.PlayAt("respawn", player);
            }
            if (match.Player.Level > level) trial.PlayAt("level_up", player);
            matchView.CollectEvents();
            if (wasAlive != player.Alive) matchView.Tick(true);
            trial.SyncPresentation();
            readouts.Collect();
            if (matchShop.IsOpen) matchShop.RefreshGold();
            if (match.Result != BattleResult.None) FinishMatch();
        }

        void ToggleMatchShop()
        {
            if (matchShop.IsOpen) { matchShop.Close(); return; }
            if (!CanIssueCommands()) return;
            CancelPendingCast();
            CancelWardPlacement();
            matchCameraEdge.Stop();
            matchView.HideStats();
            orders.Clear();
            move = Vector2.zero;
            matchShop.Open(catalog.Current.Shop, match.Player.Hero, match.Player.Inventory);
        }

        void BuyMatchItem(ShopItem item)
        {
            if (match == null || !matchShop.IsOpen) return;
            bool bought = match.TryBuy(match.Player, item.Key, out string reason);
            if (bought) StarAudio.PlayEffect("purchase");
            matchShop.Refresh();
            matchShop.ShowResult(bought ? "已购入 " + item.Name : reason, !bought);
        }

        void SellMatchItem(int slot)
        {
            if (match == null || !matchShop.IsOpen) return;
            bool sold = match.TrySell(match.Player, slot, out string reason);
            matchShop.Refresh();
            matchShop.ShowResult(sold ? "已卖出一件" : reason, !sold);
        }

        void LevelSkill(string slot)
        {
            if (match != null && match.TryLevelSkill(match.Player, slot)) matchView.Tick(true);
        }

        void Surrender()
        {
            if (match == null) return;
            match.Surrender();
            FinishMatch();
        }

        void FinishMatch()
        {
            var result = match;
            if (result == null) return;
            match = null;
            sceneAudio.StopMusic();
            matchView.CloseDeathRecap();
            matchShop.Close();
            matchView.ShowResult(result, ReturnFromMatch);
            DisposeTrial();
            Debug.Log($"[StarPlan] Match finished, result={result.Result}, winner={result.WinningTeam}");
        }

        void ReturnFromMatch()
        {
            _ = sceneAudio.SetSelectionMusic(); // 结算后回到选人大厅
            matchView.CloseDeathRecap();
            matchView.Hide();
            draft = null;
            lobby.Back();
            ShowCatalog(catalog.Current);
        }
    }
}

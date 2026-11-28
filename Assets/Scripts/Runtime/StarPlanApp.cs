using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp : MonoBehaviour
    {
        static readonly KeyCode[] SkillKeys = { KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.R };
        static readonly string[] SkillSlots = { "Q", "W", "E", "R" };
        readonly List<PackDiagnostic> notes = new List<PackDiagnostic>();
        readonly TrialOrders orders = new TrialOrders();
        readonly HeroPortraits portraits = new HeroPortraits();
        StepOneLobby lobby;
        TrialShopView shop;
        BattleReadouts readouts;
        PackCatalog catalog;
        Camera view;
        StarAudio sceneAudio;
        TrainingWorld world;
        BattleTrial trial;
        HeroPack hero;
        SkinPack skin;
        MapPack map;
        DummySettings dummy = new DummySettings(1400, 0, 0);
        string desktopPreference;
        bool working;
        Vector2 move;

        void Awake()
        {
            Time.fixedDeltaTime = TrainingWorld.Step;


            var cameraObject = new GameObject("View camera", typeof(Camera), typeof(AudioListener), typeof(StarMasterOutput));
            cameraObject.transform.SetParent(transform, false);
            view = cameraObject.GetComponent<Camera>();
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = StarTheme.Space;

            lobby = new StepOneLobby(transform, ReadCurrent, PickFolder, PickZip, Enter, Leave,
                RereadTrial, SetDummy, ToggleShop, AddNote, ReturnToMain, portraits);
            shop = new TrialShopView(lobby.TrainingRoot, lobby.UiFont, () => shop.Close(),
                AddTrialGold, BuyTrialItem, SellTrialItem);
            InitializeMatch();
            string applicationDirectory = DesktopDiagnostics.ApplicationDirectory;
            string storageDirectory = Application.isEditor
                ? Directory.GetParent(applicationDirectory)?.FullName ?? applicationDirectory
                : applicationDirectory;
            string state = Path.Combine(storageDirectory, ".starplan-data");
            catalog = new PackCatalog(Path.Combine(state, "assets"),
                Path.Combine(Application.streamingAssetsPath, "default-packs"));
            notes.AddRange(catalog.BuiltInMapNotes);
            foreach (var diagnostic in catalog.BuiltInMapNotes) Debug.LogWarning("[StarPlan] " + diagnostic);
            desktopPreference = Path.Combine(state, "source.txt");
            DesktopOptions.Load(Path.Combine(state, "desktop-settings.json"));
            sceneAudio = StarAudio.Create(transform);
            _ = sceneAudio.SetMusic(false);
            InitializeMainMenu(state);
            lobby.ApplyLayout(catalog.Current.Layout);
            ShowCatalog(catalog.Current);
            ShowCounts(catalog.Current, 0);
            RefreshMainMenu(catalog.Current);
        }

        void Start()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--packs");
            if (index >= 0 && index + 1 < args.Length)
            {
                lobby.PathText = args[index + 1];
                ReadCurrent();
                return;
            }

            try
            {
                if (File.Exists(desktopPreference))
                {
                    string previous = File.ReadAllText(desktopPreference).Trim();
                    if (Directory.Exists(previous) || File.Exists(previous)) lobby.PathText = previous;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AddNote(PackSeverity.Warning, "无法读取上次打开的包。");
                Debug.LogWarning($"[StarPlan] {error}");
            }
            if (string.IsNullOrWhiteSpace(lobby.PathText))
            {
                string besideProgram = DesktopDiagnostics.ApplicationDirectory;
                string bundledPacks = Path.Combine(besideProgram, "packs");
                if (Directory.Exists(bundledPacks)) lobby.PathText = bundledPacks;
                else if (Directory.Exists(Path.Combine(besideProgram, "chars")) ||
                         Directory.Exists(Path.Combine(besideProgram, "map")) ||
                         Directory.Exists(Path.Combine(besideProgram, "modes")))
                    lobby.PathText = besideProgram;
            }
            if (!string.IsNullOrWhiteSpace(lobby.PathText)) ReadCurrent();
        }

        void ReadCurrent() => _ = ReadDesktop(null);
        void PickFolder() => _ = ReadDesktop(WindowsPackagePicker.ChooseFolderAsync);
        void PickZip() => _ = ReadDesktop(WindowsPackagePicker.ChooseZipAsync);

        async Task ReadDesktop(Func<Task<string>> picker)
        {
            if (working) return;
            SetWorking(true);
            try
            {
                string path = picker == null ? lobby.PathText.Trim() : await picker();
                if (string.IsNullOrEmpty(path))
                {
                    if (picker == null) lobby.SetStatus("请输入路径或选择一个包。");
                    return;
                }

                lobby.PathText = path;
                PackRefreshResult result = await Task.Run(() => catalog.Refresh(path));
                Apply(result);
                if (result.SourceAvailable)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(desktopPreference));
                        File.WriteAllText(desktopPreference, path);
                    }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    {
                        AddNote(PackSeverity.Warning, "无法记住此包路径。");
                        Debug.LogWarning($"[StarPlan] {error}");
                    }
                }
            }
            catch (Exception error) { ShowProblem(error, "无法读取所选的包。"); }
            finally { SetWorking(false); }
        }

        void Apply(PackRefreshResult result)
        {
            if (result.SourceAvailable)
            {
                portraits.Forget();
                sceneAudio.InvalidatePaths();
            }
            if (activeMode != null && result.SourceAvailable)
            {
                activeMode = Matching(result.Snapshot.Modes, activeMode);
                lobby.SetMode(activeMode?.Name ?? "竞技场", RandomPick);
            }
            ShowCatalog(result.Snapshot);
            string summary = ShowCounts(result.Snapshot, result.Failed);
            if (!result.SourceAvailable) lobby.SetStatus("读取失败，请查看读取结果。");
            notes.Clear();
            foreach (var diagnostic in result.Diagnostics)
            {
                notes.Add(diagnostic);
                Debug.Log("[StarPlan] " + diagnostic);
            }
            if (notes.Count == 0)
                notes.Add(new PackDiagnostic(result.SourceAvailable ? PackSeverity.Info : PackSeverity.Error,
                    "", 0, result.SourceAvailable ? "读取完成。" : "无法访问包源。"));
            lobby.ShowLog(notes);
            if (result.SourceAvailable) lobby.ApplyLayout(result.Snapshot.Layout);
            else if (mainMenu.PackagePanelOpen) mainMenu.SetSource(lobby.PathText);
            RefreshMainMenu(result.Snapshot, result.SourceAvailable);
            Debug.Log("[StarPlan] " + summary);
        }

        string ShowCounts(PackSnapshot snapshot, int failed)
        {
            string summary = $"人物 {snapshot.Heroes.Count} · 地图 {snapshot.Maps.Count} · 装备 {snapshot.Shop.Count} · 失败 {failed}";
            lobby.SetSummary(summary);
            readSummary = $"人物 {snapshot.Heroes.Count} · 地图 {snapshot.Maps.Count} · 模式 {snapshot.Modes.Count} · 失败 {failed}";
            return summary;
        }

        void ShowCatalog(PackSnapshot snapshot)
        {
            hero = Matching(snapshot.Heroes, hero);
            skin = hero?.Skins.FirstOrDefault(item => item.Id == skin?.Id);
            IReadOnlyList<MapPack> available = activeMode == null ? snapshot.Maps :
                snapshot.Maps.Where(item => item.Match != null && activeMode.CanUseMap(item)).ToArray();
            map = Matching(available, map) ?? available.FirstOrDefault();
            lobby.ShowCatalog(snapshot.Heroes, available, hero, skin, map,
                item =>
                {
                    if (working) return;
                    if (hero != item) skin = null;
                    hero = item;
                    ShowCatalog(catalog.Current);
                },
                item =>
                {
                    if (working) return;
                    skin = item;
                    ShowCatalog(catalog.Current);
                },
                item =>
                {
                    if (working) return;
                    map = item;
                    ShowCatalog(catalog.Current);
                });
        }
        static T Matching<T>(IReadOnlyList<T> items, T previous) where T : ContentPack
        {
            return previous == null ? null : items.FirstOrDefault(x =>
                string.Equals(x.Id, previous.Id, StringComparison.OrdinalIgnoreCase));
        }

        void Enter()
        {
            if (map?.Match != null) OpenDraft();
            else _ = EnterAsync();
        }

        async Task EnterAsync()
        {
            if (working || world != null || hero == null || map == null) return;
            SetWorking(true);
            try
            {
                await OpenTrialAsync();
            }
            catch (Exception error)
            {
                ShowProblem(error, error is InvalidDataException ? error.Message : "无法载入试走场景。");
            }
            finally { SetWorking(false); }
        }

        async Task OpenTrialAsync(ShopInventory inventory = null)
        {
            var selectedHero = hero;
            var selectedMap = map;
            var selectedSkin = skin;
            string skinIssue = "";
            try
            {
                world = await TrainingWorld.LoadAsync(view, selectedMap, selectedHero, selectedSkin);
            }
            catch (InvalidDataException error) when (selectedSkin != null &&
                error.Message.StartsWith(selectedSkin.SourceFile, StringComparison.Ordinal))
            {
                skinIssue = error.Message + "，已使用默认皮肤。";
                Debug.LogWarning($"[StarPlan] {error}");
                selectedSkin = skin = null;
                ShowCatalog(catalog.Current);
                world = await TrainingWorld.LoadAsync(view, selectedMap, selectedHero);
            }

            try
            {
                trial = new BattleTrial(world, selectedHero, selectedSkin, selectedMap, dummy,
                    inventory ?? new ShopInventory(catalog.Current.Shop, selectedHero.Id), sceneAudio, view);
                await Task.WhenAll(trial.PrewarmEffectsAsync(), trial.PrewarmSoundsAsync(catalog.Current.Shop));
                readouts = new BattleReadouts(lobby.BattleMarks, view, lobby.UiFont, world, trial);
                orders.Clear();
            }
            catch
            {
                world.Dispose();
                world = null;
                throw;
            }
            _ = sceneAudio.SetMusic(true, selectedMap.MusicPath);
            lobby.ShowTraining(selectedHero.Name, selectedMap.Name);
            lobby.ShowDummySettings(dummy);
            lobby.SetBattleMessage(skinIssue, skinIssue.Length != 0);
            UpdateBattleSummary();
            Debug.Log($"[StarPlan] Trial started, hero={selectedHero.Id}, map={selectedMap.Id}, spawn={world.Position}");
        }

        void ToggleShop()
        {
            if (working || trial == null) return;
            if (shop.IsOpen) { shop.Close(); return; }
            orders.Clear();
            move = Vector2.zero;
            shop.Open(catalog.Current.Shop, hero, trial.Inventory);
        }

        void AddTrialGold()
        {
            if (working || trial == null || !shop.IsOpen) return;
            trial.Inventory.AddGold(10000);
            shop.Refresh();
            shop.ShowResult("已加 10000 金币");
        }

        void BuyTrialItem(ShopItem item)
        {
            if (working || trial == null || !shop.IsOpen) return;
            bool bought = trial.Inventory.TryBuy(item.Key, out string reason);
            if (bought)
            {
                trial.InstallInventory();
                StarAudio.PlayEffect("purchase");
            }
            shop.Refresh();
            shop.ShowResult(bought ? "已购入 " + item.Name : reason, !bought);
        }

        void SellTrialItem(int slot)
        {
            if (working || trial == null || !shop.IsOpen) return;
            bool sold = trial.Inventory.TrySell(slot, out string reason);
            if (sold) trial.InstallInventory();
            shop.Refresh();
            shop.ShowResult(sold ? "已卖出一件" : reason, !sold);
        }

        void SetDummy(DummySettings settings)
        {
            if (working || trial == null) return;
            dummy = settings;
            trial.ConfigureDummy(settings);
            lobby.SetBattleMessage("已配置木桩。");
            UpdateBattleSummary();
        }

        void RereadTrial() => _ = RereadTrialAsync();

        async Task RereadTrialAsync()
        {
            if (working || trial == null) return;
            shop.Close();
            SetWorking(true);
            try
            {
                string path = lobby.PathText.Trim();
                if (string.IsNullOrEmpty(path))
                {
                    lobby.SetBattleMessage("需要先选一个包根目录。", true);
                    return;
                }
                var activeHero = hero;
                PackRefreshResult result = await Task.Run(() => catalog.RefreshHero(path, activeHero));
                var replacement = result.Snapshot.Heroes.FirstOrDefault(item =>
                    string.Equals(item.SourceFile, activeHero.SourceFile, StringComparison.OrdinalIgnoreCase));
                var issue = result.Diagnostics.FirstOrDefault(item => item.Severity == PackSeverity.Error);
                if (!result.SourceAvailable || replacement == null || result.Failed != 0)
                {
                    lobby.SetBattleMessage(issue?.ToString() ?? "重读失败，继续使用当前人物。", true);
                    return;
                }
                var inventory = string.Equals(replacement.Id, activeHero.Id, StringComparison.OrdinalIgnoreCase)
                    ? trial.Inventory : null;
                inventory?.Rebind(result.Snapshot.Shop);
                portraits.Forget(activeHero);
                sceneAudio.InvalidatePaths();
                hero = replacement;
                skin = hero.Skins.FirstOrDefault(item => item.Id == skin?.Id);
                DisposeTrial();
                await OpenTrialAsync(inventory);
                lobby.SetBattleMessage("已重读当前人物，回到出生点。");
                Debug.Log($"[StarPlan] Trial package reloaded, hero={hero.Id}, spawn={world.Position}");
            }
            catch (Exception error)
            {
                if (world == null) lobby.Back();
                ShowProblem(error, error is InvalidDataException ? error.Message : "无法重读试走人物。");
            }
            finally { SetWorking(false); }
        }

        void Leave()
        {
            if (working || world == null) return;
            Debug.Log($"[StarPlan] Trial ended, position={world.Position}");
            _ = sceneAudio.SetMusic(false);
            DisposeTrial();
            lobby.Back();
            ShowCatalog(catalog.Current);
        }

        void DisposeTrial()
        {
            shop.Close();
            matchShop?.Close();
            readouts?.Dispose();
            readouts = null;
            trial?.Dispose();
            trial = null;
            world.Dispose();
            world = null;
            move = Vector2.zero;
            orders.Clear();
        }

        void RestoreLayout() => lobby.ApplyLayout(null);

        void Update()
        {
            if (working) return;
            if (match != null) { UpdateMatch(); return; }
            if (matchView.IsDraft)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) ReturnFromMatch();
                return;
            }
            if (trial == null)
            {
                if (HandleOuterMenu()) return;
                lobby.SyncScreen();
                if (Input.GetKeyDown(KeyCode.Escape) && !lobby.CloseResults()) ReturnToMain();
                if (Input.GetKeyDown(KeyCode.F8)) RestoreLayout();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (shop.IsOpen) shop.Close();
                else Leave();
                return;
            }
            if (Input.GetKeyDown(KeyCode.F5)) { RereadTrial(); return; }
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected && selected.GetComponent<InputField>() is InputField text && text.isFocused)
            {
                move = Vector2.zero;
                return;
            }
            if (Input.GetKeyDown(KeyCode.B)) { ToggleShop(); return; }
            if (shop.IsOpen) return;

            move = world.ScreenToGround(new Vector2(
                Direction(KeyCode.RightArrow) - Direction(KeyCode.LeftArrow),
                Direction(KeyCode.UpArrow) - Direction(KeyCode.DownArrow)));
            bool pointerOnUi = EventSystem.current && EventSystem.current.IsPointerOverGameObject();
            if (!pointerOnUi && Input.mouseScrollDelta.y != 0) world.Zoom(Input.mouseScrollDelta.y);
            bool command = !pointerOnUi && Input.GetMouseButtonDown(1);
            int itemSlot = PressedItemSlot();
            if (!command && itemSlot == 0 && !SkillKeys.Any(Input.GetKeyDown)) return;
            Vector2 point = AimPoint(out bool hasGround);
            Vector2 pointer = Input.mousePosition;
            if (command) IssueWorldOrder(pointer, point, hasGround);
            var target = trial.PickTarget(view, pointer, point, false);
            for (int i = 0; i < SkillKeys.Length; i++)
                if (Input.GetKeyDown(SkillKeys[i])) trial.Session.QueueSkill(trial.Player, SkillSlots[i], point, target);
            if (itemSlot != 0) trial.Session.QueueItem(trial.Player, itemSlot, point, target);
        }

        void IssueWorldOrder(Vector2 pointer, Vector2 point, bool hasGround)
        {
            var enemy = trial.PickTarget(view, pointer, point, true);
            if (enemy != null && trial.Session.CanAttackTarget(trial.Player, enemy)) orders.Enemy(enemy);
            else if (hasGround) orders.Ground(point);
        }

        static int PressedItemSlot()
        {
            for (int i = 0; i < 6; i++)
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i)) ||
                    Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad1 + i)))
                    return i + 1;
            return 0;
        }

        Vector2 AimPoint(out bool hasGround)
        {
            var plane = new Plane(Vector3.up, world.Position);
            var ray = view.ScreenPointToRay(Input.mousePosition);
            hasGround = plane.Raycast(ray, out float distance);
            return hasGround
                ? TrainingWorld.PackPoint(ray.GetPoint(distance))
                : trial.Player.Position + trial.Player.Facing * 100f;
        }

        static int Direction(KeyCode key) => Input.GetKey(key) ? 1 : 0;

        void FixedUpdate()
        {
            if (trial == null || working) return;
            if (match != null) { StepMatch(); return; }
            if (trial.Step(shop.IsOpen ? Vector2.zero : orders.Movement(trial, move))) shop.Refresh();
            readouts.Collect();
            UpdateBattleSummary();
            BattleResult result = trial.Session.Result;
            if (result == BattleResult.None) return;
            string message = result == BattleResult.Draw ? "平局" :
                trial.Session.WinningTeam == trial.Player.Team ? "胜利" : "失败";
            Leave();
            lobby.SetStatus(message);
        }

        void UpdateBattleSummary()
        {
            var player = trial.Player;
            var target = trial.Dummy;
            lobby.RenderTrialSkills(player);
            lobby.SetBattleSummary($"人物 {player.Health:0}/{player.MaxHealth:0}　木桩 {target.Health:0}/{target.MaxHealth:0}　金币 {trial.Inventory.Gold}");
        }

        void LateUpdate()
        {
            world?.Render();
            if (match != null) matchView.TrackCamera(view, world);
            trial?.Render(orders.Target, view);
            readouts?.Render();
        }

        void OnDestroy()
        {
            if (world != null) DisposeTrial();
            codex?.Dispose();
            mainMenu?.Dispose();
            lobby?.Dispose();
            matchView?.Dispose();
            portraits.Dispose();
        }

        void SetWorking(bool value)
        {
            working = value;
            lobby.SetBusy(value);
            mainMenu?.SetBusy(value);
        }

        void AddNote(PackSeverity severity, string note) => AddNote(new PackDiagnostic(severity, "", 0, note));

        void AddNote(PackDiagnostic diagnostic)
        {
            notes.Add(diagnostic);
            lobby.ShowLog(notes);
            mainMenu?.ShowLog(notes, readSummary);
            Debug.Log("[StarPlan] " + diagnostic);
        }

        void ShowProblem(Exception error, string message)
        {
            lobby.SetStatus("操作未完成，请查看读取结果。");
            AddNote(PackSeverity.Error, message);
            Debug.LogWarning($"[StarPlan] {error}");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartApp()
        {
            if (!PackCheckCommand.Requested)
                new GameObject("Star Plan").AddComponent<StarPlanApp>();
        }
    }
}

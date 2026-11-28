using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        StarMainMenu mainMenu;
        StarCodexView codex;
        ModePack activeMode;
        StarBackgroundChoice menuBackground;
        string backgroundPreference;
        string packCheckCache;
        string readSummary = "";

        bool RandomPick => activeMode?.Pick == ModePick.Random;

        void InitializeMainMenu(string storage)
        {
            backgroundPreference = Path.Combine(storage, "mainmenu-background.txt");
            menuBackground = StarBackgroundChoice.Load(backgroundPreference);
            packCheckCache = Path.Combine(storage, "checks");
            mainMenu = new StarMainMenu(transform, OpenMode, OpenHeroes, OpenMaps, PickMenuBackground,
                () => ApplyMenuBackground(null, null), ReadFromMainMenu, PickFolder, PickZip,
                path => _ = CheckPackAsync(path.Trim()), SaveDesktopSettings);
            lobby.BindBackground(mainMenu.Background);
            codex = new StarCodexView(transform, ReturnToMain, ChangeMenuBackground, portraits);
            ReturnToMain();
        }

        void SaveDesktopSettings(DesktopSettings value)
        {
            if (DesktopOptions.Save(value)) return;
            AddNote(PackSeverity.Warning, "无法保存本机设置。");
        }

        void ReadFromMainMenu(string path)
        {
            if (working) return;
            lobby.PathText = path;
            ReadCurrent();
        }

        async Task CheckPackAsync(string path)
        {
            if (working) return;
            SetWorking(true);
            mainMenu.ShowPackCheck(null);
            try
            {
                var checker = new PackChecker(packCheckCache);
                mainMenu.ShowPackCheck(await Task.Run(() => checker.Check(path)));
            }
            catch (Exception error)
            {
                Debug.LogWarning("[StarPlan] 检查包失败：" + error);
                mainMenu.ShowPackCheck(new PackCheckResult(0, new[]
                {
                    new PackDiagnostic(PackSeverity.Error, "包路径", 1, "无法完成检查，请查看本机日志。")
                }));
            }
            finally { SetWorking(false); }
        }

        void RefreshMainMenu(PackSnapshot latest, bool readSucceeded = false)
        {
            mainMenu.SetSource(lobby.PathText);
            mainMenu.ShowModes(latest.Modes);
            mainMenu.ShowLog(notes, readSummary);
            RefreshMenuBackground(latest, readSucceeded);
        }

        void RefreshMenuBackground(PackSnapshot latest, bool readSucceeded)
        {
            bool resolved = menuBackground.TryResolve(latest, out var character, out var variant);
            if (readSucceeded && !resolved && !string.IsNullOrEmpty(menuBackground.HeroId))
                RememberMenuBackground(null, null);
            mainMenu.SetBackground(resolved ? character : null, resolved ? variant : null);
        }

        void OpenMode(ModePack mode)
        {
            if (working) return;
            activeMode = mode;
            map = Matching(catalog.Current.Maps, map);
            codex.Hide();
            mainMenu.Show(false);
            lobby.SetMode(mode?.Name ?? "竞技场", RandomPick);
            lobby.Back();
            ShowCatalog(catalog.Current);
        }

        void OpenHeroes()
        {
            if (working) return;
            mainMenu.Show(false);
            codex.ShowHeroes(catalog.Current, selected: hero);
        }

        void OpenMaps()
        {
            if (working) return;
            mainMenu.Show(false);
            codex.ShowMaps(catalog.Current, map);
        }

        void PickMenuBackground()
        {
            if (working) return;
            menuBackground.TryResolve(catalog.Current, out var character, out var variant);
            mainMenu.Show(false);
            codex.ShowHeroes(catalog.Current, true, character, variant);
        }

        void ChangeMenuBackground(HeroPack character, SkinPack variant)
        {
            ApplyMenuBackground(character, variant);
            ReturnToMain();
        }

        void ApplyMenuBackground(HeroPack character, SkinPack variant)
        {
            RememberMenuBackground(character, variant);
            mainMenu.SetBackground(character, variant);
        }

        void RememberMenuBackground(HeroPack character, SkinPack variant)
        {
            menuBackground = StarBackgroundChoice.From(character, variant);
            try { StarBackgroundChoice.Save(backgroundPreference, character, variant); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                AddNote(PackSeverity.Warning, "无法保存主菜单背景到本机。");
            }
        }

        void ReturnToMain()
        {
            if (working) return;
            codex?.Hide();
            lobby.HideHome();
            activeMode = null;
            mainMenu.Show(true);
            mainMenu.SetSource(lobby.PathText);
        }

        bool HandleOuterMenu()
        {
            if (codex.IsOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) ReturnToMain();
                return true;
            }
            if (!mainMenu.Visible) return false;
            if (Input.GetKeyDown(KeyCode.Escape)) mainMenu.CloseModal();
            return true;
        }
    }
}

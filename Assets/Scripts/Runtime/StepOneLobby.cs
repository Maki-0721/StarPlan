using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class StepOneLobby
    {
        static readonly Color Glass = Color.Lerp(StarTheme.Panel, StarTheme.SolidPanel, .36f);

        readonly LobbyView home;
        readonly RectTransform training;
        readonly RectTransform battleMarks;
        readonly Text trainingCaption;
        readonly Text battleSummary;
        readonly Text battleMessage;
        readonly SkillBadges trialSkills;
        readonly Button reload;
        readonly Button dummyApply;
        readonly Button openShop;
        readonly Text shopCaption;
        readonly InputField dummyHealth;
        readonly InputField dummyArmor;
        readonly InputField dummyResistance;
        readonly Font font;
        internal RectTransform TrainingRoot => training;
        internal RectTransform BattleMarks => battleMarks;
        internal Font UiFont => font;

        internal StepOneLobby(Transform parent, Action readSource, Action chooseFolder,
            Action chooseZip, Action enter, Action goBack, Action reread, Action<DummySettings> configure,
            Action shop, Action<PackDiagnostic> layoutWarning, Action mainMenu, HeroPortraits portraits)
        {
            var canvas = new GameObject("Step One UI", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(parent, false);
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;

            if (!EventSystem.current)
                new GameObject("Input events", typeof(EventSystem), typeof(StandaloneInputModule)).transform.SetParent(parent, false);

            font = StarTheme.BodyFont;
            if (!font) throw new InvalidOperationException("Noto Sans SC Regular was not bundled.");
            var root = canvas.GetComponent<RectTransform>();
            home = new LobbyView(parent, font, readSource, chooseFolder, chooseZip, enter, mainMenu);
            home.BindPortraits(portraits);
            home.LayoutWarning += layoutWarning;
            training = Box(root, "Movement UI", 0, 0, 1, 1);
            battleMarks = Box(training, "Battle readouts", 0, 0, 1, 1);
            var captionBox = Box(training, "Movement information", .023f, .90f, .309f, .974f);
            StarTheme.PanelImage(captionBox, Glass).raycastTarget = true;
            var emblem = Box(captionBox, "Trial star", .050f, .52f, .050f, .52f);
            emblem.sizeDelta = new Vector2(20, 20);
            StarTheme.Star(emblem);
            trainingCaption = Label(captionBox, "", 20, TextAnchor.MiddleLeft, .092f, .47f, .97f, .94f);
            trainingCaption.font = StarTheme.TitleFont;
            trainingCaption.color = StarTheme.Title;
            trainingCaption.resizeTextForBestFit = true;
            trainingCaption.resizeTextMinSize = 12;
            trainingCaption.resizeTextMaxSize = 20;
            var hint = Label(captionBox, "右键移动／追打 · QWER · 1–6 装备", 14, TextAnchor.MiddleLeft,
                .092f, .07f, .97f, .46f);
            hint.color = StarTheme.Muted;
            hint.resizeTextForBestFit = true;
            hint.resizeTextMinSize = 9;
            hint.resizeTextMaxSize = 14;
            MakeButton(training, "回大厅", .80f, .907f, .969f, .967f, goBack);
            var panel = Box(training, "Trial controls", .023f, .025f, .969f, .188f);
            StarTheme.PanelImage(panel, Glass).raycastTarget = true;
            StarTheme.Corners(panel);
            var skillTray = Box(training, "Trial skills", .50f, .239f, .50f, .239f);
            trialSkills = new SkillBadges(skillTray, 49, true);
            battleSummary = Label(panel, "", 19, TextAnchor.MiddleLeft, .029f, .65f, .976f, .96f);
            battleSummary.color = StarTheme.Title;
            battleMessage = Label(panel, "", 15, TextAnchor.MiddleLeft, .029f, .04f, .976f, .25f);
            dummyHealth = DummyInput(panel, "木桩血量", .016f, .171f);
            dummyArmor = DummyInput(panel, "护甲", .194f, .308f);
            dummyResistance = DummyInput(panel, "法抗", .326f, .439f);
            dummyApply = MakeButton(panel, "应用", .461f, .29f, .544f, .62f, () =>
            {
                if (!TryFloat(dummyHealth.text, out float health) || health <= 0 ||
                    !TryFloat(dummyArmor.text, out float armor) || !TryFloat(dummyResistance.text, out float resist))
                {
                    SetBattleMessage("血量须大于 0，护甲和法抗须为数字。", true);
                    return;
                }
                configure(new DummySettings(health, armor, resist));
            }, primary: true);
            openShop = MakeButton(panel, "商店", .567f, .29f, .733f, .62f, shop, sound: null);
            shopCaption = openShop.GetComponentInChildren<Text>();
            reload = MakeButton(panel, "重新读取（F5）", .765f, .29f, .983f, .62f, reread);
            training.gameObject.SetActive(false);
        }

        static bool TryFloat(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsNaN(value) && !float.IsInfinity(value);

        internal string PathText { get => home.PathText; set => home.PathText = value; }

        internal void SetBusy(bool value)
        {
            home.SetBusy(value);
            reload.interactable = !value;
            dummyApply.interactable = !value;
            openShop.interactable = !value;
        }

        internal void SetSummary(string value) => home.SetSummary(value);
        internal void SetStatus(string value) => home.SetStatus(value);
        internal void ApplyLayout(LayoutPack layout) => home.ApplyLayout(layout);
        internal void SetMode(string name, bool random) => home.SetMode(name, random);
        internal void BindBackground(StarHeroPreview shared) => home.BindBackground(shared);
        internal void SetBackgroundArt(Texture2D art) => home.SetBackgroundArt(art);
        internal void SyncScreen() => home.SyncScreen();
        internal bool CloseResults() => home.CloseResults();
        internal void HideHome() => home.Show(false);

        internal void ShowCatalog(IReadOnlyList<HeroPack> heroes, IReadOnlyList<MapPack> maps,
            HeroPack hero, SkinPack skin, MapPack map, Action<HeroPack> pickHero,
            Action<SkinPack> pickSkin, Action<MapPack> pickMap) =>
            home.ShowCatalog(heroes, maps, hero, skin, map, pickHero, pickSkin, pickMap);

        internal void ShowLog(IEnumerable<PackDiagnostic> messages) => home.ShowLog(messages);
        internal void ShowTraining(string name, string map)
        {
            trainingCaption.text = name + "  /  " + map;
            shopCaption.text = "商店（" + DesktopOptions.Label(GameplayBinding.Shop) + "）";
            home.Show(false);
            training.gameObject.SetActive(true);
        }

        internal void ShowDummySettings(DummySettings settings)
        {
            dummyHealth.text = settings.Health.ToString("G", CultureInfo.InvariantCulture);
            dummyArmor.text = settings.Armor.ToString("G", CultureInfo.InvariantCulture);
            dummyResistance.text = settings.MagicResist.ToString("G", CultureInfo.InvariantCulture);
        }

        internal void SetBattleSummary(string details)
        {
            if (battleSummary.text != details) battleSummary.text = details;
        }

        internal void RenderTrialSkills(BattleActor player) => trialSkills.Refresh(player);

        internal void SetBattleMessage(string message, bool error = false)
        {
            battleMessage.text = message;
            battleMessage.color = error ? StarTheme.Red : StarTheme.Muted;
        }

        internal void Back()
        {
            training.gameObject.SetActive(false);
            home.Show(true);
        }

        internal void Dispose()
        {
            trialSkills.Dispose();
            home.Dispose();
        }

        InputField DummyInput(RectTransform parent, string title, float start, float end)
        {
            float labelEnd = start + (end - start) * .41f;
            Label(parent, title, 15, TextAnchor.MiddleCenter, start, .29f, labelEnd, .62f).color = StarTheme.Muted;
            var area = Box(parent, title + " input", labelEnd, .29f, end, .62f);
            var fill = StarTheme.PanelImage(area, StarTheme.Space, 8);
            fill.raycastTarget = true;
            var input = area.gameObject.AddComponent<InputField>();
            input.targetGraphic = fill;
            input.textComponent = Label(area, "", 17, TextAnchor.MiddleCenter, .06f, 0, .94f, 1);
            input.customCaretColor = true;
            input.caretColor = StarTheme.Gold;
            return input;
        }

        Button MakeButton(RectTransform parent, string value, float x1, float y1, float x2, float y2, Action clicked,
            bool primary = false, string sound = "ui_click")
        {
            var area = Box(parent, value, x1, y1, x2, y2);
            const int radius = 10;
            var fill = StarTheme.PanelImage(area, primary ? Color.white : StarTheme.SolidPanel, radius);
            if (primary) fill.sprite = StarTheme.GoldGradient(radius);
            fill.raycastTarget = true;
            var button = UiSound.AddButton(area, fill, clicked, sound);
            var caption = Label(area, value, 17, TextAnchor.MiddleCenter, .035f, 0, .965f, 1);
            caption.color = primary ? StarTheme.Space : StarTheme.Ink;
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 11;
            caption.resizeTextMaxSize = 17;
            return button;
        }

        Text Label(RectTransform parent, string value, int size, TextAnchor align,
            float x1, float y1, float x2, float y2)
        {
            var rect = Box(parent, "Text", x1, y1, x2, y2);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.color = StarTheme.Ink;
            label.alignment = align;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.text = value;
            return label;
        }

        static RectTransform Box(RectTransform parent, string name, float x1, float y1, float x2, float y2)
        {
            var node = new GameObject(name, typeof(RectTransform));
            var rect = node.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(x1, y1);
            rect.anchorMax = new Vector2(x2, y2);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }
    }
}

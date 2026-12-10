using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class StarMainMenu : IDisposable
    {
        readonly RectTransform root, cards, packages, settings, diagnostics;
        readonly InputField source;
        readonly StarSettingsView settingsView;
        readonly ScrollRect modeScroll, diagnosticsScroll;
        readonly Text backgroundCaption, readSummary, packageResultTitle;
        readonly StarHeroPreview background;
        readonly RectTransform backgroundHost;
        readonly SplashBackdrop splashBackdrop;
        Texture2D splashTexture;
        HeroPack backgroundHero;
        SkinPack backgroundSkin;
        bool backgroundUsesSplash;
        readonly Action<ModePack> enterMode;
        readonly Dictionary<string, Task<Texture2D>> covers = new Dictionary<string, Task<Texture2D>>(StringComparer.Ordinal);
        readonly Button[] packageActions;
        bool disposed;
        int backgroundVersion;

        internal bool Visible => root.gameObject.activeSelf;
        internal bool PackagePanelOpen => packages.gameObject.activeSelf;
        internal StarHeroPreview Background => background;
        internal event Action<Texture2D> BackgroundArtChanged;

        internal StarMainMenu(Transform parent, Action<ModePack> enter, Action heroes, Action maps,
            Action backgroundPicker, Action resetBackground, Action<string> read, Action pickFolder, Action pickZip,
            Action<string> checkPack,
            Action<DesktopSettings> applySettings)
        {
            enterMode = enter;
            var surface = new GameObject("Star Main Menu", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            surface.transform.SetParent(parent, false);
            var canvas = surface.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 4;
            var scaler = surface.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            root = surface.GetComponent<RectTransform>();
            StarTheme.PaintBackground(root);

            splashBackdrop = new SplashBackdrop(root);

            backgroundHost = StarTheme.Node(root, "Menu background stage", .533f, .135f, .970f, .864f);
            background = new StarHeroPreview(backgroundHost);
            var title = StarTheme.Node(root, "Main title", .058f, .065f, .455f, .195f);
            Text(title, "星计划", 96, StarTheme.Title, TextAnchor.MiddleLeft, true);
            Text(StarTheme.Node(root, "Wordmark", .064f, .196f, .429f, .236f),
                "S T A R   P L A N", 21, StarTheme.Title, TextAnchor.MiddleLeft);
            StarTheme.Constellation(StarTheme.Node(root, "Menu constellation", .242f, .105f, .432f, .166f));

            Text(StarTheme.Node(root, "Choose mode", .064f, .284f, .47f, .339f),
                "选择模式", 37, StarTheme.Title, TextAnchor.MiddleLeft, true);
            modeScroll = Scroll(StarTheme.Node(root, "Mode cards", .060f, .356f, .565f, .813f), true);
            cards = modeScroll.content;

            var change = StarTheme.Node(root, "更换背景", .671f, .815f, .962f, .873f);
            var changeFill = StarTheme.PanelImage(change, StarTheme.Panel, 30);
            AttachButton(change, changeFill, backgroundPicker, null);
            var changeIcon = StarTheme.Square(StarTheme.Node(change, "Background star", .034f, .16f, .132f, .84f));
            StarTheme.Star(changeIcon);
            backgroundCaption = Text(StarTheme.Node(change, "Background selection", .133f, .01f, .967f, .99f),
                "", 22, StarTheme.Title, TextAnchor.MiddleCenter);

            var footer = StarTheme.Node(root, "Main navigation", .051f, .901f, .967f, .977f);
            StarTheme.PanelImage(footer, StarTheme.Panel, 42);
            Button(footer, "英雄图鉴", .035f, .145f, .189f, .855f, heroes, sound: null);
            Button(footer, "地图图鉴", .200f, .145f, .354f, .855f, maps, sound: null);
            Button(footer, "读取包", .365f, .145f, .519f, .855f, () => ShowModal(packages), sound: null);
            Button(footer, "设置", .530f, .145f, .684f, .855f, OpenSettings, sound: null);
            readSummary = Text(StarTheme.Node(footer, "Read package summary", .702f, .035f, .968f, .965f),
                "", 16, StarTheme.Muted, TextAnchor.MiddleRight);
            Text(StarTheme.Node(root, "Version", .889f, .977f, .965f, .999f),
                "v" + Application.version, 14, StarTheme.Muted, TextAnchor.MiddleRight);

            packages = Modal("读取包面板", .224f, .172f, .776f, .824f, out var packagePanel);
            Text(StarTheme.Node(packagePanel, "Package title", .055f, .027f, .80f, .161f),
                "读取包", 37, StarTheme.Title, TextAnchor.MiddleLeft, true);
            Button(packagePanel, "关闭读取包", .900f, .035f, .968f, .129f, () => HideModal(packages), "×", sound: null);
            var edit = StarTheme.Node(packagePanel, "Package source", .055f, .169f, .945f, .271f);
            var fieldFill = StarTheme.PanelImage(edit, StarTheme.Space);
            fieldFill.raycastTarget = true;
            source = edit.gameObject.AddComponent<InputField>();
            source.targetGraphic = fieldFill;
            source.textComponent = Text(StarTheme.Node(edit, "Package input", .026f, 0, .970f, 1),
                "", 23, StarTheme.Ink, TextAnchor.MiddleLeft);
            source.placeholder = Text(StarTheme.Node(edit, "Package hint", .026f, 0, .970f, 1),
                "包根目录或 ZIP 的路径", 23, StarTheme.Muted, TextAnchor.MiddleLeft);
            source.onEndEdit.AddListener(value =>
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) read(value);
            });
            packageActions = new[]
            {
                Button(packagePanel, "读取", .055f, .298f, .229f, .388f, () => read(source.text), primary: true),
                Button(packagePanel, "选目录", .249f, .298f, .423f, .388f, pickFolder),
                Button(packagePanel, "选 ZIP", .444f, .298f, .618f, .388f, pickZip),
                Button(packagePanel, "检查包", .638f, .298f, .812f, .388f, () => checkPack(source.text))
            };
            packageResultTitle = Text(StarTheme.Node(packagePanel, "Read results heading", .055f, .421f, .94f, .510f),
                "读取结果", 24, StarTheme.Title, TextAnchor.MiddleLeft, true);
            diagnosticsScroll = Scroll(StarTheme.Node(packagePanel, "Package diagnostics", .056f, .522f, .944f, .934f), false);
            diagnostics = diagnosticsScroll.content;

            settings = Modal("设置面板", .194f, .136f, .806f, .878f, out var settingsPanel);
            settingsView = new StarSettingsView(settingsPanel, () => HideModal(settings), applySettings,
                backgroundPicker, resetBackground);
            packages.gameObject.SetActive(false);
            settings.gameObject.SetActive(false);
            SetBackground(null, null);
        }

        void OpenSettings()
        {
            settingsView.Open();
            ShowModal(settings);
        }

        internal void Show(bool show)
        {
            if (show) background.PlaceBackground(backgroundHost, false);
            root.gameObject.SetActive(show);
            if (!show) { HideModal(packages); HideModal(settings); }
        }

        internal bool CloseModal()
        {
            if (packages.gameObject.activeSelf) { HideModal(packages); return true; }
            if (settings.gameObject.activeSelf) { HideModal(settings); return true; }
            return false;
        }

        internal bool HandleSettingsCapture() => settingsView.HandleKeyCapture();

        internal void SetBusy(bool busy)
        {
            source.interactable = !busy;
            foreach (var action in packageActions) action.interactable = !busy;
        }

        internal void SetSource(string path)
        {
            source.SetTextWithoutNotify(path ?? "");
        }

        internal void SetBackground(HeroPack hero, SkinPack skin, bool useSplash = false)
        {
            if (backgroundVersion != 0 && backgroundHero == hero && backgroundSkin == skin &&
                backgroundUsesSplash == useSplash) return;
            backgroundHero = hero;
            backgroundSkin = skin;
            backgroundUsesSplash = useSplash;
            int request = ++backgroundVersion;
            string path = useSplash ? hero?.SplashFor(skin) : null;
            if (path != null) background.Set(null);
            SetBackdrop(null);
            if (path != null)
            {
                backgroundCaption.text = "背景样式：立绘 · " + (skin?.Name ?? hero.Name);
                _ = ShowSplash(path, hero, skin, request);
            }
            else ShowBackgroundPreview(hero, skin, !useSplash);
        }

        async Task ShowSplash(string path, HeroPack hero, SkinPack skin, int request)
        {
            var art = await StarHeroPreview.ReadImage(path);
            if (disposed || request != backgroundVersion)
            {
                if (art) Object.Destroy(art);
                return;
            }
            if (art) SetBackdrop(art);
            else ShowBackgroundPreview(hero, skin, false);
        }

        void ShowBackgroundPreview(HeroPack hero, SkinPack skin, bool showModel)
        {
            showModel = showModel && StarHeroPreview.HasModel(hero, skin);
            background.Set(hero, skin, showModel: showModel);
            backgroundCaption.text = hero == null ? "背景样式：默认星云" :
                (showModel ? "背景样式：3D 模型 · " : "背景样式：头像 · ") + (skin?.Name ?? hero.Name);
        }

        void SetBackdrop(Texture2D art)
        {
            var previous = splashTexture;
            splashTexture = art;
            splashBackdrop.Set(art);
            BackgroundArtChanged?.Invoke(art);
            if (previous) Object.Destroy(previous);
        }

        internal void ShowModes(IReadOnlyList<ModePack> modes)
        {
            float position = modeScroll.horizontalNormalizedPosition;
            Clear(cards);
            ModeCard(null);
            foreach (var mode in modes) ModeCard(mode);
            if (modes.Count == 0) EmptyCard();
            modeScroll.horizontalNormalizedPosition = position;
        }

        internal void ShowLog(IEnumerable<PackDiagnostic> lines, string summary)
        {
            readSummary.text = summary;
            packageResultTitle.text = "读取结果";
            Clear(diagnostics);
            bool any = false;
            foreach (var line in lines.OrderByDescending(item => item.Severity == PackSeverity.Error))
            {
                any = true;
                AddLine(string.IsNullOrEmpty(line.File) ? line.Message : line.ToString(),
                    line.Severity == PackSeverity.Error ? StarTheme.Red : StarTheme.Muted);
            }
            if (!any) AddLine("暂无读取结果。", StarTheme.Muted);
            diagnosticsScroll.verticalNormalizedPosition = 1;
        }

        internal void ShowPackCheck(PackCheckResult result)
        {
            packageResultTitle.text = "检查结果";
            Clear(diagnostics);
            if (result == null)
                AddLine("正在检查包内的配置和资源引用…", StarTheme.Title);
            else
            {
                AddLine(result.Summary, StarTheme.Title);
                foreach (var issue in result.Issues)
                    AddLine(PackCheckResult.Format(issue),
                        issue.Severity == PackSeverity.Error ? StarTheme.Red : new Color32(255, 196, 126, 255));
            }
            diagnosticsScroll.verticalNormalizedPosition = 1;
        }

        void AddLine(string line, Color tint)
        {
            var row = Text(StarTheme.Node(diagnostics, "Package result", 0, 0, 1, 1),
                line, 18, tint, TextAnchor.UpperLeft);
            row.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        void ModeCard(ModePack mode)
        {
            string label = mode?.Name ?? "竞技场";
            var card = StarTheme.Node(cards, label, 0, 0, 1, 1);
            card.gameObject.AddComponent<LayoutElement>().preferredWidth = 342;
            var fill = StarTheme.PanelImage(card, new Color32(17, 19, 52, 216));
            AttachButton(card, fill, () => enterMode(mode));
            var cover = StarTheme.Node(card, "Mode cover", .035f, .029f, .965f, .666f);
            if (mode == null)
                StarTheme.Image(cover, "mode_arena");
            else
            {
                StarTheme.PanelImage(cover, new Color32(15, 18, 48, 230));
                var ring = StarTheme.Square(StarTheme.Node(cover, "Mode sigil", .127f, .047f, .873f, .953f));
                StarTheme.Astrolabe(ring);
                StarTheme.Pulse(StarTheme.Star(StarTheme.Node(ring, "Mode star", .27f, .27f, .73f, .73f)), .75f);
                if (mode.CoverPath != null) _ = PaintCover(cover, mode.CoverPath);
            }
            Text(StarTheme.Node(card, "Mode name", .072f, .695f, .930f, .824f),
                label, 33, StarTheme.Title, TextAnchor.MiddleLeft, true);
            var desc = Text(StarTheme.Node(card, "Mode description", .075f, .838f, .927f, .957f),
                mode?.Description ?? "常规 MOBA，推掉敌方水晶获胜", 18, StarTheme.Muted, TextAnchor.UpperLeft);
            desc.horizontalOverflow = HorizontalWrapMode.Wrap;
            StarTheme.Corners(card);
        }

        void EmptyCard()
        {
            var slot = StarTheme.Node(cards, "空模式槽", 0, 0, 1, 1);
            slot.gameObject.AddComponent<LayoutElement>().preferredWidth = 342;
            StarTheme.PanelImage(slot, new Color32(17, 19, 52, 122));
            slot.Find("Gold hairline").gameObject.SetActive(false);
            var dashes = StarTheme.Node(slot, "Dashed slot edge", .012f, .012f, .988f, .988f);
            dashes.gameObject.AddComponent<StarDashedFrame>();
            StarTheme.Image(StarTheme.Square(StarTheme.Node(slot, "Empty slot star", .357f, .215f, .643f, .466f)),
                "star_white", new Color(1, .92f, .77f, .63f));
            Text(StarTheme.Node(slot, "Empty slot title", .075f, .482f, .925f, .615f),
                "空模式槽", 29, StarTheme.Title, TextAnchor.MiddleCenter, true);
            Text(StarTheme.Node(slot, "Empty slot hint", .072f, .634f, .928f, .733f),
                "放入模式包后出现在这里", 18, StarTheme.Muted, TextAnchor.MiddleCenter);
        }

        async Task PaintCover(RectTransform root, string path)
        {
            if (!covers.TryGetValue(path, out var load))
                covers.Add(path, load = StarHeroPreview.ReadImage(path));
            var texture = await load;
            if (disposed || !root || !texture) return;
            var art = StarTheme.Node(root, "Pack mode cover", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            art.texture = texture;
            art.raycastTarget = false;
            art.uvRect = StarHeroPreview.CenterCrop(texture, root.rect.width / Mathf.Max(1, root.rect.height));
        }

        RectTransform Modal(string title, float x, float y, float right, float bottom, out RectTransform panel)
        {
            var overlay = StarTheme.Node(root, title, 0, 0, 1, 1);
            var shade = overlay.gameObject.AddComponent<Image>();
            shade.color = new Color32(7, 10, 28, 177);
            AttachButton(overlay, shade, () => HideModal(overlay));
            panel = StarTheme.Node(overlay, "Modal content", x, y, right, bottom);
            StarTheme.PanelImage(panel, new Color32(17, 19, 52, 250)).raycastTarget = true;
            panel.gameObject.AddComponent<StarModalSurface>();
            StarTheme.Corners(panel);
            return overlay;
        }

        void ShowModal(RectTransform modal)
        {
            HideModal(modal == packages ? settings : packages);
            UiSound.SetPanel(modal, true);
            modal.SetAsLastSibling();
        }

        static void HideModal(RectTransform modal) => UiSound.SetPanel(modal, false);

        static ScrollRect Scroll(RectTransform frame, bool horizontal)
        {
            var hit = frame.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            frame.gameObject.AddComponent<RectMask2D>();
            var items = StarTheme.Node(frame, "Items", 0, 0, horizontal ? 0 : 1, horizontal ? 1 : 0);
            items.pivot = new Vector2(0, 1);
            var layout = horizontal ? (HorizontalOrVerticalLayoutGroup)items.gameObject.AddComponent<HorizontalLayoutGroup>() :
                items.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = horizontal ? 22 : 8;
            layout.padding = horizontal ? new RectOffset(3, 3, 4, 4) : new RectOffset(4, 16, 3, 4);
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = !horizontal;
            layout.childForceExpandHeight = horizontal;
            var fit = items.gameObject.AddComponent<ContentSizeFitter>();
            if (horizontal) fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            else fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = frame.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = frame;
            scroll.content = items;
            scroll.horizontal = horizontal;
            scroll.vertical = !horizontal;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 100; // 默认 1 几乎滚不动。
            return scroll;
        }

        static Text Text(RectTransform node, string value, int size, Color color, TextAnchor align, bool heading = false)
        {
            var text = node.gameObject.AddComponent<Text>();
            text.text = value;
            text.font = heading ? StarTheme.TitleFont : StarTheme.BodyFont;
            text.fontSize = size;
            text.color = color;
            text.alignment = align;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        static Button Button(RectTransform parent, string name, float left, float top, float right, float bottom,
            Action click, string caption = null, bool primary = false, string sound = "ui_click")
        {
            var rect = StarTheme.Node(parent, name, left, top, right, bottom);
            var fill = StarTheme.PanelImage(rect, primary ? StarTheme.Gold : StarTheme.Panel, 23);
            Text(StarTheme.Node(rect, "Label", .02f, 0, .98f, 1),
                caption ?? name, 23, primary ? StarTheme.Space : StarTheme.Title, TextAnchor.MiddleCenter);
            return AttachButton(rect, fill, click, sound);
        }

        static Button AttachButton(RectTransform node, Graphic image, Action click, string sound = "ui_click") =>
            UiSound.AddButton(node, image, click, sound);

        static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                child.gameObject.SetActive(false);
                Object.Destroy(child.gameObject);
            }
        }

        public void Dispose()
        {
            disposed = true;
            background.Dispose();
            if (splashTexture) Object.Destroy(splashTexture);
            foreach (var task in covers.Values)
                if (task.Status == TaskStatus.RanToCompletion && task.Result) Object.Destroy(task.Result);
        }
    }

    internal sealed class StarModalSurface : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
    {
        public void OnPointerClick(UnityEngine.EventSystems.PointerEventData eventData) { }
    }

    internal sealed class StarDashedFrame : MaskableGraphic
    {
        protected override void Awake() { base.Awake(); raycastTarget = false; }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            var tint = new Color32(243, 217, 139, 115);
            for (float x = rect.xMin + 6; x < rect.xMax - 5; x += 15)
            {
                float end = Mathf.Min(rect.xMax - 6, x + 7);
                Quad(mesh, x, rect.yMin, end, rect.yMin + 1, tint);
                Quad(mesh, x, rect.yMax - 1, end, rect.yMax, tint);
            }
            for (float y = rect.yMin + 6; y < rect.yMax - 5; y += 15)
            {
                float end = Mathf.Min(rect.yMax - 6, y + 7);
                Quad(mesh, rect.xMin, y, rect.xMin + 1, end, tint);
                Quad(mesh, rect.xMax - 1, y, rect.xMax, end, tint);
            }
        }

        static void Quad(VertexHelper mesh, float x, float y, float right, float top, Color32 color)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(new Vector2(x, y), color, Vector2.zero);
            mesh.AddVert(new Vector2(x, top), color, Vector2.zero);
            mesh.AddVert(new Vector2(right, top), color, Vector2.zero);
            mesh.AddVert(new Vector2(right, y), color, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2); mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}

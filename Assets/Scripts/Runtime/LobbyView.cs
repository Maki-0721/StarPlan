using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UiLayoutElement = UnityEngine.UI.LayoutElement;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class LobbyView
    {
        static readonly Color Background = StarTheme.Space;
        static readonly Color Panel = StarTheme.Panel;
        static readonly Color Border = StarTheme.Border;
        static readonly Color Primary = StarTheme.Gold;
        static readonly Color Gold = StarTheme.Gold;
        static readonly Color Body = StarTheme.Ink;
        static readonly Color Muted = StarTheme.Muted;
        static readonly Color Error = StarTheme.Red;
        const float SplashPanelOpacity = .97f;
        static readonly (string Id, string Label)[] Roles =
        {
            ("", "全部"), ("marksman", "射手"), ("fighter", "战士"), ("mage", "法师"),
            ("jungle", "打野"), ("tank", "坦克"), ("support", "辅助"), ("assassin", "刺客")
        };

        sealed class Control
        {
            internal RectTransform Root;
            internal LayoutAnchor Anchor;
            internal float X, Y, W, H;
            internal Image Fill;
            internal Color DefaultColor;
            internal RawImage Art;
            internal Text Label;
            internal LobbyLayoutElement Override;
            internal string ImagePath;
            internal bool HasImage => Art && Art.gameObject.activeSelf;
        }

        readonly Dictionary<string, Control> elements = new Dictionary<string, Control>();
        readonly Dictionary<string, Task<Texture2D>> textures = new Dictionary<string, Task<Texture2D>>(StringComparer.Ordinal);
        HeroPortraits portraits;
        readonly Font font;
        readonly Canvas canvas;

        readonly RectTransform root, roles, characters, maps, portrait, skins, drawer, drawerOutside, logRows;
        readonly Image footerFill;
        readonly RectTransform backgroundHost;
        StarHeroPreview background;
        readonly SplashBackdrop splashBackdrop;
        RectTransform heroChart;
        bool splashVisible;
        Image emptyCircleStar;
        readonly LobbyStars stars;
        readonly Image nebula, launchGlow;
        readonly Text modeCaption;
        bool randomPick;
        readonly InputField path;
        readonly Text inputHint, pathDisplay, feedback;
        readonly TextGenerator pathMeasure = new TextGenerator();
        readonly Button read, pickFolder, pickZip, start;
        readonly ScrollRect characterScroll, mapScroll, skinScroll, logScroll;
        readonly Control backdrop, roleTabs, charList, preview, skinPicker, mapList, results, launch;
        IReadOnlyList<HeroPack> heroes = Array.Empty<HeroPack>();
        IReadOnlyList<MapPack> availableMaps = Array.Empty<MapPack>();
        HeroPack selectedHero;
        SkinPack selectedSkin;
        MapPack selectedMap;
        Action<HeroPack> selectHero;
        Action<SkinPack> selectSkin;
        Action<MapPack> selectMap;
        string currentRole = "";
        string summary = "人物 0 · 地图 0 · 装备 0 · 失败 0";
        bool busy;
        bool disposed;
        int screenHeight, screenWidth;
        string displayedPath;
        float displayedPathWidth;
        bool editingPath;

        internal LobbyView(Transform parent, Font font, Action readSource, Action chooseFolder,
            Action chooseZip, Action enter, Action back)
        {
            this.font = font;
            var canvasObject = new GameObject("Star Plan Lobby", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(parent, false);
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            root = canvasObject.GetComponent<RectTransform>();

            backdrop = NewControl("background", LayoutAnchor.TopLeft, 0, 0, 100, 100, Background, flat: true);
            nebula = StarTheme.Image(Node(backdrop.Root, "Star cloud", 0, 0, 1, 1), "bg_nebula");
            stars = Node(backdrop.Root, "Stars", 0, 0, 1, 1).gameObject.AddComponent<LobbyStars>();
            backdrop.Label = Label(backdrop.Root, "", 24, Body, TextAnchor.MiddleCenter);
            splashBackdrop = new SplashBackdrop(root, soften: true);
            var title = NewControl("title", LayoutAnchor.TopLeft, 2.6f, 1.4f, 32, 9.2f);
            title.Label = Label(title.Root, "星计划", 70, Body, TextAnchor.MiddleLeft);
            title.Label.font = StarTheme.TitleFont;
            title.Label.verticalOverflow = VerticalWrapMode.Overflow;
            StarTheme.Constellation(Node(title.Root, "Title stars", .39f, .25f, .80f, .66f));
            var logo = NewControl("logo", LayoutAnchor.TopLeft, 2.8f, 10.05f, 28, 3);
            logo.Label = Label(logo.Root, "S T A R   P L A N", 19, Muted, TextAnchor.MiddleLeft);

            var backplate = Node(root, "返回主菜单", .739f, .042f, .829f, .099f);
            Button(backplate, Surface(backplate, Panel, Border, 27), back);
            Label(backplate, "回主菜单", 23, StarTheme.Title, TextAnchor.MiddleCenter);
            modeCaption = Label(root, "", 23, StarTheme.Title, TextAnchor.MiddleRight, .554f, .04f, .723f, .100f);
            modeCaption.font = StarTheme.TitleFont;

            charList = NewControl("charList", LayoutAnchor.TopLeft, 2, 17.5f, 28, 65.7f, Panel);
            charList.Label = Label(charList.Root, "群星", 33, StarTheme.Title, TextAnchor.MiddleLeft, .043f, .008f, .956f, .092f);
            charList.Label.font = StarTheme.TitleFont;
            StarTheme.Corners(charList.Root);
            characterScroll = Scroll(charList.Root, "Character cards", .03f, .209f, .97f, .975f);
            characters = characterScroll.content;

            roleTabs = NewControl("roleTabs", LayoutAnchor.TopLeft, 2.72f, 24.32f, 26.56f, 5.85f);
            roleTabs.Label = Label(roleTabs.Root, "", 18, Muted, TextAnchor.MiddleLeft, .015f, 0, .985f, .32f);
            roles = Node(roleTabs.Root, "Role filters", 0, 0, 1, 1);

            preview = NewControl("preview", LayoutAnchor.TopLeft, 31, 17.5f, 40, 53.8f, Panel);
            StarTheme.Corners(preview.Root);
            portrait = Node(preview.Root, "Selected portrait", 0, 0, 1, 1);
            backgroundHost = Node(preview.Root, "Lobby center background", .075f, .005f, .925f, .824f);

            skinPicker = NewControl("skinPicker", LayoutAnchor.TopLeft, 31, 72.3f, 40, 10.9f, Panel);
            skinPicker.Label = Label(skinPicker.Root, "皮肤", 23, StarTheme.Title, TextAnchor.MiddleLeft, .03f, .035f, .13f, .94f);
            skinPicker.Label.font = StarTheme.TitleFont;
            skinScroll = Scroll(skinPicker.Root, "Skin cards", .144f, .070f, .975f, .96f, horizontal: true);
            skins = skinScroll.content;

            mapList = NewControl("mapList", LayoutAnchor.TopRight, 2, 17.5f, 26, 65.7f, Panel);
            mapList.Label = Label(mapList.Root, "星图", 33, StarTheme.Title, TextAnchor.MiddleLeft, .044f, .008f, .956f, .092f);
            mapList.Label.font = StarTheme.TitleFont;
            StarTheme.Corners(mapList.Root);
            mapScroll = Scroll(mapList.Root, "Map cards", .035f, .10f, .965f, .975f);
            maps = mapScroll.content;

            var footer = Node(root, "Footer", .02f, .861f, .98f, .985f);
            footerFill = Surface(footer, Panel, Border, 50);
            var pathField = NewControl("pathField", LayoutAnchor.BottomLeft, 3, 3.7f, 26.3f, 6.4f, Background);
            path = pathField.Root.gameObject.AddComponent<InputField>();
            path.targetGraphic = pathField.Fill;
            pathField.Fill.raycastTarget = true;
            path.textComponent = Label(pathField.Root, "", 21, Body, TextAnchor.MiddleLeft, .035f, 0, .97f, 1);
            inputHint = Label(pathField.Root, "包根目录或 ZIP 的路径", 20, Muted,
                TextAnchor.MiddleLeft, .035f, 0, .97f, 1);
            path.placeholder = inputHint;
            pathDisplay = Label(pathField.Root, "", 21, Body, TextAnchor.MiddleLeft, .035f, 0, .97f, 1);
            pathDisplay.horizontalOverflow = HorizontalWrapMode.Overflow;
            pathDisplay.verticalOverflow = VerticalWrapMode.Overflow;
            path.onValueChanged.AddListener(_ => UpdatePathDisplay());
            path.onEndEdit.AddListener(_ =>
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) readSource();
            });
            var readControl = NewControl("readButton", LayoutBounds.ReadButtonAnchor, LayoutBounds.ReadButtonX,
                LayoutBounds.ReadButtonY, LayoutBounds.ReadButtonW, LayoutBounds.ReadButtonH, Panel);
            read = ControlButton(readControl, "读取", 22, Body, () => { CloseResults(); readSource(); });
            pickFolder = ControlButton(NewControl("pickFolder", LayoutAnchor.BottomLeft, 37.2f, 3.7f, 6.4f, 6.4f, Panel),
                "选目录", 22, Body, chooseFolder);
            pickZip = ControlButton(NewControl("pickZip", LayoutAnchor.BottomLeft, 44.2f, 3.7f, 6.4f, 6.4f, Panel),
                "选 ZIP", 22, Body, chooseZip);
            results = NewControl("results", LayoutAnchor.BottomLeft, 51.5f, 3.7f, 27.8f, 6.4f);
            ControlButton(results, summary, 22, Body, ToggleResults, transparent: true, sound: null);
            launch = NewControl("startButton", LayoutAnchor.BottomRight, 2.6f, 2.8f, 16.2f, 8.2f, Primary, radius: 43);
            launch.Fill.sprite = StarTheme.GoldGradient(43);
            var glow = Node(launch.Root, "Launch halo", -.037f, -.13f, 1.037f, 1.13f);
            glow.SetAsFirstSibling();
            launchGlow = glow.gameObject.AddComponent<Image>();
            launchGlow.sprite = StarTheme.GoldGlow(43);
            launchGlow.type = Image.Type.Sliced;
            launchGlow.raycastTarget = false;
            start = ControlButton(launch, "启程", 36, Background, enter, sound: "ui_confirm");
            launch.Label.font = StarTheme.TitleFont;
            launch.Label.alignment = TextAnchor.MiddleCenter;
            var launchStar = StarTheme.Square(Node(launch.Root, "Launch star", .157f, .275f, .305f, .725f));
            StarTheme.Image(launchStar, "star_white", new Color32(98, 62, 21, 255));

            feedback = Label(root, "", 19, Muted, TextAnchor.MiddleLeft, .03f, .835f, .98f, .86f);
            drawerOutside = Node(root, "Close results outside", 0, 0, 1, 1);
            var outside = drawerOutside.gameObject.AddComponent<Image>();
            outside.color = Color.clear;
            Button(drawerOutside, outside, () => CloseResults(), transparent: true, sound: null);
            drawer = Node(root, "Read results drawer", .515f, .46f, .793f, .876f);
            Surface(drawer, StarTheme.SolidPanel, Border).raycastTarget = true;
            var close = Node(drawer, "Close results", .874f, .025f, .97f, .135f);
            Button(close, Surface(close, Panel, Border), () => CloseResults(), sound: null);
            Label(close, "×", 25, Body, TextAnchor.MiddleCenter);
            Label(drawer, "读取结果", 23, Body, TextAnchor.MiddleLeft, .04f, 0, .96f, .14f);
            logScroll = Scroll(drawer, "Diagnostics", .04f, .14f, .96f, .96f);
            logRows = logScroll.content;
            drawer.gameObject.SetActive(false);
            drawerOutside.gameObject.SetActive(false);
            readControl.Root.SetAsLastSibling();
            ApplyLayout(null);
            SetBusy(false);
        }

        internal event Action<PackDiagnostic> LayoutWarning;

        internal void BindPortraits(HeroPortraits library) => portraits = library;

        internal void SetMode(string name, bool random)
        {
            modeCaption.text = name;
            randomPick = random;
        }

        internal string PathText { get => path.text; set => path.text = value ?? ""; }

        internal void BindBackground(StarHeroPreview shared)
        {
            background = shared;
            background.CharacterChanged += SyncBackgroundCircle;
            SyncBackgroundCircle();
        }

        internal void SetBackgroundArt(Texture2D art)
        {
            splashVisible = art;
            splashBackdrop.Set(art);
            UpdateSplashPanels();
            SyncBackgroundCircle();
        }

        internal void Show(bool value)
        {
            if (!value) CloseResults();
            else background?.PlaceBackground(backgroundHost, true);
            root.gameObject.SetActive(value);
        }

        internal void SetBusy(bool value)
        {
            busy = value;
            read.interactable = pickFolder.interactable = pickZip.interactable = path.interactable = !busy;
            UpdateStart();
        }

        internal void SetSummary(string value)
        {
            summary = value;
            SetText(results, summary, 22, Body);
            feedback.text = "";
        }

        internal void SetStatus(string value) => feedback.text = value;

        internal void ShowLog(IEnumerable<PackDiagnostic> messages)
        {
            Clear(logRows);
            bool any = false;
            foreach (var message in messages.OrderByDescending(item => item.Severity == PackSeverity.Error))
            {
                any = true;
                string line = string.IsNullOrEmpty(message.File) ? message.Message : message.ToString();
                DiagnosticLine(line, message.Severity == PackSeverity.Error ? Error : Muted);
            }
            if (!any) DiagnosticLine("暂无读取结果。", Muted);
            logScroll.verticalNormalizedPosition = 1;
        }

        void DiagnosticLine(string line, Color tint)
        {
            var label = Label(logRows, line, 18, tint, TextAnchor.UpperLeft);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
        }

        void ToggleResults() => SetResultsOpen(!drawer.gameObject.activeSelf);

        internal bool CloseResults()
        {
            if (!drawer.gameObject.activeSelf) return false;
            SetResultsOpen(false);
            return true;
        }

        void SetResultsOpen(bool open)
        {
            UiSound.SetPanel(drawer, open);
            drawerOutside.gameObject.SetActive(open);
        }

        internal void ShowCatalog(IReadOnlyList<HeroPack> newHeroes, IReadOnlyList<MapPack> newMaps,
            HeroPack hero, SkinPack skin, MapPack map, Action<HeroPack> pickHero,
            Action<SkinPack> pickSkin, Action<MapPack> pickMap)
        {
            bool resetCharacters = !ReferenceEquals(heroes, newHeroes);
            bool resetMaps = !ReferenceEquals(availableMaps, newMaps);
            bool resetSkins = selectedHero?.Id != hero?.Id;
            heroes = newHeroes;
            availableMaps = newMaps;
            selectedHero = hero;
            selectedSkin = skin;
            selectedMap = map;
            selectHero = pickHero;
            selectSkin = pickSkin;
            selectMap = pickMap;
            DrawCharacters();
            DrawMaps();
            DrawPreview();
            if (resetCharacters) characterScroll.verticalNormalizedPosition = 1;
            if (resetMaps) mapScroll.verticalNormalizedPosition = 1;
            if (resetSkins) skinScroll.horizontalNormalizedPosition = 0;
            UpdateStart();
        }

        internal void ApplyLayout(LayoutPack layout)
        {
            stars.enabled = true;
            bool desktop = Application.platform == RuntimePlatform.WindowsPlayer ||
                Application.platform == RuntimePlatform.WindowsEditor;
            foreach (var entry in elements)
            {
                var element = entry.Value;
                var style = layout?.Element(entry.Key, desktop);
                element.Override = style;
                var bounds = LayoutBounds.FromAnchor(style?.Anchor ?? element.Anchor,
                    style?.X ?? element.X, style?.Y ?? element.Y, style?.W ?? element.W, style?.H ?? element.H);
                Place(element.Root, bounds.X / 100, bounds.Y / 100, (bounds.X + bounds.W) / 100,
                    (bounds.Y + bounds.H) / 100);
                element.Root.gameObject.SetActive(style?.Visible ?? true);
                if (element.Fill) element.Fill.color = style?.Color ?? element.DefaultColor;
                element.ImagePath = style?.ImagePath;
                if (element.Art) element.Art.gameObject.SetActive(false);
                if (element.ImagePath != null)
                {
                    if (!element.Art)
                    {
                        element.Art = Node(element.Root, "Layout image", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
                        element.Art.raycastTarget = false;
                        element.Art.transform.SetSiblingIndex(element.Fill.transform == element.Root ? 0 : 1);
                    }
                    string sharedImage = desktop ? layout.Element(entry.Key, false)?.ImagePath : null;
                    _ = ShowLayoutArt(entry.Key, element, element.ImagePath, sharedImage, layout.SourceFile);
                }
            }
            nebula.enabled = !backdrop.HasImage && !(backdrop.Override?.Color.HasValue ?? false);
            UpdateSplashPanels();
            UpdateLabels();
            DrawCharacters();
            DrawMaps();
            DrawPreview();
            UpdateStart();
            if (!results.Root.gameObject.activeSelf) CloseResults();
        }

        void UpdateSplashPanels()
        {
            UpdateSplashPanel(charList);
            UpdateSplashPanel(preview);
            UpdateSplashPanel(skinPicker);
            UpdateSplashPanel(mapList);
            footerFill.color = SplashPanelColor(Panel);
        }

        void UpdateSplashPanel(Control control)
        {
            if (!control.HasImage && !(control.Override?.Color.HasValue ?? false))
                control.Fill.color = SplashPanelColor(control.DefaultColor);
        }

        Color SplashPanelColor(Color color)
        {
            if (splashVisible) color.a = SplashPanelOpacity;
            return color;
        }

        internal void SyncScreen()
        {
            UpdatePathDisplay();
            if (Screen.height == screenHeight && Screen.width == screenWidth) return;
            screenHeight = Screen.height;
            screenWidth = Screen.width;
            UpdateLabels();
            DrawPreview();
        }

        void UpdateLabels()
        {
            SetText(backdrop, "", 24, Body);
            SetText(elements["title"], "星计划", 70, StarTheme.Title);
            SetText(elements["logo"], "S T A R   P L A N", 19, Muted);
            SetText(charList, "群星", 33, StarTheme.Title);
            SetText(mapList, "星图", 33, StarTheme.Title);
            SetText(skinPicker, "皮肤", 23, StarTheme.Title);
            SetText(roleTabs, "", 18, Muted);
            Place(roles, 0, string.IsNullOrEmpty(roleTabs.Label.text) ? 0 : .34f, 1, 1);
            var pathField = elements["pathField"];
            inputHint.text = pathField.Override?.Text ?? "包根目录或 ZIP 的路径";
            inputHint.color = pathField.Override?.TextColor ?? Muted;
            inputHint.fontSize = FontSize(pathField, 20);
            pathDisplay.color = pathField.Override?.TextColor ?? Body;
            pathDisplay.fontSize = path.textComponent.fontSize = FontSize(pathField, 21);
            displayedPath = null;
            UpdatePathDisplay();
            SetText(elements["readButton"], "读取", 22, Body);
            SetText(elements["pickFolder"], "选目录", 22, Body);
            SetText(elements["pickZip"], "选 ZIP", 22, Body);
            SetText(results, summary, 22, Body);
            SetText(launch, "启程", 36, Background);
            UpdateStart();
        }

        void UpdatePathDisplay()
        {
            string raw = path.text;
            float width = pathDisplay.rectTransform.rect.width;
            bool focused = path.isFocused;
            if (raw == displayedPath && width == displayedPathWidth && focused == editingPath) return;
            displayedPath = raw;
            displayedPathWidth = width;
            editingPath = focused;
            var tint = pathDisplay.color;
            path.textComponent.color = focused ? tint : new Color(tint.r, tint.g, tint.b, 0);
            pathDisplay.enabled = !focused;
            if (focused || string.IsNullOrEmpty(raw))
            {
                pathDisplay.text = "";
                return;
            }

            string shown = raw.Replace('/', (char)92);
            var settings = pathDisplay.GetGenerationSettings(Vector2.zero);
            float available = width * pathDisplay.pixelsPerUnit;
            if (available > 0 && pathMeasure.GetPreferredWidth(shown, settings) > available)
            {
                int slash = shown.LastIndexOf((char)92);
                string tail = slash >= 0 ? shown.Substring(slash) : shown;
                if (pathMeasure.GetPreferredWidth("…" + tail, settings) <= available) shown = "…" + tail;
                else
                {
                    int first = 0;
                    while (first + 1 < tail.Length && pathMeasure.GetPreferredWidth("…" + tail.Substring(first), settings) > available)
                        first += char.IsHighSurrogate(tail[first]) ? 2 : 1;
                    shown = "…" + tail.Substring(first);
                }
            }
            pathDisplay.text = shown;
        }

        void SetText(Control element, string value, int size, Color tint)
        {
            element.Label.text = element.Override?.Text ?? value;
            element.Label.fontSize = FontSize(element, size);
            element.Label.color = element.Override?.TextColor ?? tint;
        }

        int FontSize(Control element, int fallback) => element.Override?.FontSize is float percent
            ? Mathf.Max(1, Mathf.RoundToInt(Screen.height / Mathf.Max(.01f, canvas.scaleFactor) * percent / 100f))
            : fallback;

        void UpdateStart()
        {
            bool ready = (randomPick ? heroes.Count != 0 : selectedHero != null) && selectedMap != null;
            start.interactable = ready && !busy;
            bool native = ready && !launch.HasImage && !(launch.Override?.Color.HasValue ?? false);
            launch.Fill.sprite = native ? StarTheme.GoldGradient(43) : StarTheme.RoundFill(43);
            launch.Fill.color = native ? Color.white : ready ? (launch.HasImage ? Color.clear : launch.Override?.Color ?? Primary) : StarTheme.SolidPanel;
            launchGlow.enabled = native;
            launch.Label.color = ready ? launch.Override?.TextColor ?? Background : Muted;
            if (launch.Art) launch.Art.color = ready ? Color.white : new Color(.42f, .44f, .48f, .32f);
        }

        void DrawCharacters()
        {
            Clear(roles);
            Clear(characters);
            for (int i = 0; i < Roles.Length; i++)
            {
                var role = Roles[i];
                bool active = currentRole == role.Id;
                var tab = Node(roles, role.Label, (i + .055f) / 8, 0, (i + .945f) / 8, 1);
                var fill = Surface(tab, active ? Gold : roleTabs.Override?.Color ?? Panel, Border, 19);
                Button(tab, fill, () =>
                {
                    if (busy || currentRole == role.Id) return;
                    currentRole = role.Id;
                    DrawCharacters();
                    characterScroll.verticalNormalizedPosition = 1;
                });
                string artwork = role.Id.Length == 0 ? "star_white" : "role_" + role.Id;
                var badge = Square(Node(tab, "Role figure", .20f, .10f, .80f, .61f));
                StarTheme.Image(badge, artwork, active ? new Color32(71, 44, 34, 255) : Color.white);
                Label(tab, role.Label, 15, active ? Background : Body,
                    TextAnchor.MiddleCenter, .01f, .57f, .99f, .98f).verticalOverflow = VerticalWrapMode.Overflow;
            }

            foreach (var hero in heroes)
            {
                if (currentRole.Length > 0 && !hero.Roles.Contains(currentRole, StringComparer.OrdinalIgnoreCase)) continue;
                bool selected = !randomPick && hero == selectedHero;
                var card = ListCard(characters, hero.Name, 87, selected, () => { if (!randomPick) selectHero?.Invoke(hero); },
                    selected ? "ui_click" : "ui_confirm");
                if (randomPick) card.GetComponent<Button>().interactable = false;
                var tile = Square(Node(card, "Planet portrait", .021f, .094f, .188f, .906f));
                new HeroPortraitBadge(tile, 29, "Pack image").Set(portraits, hero, null);
                Label(card, hero.Name, 26, selected ? StarTheme.Title : Body,
                    TextAnchor.MiddleLeft, .210f, .11f, .91f, .55f);
                Label(card, RoleCaption(hero), 18, Muted, TextAnchor.MiddleLeft, .213f, .54f, .92f, .91f);
                if (selected)
                {
                    var flare = StarTheme.Star(Square(Node(card, "Selected star", .887f, .26f, .977f, .74f)));
                    StarTheme.Pulse(flare);
                }
            }
        }

        void DrawMaps()
        {
            Clear(maps);
            foreach (var map in availableMaps)
            {
                bool selected = map == selectedMap;
                var card = ListCard(maps, map.Name, selected ? 214 : 84, selected, () => selectMap?.Invoke(map));
                var tile = selected ? Node(card, "Map thumbnail", .025f, .041f, .975f, .733f)
                    : Node(card, "Map thumbnail", .027f, .115f, .251f, .885f);
                AddMapThumbnail(tile, map.Name, map.Id, map.PreviewPath, selected ? 57 : 23);
                if (selected)
                {
                    var caption = Label(card, map.Name, 29, StarTheme.Title, TextAnchor.MiddleLeft, .036f, .742f, .950f, .986f);
                    caption.font = StarTheme.TitleFont;
                    StarTheme.Star(Square(Node(card, "Selected map star", .868f, .764f, .974f, .965f)));
                }
                else Label(card, map.Name, 22, Body, TextAnchor.MiddleLeft, .282f, .09f, .978f, .91f);
            }
            if (availableMaps.Count == 0) Label(maps, "没有可选地图。", 20, Muted, TextAnchor.MiddleLeft);
        }

        void DrawPreview()
        {
            Clear(portrait);
            Clear(skins);
            emptyCircleStar = null;
            bool hasSelection = selectedHero != null && !randomPick;
            skinPicker.Root.gameObject.SetActive(hasSelection && (skinPicker.Override?.Visible ?? true));
            var display = Square(Node(portrait, "Hero star chart", .075f, .005f, .925f, .824f));
            heroChart = display;
            StarTheme.Astrolabe(display, roomyInner: true);
            if (!hasSelection)
            {
                emptyCircleStar = StarTheme.Star(Square(Node(display, "Unselected star", .294f, .294f, .706f, .706f)));
                StarTheme.Pulse(emptyCircleStar, .62f);
                SyncBackgroundCircle();
                string message = heroes.Count == 0 ? "还没有人物包，点左下角读取" :
                    randomPick ? "启程后随机分配人物" : "在左侧选择人物";
                Label(portrait, preview.Override?.Text ?? message, FontSize(preview, 26),
                    preview.Override?.TextColor ?? Muted, TextAnchor.MiddleCenter, .04f, .832f, .96f, .971f);
                return;
            }

            SyncBackgroundCircle();
            var tile = Node(display, "Large portrait", .235f, .235f, .765f, .765f);
            new HeroPortraitBadge(tile, 112, "Pack image").Set(portraits, selectedHero, selectedSkin);
            var title = Label(portrait, preview.Override?.Text ?? selectedHero.Name, FontSize(preview, 39),
                preview.Override?.TextColor ?? StarTheme.Title, TextAnchor.MiddleCenter, .03f, .811f, .97f, .901f);
            title.font = StarTheme.TitleFont;
            title.verticalOverflow = VerticalWrapMode.Overflow;
            var roleList = selectedHero.Roles;
            for (int i = 0; i < roleList.Count; i++)
            {
                float left = .5f - roleList.Count * .065f + .13f * i;
                var pill = Node(portrait, "Role " + roleList[i], left + .008f, .925f, left + .122f, .982f);
                StarTheme.PanelImage(pill, new Color32(53, 48, 72, 208), 16);
                Label(pill, StarTheme.Role(roleList[i]), 17, StarTheme.Title,
                    TextAnchor.MiddleCenter, 0, 0, 1, 1).verticalOverflow = VerticalWrapMode.Overflow;
            }

            SkinCard(null);
            foreach (var skin in selectedHero.Skins) SkinCard(skin);
        }

        void SyncBackgroundCircle()
        {
            bool selected = selectedHero != null && !randomPick;
            bool show = !splashVisible && !selected && background?.HasCharacter == true;
            backgroundHost.gameObject.SetActive(show);
            if (heroChart) heroChart.gameObject.SetActive(!splashVisible || selected);
            if (emptyCircleStar) emptyCircleStar.gameObject.SetActive(!show);
        }

        void SkinCard(SkinPack skin)
        {
            string name = skin?.Name ?? "默认皮肤";
            bool selected = skin == selectedSkin;
            var card = Node(skins, name, 0, 0, 1, 1);
            card.gameObject.AddComponent<UiLayoutElement>().preferredWidth = 83;
            var clickArea = card.gameObject.AddComponent<Image>();
            clickArea.color = Color.clear;
            Button(card, clickArea, () => selectSkin?.Invoke(skin), sound: selected ? "ui_click" : "ui_confirm");
            var bead = Square(Node(card, "Skin star", .10f, .025f, .90f, .725f));
            if (selected) StarTheme.Image(bead, "skill_ring");
            var tile = Node(bead, "Skin thumbnail", .109f, .109f, .891f, .891f);
            new HeroPortraitBadge(tile, 23, "Pack image").Set(portraits, selectedHero, skin);
            var label = Label(card, name, 14, selected ? Gold : Muted,
                TextAnchor.MiddleCenter, .015f, .735f, .985f, .981f);
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 10;
            label.resizeTextMaxSize = 14;
        }

        static string RoleCaption(HeroPack hero) => string.Join("  /  ", hero.Roles.Select(StarTheme.Role));

        RectTransform ListCard(RectTransform parent, string name, float height, bool selected, Action click,
            string sound = "ui_click")
        {
            var card = Node(parent, name, 0, 0, 1, 1);
            card.gameObject.AddComponent<UiLayoutElement>().preferredHeight = height;
            var fill = Surface(card, selected ? new Color32(62, 48, 59, 195) :
                new Color32(17, 19, 52, 169), selected ? Gold : Border);
            Button(card, fill, click, sound: sound);
            return card;
        }

        void AddMapThumbnail(RectTransform tile, string name, string id, string file, int initialSize)
        {
            StarTheme.MapNebula(tile, id);
            string first = string.IsNullOrEmpty(name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(name);
            var initial = Label(tile, first, initialSize, StarTheme.Title, TextAnchor.MiddleCenter);
            initial.font = StarTheme.TitleFont;
            initial.verticalOverflow = VerticalWrapMode.Overflow;
            if (file != null) _ = ShowTileArt(tile, file, initial);
        }

        async Task ShowTileArt(RectTransform tile, string file, Text initial)
        {
            var texture = await TextureFor(file);
            if (!tile || !texture || disposed) return;
            var artNode = Node(tile, "Pack image", 0, 0, 1, 1);
            var art = artNode.gameObject.AddComponent<RawImage>();
            art.texture = texture;
            art.raycastTarget = false;
            if (initial) initial.enabled = false;
            float aspect = ((float)texture.width / texture.height) /
                Mathf.Max(.01f, tile.rect.width / Mathf.Max(1, tile.rect.height));
            if (aspect > 1) art.uvRect = new Rect((1 - 1 / aspect) / 2, 0, 1 / aspect, 1);
            else if (aspect < 1) art.uvRect = new Rect(0, (1 - aspect) / 2, 1, aspect);
        }
        async Task ShowLayoutArt(string name, Control control, string file, string sharedImage, string sourceFile)
        {
            var texture = await TextureFor(file);
            bool invalid = !texture;
            if (invalid && sharedImage != null && sharedImage != file) texture = await TextureFor(sharedImage);
            if (disposed || !control.Art || control.ImagePath != file) return;
            if (invalid)
                LayoutWarning?.Invoke(new PackDiagnostic(PackSeverity.Warning, sourceFile, 0,
                    name + " 的图片无法显示，已回退。"));
            if (!texture) return;
            control.Art.texture = texture;
            control.Art.gameObject.SetActive(true);
            control.Fill.color = Color.clear;
            if (control == backdrop) { stars.enabled = false; nebula.enabled = false; }
            if (control == launch) UpdateStart();
        }

        Task<Texture2D> TextureFor(string file)
        {
            if (!textures.TryGetValue(file, out var work)) textures.Add(file, work = ReadTexture(file));
            return work;
        }

        async Task<Texture2D> ReadTexture(string file)
        {
            try
            {
                byte[] data = await Task.Run(() => File.ReadAllBytes(file));
                if (disposed) return null;
                var texture = new Texture2D(2, 2);
                if (ImageConversion.LoadImage(texture, data, true)) return texture;
                Object.Destroy(texture);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is UnityException)
            {
                Debug.LogWarning("[StarPlan] 无法显示包内图片。");
            }
            return null;
        }

        internal void Dispose()
        {
            disposed = true;
            if (background != null) background.CharacterChanged -= SyncBackgroundCircle;
            splashBackdrop.Dispose();
            foreach (var task in textures.Values)
                if (task.Status == TaskStatus.RanToCompletion && task.Result) Object.Destroy(task.Result);

        }

        Control NewControl(string name, LayoutAnchor anchor, float x, float y, float w, float h,
            Color? color = null, bool flat = false, int radius = 14)
        {
            var node = Node(root, name, 0, 0, 1, 1);
            var control = new Control { Root = node, Anchor = anchor, X = x, Y = y, W = w, H = h,
                DefaultColor = color ?? Color.clear };
            if (color.HasValue || flat)
            {
                if (flat)
                {
                    control.Fill = node.gameObject.AddComponent<Image>();
                    control.Fill.raycastTarget = false;
                    control.Fill.color = control.DefaultColor;
                }
                else control.Fill = Surface(node, control.DefaultColor, Border, radius);
            }
            else
            {
                control.Fill = node.gameObject.AddComponent<Image>();
                control.Fill.raycastTarget = false;
                control.Fill.color = Color.clear;
            }
            elements.Add(name, control);
            return control;
        }

        Image Surface(RectTransform node, Color color, Color borderColor, int radius = 14)
        {
            var edge = node.gameObject.AddComponent<Image>();
            edge.sprite = StarTheme.RoundBorder(radius);
            edge.type = Image.Type.Sliced;
            edge.fillCenter = false;
            edge.color = borderColor;
            edge.raycastTarget = false;
            var inset = Node(node, "Fill", 0, 0, 1, 1);
            var image = inset.gameObject.AddComponent<Image>();
            image.sprite = StarTheme.RoundFill(radius);
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
        Button ControlButton(Control element, string text, int size, Color tint, Action click, bool transparent = false,
            string sound = "ui_click")
        {
            element.Label = Label(element.Root, text, size, tint, TextAnchor.MiddleCenter, .03f, 0, .97f, 1);
            element.Label.verticalOverflow = VerticalWrapMode.Overflow;
            return Button(element.Root, element.Fill, click, transparent, sound);
        }

        static Button Button(RectTransform node, Graphic target, Action click, bool transparent = false,
            string sound = "ui_click")
        {
            var button = UiSound.AddButton(node, target, click, sound);
            var colors = button.colors;
            colors.highlightedColor = transparent ? Color.white : new Color(.91f, .95f, 1);
            colors.pressedColor = new Color(.81f, .88f, .98f);
            colors.selectedColor = Color.white;
            colors.disabledColor = Color.white;
            button.colors = colors;
            return button;
        }

        Text Label(RectTransform parent, string value, int size, Color tint, TextAnchor align,
            float left = 0, float top = 0, float right = 1, float bottom = 1)
        {
            var label = Node(parent, "Text", left, top, right, bottom).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.color = tint;
            label.alignment = align;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.text = value;
            return label;
        }

        static ScrollRect Scroll(RectTransform parent, string name, float left, float top, float right, float bottom,
            bool horizontal = false)
        {
            var viewport = Node(parent, name, left, top, right, bottom);
            var hit = viewport.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Node(viewport, "Items", 0, 0, horizontal ? 0 : 1, horizontal ? 1 : 0);
            content.pivot = new Vector2(0, 1);
            var layout = horizontal
                ? (HorizontalOrVerticalLayoutGroup)content.gameObject.AddComponent<HorizontalLayoutGroup>()
                : content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(3, 3, 3, 3);
            layout.spacing = 8;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = !horizontal;
            layout.childForceExpandHeight = horizontal;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            if (horizontal) fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            else fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = horizontal;
            scroll.vertical = !horizontal;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 100; // 默认 1 几乎滚不动；100 约一格一行人物卡。
            return scroll;
        }

        static RectTransform Node(RectTransform parent, string name, float left, float top, float right, float bottom)
        {
            var node = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            node.SetParent(parent, false);
            Place(node, left, top, right, bottom);
            return node;
        }

        static RectTransform Square(RectTransform slot)
        {
            var square = Node(slot, "Square", 0, 0, 1, 1);
            square.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            return square;
        }

        static void Place(RectTransform node, float left, float top, float right, float bottom)
        {
            node.anchorMin = new Vector2(left, 1 - bottom);
            node.anchorMax = new Vector2(right, 1 - top);
            node.offsetMin = node.offsetMax = Vector2.zero;
        }

        static void Clear(RectTransform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                child.gameObject.SetActive(false);
                Object.Destroy(child.gameObject);
            }
        }
    }
}

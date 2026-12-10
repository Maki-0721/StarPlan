using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class StarCodexView : IDisposable
    {
        static readonly string[] Slots = { "Q", "W", "E", "R" };
        readonly Action<HeroPack, SkinPack, bool> background;
        readonly RectTransform root, rows, details, previewHost;
        readonly ScrollRect list;
        readonly Text title, listTitle;
        readonly StarHeroPreview preview;
        readonly CombatTooltip combatTooltip;
        readonly HeroPortraits portraits;
        readonly Dictionary<ContentPack, Image> listSurfaces = new Dictionary<ContentPack, Image>();
        readonly Dictionary<string, Task<Texture2D>> textures = new Dictionary<string, Task<Texture2D>>(PackFiles.NameComparer);
        ScrollRect skinChoices;
        HeroPack selectedHero;
        SkinPack selectedSkin;
        bool choosingBackground, disposed;

        internal bool IsOpen => root.gameObject.activeSelf;

        internal StarCodexView(Transform parent, Action onBack, Action<HeroPack, SkinPack, bool> onBackground, HeroPortraits portraits)
        {
            background = onBackground;
            this.portraits = portraits;
            var canvas = new GameObject("Star Codex", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.transform.SetParent(parent, false);
            root = canvas.GetComponent<RectTransform>();
            var overlay = canvas.GetComponent<Canvas>();
            overlay.renderMode = RenderMode.ScreenSpaceOverlay;
            overlay.sortingOrder = 90;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            StarTheme.PaintBackground(root);
            title = Label(root, "图鉴标题", "", 51, .055f, .033f, .7f, .121f, StarTheme.Title, heading: true);
            StarTheme.Constellation(StarTheme.Node(root, "Title constellation", .242f, .049f, .372f, .105f));
            var back = StarTheme.Node(root, "图鉴返回", .825f, .051f, .951f, .108f);
            Button(back, "返回", StarTheme.Panel, onBack, StarTheme.Title, sound: null);

            var rail = StarTheme.Node(root, "Codex index", .05f, .145f, .3f, .935f);
            StarTheme.PanelImage(rail);
            StarTheme.Corners(rail);
            listTitle = Label(rail, "索引标题", "", 26, .085f, .018f, .92f, .116f, StarTheme.Title, heading: true);
            list = Scroll(rail, "Codex selection", .045f, .112f, .955f, .966f, false);
            rows = list.content;

            var panel = StarTheme.Node(root, "Codex detail panel", .319f, .145f, .951f, .935f);
            StarTheme.PanelImage(panel);
            StarTheme.Corners(panel);
            details = StarTheme.Node(panel, "Codex details", 0, 0, 1, 1);
            previewHost = StarTheme.Node(panel, "Codex hero turntable", .02f, .18f, .57f, .786f);
            preview = new StarHeroPreview(previewHost, true);
            combatTooltip = CombatTooltip.Create(root, StarTheme.BodyFont);
            root.gameObject.SetActive(false);
        }

        internal void ShowHeroes(PackSnapshot snapshot, bool pickBackground = false, HeroPack selected = null, SkinPack skin = null)
        {
            Open(pickBackground ? "更换背景" : "英雄图鉴", "英雄");
            choosingBackground = pickBackground;
            var heroes = snapshot?.Heroes;
            if (heroes != null)
                foreach (var hero in heroes)
                    AddCard(hero, hero.PortraitPath, string.Join(" · ", hero.Roles.Select(StarTheme.Role)),
                        () => SelectHero(hero, selectedHero == hero ? selectedSkin : null));
            if (selected != null && heroes != null) selected = heroes.FirstOrDefault(hero =>
                PackFiles.NameComparer.Equals(hero.Id, selected.Id));
            selected ??= heroes?.FirstOrDefault();
            if (skin != null) skin = selected?.Skins.FirstOrDefault(item => PackFiles.NameComparer.Equals(item.Id, skin.Id));
            SelectHero(selected, skin);
        }

        internal void ShowMaps(PackSnapshot snapshot, MapPack selected = null)
        {
            Open("地图图鉴", "地图");
            choosingBackground = false;
            var maps = snapshot?.Maps;
            if (maps != null)
                foreach (var map in maps)
                    AddCard(map, map.PreviewPath, map.Match == null ? "试验场" : $"每队 {map.Match.Seats.Count} 席", () => SelectMap(map));
            if (selected != null && maps != null) selected = maps.FirstOrDefault(map =>
                PackFiles.NameComparer.Equals(map.Id, selected.Id));
            SelectMap(selected ?? maps?.FirstOrDefault());
        }

        internal void Hide()
        {
            if (!root || !root.gameObject.activeSelf) return;
            ClearContents();
            UiSound.SetPanel(root, false);
        }

        void ClearContents()
        {
            preview.Set(null);
            Clear(details);
            Clear(rows);
            listSurfaces.Clear();
            skinChoices = null;
            ReleaseTextures();
        }

        void Open(string heading, string index)
        {
            if (root.gameObject.activeSelf) ClearContents();
            UiSound.SetPanel(root, true);
            list.verticalNormalizedPosition = 1;
            title.text = heading;
            listTitle.text = index;
        }

        void AddCard(ContentPack pack, string picture, string summary, Action select)
        {
            var row = StarTheme.Node(rows, pack.Name, 0, 0, 1, 1);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 81;
            listSurfaces[pack] = Button(row, null, new Color32(21, 24, 63, 200), select, StarTheme.Ink, 12);
            Portrait(row, "Card portrait", pack.Id, pack.Name, picture, .029f, .113f, .19f, .887f, pack as HeroPack);
            Label(row, "Card name", pack.Name, 24, .224f, .08f, .966f, .55f, StarTheme.Ink);
            Label(row, "Card summary", summary, 17, .224f, .58f, .966f, .949f, StarTheme.Muted);
        }

        void Highlight(ContentPack current)
        {
            foreach (var choice in listSurfaces)
                choice.Value.color = choice.Key == current ? new Color32(101, 84, 97, 229) : new Color32(21, 24, 63, 200);
        }

        void SelectHero(HeroPack hero, SkinPack skin)
        {
            float scrollPosition = hero == selectedHero && skinChoices ? skinChoices.horizontalNormalizedPosition : 0;
            selectedHero = hero;
            selectedSkin = skin;
            skinChoices = null;
            Clear(details);
            Highlight(hero);
            previewHost.gameObject.SetActive(hero != null);
            preview.Set(hero, skin, portraits);
            if (hero == null)
            {
                Empty("还没有可以查看的英雄。");
                if (choosingBackground)
                    DetailButton("使用默认背景", .73f, .858f, .945f, .94f, () => background(null, null, false), false);
                return;
            }

            Label(details, "Hero name", hero.Name, 42, .05f, .048f, .92f, .137f, StarTheme.Title, heading: true);
            bool hasModel = StarHeroPreview.HasModel(hero, skin);
            if (hasModel)
            {
                DetailButton("立绘", .17f, .79f, .295f, .844f, () => preview.Set(hero, skin, portraits), false);
                DetailButton("3D 模型", .312f, .79f, .437f, .844f, () => preview.Set(hero, skin, showModel: true), false);
            }
            RoleBadges(hero);
            var skills = StarTheme.Node(details, "Hero skill list", .588f, .219f, .955f, .799f);
            StarTheme.PanelImage(skills, new Color32(10, 13, 46, 172));
            Label(skills, "Skills header", "技能", 27, .052f, .035f, .924f, .139f, StarTheme.Title, heading: true);
            var scroll = Scroll(skills, "Skill details", .042f, .155f, .955f, .957f, false);
            var shown = new HashSet<(string, BattleSkill)>();
            foreach (string slot in Slots)
            {
                hero.Battle.StartSkills.TryGetValue(slot, out string skillId);
                hero.Battle.Skills.TryGetValue(skillId ?? "", out var skill);
                SkillRow(scroll.content, slot, skill);
                if (skill != null) shown.Add((slot, skill));
            }
            foreach (var effect in hero.Battle.Effects.Values.OrderBy(effect => effect.Order))
            {
                if (effect.Type != BattleEffectType.SetSkill) continue;
                string slot = effect.Text("slot")?.ToUpperInvariant();
                string skillId = effect.Text("skill");
                if (!Slots.Contains(slot) || skillId == null || !hero.Battle.Skills.TryGetValue(skillId, out var variant) ||
                    !shown.Add((slot, variant))) continue;
                SkillRow(scroll.content, slot, variant);
            }
            if (hero.Battle.StartState != null && hero.Battle.States.TryGetValue(hero.Battle.StartState, out var passive) &&
                SkillBadges.HasDetails(passive))
                SkillRow(scroll.content, "被", passive.DisplayName, passive.Description, passive.IconPath);
            foreach (var attack in hero.Battle.Attacks.Values.Where(SkillBadges.HasDetails))
                SkillRow(scroll.content, "普", attack);

            if (hero.Skins.Count != 0)
            {
                skinChoices = Skins(hero, skin);
                if (scrollPosition > 0)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(skinChoices.content);
                    skinChoices.horizontalNormalizedPosition = scrollPosition;
                }
            }
            if (choosingBackground)
            {
                DetailButton("默认星云", .55f, .858f, .678f, .942f, () => background(null, null, false), false);
                bool hasSplash = hero.SplashFor(skin) != null;
                if (hasModel)
                    DetailButton("设为 3D 背景", .691f, .858f, .817f, .942f, () => background(hero, skin, false), !hasSplash);
                if (hasSplash)
                    DetailButton("立绘铺满", .83f, .858f, .956f, .942f, () => background(hero, skin, true), true);
            }
        }

        void RoleBadges(HeroPack hero)
        {
            for (int i = 0; i < hero.Roles.Count; i++)
            {
                string role = hero.Roles[i];
                float x = .049f + i * .105f;
                var badge = StarTheme.Node(details, "Role " + role, x, .148f, x + .095f, .197f);
                StarTheme.PanelImage(badge, new Color32(68, 62, 103, 185), 19);
                var icon = StarTheme.Node(badge, "Role icon", .05f, .12f, .3f, .88f);
                StarTheme.Image(icon, "role_" + role, StarTheme.Gold);
                Label(badge, "Role name", StarTheme.Role(role), 17, .34f, .02f, .96f, .98f, StarTheme.Title);
            }
        }

        void SkillRow(RectTransform container, string slot, BattleSkill skill)
        {
            var row = SkillRow(container, slot, skill?.DisplayName, skill?.Description, skill?.IconPath);
            if (skill != null)
                combatTooltip.Bind(row, () => CombatDescriptions.Skill(selectedHero?.Battle, skill, slot, 1));
        }

        RectTransform SkillRow(RectTransform container, string slot, string name, string explanation, string icon)
        {
            var row = StarTheme.Node(container, "Skill " + slot, 0, 0, 1, 1);
            bool description = !string.IsNullOrWhiteSpace(explanation);
            bool named = !string.IsNullOrWhiteSpace(name);
            float rowHeight = named ? 82 : 58;
            if (description)
                rowHeight = Mathf.Max(114, 56 + Mathf.Ceil(explanation.Length / 17f) * 25);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
            StarTheme.PanelImage(row, new Color32(34, 34, 78, 169), 10);
            var border = StarTheme.Square(StarTheme.Node(row, "Skill ring", .025f, 6 / rowHeight, .141f, 52 / rowHeight));
            var center = StarTheme.Node(border, "Skill icon mask", .09f, .09f, .91f, .91f);
            StarTheme.RoundMask(center);
            var key = Label(center, "Skill binding", slot, 24, .04f, .02f, .96f, .98f,
                StarTheme.Gold, TextAnchor.MiddleCenter, true);
            if (!string.IsNullOrEmpty(icon))
            {
                var art = StarTheme.Node(center, "Skill icon", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
                art.raycastTarget = art.enabled = false;
                _ = ApplyArt(art, icon, 1, key);
            }
            StarTheme.Image(border, "skill_ring");
            if (named)
                Label(row, "Skill name", name, 23, .166f, 6 / rowHeight, .967f,
                    43 / rowHeight, StarTheme.Title, heading: true);
            if (description)
            {
                var text = Label(row, "Skill description", explanation, 18, .166f, (named ? 43 : 12) / rowHeight,
                    .958f, 1 - 8 / rowHeight, StarTheme.Ink, TextAnchor.UpperLeft);
                text.resizeTextForBestFit = false;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
            }
            else
                Label(row, "Skill description placeholder", "未写技能说明", 18, .166f,
                    (named ? 43 : 9) / rowHeight, .958f, 1 - 9 / rowHeight, StarTheme.Muted);
            return row;
        }

        ScrollRect Skins(HeroPack hero, SkinPack skin)
        {
            Label(details, "Skins caption", "皮肤", 22, .058f, .771f, .499f, .828f, StarTheme.Title, heading: true);
            var choices = Scroll(details, "Skin choices", .055f, .83f, choosingBackground ? .55f : .914f, .958f, true);
            AddSkin(null);
            foreach (var item in hero.Skins) AddSkin(item);
            return choices;

            void AddSkin(SkinPack option)
            {
                string name = option?.Name ?? "原皮";
                var node = StarTheme.Node(choices.content, name, 0, 0, 1, 1);
                node.gameObject.AddComponent<LayoutElement>().preferredWidth = 107f;
                Button(node, null, option == skin ? new Color32(107, 85, 98, 231) :
                    new Color32(28, 29, 72, 187), () => SelectHero(hero, option), StarTheme.Ink);
                Portrait(node, "Skin portrait", option?.Id ?? hero.Id, name, option?.PortraitPath ?? hero.PortraitPath,
                    .232f, .024f, .768f, .665f, hero, option);
                Label(node, "Skin name", name, 16, .031f, .69f, .969f, .966f, StarTheme.Ink, TextAnchor.MiddleCenter);
            }
        }

        void SelectMap(MapPack map)
        {
            selectedHero = null;
            selectedSkin = null;
            previewHost.gameObject.SetActive(false);
            preview.Set(null);
            Clear(details);
            Highlight(map);
            if (map == null)
            {
                Empty("还没有可以查看的地图。");
                return;
            }

            Label(details, "Map name", map.Name, 42, .051f, .045f, .949f, .14f, StarTheme.Title, heading: true);
            var picture = StarTheme.Node(details, "Map picture", .055f, .168f, .675f, .921f);
            StarTheme.PanelImage(picture, new Color32(35, 37, 86, 180));
            StarTheme.MapNebula(StarTheme.Node(picture, "Map art", .015f, .02f, .985f, .98f), map.Id);
            var first = Label(picture, "Map initial", Initial(map.Name), 138, .15f, .112f, .85f, .882f,
                StarTheme.Title, TextAnchor.MiddleCenter, true);
            if (map.PreviewPath != null)
            {
                var art = StarTheme.Node(picture, "Map preview", .015f, .02f, .985f, .98f).gameObject.AddComponent<RawImage>();
                art.raycastTarget = false;
                art.enabled = false;
                var ratio = art.gameObject.AddComponent<AspectRatioFitter>();
                ratio.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
                _ = ApplyArt(art, map.PreviewPath, null, first, ratio);
            }
            var features = StarTheme.Node(details, "Map features", .709f, .168f, .949f, .921f);
            StarTheme.PanelImage(features, new Color32(10, 13, 46, 171));
            var rules = map.Match;
            Feature("席位", rules == null ? "试验场" : $"每队 {rules.Seats.Count} 席", .073f);
            Feature("防御塔", YesNo(rules != null && rules.Towers.Count > 0), .295f);
            Feature("兵线", YesNo(rules?.Wave != null), .517f);
            Feature("野怪", YesNo(rules != null && rules.Camps.Any(camp => camp.Members.Count > 0)), .739f);

            void Feature(string name, string value, float top)
            {
                Label(features, name + " title", name, 21, .092f, top, .903f, top + .066f, StarTheme.Muted);
                Label(features, name + " value", value, 29, .092f, top + .069f, .903f,
                    top + .169f, StarTheme.Title, heading: true);
            }
        }

        void Empty(string message) => Label(details, "Empty codex", message, 26, .10f, .35f, .90f, .65f,
            StarTheme.Muted, TextAnchor.MiddleCenter);

        void DetailButton(string name, float left, float top, float right, float bottom, Action action, bool primary)
        {
            var node = StarTheme.Node(details, name, left, top, right, bottom);
            Button(node, name, primary ? StarTheme.Gold : StarTheme.Panel, action,
                primary ? StarTheme.Space : StarTheme.Title, 16);
        }

        void Portrait(RectTransform parent, string label, string id, string name, string path,
            float left, float top, float right, float bottom, HeroPack hero = null, SkinPack skin = null)
        {
            var circle = StarTheme.Square(StarTheme.Node(parent, label, left, top, right, bottom));
            if (hero != null)
            {
                new HeroPortraitBadge(circle, 25, "Planet art").Set(portraits, hero, skin);
                return;
            }
            StarTheme.RoundMask(circle);
            var tint = StarTheme.Node(circle, "Planet tint", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            tint.sprite = StarTheme.Planet(id);
            tint.raycastTarget = false;
            var first = Label(circle, "Planet initial", Initial(name), 25, 0, 0, 1, 1, StarTheme.Title,
                TextAnchor.MiddleCenter, true);
            if (path == null) return;
            var art = StarTheme.Node(circle, "Planet art", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            art.raycastTarget = false;
            art.enabled = false;
            _ = ApplyArt(art, path, 1, first);
        }

        static string Initial(string name) => string.IsNullOrEmpty(name) ? "?" : StringInfo.GetNextTextElement(name);
        static string YesNo(bool value) => value ? "有" : "无";

        async Task ApplyArt(RawImage view, string path, float? crop, Text fallback, AspectRatioFitter ratio = null)
        {
            if (!textures.TryGetValue(path, out var load)) textures[path] = load = StarHeroPreview.ReadImage(path);
            var asset = await load;
            if (disposed || !view || !view.gameObject.activeInHierarchy || !asset) return;
            view.texture = asset;
            if (crop.HasValue) view.uvRect = StarHeroPreview.CenterCrop(asset, crop.Value);
            if (ratio) ratio.aspectRatio = (float)asset.width / asset.height;
            view.enabled = true;
            if (fallback) fallback.enabled = false;
        }

        void ReleaseTextures()
        {
            foreach (var task in textures.Values) _ = DestroyWhenReady(task);
            textures.Clear();
        }

        static async Task DestroyWhenReady(Task<Texture2D> task)
        {
            var asset = await task;
            if (asset) Object.Destroy(asset);
        }

        static ScrollRect Scroll(RectTransform parent, string name, float left, float top, float right, float bottom,
            bool horizontal)
        {
            var area = StarTheme.Node(parent, name, left, top, right, bottom);
            var scroll = area.gameObject.AddComponent<ScrollRect>();
            var viewport = StarTheme.Node(area, "Scroll viewport", 0, 0, 1, 1);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hitPlane = viewport.gameObject.AddComponent<Image>();
            hitPlane.color = Color.clear;
            var body = StarTheme.Node(viewport, "Scroll rows", 0, 0, 1, 1);
            body.anchorMin = horizontal ? new Vector2(0, 0) : new Vector2(0, 1);
            body.anchorMax = horizontal ? new Vector2(0, 1) : new Vector2(1, 1);
            body.pivot = horizontal ? new Vector2(0, .5f) : new Vector2(.5f, 1);
            body.sizeDelta = Vector2.zero;
            body.anchoredPosition = Vector2.zero;
            HorizontalOrVerticalLayoutGroup arranger = horizontal ?
                (HorizontalOrVerticalLayoutGroup)body.gameObject.AddComponent<HorizontalLayoutGroup>() :
                body.gameObject.AddComponent<VerticalLayoutGroup>();
            arranger.childControlWidth = arranger.childControlHeight = true;
            arranger.childForceExpandWidth = !horizontal;
            arranger.childForceExpandHeight = horizontal;
            arranger.spacing = horizontal ? 7 : 9;
            arranger.padding = new RectOffset(4, 4, 4, 4);
            var fit = body.gameObject.AddComponent<ContentSizeFitter>();
            if (horizontal) fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            else fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = body;
            scroll.viewport = viewport;
            scroll.horizontal = horizontal;
            scroll.vertical = !horizontal;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 100; // 原 38 偏慢，和大厅列表统一。
            return scroll;
        }

        static Image Button(RectTransform node, string caption, Color tint, Action click, Color text, float radius = 14,
            string sound = "ui_click")
        {
            var surface = StarTheme.PanelImage(node, tint, radius);
            UiSound.AddButton(node, surface, click, sound);
            if (caption != null) Label(node, "Button text", caption, 22, .04f, .04f, .96f, .96f, text, TextAnchor.MiddleCenter);
            return surface;
        }

        static Text Label(RectTransform parent, string name, string value, int size, float left, float top,
            float right, float bottom, Color tint, TextAnchor anchor = TextAnchor.MiddleLeft, bool heading = false)
        {
            var label = StarTheme.Node(parent, name, left, top, right, bottom).gameObject.AddComponent<Text>();
            label.font = heading ? StarTheme.TitleFont : StarTheme.BodyFont;
            label.fontSize = size;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Max(9, size / 2);
            label.resizeTextMaxSize = size;
            label.alignment = anchor;
            label.color = tint;
            label.text = value;
            label.raycastTarget = false;
            return label;
        }

        static void Clear(RectTransform container)
        {
            for (int i = container.childCount - 1; i >= 0; i--)
            {
                var child = container.GetChild(i).gameObject;
                child.SetActive(false);
                Object.Destroy(child);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Hide();
            preview.Dispose();
            if (root) Object.Destroy(root.gameObject);
        }
    }
}

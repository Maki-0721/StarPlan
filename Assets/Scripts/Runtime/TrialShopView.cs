using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class TrialShopView
    {
        const string All = "";
        const string Recommended = "@recommended";
        static readonly Color ButtonColor = Color.Lerp(StarTheme.SolidPanel, StarTheme.Ink, .055f);
        static readonly Color SelectedColor = Color.Lerp(StarTheme.SolidPanel, StarTheme.Gold, .30f);

        readonly RectTransform root;
        readonly RectTransform categories;
        readonly RectTransform items;
        readonly Font font;
        readonly InputField search;
        readonly Text gold;
        readonly Text name;
        readonly Text description;
        readonly Text result;
        readonly Text costs;
        readonly Button buy;
        readonly Button sell;
        readonly Button[] bag = new Button[6];
        readonly Dictionary<string, Task<Texture2D>> itemIcons = new Dictionary<string, Task<Texture2D>>(StringComparer.Ordinal);
        readonly Action<ShopItem> buyItem;
        readonly Action<int> sellItem;
        readonly Func<bool> canTrade;
        readonly Dictionary<ShopItem, Button> rows = new Dictionary<ShopItem, Button>();
        bool trading;
        int shownGold = -1;
        ShopCatalog catalog;
        HeroPack hero;
        ShopInventory inventory;
        ShopItem selected;
        string category = All;
        int selectedSlot = -1;

        internal bool IsOpen => root.gameObject.activeInHierarchy;

        internal TrialShopView(RectTransform parent, Font font, Action close, Action topUp,
            Action<ShopItem> buyItem, Action<int> sellItem, Func<bool> canTrade = null)
        {
            this.font = font;
            this.buyItem = buyItem;
            this.sellItem = sellItem;
            this.canTrade = canTrade;
            Color shadeColor = StarTheme.Space;
            shadeColor.a = .75f;
            bool match = topUp == null;
            var shade = Box(parent, "Shop overlay", 0, 0, 1, 1, match ? (Color?)null : shadeColor);
            root = shade;
            string title = match ? "商店" : "试验场商店";
            var panel = Box(shade, title, match ? .018f : .055f, match ? .174f : .064f,
                match ? .647f : .945f, .946f);
            Color glass = topUp == null ? StarTheme.SolidPanel : Color.Lerp(StarTheme.Panel, StarTheme.SolidPanel, .70f);
            StarTheme.PanelImage(panel, glass);
            StarTheme.Corners(panel);
            var heading = Label(panel, title, 30, .025f, .888f, .36f, .982f);
            heading.font = StarTheme.TitleFont;
            heading.color = StarTheme.Title;
            gold = Label(panel, "", 21, .383f, .907f, .645f, .975f);
            gold.color = StarTheme.Gold;
            if (topUp != null) MakeButton(panel, "加 10000 金币", .628f, .908f, .814f, .974f, topUp);
            MakeButton(panel, "关闭（B）", .828f, .908f, .973f, .974f, close, sound: null);

            categories = Scroll(panel, "Shop categories", .024f, .234f, .201f, .863f);
            items = Scroll(panel, "Shop items", .216f, .234f, .584f, .771f);
            search = Search(panel, .216f, .791f, .584f, .863f);
            search.onValueChanged.AddListener(_ => PopulateItems());

            var details = Box(panel, "Shop details", .599f, .234f, .975f, .863f);
            StarTheme.PanelImage(details, StarTheme.Space, 9);
            name = Label(details, "", 25, .035f, .842f, .965f, .99f);
            name.color = StarTheme.Title;
            var detailText = Scroll(details, "Shop stat and recipe details", .026f, .323f, .977f, .837f);
            description = Label(detailText, "", 17, 0, 0, 1, 1, TextAnchor.UpperLeft);
            costs = Label(details, "", 18, .035f, .17f, .966f, .31f);
            buy = MakeButton(details, "购买", .035f, .034f, .42f, .163f, () =>
            {
                if (selected != null && trading) this.buyItem(selected);
            }, primary: true);
            sell = MakeButton(details, "卖出所选格", .485f, .034f, .965f, .163f, () =>
            {
                if (selectedSlot >= 0 && trading) this.sellItem(selectedSlot);
            });

            Label(panel, "装备栏 · 数字键 1–6 施放主动", 17, .025f, .183f, .449f, .231f);
            result = Label(panel, "", 16, .447f, .178f, .973f, .229f, TextAnchor.MiddleRight);
            for (int i = 0; i < bag.Length; i++)
            {
                int slot = i;
                float x = .024f + i * .159f;
                bag[i] = MakeButton(panel, "", x, .044f, x + .147f, .166f, () =>
                {
                    selectedSlot = selectedSlot == slot ? -1 : slot;
                    PopulateBag();
                    ShowDetails();
                });
            }
            root.gameObject.SetActive(false);
        }

        internal void Open(ShopCatalog value, HeroPack character, ShopInventory stock)
        {
            if (hero != character)
            {
                category = All;
                selected = null;
                selectedSlot = -1;
                search.SetTextWithoutNotify("");
            }
            catalog = value;
            hero = character;
            inventory = stock;
            UiSound.SetPanel(root, true);
            trading = canTrade?.Invoke() ?? true;
            shownGold = -1;
            ShowTradeStatus();
            Refresh();
        }

        internal void Close()
        {
            search.DeactivateInputField();
            UiSound.SetPanel(root, false);
            Clear(items);
            rows.Clear();
            foreach (var icon in itemIcons.Values) _ = ReleaseIcon(icon);
            itemIcons.Clear();
        }

        internal void Refresh()
        {
            if (!IsOpen || inventory == null) return;
            RefreshGold();
            PopulateCategories();
            PopulateItems();
            PopulateBag();
        }

        internal void RefreshGold()
        {
            if (!IsOpen || inventory == null) return;
            bool allowed = canTrade?.Invoke() ?? true;
            if (allowed == trading && shownGold == inventory.Gold) return;
            if (trading != allowed)
            {
                trading = allowed;
                ShowTradeStatus();
            }
            shownGold = inventory.Gold;
            gold.text = "金币 " + Number(shownGold);
            ShowDetails();
        }

        void ShowTradeStatus() => ShowResult(trading ? "" : "离开泉水时只能查看 · 死亡时可交易。", !trading);

        internal void ShowResult(string message, bool error = false)
        {
            result.text = message;
            result.color = error ? StarTheme.Red : StarTheme.Blue;
        }

        void PopulateCategories()
        {
            Clear(categories);
            var choices = catalog.CategoriesFor(hero.Id);
            bool hasRecommendation = hero.RecommendedItemIds.Count != 0;
            if (category == Recommended && !hasRecommendation ||
                category != All && category != Recommended && !choices.Any(item => item.Key == category))
                category = All;
            Category("全部", All);
            if (hasRecommendation) Category("推荐", Recommended);
            foreach (var choice in choices) Category(choice.Name, choice.Key);
        }

        void Category(string title, string key) => Row(categories, title, category == key, () =>
        {
            category = key;
            selected = null;
            PopulateCategories();
            PopulateItems();
        });

        void PopulateItems()
        {
            if (hero == null || inventory == null) return;
            Clear(items);
            rows.Clear();
            var visible = category == Recommended ? catalog.Recommended(hero) : catalog.VisibleFor(hero.Id);
            string query = search.text.Trim();
            var matches = visible.Where(item =>
                (category == All || category == Recommended || item.Stats.ContainsKey(category)) &&
                (query.Length == 0 || item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    item.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            string key = selected?.Key;
            selected = matches.FirstOrDefault(item => item.Key == key) ?? matches.FirstOrDefault();
            foreach (var item in matches) ItemRow(item);
            if (matches.Length == 0) EmptyRow(items);
            ShowDetails();
        }

        void PopulateBag()
        {
            for (int i = 0; i < bag.Length; i++)
            {
                var slot = inventory.Slots[i];
                bag[i].interactable = slot != null;
                if (slot == null && selectedSlot == i) selectedSlot = -1;
                bag[i].GetComponentInChildren<Text>().text = slot == null ? $"{i + 1}  空" :
                    $"{i + 1}  {slot.Item.Name}" + (slot.Count > 1 ? $" ×{slot.Count}" : "") +
                    (slot.Item.Active != null ? "\n主动" : "");
                bag[i].targetGraphic.color = selectedSlot == i ? SelectedColor : ButtonColor;
            }
        }

        void ShowDetails()
        {
            if (selected == null)
            {
                name.text = "";
                description.text = "";
                costs.text = "";
                buy.interactable = false;
            }
            else
            {
                var lines = new List<string>();
                foreach (var stat in selected.Stats)
                    lines.Add($"{ShopCatalog.StatName(stat.Key)} {stat.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)}");
                if (selected.Recipe.Count != 0)
                {
                    lines.Add("合成树");
                    AddRecipe(lines, selected, 0);
                }
                if (!string.IsNullOrEmpty(selected.OwnerId)) lines.Add("当前人物专属");
                if (selected.Passives.Count != 0) lines.Add("拥有被动效果");
                if (selected.Active != null) lines.Add("主动 · 用对应装备格数字键");
                if (selected.Stack > 1) lines.Add("最大叠放 " + selected.Stack);
                var quote = inventory.Quote(selected);
                if (!quote.CanBuy && !string.IsNullOrEmpty(quote.Reason)) lines.Add(quote.Reason);
                name.text = selected.Name;
                description.text = string.Join("\n", lines);
                costs.text = $"总价 {Number(quote.TotalPrice)}  ·  抵扣 {Number(quote.Credit)}\n实付 {Number(quote.Cost)} 金币";
                buy.interactable = trading && quote.CanBuy;
            }

            var slot = selectedSlot < 0 ? null : inventory.Slots[selectedSlot];
            sell.interactable = trading && slot != null;
            sell.GetComponentInChildren<Text>().text = slot == null ? "卖出所选格" :
                "卖出 · " + Number((int)(slot.Item.Price * 7L / 10L)) + " 金币";
        }

        void AddRecipe(List<string> rows, ShopItem item, int depth)
        {
            foreach (var pair in item.Recipe.GroupBy(id => id, PackFiles.NameComparer))
            {
                var part = catalog.Find(pair.Key, hero.Id);
                if (part == null) continue;
                int count = pair.Count();
                rows.Add(new string('　', depth) + "└ " + part.Name + (count > 1 ? " ×" + count : "") +
                    "　" + Number(part.Price));
                if (part.Recipe.Count != 0) AddRecipe(rows, part, depth + 1);
            }
        }

        void SelectItem(ShopItem item)
        {
            if (selected != null && rows.TryGetValue(selected, out var old)) old.targetGraphic.color = ButtonColor;
            selected = item;
            if (rows.TryGetValue(item, out var row)) row.targetGraphic.color = SelectedColor;
            ShowDetails();
        }

        static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

        InputField Search(RectTransform parent, float x1, float y1, float x2, float y2)
        {
            RectTransform box = Box(parent, "Shop search", x1, y1, x2, y2);
            var fill = StarTheme.PanelImage(box, StarTheme.Space, 9);
            fill.raycastTarget = true;
            var field = box.gameObject.AddComponent<InputField>();
            field.targetGraphic = fill;
            field.textComponent = Label(box, "", 18, .035f, 0, .965f, 1);
            field.customCaretColor = true;
            field.caretColor = StarTheme.Gold;
            var hint = Label(box, "搜索名称或 ID", 17, .035f, 0, .965f, 1);
            hint.color = StarTheme.Muted;
            field.placeholder = hint;
            return field;
        }

        void ItemRow(ShopItem item)
        {
            var row = Row(items, item.Name, item == selected, () => SelectItem(item));
            rows[item] = row;
            row.gameObject.AddComponent<ShopQuickBuy>().Purchase = () =>
            {
                SelectItem(item);
                if (trading) buyItem(item);
            };
            var surface = (RectTransform)row.transform;
            var caption = row.GetComponentInChildren<Text>().rectTransform;
            caption.anchorMin = Vector2.zero;
            caption.anchorMax = new Vector2(.60f, 1);
            caption.offsetMin = new Vector2(43, 0);
            caption.offsetMax = new Vector2(-3, 0);

            var price = Label(surface, Number(item.Price) + " 金币", 16, .60f, 0, 1, 1, TextAnchor.MiddleRight);
            price.name = "Item price";
            price.color = StarTheme.Gold;
            price.rectTransform.offsetMax = new Vector2(-10, 0);
            price.resizeTextForBestFit = true;
            price.resizeTextMinSize = 10;
            price.resizeTextMaxSize = 16;

            var badge = Box(surface, "Item icon", 0, .5f, 0, .5f);
            badge.sizeDelta = new Vector2(27, 27);
            badge.anchoredPosition = new Vector2(22, 0);
            var well = Box(badge, "Icon crop", .09f, .09f, .91f, .91f);
            StarTheme.RoundMask(well);
            var fill = Box(well, "Icon background", 0, 0, 1, 1, StarTheme.Space).GetComponent<Image>();
            fill.raycastTarget = false;
            var art = Box(well, "Item artwork", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            art.raycastTarget = false;
            art.enabled = false;
            var fallback = Label(well, StringInfo.GetNextTextElement(item.Name), 15, 0, 0, 1, 1, TextAnchor.MiddleCenter);
            fallback.name = "Item initial";
            fallback.color = StarTheme.Title;
            StarTheme.Image(Box(badge, "Gold icon ring", 0, 0, 1, 1), "skill_ring");

            if (item.IconPath == null) return;
            if (!itemIcons.TryGetValue(item.IconPath, out var loading))
                itemIcons.Add(item.IconPath, loading = StarHeroPreview.ReadImage(item.IconPath));
            _ = SetItemIcon(loading, art, fallback);
        }

        static async Task SetItemIcon(Task<Texture2D> loading, RawImage art, Text fallback)
        {
            var texture = await loading;
            if (!texture || !art || !art.gameObject.activeInHierarchy) return;
            art.texture = texture;
            art.uvRect = StarHeroPreview.CenterCrop(texture, 1);
            art.enabled = true;
            fallback.enabled = false;
        }

        static async Task ReleaseIcon(Task<Texture2D> loading)
        {
            var texture = await loading;
            if (texture) Object.Destroy(texture);
        }

        Button Row(RectTransform parent, string title, bool selectedRow, Action clicked)
        {
            var button = MakeButton(parent, title, 0, 0, 1, 1, clicked);
            button.targetGraphic.color = selectedRow ? SelectedColor : ButtonColor;
            button.gameObject.AddComponent<LayoutElement>().preferredHeight = 35;
            var caption = button.GetComponentInChildren<Text>();
            caption.alignment = TextAnchor.MiddleLeft;
            caption.rectTransform.anchorMin = new Vector2(.035f, 0);
            return button;
        }

        void EmptyRow(RectTransform parent)
        {
            var label = Label(parent, "没有匹配装备", 18, 0, 0, 1, 1);
            label.gameObject.AddComponent<LayoutElement>().preferredHeight = 35;
        }

        RectTransform Scroll(RectTransform parent, string name, float x1, float y1, float x2, float y2)
        {
            RectTransform viewport = Box(parent, name, x1, y1, x2, y2);
            StarTheme.PanelImage(viewport, StarTheme.Space, 9).raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = Box(viewport, "Rows", 0, 1, 1, 1);
            content.pivot = new Vector2(.5f, 1);
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(7, 7, 7, 7);
            layout.spacing = 5;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            return content;
        }

        Button MakeButton(RectTransform parent, string title, float x1, float y1, float x2, float y2, Action clicked,
            bool primary = false, string sound = "ui_click")
        {
            var surface = Box(parent, title, x1, y1, x2, y2);
            const int radius = 9;
            var fill = StarTheme.PanelImage(surface, primary ? Color.white : ButtonColor, radius);
            if (primary) fill.sprite = StarTheme.GoldGradient(radius);
            var button = UiSound.AddButton(surface, fill, clicked, sound);
            var caption = Label(surface, title, 18, 0, 0, 1, 1, TextAnchor.MiddleCenter);
            if (primary) caption.color = StarTheme.Space;
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 11;
            caption.resizeTextMaxSize = 18;
            return button;
        }

        Text Label(RectTransform parent, string value, int size, float x1, float y1, float x2, float y2,
            TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var text = Box(parent, "Shop text", x1, y1, x2, y2).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.color = StarTheme.Ink;
            text.alignment = alignment;
            text.supportRichText = false;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }

        static RectTransform Box(RectTransform parent, string name, float x1, float y1, float x2, float y2,
            Color? background = null)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(x1, y1);
            rect.anchorMax = new Vector2(x2, y2);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            if (background.HasValue) rect.gameObject.AddComponent<Image>().color = background.Value;
            return rect;
        }

        static void Clear(RectTransform content)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var row = content.GetChild(i).gameObject;
                row.SetActive(false);
                Object.Destroy(row);
            }
        }
    }

    internal sealed class ShopQuickBuy : MonoBehaviour, IPointerClickHandler
    {
        internal Action Purchase;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Right ||
                eventData.button == PointerEventData.InputButton.Left && eventData.clickCount == 2)
                Purchase?.Invoke();
        }
    }
}

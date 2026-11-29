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
    internal sealed class MatchShopView
    {
        const float Width = 1120, Height = 650, CardStep = 78;
        const int Columns = 2, PoolSize = 14;
        static readonly Color CardFill = new Color32(32, 34, 65, 255);
        static readonly Color SelectionFill = new Color32(70, 60, 72, 255);
        static readonly Color RightFill = new Color32(12, 15, 43, 255);
        static readonly string[] Categories = { "全部", "攻击装", "法术装", "防御装", "功能装", "消耗品", "英雄专属", "其他" };
        static readonly string[][] CategoryStats =
        {
            new[] { "physicalAttack", "attackSpeed", "criticalChance", "criticalDamage", "lifeSteal", "armorPen",
                "armorPenPercent", "physicalPenetration", "attackRange" },
            new[] { "magicAttack", "cooldownReduction", "manaRegen", "maxMana", "magicPen", "magicPenPercent", "magicPenetration" },
            new[] { "maxHealth", "armor", "magicResist", "healthRegen", "minHealth", "damageTaken", "physicalDamageTaken", "magicDamageTaken" },
            new[] { "moveSpeed", "cooldownReduction", "attackRange" }
        };

        sealed class Glyph
        {
            internal RawImage Art;
            internal Text Fallback;
            internal ShopItem Item;
        }

        sealed class Card
        {
            internal Button Button;
            internal Text Name, Price;
            internal Glyph Icon;
            internal ShopItem Item;
        }

        readonly RectTransform root, panel, filterRow, grid, details, upgrades;
        readonly ScrollRect itemScroll, detailScroll, upgradeScroll;
        readonly Text title, quoteText, statText, message, balance, itemCount;
        readonly InputField search;
        readonly Glyph detailIcon;
        readonly Button all, recommended, buy, sell;
        readonly Button[] categoryButtons = new Button[Categories.Length];
        readonly Button[] bag = new Button[ShopInventory.SlotCount];
        readonly Glyph[] bagIcons = new Glyph[ShopInventory.SlotCount];
        readonly Text[] bagCounts = new Text[ShopInventory.SlotCount];
        readonly Card[] cards = new Card[PoolSize];
        readonly Dictionary<string, Task<Texture2D>> icons = new Dictionary<string, Task<Texture2D>>(PackFiles.NameComparer);
        readonly Action<ShopItem> buyItem;
        readonly Action<int> sellItem;
        readonly Func<bool> canTrade;
        ShopItem[] catalogueItems = Array.Empty<ShopItem>(), heroRecommendations = Array.Empty<ShopItem>();
        ShopItem[] filtered = Array.Empty<ShopItem>();
        ShopCatalog catalog;
        ShopInventory inventory;
        HeroPack hero;
        ShopItem selected;
        int category, selectedSlot = -1, shownGold = -1, firstVisible = -1;
        string statFilter;
        bool recommendOnly, trading;
        float resultUntil;
        Vector2 fittedSize;

        internal bool IsOpen => root.gameObject.activeInHierarchy;
        internal bool Searching => search.isFocused;

        internal MatchShopView(RectTransform parent, Action close, Action<ShopItem> buyItem, Action<int> sellItem,
            Func<bool> canTrade)
        {
            this.buyItem = buyItem;
            this.sellItem = sellItem;
            this.canTrade = canTrade;

            root = StarTheme.Node(parent, "Match shop overlay", 0, 0, 1, 1);
            root.gameObject.AddComponent<Image>().color = new Color32(7, 10, 28, 117);
            panel = At(root, "Match shop", 0, 0, Width, Height);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0, .5f);
            panel.anchoredPosition = new Vector2(24, 0);
            StarTheme.PanelImage(panel, StarTheme.SolidPanel, 13);
            StarTheme.PanelImage(At(panel, "Details column", 684, 0, 436, Height), RightFill, 13);
            StarTheme.Corners(panel);
            TextAt(panel, "商店", 450, 4, 220, 48, 29, StarTheme.Title, TextAnchor.MiddleCenter, titleFont: true);
            ButtonAt(panel, "关闭", 1060, 12, 44, 36, close, label: "×", size: 22);

            var searchBox = At(panel, "搜索装备", 22, 64, 178, 48);
            var searchImage = StarTheme.PanelImage(searchBox, StarTheme.Space, 8);
            searchImage.raycastTarget = true;
            search = searchBox.gameObject.AddComponent<InputField>();
            search.targetGraphic = searchImage;
            search.textComponent = TextAt(searchBox, "", 9, 0, 160, 48, 18);
            search.textComponent.resizeTextForBestFit = false;
            search.placeholder = TextAt(searchBox, "搜索装备", 9, 0, 160, 48, 18, StarTheme.Muted);
            search.characterLimit = 48;
            search.customCaretColor = true;
            search.caretColor = StarTheme.Gold;
            search.onValueChanged.AddListener(_ => Filter());
            all = ButtonAt(panel, "全部装备", 216, 64, 202, 48, () => ChangeTab(false));
            recommended = ButtonAt(panel, "推荐装备", 430, 64, 202, 48, () => ChangeTab(true));
            for (int i = 0; i < categoryButtons.Length; i++)
            {
                int choice = i;
                categoryButtons[i] = ButtonAt(panel, Categories[i], 22, 124 + i * 40, 160, 36, () =>
                {
                    category = choice;
                    statFilter = null;
                    RebuildFilters();
                    Filter();
                });
            }
            itemCount = TextAt(panel, "", 22, 476, 160, 31, 17, StarTheme.Muted, TextAnchor.MiddleCenter);
            filterRow = At(panel, "属性分类", 202, 124, 466, 38);
            itemScroll = Scroll(panel, "装备网格", 202, 126, 466, 384, true, out grid);
            itemScroll.onValueChanged.AddListener(_ => DrawCards());
            for (int i = 0; i < cards.Length; i++) cards[i] = BuildCard();

            TextAt(panel, "可合成", 705, 66, 79, 40, 18, StarTheme.Title);
            upgradeScroll = Scroll(panel, "可合成装备", 790, 62, 304, 56, false, out upgrades);
            detailIcon = IconAt(panel, 706, 134, 66);
            title = TextAt(panel, "", 788, 129, 306, 39, 24, StarTheme.Title, titleFont: true);
            quoteText = TextAt(panel, "", 788, 168, 306, 32, 17, StarTheme.Gold);
            detailScroll = Scroll(panel, "装备说明和合成树", 706, 212, 388, 298, true, out details);
            statText = TextAt(details, "", 0, 0, 374, 48, 17, alignment: TextAnchor.UpperLeft, wrap: true);

            Rule(panel, 22, 524, 1074, 1);
            TextAt(panel, "当前装备", 24, 532, 170, 28, 20, StarTheme.Title);
            for (int i = 0; i < bag.Length; i++)
            {
                int slot = i;
                bag[i] = ButtonAt(panel, "装备格 " + (i + 1), 24 + i * 66, 568, 60, 60,
                    () => SelectSlot(slot), label: "");
                var cell = (RectTransform)bag[i].transform;
                bagIcons[i] = IconAt(cell, 7, 7, 46);
                bagCounts[i] = TextAt(cell, "", 1, 33, 54, 22, 13, StarTheme.Title, TextAnchor.LowerRight);
            }
            message = TextAt(panel, "", 436, 560, 300, 66, 17, StarTheme.Muted, wrap: true);
            StarTheme.PanelImage(At(panel, "金币余额", 750, 534, 344, 39), StarTheme.Space, 8);
            StarTheme.Image(At(panel, "金币", 760, 540, 27, 27), "coin_star");
            balance = TextAt(panel, "", 795, 537, 287, 33, 22, StarTheme.Gold);
            buy = ButtonAt(panel, "购买", 750, 583, 162, 49, BuySelected, primary: true, size: 22);
            sell = ButtonAt(panel, "出售", 924, 583, 170, 49, () =>
            {
                if (selectedSlot >= 0 && trading) sellItem(selectedSlot);
            }, size: 21);

            root.gameObject.SetActive(false);
        }

        internal void Open(ShopCatalog value, HeroPack character, ShopInventory stock)
        {
            if (hero != character || inventory != stock)
            {
                category = 0;
                recommendOnly = false;
                statFilter = null;
                selected = null;
                selectedSlot = -1;
                search.SetTextWithoutNotify("");
            }
            hero = character;
            inventory = stock;
            catalog = value;
            catalogueItems = value.VisibleFor(character.Id).OrderBy(item => item.Price).ToArray();
            heroRecommendations = value.Recommended(character).ToArray();
            resultUntil = 0;
            shownGold = -1;
            UiSound.SetPanel(root, true);
            FitPanel();
            RebuildFilters();
            Filter();
            Refresh();
        }

        internal void Close()
        {
            search.DeactivateInputField();
            UiSound.SetPanel(root, false);
            foreach (var icon in icons.Values) _ = ReleaseIcon(icon);
            icons.Clear();
            foreach (var card in cards) SetIcon(card.Icon, null);
            foreach (var icon in bagIcons) SetIcon(icon, null);
            SetIcon(detailIcon, null);
        }

        internal void Refresh()
        {
            if (!IsOpen || inventory == null) return;
            RefreshBag();
            shownGold = -1;
            RefreshGold();
        }

        internal void RefreshGold()
        {
            if (!IsOpen || inventory == null) return;
            FitPanel();
            bool allowed = canTrade();
            if (allowed != trading || inventory.Gold != shownGold)
            {
                trading = allowed;
                shownGold = inventory.Gold;
                balance.text = Number(shownGold) + " 金币";
                DrawCards(true);
                RefreshQuote();
            }
            else if (resultUntil > 0 && Time.unscaledTime >= resultUntil)
            {
                resultUntil = 0;
                RefreshQuote();
            }
        }

        internal void ShowResult(string text, bool error = false)
        {
            message.text = text;
            message.color = error ? StarTheme.Red : StarTheme.Gold;
            resultUntil = Time.unscaledTime + 4;
        }

        void ChangeTab(bool recommend)
        {
            recommendOnly = recommend;
            Filter();
        }

        void FitPanel()
        {
            Vector2 size = root.rect.size;
            if (size == fittedSize) return;
            fittedSize = size;
            float scale = Mathf.Min(1.5f, Mathf.Min((size.x - 48) / Width, (size.y - 48) / Height));
            panel.localScale = Vector3.one * Mathf.Max(.1f, scale);
        }

        void RebuildFilters()
        {
            Clear(filterRow);
            var stats = category is >= 1 and <= 4
                ? CategoryStats[category - 1].Where(stat => catalogueItems.Any(item => item.Stats.ContainsKey(stat))).ToArray()
                : Array.Empty<string>();
            filterRow.gameObject.SetActive(stats.Length > 0);
            float top = stats.Length == 0 ? 126 : 170;
            var view = itemScroll.viewport;
            view.anchoredPosition = new Vector2(202, -top);
            view.sizeDelta = new Vector2(466, 510 - top);
            if (stats.Length == 0) return;
            float width = 466f / (stats.Length + 1);
            for (int i = 0; i <= stats.Length; i++)
            {
                string key = i == 0 ? null : stats[i - 1];
                var button = ButtonAt(filterRow, key ?? "全部属性", i * width, 0, width - 4, 36, () =>
                {
                    statFilter = key;
                    RebuildFilters();
                    Filter();
                }, label: key == null ? "全部" : ShopCatalog.StatName(key), size: 16);
                PaintSelected(button, statFilter == key);
            }
        }

        bool InCategory(ShopItem item)
        {
            switch (category)
            {
                case 0: return true;
                case 5: return item.Consumable;
                case 6: return item.OwnerId != null;
                case 7: return item.OwnerId == null && !item.Consumable &&
                    !CategoryStats.Any(group => group.Any(item.Stats.ContainsKey));
                default: return statFilter != null ? item.Stats.ContainsKey(statFilter) :
                    CategoryStats[category - 1].Any(item.Stats.ContainsKey);
            }
        }

        void Filter()
        {
            if (hero == null) return;
            string query = search.text.Trim();
            var visible = recommendOnly ? heroRecommendations : catalogueItems;
            filtered = visible.Where(item => InCategory(item) &&
                (query.Length == 0 || item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 item.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            itemCount.text = filtered.Length > 0 ? filtered.Length + " 件装备" :
                recommendOnly && query.Length == 0 && heroRecommendations.Length == 0 ? "此人物暂无推荐" : "没有匹配装备";
            PaintSelected(all, !recommendOnly);
            PaintSelected(recommended, recommendOnly);
            for (int i = 0; i < categoryButtons.Length; i++) PaintSelected(categoryButtons[i], category == i);
            grid.sizeDelta = new Vector2(460, Mathf.Max(itemScroll.viewport.sizeDelta.y,
                Mathf.CeilToInt(filtered.Length / (float)Columns) * CardStep));
            itemScroll.StopMovement();
            itemScroll.verticalNormalizedPosition = 1;
            grid.anchoredPosition = Vector2.zero;
            var item = filtered.FirstOrDefault(candidate => candidate == selected) ?? filtered.FirstOrDefault();
            Select(item);
        }

        Card BuildCard()
        {
            var card = new Card();
            card.Button = ButtonAt(grid, "装备卡", 0, 0, 224, 68, () => Select(card.Item), label: "");
            card.Button.gameObject.AddComponent<ShopQuickBuy>().Purchase = () =>
            {
                if (card.Item == null) return;
                Select(card.Item);
                BuySelected();
            };
            var surface = (RectTransform)card.Button.transform;
            card.Icon = IconAt(surface, 8, 7, 54);
            card.Name = TextAt(surface, "", 70, 3, 146, 31, 19, StarTheme.Title);
            card.Price = TextAt(surface, "", 70, 35, 146, 27, 18);
            return card;
        }

        void DrawCards(bool force = false)
        {
            if (!IsOpen || inventory == null) return;
            int start = Mathf.Max(0, Mathf.FloorToInt(grid.anchoredPosition.y / CardStep) * Columns);
            if (start == firstVisible && !force) return;
            firstVisible = start;
            for (int i = 0; i < cards.Length; i++)
            {
                var card = cards[i];
                int index = start + i;
                card.Item = index < filtered.Length ? filtered[index] : null;
                card.Button.gameObject.SetActive(card.Item != null);
                if (card.Item == null) continue;
                ((RectTransform)card.Button.transform).anchoredPosition =
                    new Vector2(index % Columns * 236, -(index / Columns) * CardStep);
                SetIcon(card.Icon, card.Item);
                card.Name.text = card.Item.Name;
                int price = trading ? inventory.Quote(card.Item).Cost : card.Item.Price;
                card.Price.text = Number(price) + " 金币";
                card.Price.color = price <= inventory.Gold ? StarTheme.Gold : StarTheme.Muted;
                PaintSelected(card.Button, card.Item == selected);
            }
        }

        void Select(ShopItem item, int fromSlot = -1)
        {
            selected = item;
            selectedSlot = fromSlot;
            resultUntil = 0;
            DrawCards(true);
            RefreshBag();
            RefreshDetail();
            RefreshQuote();
        }

        void SelectSlot(int slot)
        {
            var owned = inventory?.Slots[slot];
            if (owned != null) Select(owned.Item, slot);
        }

        void RefreshBag()
        {
            if (inventory == null) return;
            if (selectedSlot >= 0 && inventory.Slots[selectedSlot] == null) selectedSlot = -1;
            for (int i = 0; i < bag.Length; i++)
            {
                var stock = inventory.Slots[i];
                var icon = bagIcons[i];
                SetIcon(icon, stock?.Item);
                if (stock == null) icon.Fallback.text = DesktopOptions.Label(GameplayBindings.Item(i));
                bagCounts[i].text = stock?.Count > 1 ? "×" + stock.Count : "";
                PaintSelected(bag[i], selectedSlot == i);
            }
        }

        void RefreshDetail()
        {
            Clear(upgrades);
            Clear(details, statText.rectTransform);
            SetIcon(detailIcon, selected);
            title.text = selected?.Name ?? "选择装备";
            var parents = selected == null ? Array.Empty<ShopItem>() : catalogueItems
                .Where(item => item.Recipe.Contains(selected.Key, PackFiles.NameComparer)).ToArray();
            for (int i = 0; i < parents.Length; i++)
            {
                var next = parents[i];
                var link = ButtonAt(upgrades, next.Name, i * 58, 0, 50, 50, () => Select(next), label: "");
                SetIcon(IconAt((RectTransform)link.transform, 4, 4, 42), next);
            }
            if (parents.Length == 0) TextAt(upgrades, "—", 0, 0, 150, 50, 18, StarTheme.Muted);
            upgradeScroll.StopMovement();
            upgrades.sizeDelta = new Vector2(Mathf.Max(304, parents.Length * 58), 50);
            upgrades.anchoredPosition = Vector2.zero;
            var stats = selected == null ? new List<string>() : selected.Stats.Select(stat =>
                ShopCatalog.StatName(stat.Key) + " " + stat.Value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture)).ToList();
            if (selected?.OwnerId != null) stats.Add("当前人物专属");
            if (selected?.Passives.Count > 0) stats.Add("拥有被动效果");
            if (selected?.Active != null)
                stats.Add("主动 · " + (selected.Active.DisplayName ?? "使用对应装备键"));
            if (selected?.Consumable == true) stats.Add("最大叠放 " + selected.Stack);
            statText.text = string.Join("\n", stats);
            float y = Mathf.Max(22, statText.preferredHeight + 8);
            statText.rectTransform.sizeDelta = new Vector2(374, y);
            if (selected != null)
            {
                TextAt(details, "合成树", 0, y, 374, 28, 19, StarTheme.Title);
                y += 32;
                if (selected.Recipe.Count == 0)
                {
                    TextAt(details, "基础装备", 0, y, 374, 32, 17, StarTheme.Muted);
                    y += 34;
                }
                else y = DrawRecipe(y);
            }
            details.sizeDelta = new Vector2(374, Mathf.Max(298, y));
            detailScroll.StopMovement();
            detailScroll.verticalNormalizedPosition = 1;
            details.anchoredPosition = Vector2.zero;
        }

        float DrawRecipe(float y)
        {
            // Repeat an ingredient row wherever it is used, then let users click through shared subrecipes.
            var expanded = new HashSet<ShopItem>();
            var remaining = new Stack<(ShopItem Item, int Depth, int Quantity)>();
            remaining.Push((selected, 0, 1));
            while (remaining.Count > 0)
            {
                var (item, depth, quantity) = remaining.Pop();
                float x = Mathf.Min(depth, 6) * 22;
                if (depth > 0)
                {
                    Rule(details, x - 16, y + 24, 16, 2);
                    Rule(details, x - 16, y - 6, 2, 32);
                }
                var row = ButtonAt(details, item.Name, x, y, 374 - x, 50, () => Select(item), label: "");
                var surface = (RectTransform)row.transform;
                SetIcon(IconAt(surface, 5, 4, 42), item);
                string count = quantity > 1 ? " ×" + quantity : "";
                TextAt(surface, item.Name + count, 56, 1, 310 - x, 24, 18, StarTheme.Title);
                TextAt(surface, Number((long)item.Price * quantity) + " 金币", 56, 24, 310 - x, 22, 16, StarTheme.Muted);
                y += 56;
                if (!expanded.Add(item)) continue;
                foreach (var group in item.Recipe.GroupBy(key => key, PackFiles.NameComparer).Reverse())
                {
                    var part = catalog.Find(group.Key, hero.Id);
                    if (part != null) remaining.Push((part, depth + 1, group.Count()));
                }
            }
            long materials = selected.Recipe.Sum(key => (long)(catalog.Find(key, hero.Id)?.Price ?? 0));
            TextAt(details, "合成费用 " + Number(Math.Max(0, selected.Price - materials)) + " 金币",
                0, y, 374, 28, 17, StarTheme.Gold);
            return y + 30;
        }

        void RefreshQuote()
        {
            var quote = selected == null ? null : inventory.Quote(selected);
            var stock = selectedSlot < 0 ? null : inventory.Slots[selectedSlot];
            buy.interactable = trading && quote?.CanBuy == true;
            sell.interactable = trading && stock != null;
            quoteText.text = quote == null ? "" : stock != null ? "售价 " + Number(stock.Item.SellPrice) + " 金币" :
                quote.Credit > 0 ? "合成还需 " + Number(quote.Cost) + " 金币" : "价格 " + Number(quote.TotalPrice) + " 金币";
            if (resultUntil > Time.unscaledTime) return;
            message.color = StarTheme.Muted;
            message.text = !trading ? "回己方泉水可交易，阵亡时也可购买与出售。" :
                quote?.Reason ?? (stock != null ? "已选中装备格" : "");
        }

        void BuySelected()
        {
            if (selected != null && trading) buyItem(selected);
        }

        Glyph IconAt(RectTransform parent, float x, float y, float size)
        {
            var well = At(parent, "装备图标", x, y, size, size);
            StarTheme.PanelImage(well, StarTheme.Space, 6);
            var art = At(well, "包内图标", 3, 3, size - 6, size - 6).gameObject.AddComponent<RawImage>();
            art.raycastTarget = art.enabled = false;
            return new Glyph { Art = art, Fallback = TextAt(well, "", 0, 0, size, size, size >= 60 ? 28 : 21,
                StarTheme.Title, TextAnchor.MiddleCenter) };
        }

        void SetIcon(Glyph glyph, ShopItem item)
        {
            if (glyph.Item == item) return;
            glyph.Item = item;
            glyph.Art.enabled = false;
            glyph.Art.texture = null;
            glyph.Fallback.text = IconCaption(item);
            glyph.Fallback.enabled = true;
            if (item?.IconPath == null) return;
            if (!icons.TryGetValue(item.IconPath, out var loading))
                icons.Add(item.IconPath, loading = StarHeroPreview.ReadImage(item.IconPath));
            _ = ApplyIcon(loading, glyph, item);
        }

        static string IconCaption(ShopItem item)
        {
            if (item == null) return "";
            if (item.Consumable) return "耗";
            if (item.Recipe.Count > 0) return "合";
            if (item.Active != null) return "主";
            if (item.Passives.Count > 0) return "被";
            string stat = item.Stats.Keys.FirstOrDefault();
            return StringInfo.GetNextTextElement(stat == null ? item.Name : ShopCatalog.StatName(stat));
        }

        static async Task ApplyIcon(Task<Texture2D> loading, Glyph glyph, ShopItem item)
        {
            var image = await loading;
            if (!image || !glyph.Art || glyph.Item != item) return;
            glyph.Art.texture = image;
            glyph.Art.uvRect = StarHeroPreview.CenterCrop(image, 1);
            glyph.Art.enabled = true;
            glyph.Fallback.enabled = false;
        }

        static async Task ReleaseIcon(Task<Texture2D> loading)
        {
            var image = await loading;
            if (image) Object.Destroy(image);
        }

        static ScrollRect Scroll(RectTransform parent, string name, float x, float y, float width, float height,
            bool vertical, out RectTransform content)
        {
            var view = At(parent, name, x, y, width, height);
            view.gameObject.AddComponent<Image>().color = Color.clear;
            view.gameObject.AddComponent<RectMask2D>();
            content = At(view, "内容", 0, 0, width, height);
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = view;
            scroll.horizontal = !vertical;
            scroll.vertical = vertical;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 35;
            if (vertical)
            {
                var track = StarTheme.Node(view, "滚动条", .989f, 0, 1, 1);
                track.gameObject.AddComponent<Image>().color = StarTheme.Space;
                var handle = StarTheme.Node(track, "滚动滑块", 0, 0, 1, 1).gameObject.AddComponent<Image>();
                handle.color = StarTheme.Gold;
                var bar = track.gameObject.AddComponent<Scrollbar>();
                bar.direction = Scrollbar.Direction.BottomToTop;
                bar.targetGraphic = handle;
                bar.handleRect = handle.rectTransform;
                scroll.verticalScrollbar = bar;
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            }
            return scroll;
        }

        static Button ButtonAt(RectTransform parent, string name, float x, float y, float width, float height,
            Action clicked, string label = null, bool primary = false, int size = 18)
        {
            var node = At(parent, name, x, y, width, height);
            var fill = StarTheme.PanelImage(node, primary ? StarTheme.Gold : CardFill, 8);
            var button = UiSound.AddButton(node, fill, clicked);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (label != "") TextAt(node, label ?? name, 4, 0, width - 8, height, size,
                primary ? StarTheme.Space : StarTheme.Ink, TextAnchor.MiddleCenter);
            return button;
        }

        static Text TextAt(RectTransform parent, string value, float x, float y, float width, float height, int size,
            Color? color = null, TextAnchor alignment = TextAnchor.MiddleLeft, bool wrap = false, bool titleFont = false)
        {
            var text = At(parent, "文字", x, y, width, height).gameObject.AddComponent<Text>();
            text.font = titleFont ? StarTheme.TitleFont : StarTheme.BodyFont;
            text.fontSize = size;
            text.color = color ?? StarTheme.Ink;
            text.alignment = alignment;
            text.supportRichText = text.raycastTarget = false;
            text.resizeTextForBestFit = !wrap;
            text.resizeTextMinSize = 11;
            text.resizeTextMaxSize = size;
            text.text = value;
            return text;
        }

        static RectTransform At(RectTransform parent, string name, float x, float y, float width, float height)
        {
            var rect = StarTheme.Node(parent, name, 0, 0, 0, 0);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        static void Rule(RectTransform parent, float x, float y, float width, float height)
        {
            var line = At(parent, "金线", x, y, width, height).gameObject.AddComponent<Image>();
            line.color = StarTheme.Border;
            line.raycastTarget = false;
        }

        static void PaintSelected(Button button, bool selected) =>
            button.targetGraphic.color = selected ? SelectionFill : CardFill;

        static void Clear(RectTransform parent, RectTransform keep = null)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                if (child == keep) continue;
                child.gameObject.SetActive(false);
                Object.Destroy(child.gameObject);
            }
        }

        static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}

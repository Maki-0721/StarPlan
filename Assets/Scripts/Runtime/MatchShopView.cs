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
        const float Width = 1120, Height = 650, CardStep = 78, DetailHeight = 360, UpgradeRowHeight = 66;
        const int Columns = 2, PoolSize = 14;
        static readonly Color CaseFill = new Color32(23, 30, 41, 255);
        static readonly Color RightFill = new Color32(16, 22, 33, 255);
        static readonly Color WellFill = new Color32(12, 17, 25, 255);
        static readonly Color CardFill = new Color32(34, 46, 62, 255);
        static readonly Color SelectionFill = new Color32(61, 54, 41, 255);
        static readonly Color SteelEdge = new Color32(111, 132, 156, 124);
        static readonly Color BrassEdge = new Color32(189, 151, 93, 220);
        static readonly Color Highlight = new Color32(247, 213, 150, 255);
        static readonly Color Heading = new Color32(235, 223, 196, 255);
        static readonly Color SecondaryText = new Color32(172, 185, 201, 255);
        // 分级色：基础沿用钢灰，进阶冷蓝，成装铜金，消耗品淡绿；图标框和分级小字共用。
        static readonly Color ComponentTone = new Color32(139, 190, 236, 255);
        static readonly Color ComponentEdge = new Color32(104, 158, 214, 210);
        static readonly Color ConsumableTone = new Color32(128, 219, 165, 255);
        static readonly Color OwnedEdge = new Color32(108, 196, 146, 230);
        static readonly string[] TierNames = { "基础", "进阶", "成装" };
        static Texture2D reflection;
        static readonly string[] Categories = { "全部", "攻击装", "法术装", "防御装", "功能装", "消耗品", "英雄专属", "其他" };
        static readonly string[][] CategoryStats =
        {
            new[] { "physicalAttack", "attackSpeed", "criticalChance", "criticalDamage", "lifeSteal", "armorPen",
                "armorPenPercent", "physicalPenetration", "attackRange" },
            new[] { "magicAttack", "cooldownReduction", "manaRegen", "maxMana", "spellVamp", "magicPen", "magicPenPercent", "magicPenetration" },
            new[] { "maxHealth", "armor", "magicResist", "healthRegen", "minHealth", "damageTaken", "physicalDamageTaken", "magicDamageTaken" },
            new[] { "moveSpeed", "cooldownReduction", "attackRange" }
        };

        sealed class Glyph
        {
            internal RawImage Art;
            internal Text Fallback;
            internal Image Well, Edge;
            internal ShopItem Item;
        }

        sealed class Card
        {
            internal Button Button;
            internal Text Name, Price, Tier;
            internal Glyph Icon;
            internal ShopItem Item;
        }

        readonly RectTransform root, panel, filterRow, grid, details, upgradeRow, upgrades;
        readonly ScrollRect itemScroll, detailScroll, upgradeScroll;
        readonly Text title, tierText, quoteText, statText, message, balance, itemCount;
        readonly InputField search;
        readonly Glyph detailIcon;
        readonly Button all, recommended, buy, sell, back, targetToggle;
        readonly Text targetCaption;
        readonly Button[] categoryButtons = new Button[Categories.Length];
        readonly Button[] tierButtons = new Button[TierNames.Length];
        readonly Stack<ShopItem> history = new Stack<ShopItem>();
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
        int category, selectedSlot = -1, shownGold = -1, firstVisible = -1, tierFilter = -1;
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
            root.gameObject.AddComponent<Image>().color = new Color32(6, 10, 17, 132);
            panel = At(root, "Match shop", 0, 0, Width, Height);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0, .5f);
            panel.anchoredPosition = new Vector2(24, 0);
            Plate(panel, CaseFill, BrassEdge, 9);
            var inset = At(panel, "Shop frame inset", 5, 5, Width - 10, Height - 10);
            Plate(inset, Color.clear, SteelEdge, 5);
            var column = At(panel, "Details column", 687, 57, 426, 465);
            Plate(column, RightFill, SteelEdge, 5);
            Sheen(column, new Color32(91, 116, 146, 36), .37f);
            var header = At(panel, "Shop header", 6, 6, Width - 12, 44);
            Plate(header, new Color32(20, 30, 44, 255), SteelEdge, 5);
            Sheen(header, new Color32(127, 158, 193, 127));
            var footer = At(panel, "Shop footer", 7, 526, Width - 14, 116);
            Plate(footer, RightFill, SteelEdge, 5);
            Sheen(footer, new Color32(101, 125, 155, 45));
            Rule(panel, 22, 54, 1074, 1, BrassEdge);
            Rule(panel, 684, 63, 1, 451, SteelEdge);
            TitleTrim(panel, 507, false);
            TitleTrim(panel, 613, true);
            TextAt(panel, "商店", 450, 4, 220, 48, 29, Heading, TextAnchor.MiddleCenter, titleFont: true);
            ButtonAt(panel, "关闭", 1060, 12, 44, 36, close, label: "×", size: 22);

            var searchBox = At(panel, "搜索装备", 22, 64, 178, 48);
            var searchImage = Plate(searchBox, WellFill, SteelEdge, 5);
            searchImage.raycastTarget = true;
            search = searchBox.gameObject.AddComponent<InputField>();
            search.targetGraphic = searchImage;
            search.textComponent = TextAt(searchBox, "", 9, 0, 160, 48, 18);
            search.textComponent.resizeTextForBestFit = false;
            search.placeholder = TextAt(searchBox, "搜索装备", 9, 0, 160, 48, 18, SecondaryText);
            search.characterLimit = 48;
            search.customCaretColor = true;
            search.caretColor = Highlight;
            search.onValueChanged.AddListener(_ => Filter());
            all = ButtonAt(panel, "全部装备", 216, 64, 124, 48, () => ChangeTab(false));
            recommended = ButtonAt(panel, "推荐装备", 350, 64, 124, 48, () => ChangeTab(true));
            // 分级筛选：单选，再点一次取消；选中时不含消耗品。
            for (int i = 0; i < tierButtons.Length; i++)
            {
                int tier = i;
                tierButtons[i] = ButtonAt(panel, TierNames[i] + "装备", 486 + i * 62, 64, 58, 48, () =>
                {
                    tierFilter = tierFilter == tier ? -1 : tier;
                    Filter();
                }, label: TierNames[i], size: 17);
            }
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
            itemCount = TextAt(panel, "", 22, 476, 160, 31, 17, SecondaryText, TextAnchor.MiddleCenter);
            filterRow = At(panel, "属性分类", 202, 124, 466, 38);
            itemScroll = Scroll(panel, "装备网格", 202, 126, 466, 384, true, out grid);
            itemScroll.onValueChanged.AddListener(_ => DrawCards());
            for (int i = 0; i < cards.Length; i++) cards[i] = BuildCard();

            detailIcon = IconAt(panel, 706, 69, 66);
            title = TextAt(panel, "", 788, 64, 236, 39, 24, Heading, titleFont: true);
            tierText = TextAt(panel, "", 1028, 64, 66, 39, 17, SecondaryText, TextAnchor.MiddleRight);
            quoteText = TextAt(panel, "", 788, 103, 150, 32, 17, Highlight);
            // 目标装备：设为目标后 HUD 商店入口下方常驻提示下一件该买什么。
            targetToggle = ButtonAt(panel, "设为目标", 942, 103, 62, 32, ToggleTarget, label: "", size: 16);
            targetCaption = TextAt((RectTransform)targetToggle.transform, "", 2, 0, 58, 32, 15, (Color)StarTheme.Ink,
                TextAnchor.MiddleCenter);
            back = ButtonAt(panel, "上一件", 1010, 103, 84, 32, GoBack, label: "‹ 返回", size: 16);
            back.gameObject.SetActive(false);
            Rule(panel, 706, 143, 388, 1, SteelEdge);
            detailScroll = Scroll(panel, "装备说明和合成树", 706, 150, 388, DetailHeight, true, out details);
            statText = TextAt(details, "", 0, 0, 374, 48, 17, alignment: TextAnchor.UpperLeft, wrap: true);
            statText.supportRichText = true;
            upgradeRow = At(panel, "装备合成去向", 706, 444, 388, UpgradeRowHeight);
            Rule(upgradeRow, 0, 3, 388, 1, SteelEdge);
            TextAt(upgradeRow, "可合成", 0, 13, 79, 40, 18, Heading);
            upgradeScroll = Scroll(upgradeRow, "可合成装备", 84, 9, 304, 56, false, out upgrades);

            Rule(panel, 22, 524, 1074, 1, BrassEdge);
            TextAt(panel, "当前装备", 24, 532, 170, 28, 20, Heading);
            for (int i = 0; i < bag.Length; i++)
            {
                int slot = i;
                bag[i] = ButtonAt(panel, "装备格 " + (i + 1), 24 + i * 66, 568, 60, 60,
                    () => SelectSlot(slot), label: "");
                var cell = (RectTransform)bag[i].transform;
                bagIcons[i] = IconAt(cell, 7, 7, 46);
                bagCounts[i] = TextAt(cell, "", 1, 33, 54, 22, 13, Heading, TextAnchor.LowerRight);
            }
            message = TextAt(panel, "", 436, 560, 300, 66, 17, SecondaryText, wrap: true);
            Plate(At(panel, "金币余额", 750, 534, 344, 39), WellFill, BrassEdge, 5);
            StarTheme.Image(At(panel, "金币", 760, 540, 27, 27), "coin_star");
            balance = TextAt(panel, "", 795, 537, 287, 33, 22, Highlight);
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
                tierFilter = -1;
                selected = null;
                selectedSlot = -1;
                search.SetTextWithoutNotify("");
            }
            history.Clear();
            hero = character;
            inventory = stock;
            catalog = value;
            // 消耗品在前，其余按 基础 → 进阶 → 成装，同级按价格。
            catalogueItems = value.VisibleFor(character.Id).OrderBy(item => item.Consumable ? 0 : 1)
                .ThenBy(item => item.Tier).ThenBy(item => item.Price).ToArray();
            heroRecommendations = value.Recommended(character).ToArray();
            resultUntil = 0;
            shownGold = -1;
            UiSound.SetPanel(root, true);
            FitPanel();
            RebuildFilters();
            Filter();
            if (stock.Target != null && !stock.Holds(stock.Target)) Select(stock.Target);
            Refresh();
        }

        void ToggleTarget()
        {
            if (inventory == null || selected == null || selected.Consumable) return;
            inventory.Target = inventory.Target == selected ? null : selected;
            DrawCards(true);
            PaintTarget();
        }

        void PaintTarget()
        {
            bool available = selected != null && !selected.Consumable && inventory != null;
            targetToggle.gameObject.SetActive(available);
            if (!available) return;
            bool set = inventory.Target == selected;
            PaintSelected(targetToggle, set);
            targetCaption.text = set ? "★ 目标" : "☆ 目标";
            targetCaption.color = set ? Highlight : (Color)StarTheme.Ink;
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
            if (inventory.Target != null && inventory.Holds(inventory.Target)) inventory.Target = null;
            RefreshBag();
            // 买卖后合成树里的「已拥有」要跟着变，保留当前滚动位置。
            if (selected != null) RefreshDetail(true);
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
            message.color = error ? (Color)StarTheme.Red : Highlight;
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
            float scale = Mathf.Min(1.2f, Mathf.Min((size.x - 48) / Width, (size.y - 48) / Height));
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
                (tierFilter < 0 || !item.Consumable && (int)item.Tier == tierFilter) &&
                (query.Length == 0 || item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 item.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            itemCount.text = filtered.Length > 0 ? filtered.Length + " 件装备" :
                recommendOnly && query.Length == 0 && heroRecommendations.Length == 0 ? "此人物暂无推荐" : "没有匹配装备";
            PaintSelected(all, !recommendOnly);
            PaintSelected(recommended, recommendOnly);
            for (int i = 0; i < categoryButtons.Length; i++) PaintSelected(categoryButtons[i], category == i);
            for (int i = 0; i < tierButtons.Length; i++) PaintSelected(tierButtons[i], tierFilter == i);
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
            card.Name = TextAt(surface, "", 70, 3, 146, 31, 19, Heading);
            card.Price = TextAt(surface, "", 70, 35, 104, 27, 18);
            card.Tier = TextAt(surface, "", 172, 35, 44, 27, 14, SecondaryText, TextAnchor.MiddleRight);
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
                card.Price.color = price <= inventory.Gold ? Highlight : SecondaryText;
                card.Tier.text = (inventory.Target == card.Item ? "★" : "") + TierLabel(card.Item);
                card.Tier.color = TierTone(card.Item);
                PaintSelected(card.Button, card.Item == selected);
            }
        }

        // 从合成树或合成去向跳转时记下来路，「‹ 返回」回到上一件；从货品卡、分类或装备格选择时重新开始。
        void Navigate(ShopItem next)
        {
            if (next == null || next == selected) return;
            if (selected != null) history.Push(selected);
            Select(next, keepHistory: true);
        }

        void GoBack()
        {
            if (history.Count > 0) Select(history.Pop(), keepHistory: true);
        }

        void Select(ShopItem item, int fromSlot = -1, bool keepHistory = false)
        {
            if (!keepHistory) history.Clear();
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

        void RefreshDetail(bool keepScroll = false)
        {
            float scrolled = details.anchoredPosition.y;
            Clear(upgrades);
            Clear(details, statText.rectTransform);
            SetIcon(detailIcon, selected);
            title.text = selected?.Name ?? "选择装备";
            tierText.text = selected == null ? "" : TierLabel(selected);
            tierText.color = TierTone(selected);
            back.gameObject.SetActive(history.Count > 0);
            PaintTarget();
            var parents = selected == null ? Array.Empty<ShopItem>() : catalogueItems
                .Where(item => item.Recipe.Contains(selected.Key, PackFiles.NameComparer)).ToArray();
            bool hasUpgrades = parents.Length > 0;
            upgradeRow.gameObject.SetActive(hasUpgrades);
            float viewportHeight = hasUpgrades ? DetailHeight - UpgradeRowHeight : DetailHeight;
            detailScroll.viewport.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, viewportHeight);
            for (int i = 0; i < parents.Length; i++)
            {
                var next = parents[i];
                var link = ButtonAt(upgrades, next.Name, i * 58, 0, 50, 50, () => Navigate(next), label: "");
                SetIcon(IconAt((RectTransform)link.transform, 4, 4, 42), next);
            }
            upgradeScroll.StopMovement();
            upgrades.sizeDelta = new Vector2(Mathf.Max(304, parents.Length * 58), 50);
            upgrades.anchoredPosition = Vector2.zero;
            var stats = selected == null ? new List<string>() : selected.Stats.Select(StatGain).ToList();
            if (selected?.OwnerId != null) stats.Add("当前人物专属");
            if (selected?.Consumable == true) stats.Add("最大叠放 " + selected.Stack);
            bool passive = selected != null && (selected.Passives.Count > 0 || selected.Proc != null || selected.ManaGuard != null);
            string description = selected?.Description?.Trim();
            if (passive && string.IsNullOrEmpty(description)) stats.Add("拥有被动效果");
            statText.text = string.Join("\n", stats);
            float y = stats.Count > 0 ? Mathf.Max(24, statText.preferredHeight + 8) : 0;
            statText.rectTransform.sizeDelta = new Vector2(374, y);
            if (!string.IsNullOrEmpty(description)) y = DrawDescription(description, passive, y);
            var active = selected?.Active;
            if (active != null)
            {
                string activeName = string.IsNullOrWhiteSpace(active.DisplayName) || active.DisplayName == selected.Name
                    ? "主动 · 装备格快捷键"
                    : "主动 · " + active.DisplayName;
                TextAt(details, activeName, 0, y, 374, 27, 18, Highlight);
                y += 27;
                if (!string.IsNullOrWhiteSpace(active.Description))
                {
                    var activeDescription = TextAt(details, KeepTogether(active.Description), 0, y, 374, 40, 17,
                        alignment: TextAnchor.UpperLeft, wrap: true);
                    float height = activeDescription.preferredHeight + 4;
                    activeDescription.rectTransform.sizeDelta = new Vector2(374, height);
                    y += height;
                }
                y += 8;
            }
            if (selected?.Recipe.Count > 0)
            {
                TextAt(details, "合成树", 0, y, 374, 28, 19, Heading);
                y = DrawRecipe(y + 32);
            }
            details.sizeDelta = new Vector2(374, Mathf.Max(viewportHeight, y));
            detailScroll.StopMovement();
            details.anchoredPosition = new Vector2(0, keepScroll ? Mathf.Clamp(scrolled, 0, Mathf.Max(0, y - viewportHeight)) : 0);
        }

        // 包里的说明原样显示；「战法：……」这种短前缀拆成小标题，带被动的装备标题前加「被动 ·」。
        float DrawDescription(string text, bool passive, float y)
        {
            var (heading, body) = SplitDescription(text, passive);
            if (heading != null)
            {
                TextAt(details, heading, 0, y, 374, 27, 18, Highlight);
                y += 27;
            }
            var label = TextAt(details, KeepTogether(body), 0, y, 374, 40, 17, alignment: TextAnchor.UpperLeft, wrap: true);
            float height = label.preferredHeight + 4;
            label.rectTransform.sizeDelta = new Vector2(374, height);
            return y + height + 8;
        }

        static string StatGain(KeyValuePair<string, float> stat)
        {
            string name = stat.Key.ToLowerInvariant() switch
            {
                "physicalattack" => "物攻",
                "magicattack" => "法强",
                "magicresist" => "魔抗",
                _ => ShopCatalog.StatName(stat.Key)
            };
            string value = stat.Value.ToString("+0.##;−0.##;0", CultureInfo.InvariantCulture);
            if (ShopCatalog.IsPercentStat(stat.Key)) value += "%";
            return CombatDescriptions.Tint(value + " " + name, CombatDescriptions.Green);
        }

        // 旧版 UGUI 文本一遇到普通空格就只在空格处断行，「4 秒」「22 + 30%」会被拆开、整行留白。
        // 中文说明换成不断行空格，让它按字换行（字体是完整的 Noto Sans SC，带 U+00A0）。
        internal static string KeepTogether(string text) => text?.Replace(' ', ' ');

        // 对局商店和试验场商店共用：「咒刃：……」拆成小标题「被动 · 咒刃」和正文；没有短前缀时，被动装备的标题就是「被动」。
        internal static (string Heading, string Body) SplitDescription(string text, bool passive)
        {
            string heading = passive ? "被动" : null, body = text;
            int colon = text.IndexOf('：');
            if (colon > 0 && colon <= 6)
            {
                string name = text.Substring(0, colon).Trim();
                heading = passive && name != "被动" ? "被动 · " + name : name;
                body = text.Substring(colon + 1).TrimStart();
            }
            return (heading, body);
        }

        static string TierLabel(ShopItem item) => item == null ? "" : item.Consumable ? "消耗" : TierNames[(int)item.Tier];

        static Color TierTone(ShopItem item) => item == null ? SecondaryText : item.Consumable ? ConsumableTone :
            item.Tier switch { ShopTier.Complete => Highlight, ShopTier.Component => ComponentTone, _ => SecondaryText };

        static Color TierEdge(ShopItem item) => item == null || item.Consumable ? SteelEdge :
            item.Tier switch { ShopTier.Complete => BrassEdge, ShopTier.Component => ComponentEdge, _ => SteelEdge };

        // 图标只盖住井内 3 像素以内，井底色就是一圈分级色框：进阶钴蓝、成装暗铜。
        static Color TierWell(ShopItem item) => item == null || item.Consumable ? WellFill :
            item.Tier switch
            {
                ShopTier.Complete => new Color32(128, 94, 44, 255),
                ShopTier.Component => new Color32(46, 86, 134, 255),
                _ => WellFill
            };

        float DrawRecipe(float y)
        {
            // Repeat an ingredient row wherever it is used, then let users click through shared subrecipes.
            // 背包里已有的直接材料会在购买时抵扣（和 ShopInventory.Plan 一致，只算第一层），这里标绿并不再展开。
            var owned = new Dictionary<string, int>(PackFiles.NameComparer);
            foreach (var slot in inventory.Slots)
                if (slot != null) owned[slot.Item.Key] = (owned.TryGetValue(slot.Item.Key, out int held) ? held : 0) + slot.Count;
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
                int have = 0;
                if (depth == 1 && owned.TryGetValue(item.Key, out int available))
                {
                    have = Math.Min(quantity, available);
                    owned[item.Key] = available - have;
                }
                var row = ButtonAt(details, item.Name, x, y, 374 - x, 50, () => Navigate(item), label: "");
                var surface = (RectTransform)row.transform;
                if (have > 0) surface.GetChild(0).GetComponent<Image>().color = OwnedEdge;
                SetIcon(IconAt(surface, 5, 4, 42), item);
                string count = quantity > 1 ? " ×" + quantity : "";
                TextAt(surface, item.Name + count, 56, 1, 310 - x, 24, 18, Heading);
                string price = Number((long)item.Price * quantity) + " 金币";
                if (have == quantity) price = "已拥有 · 抵扣 " + price;
                else if (have > 0) price = "已有 " + have + "/" + quantity + " · " + price;
                TextAt(surface, price, 56, 24, 310 - x, 22, 16, have > 0 ? ConsumableTone : SecondaryText);
                y += 56;
                if (have == quantity && depth > 0 || !expanded.Add(item)) continue;
                foreach (var group in item.Recipe.GroupBy(key => key, PackFiles.NameComparer).Reverse())
                {
                    var part = catalog.Find(group.Key, hero.Id);
                    if (part != null) remaining.Push((part, depth + 1, group.Count()));
                }
            }
            long materials = selected.Recipe.Sum(key => (long)(catalog.Find(key, hero.Id)?.Price ?? 0));
            TextAt(details, "合成费用 " + Number(Math.Max(0, selected.Price - materials)) + " 金币",
                0, y, 374, 28, 17, Highlight);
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
            message.color = SecondaryText;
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
            var fill = Plate(well, WellFill, SteelEdge, 4);
            var edge = well.GetChild(0).GetComponent<Image>();
            var art = At(well, "包内图标", 3, 3, size - 6, size - 6).gameObject.AddComponent<RawImage>();
            art.raycastTarget = art.enabled = false;
            return new Glyph { Art = art, Well = fill, Edge = edge, Fallback = TextAt(well, "", 0, 0, size, size, size >= 60 ? 28 : 21,
                Heading, TextAnchor.MiddleCenter) };
        }

        void SetIcon(Glyph glyph, ShopItem item)
        {
            if (glyph.Item == item) return;
            glyph.Item = item;
            glyph.Edge.color = TierEdge(item);
            glyph.Well.color = TierWell(item);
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
            // 实测滚轮一格只走十几像素；90 约等于一格滚过一行合成树。
            scroll.scrollSensitivity = 90;
            if (vertical)
            {
                var track = StarTheme.Node(view, "滚动条", .989f, 0, 1, 1);
                track.gameObject.AddComponent<Image>().color = WellFill;
                var handle = StarTheme.Node(track, "滚动滑块", 0, 0, 1, 1).gameObject.AddComponent<Image>();
                handle.color = BrassEdge;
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
            var fill = Plate(node, primary ? (Color)new Color32(47, 74, 102, 255) : CardFill,
                primary ? BrassEdge : SteelEdge, 5);
            Sheen(node, primary ? new Color32(164, 201, 232, 111) : new Color32(141, 166, 196, 48));
            var button = UiSound.AddButton(node, fill, clicked);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.normalColor = new Color(.91f, .94f, .98f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(.66f, .73f, .81f);
            colors.disabledColor = new Color(.48f, .51f, .56f);
            colors.fadeDuration = .09f;
            button.colors = colors;
            if (label != "") TextAt(node, label ?? name, 4, 0, width - 8, height, size,
                primary ? Heading : (Color)StarTheme.Ink, TextAnchor.MiddleCenter);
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

        static Image Plate(RectTransform node, Color fill, Color edge, float radius)
        {
            var panelImage = StarTheme.PanelImage(node, fill, radius);
            node.GetChild(0).GetComponent<Image>().color = edge;
            return panelImage;
        }

        static void Sheen(RectTransform node, Color tint, float bottom = 1)
        {
            if (!reflection)
            {
                reflection = new Texture2D(1, 32, TextureFormat.RGBA32, false)
                {
                    name = "Shop metal reflection",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                var pixels = new Color32[32];
                for (int i = 0; i < pixels.Length; i++)
                {
                    float height = i / (float)(pixels.Length - 1);
                    float edge = Mathf.Clamp01((1 - height) * 8);
                    pixels[i] = new Color(1, 1, 1, height * height * edge);
                }
                reflection.SetPixels32(pixels);
                reflection.Apply(false, true);
            }
            var rect = StarTheme.Node(node, "Steel reflection", 0, 0, 1, bottom);
            rect.offsetMin = new Vector2(2, 2);
            rect.offsetMax = new Vector2(-2, -2);
            var surface = rect.gameObject.AddComponent<RawImage>();
            surface.texture = reflection;
            surface.color = tint;
            surface.raycastTarget = false;
        }

        static void TitleTrim(RectTransform parent, float x, bool right)
        {
            Rule(parent, x + (right ? 6 : -37), 29, 31, 1, BrassEdge);
            Rule(parent, x - 2, 27, 5, 5, Highlight).localRotation = Quaternion.Euler(0, 0, 45);
        }

        static RectTransform Rule(RectTransform parent, float x, float y, float width, float height, Color? color = null)
        {
            var rect = At(parent, "金线", x, y, width, height);
            var line = rect.gameObject.AddComponent<Image>();
            line.color = color ?? BrassEdge;
            line.raycastTarget = false;
            return rect;
        }

        static void PaintSelected(Button button, bool selected)
        {
            var color = selected ? SelectionFill : CardFill;
            if (button.targetGraphic.color == color) return;
            button.targetGraphic.color = color;
            button.transform.GetChild(0).GetComponent<Image>().color = selected ? Highlight : SteelEdge;
        }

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

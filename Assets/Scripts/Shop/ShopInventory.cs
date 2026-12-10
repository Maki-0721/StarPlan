using System;
using System.Collections.Generic;

namespace StarPlan
{
    public sealed class ShopSlot
    {
        public ShopItem Item { get; }
        public int Count { get; }

        internal ShopSlot(ShopItem item, int count)
        {
            Item = item;
            Count = count;
        }
    }

    public sealed class ShopQuote
    {
        public int TotalPrice { get; }
        public int Credit { get; }
        public int Cost => Math.Max(0, TotalPrice - Credit);
        public bool CanBuy => Reason == null;
        public string Reason { get; }

        internal ShopQuote(int totalPrice, int credit, string reason)
        {
            TotalPrice = totalPrice;
            Credit = credit;
            Reason = reason;
        }
    }

    public sealed class ShopInventory
    {
        public const int SlotCount = 6;
        readonly ShopSlot[] slots = new ShopSlot[SlotCount];
        readonly string heroId;
        ShopCatalog catalog;

        public int Gold { get; private set; }
        public IReadOnlyList<ShopSlot> Slots { get; }
        // 玩家在商店里设定的目标装备；HUD 据此提示下一件该买什么。买到手后自动清除。
        public ShopItem Target { get; set; }

        public ShopInventory(ShopCatalog catalog, string heroId, int gold = 0)
        {
            this.catalog = catalog ?? ShopCatalog.Empty;
            this.heroId = heroId;
            Slots = Array.AsReadOnly(slots);
            Gold = Math.Max(0, gold);
        }

        public void AddGold(int amount) => Gold = (int)Math.Max(0, Math.Min(int.MaxValue, (long)Gold + amount));

        public void Rebind(ShopCatalog next)
        {
            catalog = next ?? ShopCatalog.Empty;
            for (int index = 0; index < slots.Length; index++)
            {
                ShopSlot previous = slots[index];
                if (previous == null) continue;
                ShopItem current = catalog.Find(previous.Item.Key, heroId);
                slots[index] = current != null && PackFiles.NameComparer.Equals(current.Key, previous.Item.Key)
                    ? new ShopSlot(current, Math.Min(previous.Count, current.Stack))
                    : null;
            }
            var target = Target == null ? null : catalog.Find(Target.Key, heroId);
            Target = target != null && PackFiles.NameComparer.Equals(target.Key, Target.Key) ? target : null;
        }

        public bool Holds(ShopItem item)
        {
            foreach (var slot in slots)
                if (slot != null && PackFiles.NameComparer.Equals(slot.Item.Key, item.Key)) return true;
            return false;
        }

        // 朝目标装备的下一步：目标本身买得起就买目标；否则按配方从左到右，跳过背包里已有的材料，
        // 找第一件现在就买得起的材料，买不起就往它的下级找。一件都买不起时返回最先缺的那件，CanBuy 为 false。
        public (ShopItem Item, ShopQuote Quote) NextTargetStep()
        {
            if (Target == null) return (null, null);
            var targetQuote = Quote(Target);
            if (targetQuote.CanBuy || targetQuote.Reason != "金币不足") return (Target, targetQuote);
            var owned = new Dictionary<string, int>(PackFiles.NameComparer);
            foreach (var slot in slots)
                if (slot != null) owned[slot.Item.Key] = (owned.TryGetValue(slot.Item.Key, out int held) ? held : 0) + slot.Count;
            (ShopItem Item, ShopQuote Quote) firstMissing = (null, null);
            var found = Search(Target, 0);
            return found.Item != null ? found : firstMissing.Item != null ? firstMissing : (Target, targetQuote);

            (ShopItem Item, ShopQuote Quote) Search(ShopItem item, int depth)
            {
                if (depth > 8) return (null, null);
                foreach (string key in item.Recipe)
                {
                    if (owned.TryGetValue(key, out int count) && count > 0)
                    {
                        owned[key] = count - 1;
                        continue;
                    }
                    var part = catalog.Find(key, heroId);
                    if (part == null) continue;
                    var quote = Quote(part);
                    if (quote.CanBuy) return (part, quote);
                    var deeper = Search(part, depth + 1);
                    if (deeper.Item != null) return deeper;
                    if (firstMissing.Item == null && part.Recipe.Count == 0) firstMissing = (part, quote);
                }
                return (null, null);
            }
        }

        public ShopQuote Quote(ShopItem item)
        {
            var visible = item == null ? null : catalog.Find(item.Key, heroId);
            if (visible == null || !PackFiles.NameComparer.Equals(visible.Key, item.Key))
                return new ShopQuote(0, 0, "装备不可购买");
            return Plan(visible, new int[SlotCount], out _);
        }

        public bool TryBuy(string idOrKey, out string reason)
        {
            var item = catalog.Find(idOrKey, heroId);
            if (item == null)
            {
                reason = "装备不可购买";
                return false;
            }
            var used = new int[SlotCount];
            var quote = Plan(item, used, out int destination);
            reason = quote.Reason;
            if (!quote.CanBuy) return false;

            for (int index = 0; index < slots.Length; index++)
                if (used[index] > 0) Remove(index, used[index]);
            slots[destination] = new ShopSlot(item, (slots[destination]?.Count ?? 0) + 1);
            Gold -= quote.Cost;
            return true;
        }

        public bool TrySell(int slot, out string reason)
        {
            if (!Valid(slot))
            {
                reason = "这个格子没有装备";
                return false;
            }
            AddGold(slots[slot].Item.SellPrice);
            Remove(slot, 1);
            reason = null;
            return true;
        }

        public bool TryConsume(int slot)
        {
            if (!Valid(slot) || !slots[slot].Item.Consumable) return false;
            Remove(slot, 1);
            return true;
        }

        ShopQuote Plan(ShopItem item, int[] used, out int destination)
        {
            long credit = 0;
            foreach (string ingredient in item.Recipe)
            {
                for (int slot = 0; slot < slots.Length; slot++)
                {
                    var held = slots[slot];
                    if (held == null || held.Count <= used[slot] || !PackFiles.NameComparer.Equals(held.Item.Key, ingredient)) continue;
                    used[slot]++;
                    credit += held.Item.Price;
                    break;
                }
            }

            destination = -1;
            int firstFree = -1;
            for (int slot = 0; slot < slots.Length; slot++)
            {
                var held = slots[slot];
                int remaining = (held?.Count ?? 0) - used[slot];
                if (remaining == 0)
                {
                    if (firstFree < 0) firstFree = slot;
                }
                else if (remaining < item.Stack && PackFiles.NameComparer.Equals(held.Item.Key, item.Key))
                {
                    destination = slot;
                    break;
                }
            }

            if (destination < 0) destination = firstFree;
            int cappedCredit = (int)Math.Min(item.Price, credit);
            string reason = destination < 0 ? "装备格已满" : Gold < item.Price - cappedCredit ? "金币不足" : null;
            return new ShopQuote(item.Price, cappedCredit, reason);
        }

        bool Valid(int slot) => slot >= 0 && slot < slots.Length && slots[slot] != null;

        void Remove(int slot, int quantity)
        {
            var current = slots[slot];
            int remainder = current.Count - quantity;
            slots[slot] = remainder > 0 ? new ShopSlot(current.Item, remainder) : null;
        }
    }
}


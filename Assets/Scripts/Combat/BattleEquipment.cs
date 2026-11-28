using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public sealed class BattleItemUse
    {
        public BattleActor Actor { get; }
        public int Slot { get; }
        public ShopItem Item { get; }
        public string ItemKey => Item.Key;

        internal BattleItemUse(BattleActor actor, int slot, ShopItem item)
        {
            Actor = actor;
            Slot = slot;
            Item = item;
        }
    }

    internal sealed class BattleGear
    {
        internal readonly ShopItem Item;
        internal readonly int Slot;
        internal BattleRun Passive;
        internal bool Equipped = true;

        internal BattleGear(ShopItem item, int slot)
        {
            Item = item;
            Slot = slot;
        }
    }

    public sealed partial class BattleSession
    {
        public void SetEquipment(BattleActor actor, int slot, ShopItem item, int quantity = 1)
        {
            if (actor == null || !actors.Contains(actor) || slot < 1 || slot > BattleActor.EquipmentSlots)
                return;
            SetEquipmentSlot(actor, slot, item, quantity);
            ClampEquipmentResources(actor);
        }

        public void SyncEquipment(BattleActor actor, IReadOnlyList<ShopSlot> slots)
        {
            if (actor == null || !actors.Contains(actor)) return;
            for (int index = 0; index < BattleActor.EquipmentSlots; index++)
            {
                var slot = slots != null && index < slots.Count ? slots[index] : null;
                SetEquipmentSlot(actor, index + 1, slot?.Item, slot?.Count ?? 0);
            }
            ClampEquipmentResources(actor);
        }

        void SetEquipmentSlot(BattleActor actor, int slot, ShopItem item, int quantity)
        {
            if (item != null && !item.VisibleTo(actor.Hero?.Id)) return;
            if (quantity <= 0) item = null;

            var before = actor.Gear(slot);
            if (ReferenceEquals(before?.Item, item)) return;

            if (before != null)
            {
                before.Equipped = false;
                foreach (var candidate in actors)
                {
                    candidate.Modifiers.RemoveAll(modifier => modifier.Gear == before && modifier.GearPassive);
                    candidate.TimedRuns.RemoveAll(run => run.Gear == before && run.GearPassive);
                    if (candidate.Stance?.Gear == before && candidate.Stance.GearPassive) candidate.Stance = null;
                }
            }

            BattleGear after = item == null ? null : new BattleGear(item, slot);
            actor.Inventory[slot - 1] = after;
            if (after != null && TryState(item.Battle, item.Battle?.StartState, out var passive))
                after.Passive = Run(actor, passive, null, null, actor.Position, actor.Facing, 1, true, after, true);
        }

        static void ClampEquipmentResources(BattleActor actor)
        {
            actor.SetHealth(actor.Health);
            actor.Mana = Mathf.Min(actor.Mana, Mathf.Max(0, actor.Stat("maxMana")));
        }

        public void QueueItem(BattleActor actor, int slot, Vector2 point, BattleActor target = null)
        {
            var selection = actor?.Gear(slot);
            if (selection?.Item.Active == null) return;
            commands.Add(new Command(actor, null, Finite(point), target, selection));
        }

        public bool CanAttackTarget(BattleActor source, BattleActor target)
        {
            if (source == null || target == null || !actors.Contains(source) || !actors.Contains(target) ||
                !source.Alive || !target.Alive)
                return false;
            var attack = source.Attack;
            return Fits(source, target, attack?.Target ?? BattleTarget.Enemy, attack?.UnitTypes ?? BattleUnitType.All) &&
                AllowsTarget(source, target) && AllowsSelection(source, target) &&
                (source == target || !target.HasStatus("untargetable") &&
                    (source.Team == target.Team || !target.HasStatus("invisible")));
        }
    }
}

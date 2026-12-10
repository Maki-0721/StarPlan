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
        internal long PrimedUntil;

        internal BattleGear(ShopItem item, int slot)
        {
            Item = item;
            Slot = slot;
        }
    }

    public sealed partial class BattleSession
    {
        readonly List<(BattleActor Source, BattleActor Target, BattleGear Gear, float Amount)> gearHits =
            new List<(BattleActor, BattleActor, BattleGear, float)>();
        readonly Dictionary<BattleActor, (float Health, float Mana)> gearRecovery =
            new Dictionary<BattleActor, (float, float)>();
        readonly HashSet<string> triggeredGearGroups = new HashSet<string>(BattleActor.Names);

        bool IsCritical(Packet packet)
        {
            if (!packet.Basic || packet.Source?.Kind != BattleUnitKind.Hero || packet.Target.IsStructure ||
                BattleActor.Names.Equals(packet.Kind, "true")) return false;
            var frame = Frame(packet.Source);
            if (frame == null) return false;
            float chance = frame.Stat("criticalChance");
            if (chance <= 0) return false;
            if (packet.Run?.BasicCritical is bool previous) return previous;
            bool critical = chance >= 100 || random.NextDouble() * 100 < chance;
            if (packet.Run != null) packet.Run.BasicCritical = critical;
            return critical;
        }

        void ArmSpellblade(BattleActor actor)
        {
            if (actor.Kind != BattleUnitKind.Hero) return;
            foreach (var gear in actor.Inventory)
                if (gear?.Item.Proc is GearProc proc && proc.Kind == GearProcKind.Spellblade &&
                    GearReady(actor, proc.Group)) gear.PrimedUntil = Expiry(proc.Window);
        }

        bool GearReady(BattleActor source, string group) =>
            !source.GearCooldowns.TryGetValue(group, out long ends) || ends <= Tick;

        void QueueGearHit(Packet packet, BattleFrame target, float dealt)
        {
            var source = packet.Source;
            if (!packet.Basic || source?.Kind != BattleUnitKind.Hero || packet.Target.IsStructure ||
                source.Team == packet.Target.Team) return;
            bool found = false;
            foreach (var entry in source.Inventory)
                if (entry?.Item.Proc != null) { found = true; break; }
            if (!found || packet.Run != null &&
                !(packet.Run.GearHitTargets ??= new HashSet<int>()).Add(packet.Target.Id)) return;

            triggeredGearGroups.Clear();
            BattleGear spellblade = null;
            float spellbladeAmount = 0;
            foreach (var gear in source.Inventory)
            {
                var proc = gear?.Item.Proc;
                if (proc == null || !GearReady(source, proc.Group) ||
                    (proc.Kind == GearProcKind.Spellblade && gear.PrimedUntil <= Tick)) continue;
                float amount = proc.Amount.Evaluate(key => Resolve(key, packet.Run, source, packet.Target, target.Position, dealt),
                    () => BadNumber(source, null));
                if (!(amount > 0)) continue;
                if (proc.Kind == GearProcKind.Spellblade)
                {
                    if (amount <= spellbladeAmount) continue;
                    spellblade = gear;
                    spellbladeAmount = amount;
                }
                else if (triggeredGearGroups.Add(proc.Group)) Enqueue(gear, amount);
            }
            if (spellblade == null) return;
            Enqueue(spellblade, spellbladeAmount);
            foreach (var gear in source.Inventory)
                if (gear?.Item.Proc?.Kind == GearProcKind.Spellblade) gear.PrimedUntil = 0;

            void Enqueue(BattleGear item, float amount)
            {
                var proc = item.Item.Proc;
                if (proc.Cooldown > 0) source.GearCooldowns[proc.Group] = Expiry(proc.Cooldown);
                gearHits.Add((source, packet.Target, item, amount));
            }
        }

        void QueueGearRecovery(Packet packet, float actual)
        {
            var source = packet.Source;
            if (source?.Kind != BattleUnitKind.Hero || packet.Target.IsStructure || source.Team == packet.Target.Team ||
                packet.Equipment != null || packet.Run?.Gear != null || !packet.Basic && packet.Run?.Skill == null)
                return;
            var frame = Frame(source);
            if (frame == null) return;
            float fraction = Mathf.Clamp(frame.Stat(packet.Basic ? "lifeSteal" : "spellVamp"), 0, 100) / 100;
            if (!packet.Basic && packet.Run.Skill.Radius > 0) fraction /= 3;
            float mana = Guard(source)?.ReturnRate ?? 0;
            if (fraction <= 0 && mana <= 0) return;
            gearRecovery.TryGetValue(source, out var pending);
            gearRecovery[source] = (pending.Health + actual * fraction, pending.Mana + actual * mana);
        }

        static GearManaGuard? Guard(BattleActor actor)
        {
            if (actor.Kind != BattleUnitKind.Hero) return null;
            GearManaGuard? best = null;
            foreach (var gear in actor.Inventory)
                if (gear?.Item.ManaGuard is GearManaGuard option && (!best.HasValue || option.Absorb > best.Value.Absorb))
                    best = option;
            return best;
        }

        static float ManaAbsorb(BattleActor target, BattleFrame frame, float damage)
        {
            if (damage <= 0 || target.Mana <= 0 || !(Guard(target) is GearManaGuard guard) || guard.Absorb <= 0)
                return damage;
            float mana = Mathf.Min(target.Mana, frame.Mana);
            float available = Mathf.Max(0, mana - frame.Stat("maxMana") * guard.Reserve);
            float blocked = Mathf.Min(damage * guard.Absorb, available / guard.Conversion);
            target.Mana -= blocked * guard.Conversion;
            return damage - blocked;
        }

        void ApplyGearFollowUps()
        {
            foreach (var hit in gearHits)
                if (hit.Gear.Equipped && Frame(hit.Source)?.Health > 0 && Frame(hit.Target)?.Health > 0 &&
                    AllowsDamage(hit.Source, hit.Target))
                    AddPacket(hit.Source, hit.Target, null, hit.Amount, hit.Gear.Item.Proc.Damage, false, equipment: hit.Gear.Item);
            gearHits.Clear();
            foreach (var pair in gearRecovery)
            {
                var actor = pair.Key;
                var frame = Frame(actor);
                if (frame == null || frame.Health <= 0) continue;
                AddPacket(actor, actor, null, pair.Value.Health, "heal", false);
                if (pair.Value.Mana > 0) actor.Mana = Mathf.Min(frame.Stat("maxMana"), actor.Mana + pair.Value.Mana);
            }
            gearRecovery.Clear();
        }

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
            bool ward = target.Kind == BattleUnitKind.Ward;
            if (ward && source.Kind != BattleUnitKind.Hero) return false;
            return Fits(source, target, ward ? BattleTarget.Enemy : attack?.Target ?? BattleTarget.Enemy,
                ward ? BattleUnitType.Ward : attack?.UnitTypes ?? BattleUnitType.All) &&
                AllowsTarget(source, target) && AllowsSelection(source, target) &&
                (source == target || !target.HasStatus("untargetable") &&
                    (source.Team == target.Team || !target.HasStatus("invisible")));
        }
    }
}

using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestCoreEquipment(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var session = match;
            var player = session.Player;
            var actor = player.Actor;
            var inventory = player.Inventory;
            var attack = session.Shop.Find("core_attack", player.Hero.Id);
            var alloy = session.Shop.Find("star_edge_alloy", player.Hero.Id);
            var mirrorblade = session.Shop.Find("star_mirrorblade", player.Hero.Id);
            var healthTonic = session.Shop.Find("core_health_tonic", player.Hero.Id);
            var manaTonic = session.Shop.Find("core_mana_tonic", player.Hero.Id);
            run.Require(attack != null && alloy != null && mirrorblade != null &&
                healthTonic?.Active != null && manaTonic?.Active != null,
                "正式商店有基础攻击装、合成装备及两种主动消耗品。");

            var previousSlots = inventory.Slots.ToArray();
            var previousCooldowns = actor.ItemCooldowns.ToArray();
            Vector2 previousPosition = actor.Position, previousFacing = actor.Facing;
            Vector2 previousCamera = world.CameraCenter;
            bool previousFollow = world.CameraLocked;
            int previousGold = inventory.Gold;
            float previousHealth = actor.Health, previousMana = actor.Mana;
            var shopKey = SelfTestBinding(GameplayBinding.Shop);
            try
            {
                Vector2 home = session.BasePosition(player.Team);
                actor.Position = home;
                trial.SyncPresentation();
                inventory.AddGold(alloy.Price + 2 * (healthTonic.Price + manaTonic.Price));
                yield return run.Key(shopKey);
                yield return run.Wait(() => matchShop.IsOpen, "在己方泉水按商店键打开商店。");
                var root = matchView.ShopRoot;

                yield return SelfTestClickButton(run, root, "攻击装");
                float attackBefore = actor.Stat("physicalAttack");
                yield return SelfTestBuyCoreStock(run, root, inventory, attack, 1);
                run.Require(Mathf.Abs(actor.Stat("physicalAttack") - attackBefore - 7) < .01f,
                    "基础攻击装购入后，角色物理攻击增加 7。");
                string gain = CombatDescriptions.Tint("+7 物攻", CombatDescriptions.Green);
                run.Require(root.GetComponentsInChildren<Text>().Any(label => label.supportRichText && label.text == gain),
                    "基础攻击装详情以绿色显示 +7 物攻。");
                var upgrades = root.GetComponentsInChildren<RectTransform>()
                    .FirstOrDefault(node => node.name == "装备合成去向");
                run.Require(upgrades && upgrades.GetComponentsInChildren<Text>().Any(label => label.text == "可合成"),
                    "锋芒碎片显示包含可买升级件的合成去向。");
                yield return run.Shot(scope + " · 基础装备详情", "锋芒碎片显示绿色 +7 物攻及可合成装备。");

                yield return SelfTestBuyCoreStock(run, root, inventory, attack, 1);
                yield return SelfTestClickButton(run, upgrades, alloy.Name);
                int materials = SelfTestItemCount(inventory, attack);
                int completed = SelfTestItemCount(inventory, alloy);
                var quote = inventory.Quote(alloy);
                string remaining = "合成还需 " + quote.Cost + " 金币";
                run.Require(quote.CanBuy && quote.Credit == attack.Price * 2 &&
                    root.GetComponentsInChildren<Text>().Any(label => label.text == remaining) &&
                    root.GetComponentsInChildren<Text>().Any(label => label.text == attack.Name + " ×2") &&
                    root.GetComponentsInChildren<Text>().Any(label => label.text.Contains("已拥有 · 抵扣")),
                    "从合成去向点击打开双材料配方，显示两份材料及抵扣后的实付金额。");
                var well = SelfTestField<RectTransform>(matchShop, "panel").Find("装备图标");
                var art = well.GetComponentInChildren<RawImage>(true);
                yield return run.Wait(() => art.enabled && art.texture, "进阶装备详情已显示图标。", 5);
                run.Require(((Color32)well.GetComponent<Image>().color).Equals(new Color32(46, 86, 134, 255)) &&
                    art.rectTransform.anchoredPosition == new Vector2(3, -3) &&
                    art.rectTransform.sizeDelta == ((RectTransform)well).sizeDelta - Vector2.one * 6,
                    "已加载的进阶装备图标露出三像素钴蓝色框。");
                yield return run.Shot(scope + " · 双材料配方", alloy.Name + " 使用两份" + attack.Name + "，" + remaining + "。");
                yield return SelfTestClickButton(run, root, "购买");
                yield return run.Wait(() => SelfTestItemCount(inventory, attack) == materials - 2 &&
                    SelfTestItemCount(inventory, alloy) == completed + 1, "真实点击按配方消耗两份基础件。", 2);
                run.Require(GearNear(actor.Stat("physicalAttack"), attackBefore + alloy.Stats["physicalAttack"]),
                    "合成后应用成品属性并移除材料属性。");

                yield return SelfTestClickButton(run, root, "法术装");
                yield return SelfTestClickButton(run, root, "成装装备");
                var finishedCard = SelfTestShopCard(root, mirrorblade);
                run.Require(finishedCard, "法术成装里可选照影短锋。");
                var finishedRect = (RectTransform)finishedCard.transform;
                yield return run.ScrollTo(finishedRect);
                yield return run.Click(SelfTestRectPoint(finishedRect));
                yield return run.Wait(() => art.enabled && art.texture, "成装详情已显示图标。", 5);
                const string duration = "4\u00a0秒";
                const string scaling = "22\u00a0+\u00a030%";
                var details = SelfTestField<RectTransform>(matchShop, "details");
                var description = details.GetComponentsInChildren<Text>().FirstOrDefault(label => label.text.Contains(duration));
                run.Require(description && description.text.Contains(scaling) &&
                    ((Color32)well.GetComponent<Image>().color).Equals(new Color32(128, 94, 44, 255)),
                    "咒刃说明使用不断行空格，成装图标井为暗铜色。");
                Canvas.ForceUpdateCanvases();
                var lines = description.cachedTextGenerator.lines;
                run.Require(lines.Count > 1 && new[] { duration, scaling }.All(phrase =>
                {
                    int start = description.text.IndexOf(phrase, System.StringComparison.Ordinal);
                    return lines.All(line => line.startCharIdx <= start || line.startCharIdx >= start + phrase.Length);
                }), "显示多行时，咒刃的持续时间与伤害公式不会从中间断开。");
                yield return run.Shot(scope + " · 说明换行与成装色框", "照影短锋的咒刃说明及暗铜色框。");
                yield return SelfTestClickButton(run, root, "成装装备");

                yield return SelfTestClickButton(run, root, "消耗品");
                if (session.Shop.Find("cube_tonic", player.Hero.Id) != null)
                    run.Require(root.GetComponentsInChildren<Text>().Any(label => label.text == "星芽酿"),
                        "公开商店的示例绿瓶显示正式名称星芽酿。");
                yield return SelfTestBuyCoreStock(run, root, inventory, healthTonic, 2);
                yield return SelfTestBuyCoreStock(run, root, inventory, manaTonic, 2);
                run.Require(!upgrades.gameObject.activeInHierarchy,
                    "没有后续配方的药水隐藏整条合成去向。");
                int healthSlot = SelfTestEquipmentSlot(inventory, healthTonic);
                int manaSlot = SelfTestEquipmentSlot(inventory, manaTonic);
                run.Require(healthSlot >= 0 && manaSlot >= 0 && healthSlot != manaSlot &&
                    inventory.Slots[healthSlot].Count == SelfTestItemCount(inventory, healthTonic) &&
                    inventory.Slots[manaSlot].Count == SelfTestItemCount(inventory, manaTonic),
                    "同种药水叠在同一格，两种药水分别占格。");
                yield return run.Shot(scope + " · 内置装备合成与叠放", "星刃合金及两种各两瓶的药水都在背包。选中无配方药水，合成去向隐藏。");
                yield return SelfTestClickButton(run, root, "全部");
                yield return run.Key(shopKey);
                yield return run.Wait(() => CanIssueCommands(), "关店后装备快捷键可用。");

                float authoredRadius = player.Team == 0 ? session.Rules.FountainRadiusA : session.Rules.FountainRadiusB;
                float radius = Mathf.Max(session.Map.ShopRadius, authoredRadius * 100);
                Vector2 direction = (session.BasePosition(1 - player.Team) - home).normalized;
                Vector2 field = home + direction * (radius + 95);
                run.Require(world.IsStandable(field), "泉水外有可站立的恢复测试位置。");
                actor.Position = field;
                world.FocusCameraView(field, true);
                trial.SyncPresentation();
                yield return run.Move(SelfTestScreen(.5f, .55f));
                yield return SelfTestUseCoreTonic(run, session, healthTonic, healthSlot, true, 60);
                yield return SelfTestUseCoreTonic(run, session, manaTonic, manaSlot, false, 45);
                yield return run.Shot(scope + " · 药水快捷键", "满生命或法力时不消耗。缺失时回血 60、回蓝 45，各扣一瓶并进入冷却。");
            }
            finally
            {
                if (matchShop.IsOpen) matchShop.Close();
                for (int index = 0; index < previousSlots.Length; index++)
                    while (inventory.Slots[index] is ShopSlot stock && stock.Count > (previousSlots[index]?.Count ?? 0))
                    {
                        if (stock.Item.Consumable) inventory.TryConsume(index);
                        else inventory.TrySell(index, out _);
                    }

                inventory.AddGold(previousGold - inventory.Gold);
                session.Battle.SyncEquipment(actor, inventory.Slots);
                actor.ItemCooldowns.Clear();
                foreach (var cooldown in previousCooldowns) actor.ItemCooldowns[cooldown.Key] = cooldown.Value;
                actor.Position = previousPosition;
                actor.Facing = previousFacing;
                if (actor.Alive)
                {
                    actor.SetHealth(previousHealth);
                    actor.Mana = Mathf.Min(previousMana, Mathf.Max(0, actor.Stat("maxMana")));
                }
                if (match == session && world != null)
                {
                    if (previousFollow) world.FollowPlayer();
                    else world.FocusCamera(previousCamera, true);
                    trial.SyncPresentation();
                }
            }
        }

        IEnumerator SelfTestBuyCoreStock(SelfTestRun run, RectTransform root, ShopInventory inventory,
            ShopItem item, int quantity)
        {
            var card = SelfTestShopCard(root, item);
            run.Require(card, "对应分类显示 " + item.Name);
            yield return run.Wait(() => card.GetComponentsInChildren<RawImage>().Any(icon => icon.enabled && icon.texture),
                item.Name + " 的图标已显示在商店货品卡上。", 5);
            yield return run.Click(SelfTestRectPoint((RectTransform)card.transform));
            for (int index = 0; index < quantity; index++)
            {
                int count = SelfTestItemCount(inventory, item);
                yield return SelfTestClickButton(run, root, "购买");
                yield return run.Wait(() => SelfTestItemCount(inventory, item) == count + 1,
                    "一次真实购买增加一份 " + item.Name, 2);
            }
        }

        static Button SelfTestShopCard(RectTransform root, ShopItem item) =>
            root.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == "装备卡" &&
                button.GetComponentsInChildren<Text>().Any(label => label.text == item.Name));

        IEnumerator SelfTestUseCoreTonic(SelfTestRun run, MatchSession session, ShopItem item, int slot,
            bool health, float amount)
        {
            var player = session.Player;
            var actor = player.Actor;
            var inventory = player.Inventory;
            int count = inventory.Slots[slot].Count;
            var key = SelfTestBinding(GameplayBindings.Item(slot));
            string resource = health ? "生命" : "法力";
            float ReadResource() => health ? actor.Health : actor.Mana;
            void SetResource(float value)
            {
                if (health) actor.SetHealth(value);
                else actor.Mana = value;
            }

            yield return run.Wait(() => !actor.IsCasting && actor.ItemCooldown(slot + 1) <= 0,
                item.Name + " 使用前无动作占用且冷却完毕。", 2);
            float maximum = health ? actor.MaxHealth : actor.Stat("maxMana");
            run.Require(maximum > amount * 1.5f && actor.ItemSkill(slot + 1) == item.Active,
                resource + "上限足以测试恢复量且主动已装入装备格。");
            SetResource(maximum);
            long tick = session.Battle.Tick;
            yield return run.Key(key);
            yield return run.Wait(() => session.Battle.Tick >= tick + 2, "满资源输入已跨过战斗结算拍。", 2);
            run.Require(inventory.Slots[slot]?.Count == count && actor.ItemCooldown(slot + 1) <= 0 && !actor.IsCasting,
                "满" + resource + "按装备键时不消耗、不进入冷却。");

            SetResource(maximum - amount * 1.5f);
            float before = ReadResource();
            tick = session.Battle.Tick;
            yield return run.Key(key);
            yield return run.Wait(() => inventory.Slots[slot]?.Count == count - 1,
                "真实装备键使 " + item.Name + " 恰好消耗一份。", 2);
            float regeneration = actor.Stat(health ? "healthRegen" : "manaRegen") *
                (session.Battle.Tick - tick) * BattleSession.TickSeconds;
            run.Require(Mathf.Abs(ReadResource() - before - regeneration - amount) < 1f &&
                actor.ItemCooldown(slot + 1) > 0, item.Name + " 按配置恢复 " + amount + " 点" + resource + "并进入冷却。");

            yield return run.Key(key);
            run.Require(inventory.Slots[slot]?.Count == count - 1, item.Name + " 冷却中重复按键不扣第二份。");
        }

        static int SelfTestEquipmentSlot(ShopInventory inventory, ShopItem item)
        {
            for (int slot = 0; slot < inventory.Slots.Count; slot++)
                if (inventory.Slots[slot]?.Item == item) return slot;
            return -1;
        }
    }
}

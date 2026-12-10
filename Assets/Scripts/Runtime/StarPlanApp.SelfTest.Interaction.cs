using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestInteraction(SelfTestRun run, string scope)
        {
            yield return run.Wait(() => match != null && !working && trial != null && world != null,
                "正式对局已进入");
            yield return run.Pause(.75f);
            yield return run.Case(scope + " 右键地面", SelfTestGroundOrder(run, scope));
            yield return run.Case(scope + " 右键敌方单位", SelfTestTargetOrder(run, scope, false));
            yield return run.Case(scope + " 右键防御塔", SelfTestTargetOrder(run, scope, true));
            yield return run.Case(scope + " 贴边镜头", SelfTestEdgeCamera(run, scope));
            yield return run.Case(scope + " 左侧商店入口", SelfTestShopEntrance(run, scope));
            yield return run.Case(scope + " 商店购入装备", SelfTestBuyItem(run, scope));
            if (match != null && match.Map.ScenePath == null) yield return run.Case(scope + " · 内置装备与药水", SelfTestCoreEquipment(run, scope));
            yield return run.Case(scope + " 召唤师闪现", SelfTestFlash(run, scope));
            yield return run.Case(scope + " 召唤师传送", SelfTestTeleport(run, scope));
            yield return run.Case(scope + " 回城及打断", SelfTestRecall(run, scope));
            yield return run.Case(scope + " · 侦查眼", SelfTestWard(run, scope));
            yield return run.Case(scope + " C 属性页", SelfTestStats(run, scope));
            yield return run.Case(scope + " 悬停 Q 技能", SelfTestSkillTooltip(run, scope));
            yield return run.Case(scope + " Esc 设置与改键", SelfTestRebind(run, scope));
            yield return run.Case(scope + " 小地图视野框", SelfTestMinimapFrame(run, scope));
        }

        IEnumerator SelfTestGroundOrder(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            run.Require(SelfTestOpenFloor(out Vector2 point, out Vector2 screen), "镜头内有可行走的空地");
            Vector2 start = trial.Player.Position;
            yield return run.Click(screen, right: true);
            yield return run.Wait(() => SelfTestField<Vector2?>(orders, "destination") is Vector2 goal &&
                (goal - point).sqrMagnitude < 22 * 22, "真实右键登记点地目标", 1f);
            var ring = SelfTestOrderRing();
            run.Require(ring && ring.enabled && ring.startColor.r > .9f && ring.startColor.g > .65f &&
                SelfTestField<BattleActor>(orderFeedback, "target") == null, "地面显示金圈");
            yield return run.Shot(scope + " 右键地面", "金色点击反馈");
            yield return run.Wait(() => (trial.Player.Position - start).sqrMagnitude > 20 * 20,
                "玩家收到移动指令并开始行走", 3f);
            orders.Clear();
        }

        IEnumerator SelfTestTargetOrder(SelfTestRun run, string scope, bool tower)
        {
            yield return SelfTestGameplayReady(run);
            yield return run.Wait(() => !SelfTestOrderRing() || !SelfTestOrderRing().enabled, "上一光圈已经消失", 2f);
            if (tower)
            {
                yield return SelfTestTowerOrder(run, scope);
                yield break;
            }
            run.Require(SelfTestOpenFloor(out Vector2 point, out _), "镜头内有放置可见目标的空地");

            var spec = match.Map.Match.Units.Values.FirstOrDefault(unit =>
                unit.Kind == MatchUnitKind.Minion && unit.ModelPath != null);
            run.Require(spec != null, "地图包提供对应目标的模型");
            // A stationary opponent uses the installed map asset and the live target picker.
            var target = match.Battle.AddMapUnit(spec.Name, BattleUnitKind.Minion, 1 - trial.Player.Team, point,
                new Dictionary<string, float> { ["maxHealth"] = 50000, ["moveSpeed"] = 0 },
                null, spec.ModelPath, match.Map.PackageRoot);
            try
            {
                yield return run.Wait(() => SelfTestTargetModelReady(target) && SelfTestActorScreen(target, out _),
                    "对手模型已可见并可点击", 4f);
                SelfTestActorScreen(target, out Vector2 screen);
                yield return run.Click(screen, right: true);
                yield return run.Wait(() => ReferenceEquals(orders.Target, target),
                    "真实右键登记该敌方目标", 1f);
                var ring = SelfTestOrderRing();
                run.Require(ring && ring.enabled && ring.startColor.r > .9f && ring.startColor.g < .5f &&
                    ReferenceEquals(SelfTestField<BattleActor>(orderFeedback, "target"), target),
                    "敌方小兵显示红圈");
                yield return run.Shot(scope + " 右键敌方单位", "红色点击反馈跟随目标");
            }
            finally
            {
                orders.Clear();
                target.SetHealth(0);
                trial.SyncPresentation();
                match.Battle.RemoveMapUnit(target);
            }
        }

        IEnumerator SelfTestTowerOrder(SelfTestRun run, string scope)
        {
            int team = trial.Player.Team;
            var towerUnits = new HashSet<string>(match.Map.Match.Towers
                .Where(placement => placement.Team != team && !placement.WaveDefense)
                .Select(placement => placement.Unit), PackFiles.NameComparer);
            var candidates = match.Battle.Actors.Where(actor => actor.Alive && actor.Team != team &&
                actor.Kind == BattleUnitKind.Tower && match.UnitFor(actor) is MatchUnit unit &&
                unit.ModelPath != null && towerUnits.Contains(unit.Id)).ToArray();
            var tower = candidates.FirstOrDefault(actor => SelfTestActorScreen(actor, out _)) ?? candidates.FirstOrDefault();
            run.Require(tower != null, "正式对局已经生成带包模型的敌塔");
            yield return run.Wait(() => SelfTestTargetModelReady(tower), "敌塔包模型已加载", 4f);

            Vector2 originalPosition = tower.Position;
            var known = SelfTestField<Dictionary<(int, int), bool>>(match, "knownStructures");
            var sightKey = (team, tower.Id);
            bool wasKnown = known.TryGetValue(sightKey, out bool oldKnowledge);
            bool moved = false;
            try
            {
                bool found = SelfTestActorScreen(tower, out Vector2 screen);
                if (!found)
                {
                    float clearance = Mathf.Max(55, match.PlacementWidth(tower) * 50);
                    var positions = SelfTestOpenFloors().Select(value => value.Point)
                        .OrderByDescending(point => SelfTestTowerClearance(point, clearance)).Take(12).ToArray();
                    foreach (var point in positions)
                    {
                        moved = true;
                        tower.Position = point;
                        trial.SyncPresentation();
                        yield return run.Pause(.18f);
                        if (SelfTestActorScreen(tower, out screen))
                        {
                            found = true;
                            break;
                        }
                    }
                }
                run.Require(found, "敌塔包模型在镜头内可见，鼠标落点命中该塔");
                float stamp = orderFeedback ? SelfTestField<float>(orderFeedback, "started") : -1;
                yield return run.Click(screen, right: true);
                yield return run.Wait(() => ReferenceEquals(orders.Target, tower),
                    "真实右键登记该敌方防御塔", 1f);
                var ring = SelfTestOrderRing();
                run.Require((!ring || !ring.enabled) &&
                    (!orderFeedback || SelfTestField<float>(orderFeedback, "started") == stamp),
                    "攻击塔指令生效，塔脚下未触发光圈");
                yield return run.Shot(scope + " 右键防御塔", "已选中敌塔攻击，点击反馈保持隐藏");
            }
            finally
            {
                orders.Clear();
                if (moved)
                {
                    tower.Position = originalPosition;
                    trial.SyncPresentation();
                    if (wasKnown) known[sightKey] = oldKnowledge;
                    else known.Remove(sightKey);
                }
            }
        }

        IEnumerator SelfTestEdgeCamera(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            run.Require(DesktopOptions.EdgePanEnabled && !lockCameraToHero, "贴边移动开启且镜头未硬锁");
            yield return run.Key(KeyCode.Space);
            yield return run.Move(SelfTestScreen(.5f, .5f));
            yield return run.Pause();
            Vector2 start = world.CameraCenter;
            Vector2 right = world.ScreenToGround(Vector2.right).normalized;
            float rightRoom = SelfTestCameraRoom(start, right);
            float leftRoom = SelfTestCameraRoom(start, -right);
            bool goRight = rightRoom >= leftRoom;
            Vector2 direction = goRight ? right : -right;
            run.Require(Mathf.Max(rightRoom, leftRoom) > 150, "镜头预定方向有移动空间");
            yield return run.Move(new Vector2(goRight ? Screen.width - 4 : 4, Screen.height * .52f));
            yield return run.Wait(() => !world.CameraLocked && Vector2.Dot(world.CameraCenter - start, direction) > 100,
                "鼠标贴边后镜头朝对应方向移动", 3f);
            yield return run.Move(SelfTestScreen(.5f, .55f));
            yield return run.Shot(scope + " 贴边镜头", "镜头移动 " +
                (Vector2.Distance(world.CameraCenter, start) / 100).ToString("0.0") + " 米");
            yield return run.Key(KeyCode.Space);
            yield return run.Wait(() => world.CameraLocked, "空格回到玩家");
        }

        IEnumerator SelfTestShopEntrance(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var entry = matchView.ShopEntry;
            run.Require(entry && entry.isActiveAndEnabled && entry.IsInteractable(), "对局左侧有可点击的商店入口");
            var at = SelfTestRectPoint((RectTransform)entry.transform);
            var labels = entry.GetComponentsInChildren<Text>();
            run.Require(at.x > 0 && at.x < Screen.width * .3f &&
                at.y > Screen.height * .57f && at.y < Screen.height * .76f &&
                labels.Any(label => label.text == "商店"), "商店入口位于左侧上三分之一");
            run.Require(labels.Any(label => label.text == DesktopOptions.Label(GameplayBinding.Shop)),
                "商店入口显示当前快捷键");
            yield return run.Shot(scope + " 左侧商店入口", "对局里可直接用鼠标打开");
            yield return run.Click(at);
            yield return run.Wait(() => matchShop.IsOpen, "点击左侧入口打开商店");
            yield return run.Key(SelfTestBinding(GameplayBinding.Shop));
            yield return run.Wait(() => !matchShop.IsOpen, "商店快捷键可关闭鼠标打开的页面");
        }

        IEnumerator SelfTestBuyItem(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var player = match.Player;
            if (!match.CanShop(player) && player.Actor.Alive)
            {
                player.Actor.Position = match.BasePosition(player.Team);
                trial.SyncPresentation();
                yield return run.Pause();
            }
            run.Require(match.CanShop(player), "在己方泉水可交易");
            var inventory = player.Inventory;
            var item = catalog.Current.Shop.VisibleFor(player.Hero.Id)
                .Where(candidate => candidate.Price > 0 && candidate.Recipe.Count == 0)
                .OrderBy(candidate => candidate.Price).FirstOrDefault();
            run.Require(item != null, "包提供可购买的基础装备");
            if (player.Gold < item.Price) inventory.AddGold(item.Price - player.Gold + 50);

            var shortcut = SelfTestBinding(GameplayBinding.Shop);
            yield return run.Key(shortcut);
            yield return run.Wait(() => matchShop.IsOpen, "按当前商店快捷键打开对局商店");
            var root = matchView.ShopRoot;
            Button card = root.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == "装备卡" &&
                button.GetComponentsInChildren<Text>().Any(label => label.text == item.Name));
            run.Require(card, "列表显示要购买的装备");
            yield return run.Click(SelfTestRectPoint((RectTransform)card.transform));
            var purchase = SelfTestButton(run, root, "购买");
            run.Require(purchase.IsInteractable() && inventory.Quote(item).CanBuy, "购买按钮可点击");
            int count = SelfTestItemCount(inventory, item);
            int balance = inventory.Gold;
            yield return run.Click(SelfTestRectPoint((RectTransform)purchase.transform));
            yield return run.Wait(() => SelfTestItemCount(inventory, item) == count + 1 &&
                inventory.Gold < balance, "装备进入背包且金币扣除");
            yield return run.Shot(scope + " 商店购入装备", item.Name + " 已入袋");
            yield return run.Key(shortcut);
            yield return run.Wait(() => !matchShop.IsOpen, "再次按商店快捷键回到对局");
        }

        IEnumerator SelfTestStats(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            yield return run.Key(KeyCode.C);
            yield return run.Wait(() => matchView.StatsOpen, "C 打开属性页");
            yield return run.Shot(scope + " C 属性页", "对局内显示实时属性");
            yield return run.Key(KeyCode.C);
            yield return run.Wait(() => !matchView.StatsOpen, "再次按 C 关闭属性页");
        }

        IEnumerator SelfTestSkillTooltip(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var hud = SelfTestField<RectTransform>(matchView, "hud");
            var source = hud.GetComponentsInChildren<CombatTooltipSource>().FirstOrDefault(value => value.name == "Q slot");
            var skill = trial.Player.Skill("Q");
            run.Require(source && skill != null, "HUD 有 Q 技能和悬停区域");
            var tooltip = SelfTestField<CombatTooltip>(matchView, "combatTooltip");
            yield return run.Move(SelfTestRectPoint((RectTransform)source.transform));
            yield return run.Wait(() => tooltip.isActiveAndEnabled, "鼠标悬停打开 Q 技能说明");
            string body = tooltip.GetComponentInChildren<Text>().text;
            string label = skill.DisplayName ?? skill.Name;
            string cooldown = "冷却 " + CombatDescriptions.Stat(trial.Player.SkillCooldown(skill.CooldownAt(trial.Player.SkillRank("Q"))));
            run.Require(body.Contains(label) && body.Contains(cooldown) && body.Contains("耗蓝") && body.Contains("距离"),
                "技能说明与当前技能和数值一致");
            yield return run.Shot(scope + " 悬停 Q 技能", label +
                (body.Contains("下一级") ? " · 当前数值及下一级变化" : " · 当前技能数值"));
            yield return run.Move(SelfTestScreen(.5f, .55f));
            yield return run.Wait(() => !tooltip.isActiveAndEnabled, "鼠标离开后说明关闭");
        }

        IEnumerator SelfTestRebind(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var settings = SelfTestField<RectTransform>(matchView, "settingsRoot");
            yield return SelfTestOpenSettings(run, settings);
            long before = match.Battle.Tick;
            yield return run.Wait(() => settings.gameObject.activeInHierarchy && match.Battle.Tick > before + 3,
                "打开设置时对局仍继续");
            yield return SelfTestClickButton(run, settings, "按键");
            var stats = SelfTestButton(run, settings, "属性页");
            yield return run.Click(SelfTestRectPoint((RectTransform)stats.transform));
            yield return run.Key(KeyCode.Q);
            yield return run.Wait(() => settings.GetComponentsInChildren<Text>().Any(label =>
                label.text.StartsWith("键位冲突", StringComparison.Ordinal)), "Q 已被占用时显示键位冲突");
            yield return run.Key(KeyCode.G);
            yield return run.Wait(() => stats.GetComponentInChildren<Text>().text == "G", "属性键暂改为 G");
            yield return run.Shot(scope + " Esc 设置与改键", "对局继续运行，属性键修改为 G");
            yield return SelfTestClickButton(run, settings, "应用设置");
            yield return run.Wait(() => !settings.gameObject.activeInHierarchy &&
                SelfTestBinding(GameplayBinding.Stats) == KeyCode.G, "应用后保存为 G");
            yield return run.Key(KeyCode.Escape);
            yield return run.Wait(() => !matchView.EscapeOpen, "Esc 关闭对局菜单");
            yield return run.Key(KeyCode.C);
            run.Require(!matchView.StatsOpen, "原 C 键已不再打开属性");
            yield return run.Key(KeyCode.G);
            yield return run.Wait(() => matchView.StatsOpen, "新 G 键实际打开属性");
            yield return run.Key(KeyCode.G);
            yield return run.Wait(() => !matchView.StatsOpen, "新 G 键关闭属性");

            yield return SelfTestOpenSettings(run, settings);
            yield return SelfTestClickButton(run, settings, "按键");
            yield return SelfTestClickButton(run, settings, "恢复默认键位");
            yield return SelfTestClickButton(run, settings, "应用设置");
            yield return run.Wait(() => SelfTestBinding(GameplayBinding.Stats) == KeyCode.C, "属性键恢复默认 C");
            yield return run.Key(KeyCode.Escape);
            yield return run.Wait(() => !matchView.EscapeOpen, "返回对局");
        }

        IEnumerator SelfTestMinimapFrame(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var pointer = SelfTestField<MatchMapPointer>(matchView, "mapInput");
            var viewport = SelfTestField<MatchMapViewport>(matchView, "mapViewport");
            run.Require(pointer && viewport && viewport.isActiveAndEnabled, "小地图和金框有效");
            var mapArea = (RectTransform)pointer.transform;
            var center = SelfTestRectPoint(mapArea);
            var shop = SelfTestRectPoint((RectTransform)matchView.ShopEntry.transform);
            run.Require(center.x < Screen.width * .22f && center.y > Screen.height * .76f &&
                SelfTestRectPoint(mapArea, new Vector2(.5f, 0)).y > shop.y, "小地图位于左上，商店入口在下方");
            yield return run.Wait(() => SelfTestRectangleMesh(viewport), "四条金线组成水平与垂直边", 3f);
            Vector2 before = viewport.ViewCenter;
            Vector2 destination = before.x < .49f ? new Vector2(.63f, .52f) : new Vector2(.37f, .48f);
            yield return run.Click(SelfTestRectPoint(mapArea, destination));
            yield return run.Wait(() => !world.CameraLocked && (viewport.ViewCenter - before).sqrMagnitude > .012f &&
                Vector2.Distance(viewport.ViewCenter, destination) < .07f, "小地图点击后金框与镜头一起移动", 5f);
            Vector2 dragTo = new Vector2(1 - destination.x, 1 - destination.y);
            yield return run.Drag(SelfTestRectPoint(mapArea, destination), SelfTestRectPoint(mapArea, dragTo));
            yield return run.Wait(() => Vector2.Distance(viewport.ViewCenter, dragTo) < .07f,
                "小地图按住拖动后镜头到达拖动终点", 5f);
            run.Require(SelfTestRectangleMesh(viewport), "移动后的金框仍为轴对齐长方形");
            yield return run.Shot(scope + " 左上小地图视野框", "点击和拖动都能移动镜头，金框保持长方形");
            yield return run.Key(KeyCode.Space);
        }

        IEnumerator SelfTestGameplayReady(SelfTestRun run)
        {
            run.Require(match != null && trial != null && world != null, "对局仍在运行");
            if (matchShop.IsOpen) yield return run.Key(KeyCode.Escape);
            var settings = SelfTestField<RectTransform>(matchView, "settingsRoot");
            if (settings.gameObject.activeInHierarchy) yield return SelfTestClickButton(run, settings, "关闭设置");
            for (int press = 0; matchView.EscapeOpen && press < 3; press++)
                yield return run.Key(KeyCode.Escape);
            if (matchView.StatsOpen) yield return run.Key(SelfTestBinding(GameplayBinding.Stats));
            yield return run.Wait(() => CanIssueCommands() && trial.Player.Alive, "回到可操作的战场");
            orders.Clear(); // Isolate a previous test's still-running movement before placing a fixture.
            yield return run.Move(SelfTestScreen(.5f, .55f));
        }

        IEnumerator SelfTestOpenSettings(SelfTestRun run, RectTransform settings)
        {
            yield return run.Key(KeyCode.Escape);
            yield return run.Wait(() => matchView.EscapeOpen, "Esc 打开对局菜单");
            yield return SelfTestClickButton(run, SelfTestField<RectTransform>(matchView, "escapeMenu"), "设置");
            yield return run.Wait(() => settings.gameObject.activeInHierarchy, "真实点击设置按钮打开面板");
        }

        IEnumerator SelfTestClickButton(SelfTestRun run, RectTransform root, string name)
        {
            var button = SelfTestButton(run, root, name);
            yield return run.Click(SelfTestRectPoint((RectTransform)button.transform));
        }

        static Button SelfTestButton(SelfTestRun run, RectTransform root, string name)
        {
            var result = root.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == name);
            run.Require(result && result.IsInteractable(), "可点击 " + name);
            return result;
        }

        bool SelfTestOpenFloor(out Vector2 point, out Vector2 screen)
        {
            foreach (var candidate in SelfTestOpenFloors())
            {
                (point, screen) = candidate;
                return true;
            }
            point = screen = default;
            return false;
        }

        IEnumerable<(Vector2 Point, Vector2 Screen)> SelfTestOpenFloors()
        {
            float[] columns = { .56f, .45f, .63f, .39f, .52f, .69f, .34f };
            float[] rows = { .63f, .53f, .73f, .42f, .78f, .36f };
            foreach (float y in rows)
                foreach (float x in columns)
                {
                    Vector2 screen = SelfTestScreen(x, y);
                    if (!world.TryGroundUnderPointer(view.ScreenPointToRay(screen), out Vector2 point) ||
                        !world.IsStandable(point) || !world.ClearSight(trial.Player.Position, point)) continue;
                    float distance = Vector2.Distance(trial.Player.Position, point);
                    if (distance < 240 || distance > 1100 || !match.CanSeePoint(trial.Player.Team, point) ||
                        trial.PickTarget(view, screen, point, true) != null) continue;
                    yield return (point, screen);
                }
        }

        bool SelfTestTowerClearance(Vector2 point, float clearance) =>
            world.IsStandable(point + Vector2.right * clearance) &&
            world.IsStandable(point - Vector2.right * clearance) &&
            world.IsStandable(point + Vector2.up * clearance) &&
            world.IsStandable(point - Vector2.up * clearance);

        bool SelfTestActorScreen(BattleActor actor, out Vector2 point)
        {
            point = default;
            if (!trial.Visible(actor) || !trial.Session.CanAttackTarget(trial.Player, actor) ||
                !SelfTestTargetModelReady(actor, visible: true) ||
                !trial.TryReadoutPoints(actor, out var feet, out var head)) return false;
            Vector3 low = view.WorldToScreenPoint(feet), high = view.WorldToScreenPoint(head);
            if (low.z <= 0) return false;
            // The health bar uses model height, while target selection has its own hit area.
            foreach (float height in new[] { .5f, .3f, .7f, .15f, .9f, 0 })
            {
                Vector2 candidate = Vector3.Lerp(low, high, height);
                if (candidate.x <= Screen.width * .18f || candidate.x >= Screen.width * .82f ||
                    candidate.y <= Screen.height * .2f || candidate.y >= Screen.height * .85f) continue;
                if (!world.TryGroundUnderPointer(view.ScreenPointToRay(candidate), out Vector2 ground))
                    ground = Vector2.positiveInfinity;
                if (!ReferenceEquals(trial.PickTarget(view, candidate, ground, true), actor)) continue;
                point = candidate;
                return true;
            }
            return false;
        }

        bool SelfTestTargetModelReady(BattleActor actor, bool visible = false)
        {
            var units = SelfTestField<IDictionary>(trial, "units");
            var model = units.Contains(actor) ? SelfTestField<Transform>(units[actor], "Model") : null;
            return model && (!visible || model.gameObject.activeInHierarchy);
        }

        LineRenderer SelfTestOrderRing() => orderFeedback
            ? orderFeedback.GetComponentsInChildren<LineRenderer>().FirstOrDefault(line => line.name == "Order ring")
            : null;

        float SelfTestCameraRoom(Vector2 start, Vector2 direction)
        {
            Vector2 ahead = start + direction * 650;
            Vector2 min = world.CameraMapMin, max = world.CameraMapMax;
            var boundary = new Vector2(Mathf.Clamp(ahead.x, min.x, max.x), Mathf.Clamp(ahead.y, min.y, max.y));
            return Vector2.Dot(boundary - start, direction);
        }

        static bool SelfTestRectangleMesh(MatchMapViewport viewport)
        {
            Mesh mesh = viewport.canvasRenderer.GetMesh();
            if (!mesh || mesh.vertexCount != 16) return false;
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i += 4)
            {
                if (!Mathf.Approximately(vertices[i].x, vertices[i + 1].x) ||
                    !Mathf.Approximately(vertices[i + 2].x, vertices[i + 3].x) ||
                    !Mathf.Approximately(vertices[i].y, vertices[i + 3].y) ||
                    !Mathf.Approximately(vertices[i + 1].y, vertices[i + 2].y) ||
                    vertices[i + 2].x <= vertices[i].x || vertices[i + 1].y <= vertices[i].y)
                    return false;
            }
            return true;
        }

        static int SelfTestItemCount(ShopInventory inventory, ShopItem item) =>
            inventory.Slots.Where(slot => slot != null && PackFiles.NameComparer.Equals(slot.Item.Key, item.Key))
                .Sum(slot => slot.Count);

        static KeyCode SelfTestBinding(GameplayBinding binding) => DesktopOptions.Copy().bindings[(int)binding];

        static Vector2 SelfTestScreen(float x, float y) => new Vector2(Screen.width * x, Screen.height * y);

        static Vector2 SelfTestRectPoint(RectTransform rect, Vector2? uv = null) =>
            RectTransformUtility.WorldToScreenPoint(null,
                rect.TransformPoint(rect.rect.min + Vector2.Scale(rect.rect.size, uv ?? Vector2.one * .5f)));

        static T SelfTestField<T>(object owner, string name) => (T)owner.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).GetValue(owner);
    }
}

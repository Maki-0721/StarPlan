using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestSummonerEffects(SelfTestRun run, MapPack stage, HeroPack character)
        {
            var battle = new BattleSession();
            var stats = new Dictionary<string, float> { ["maxHealth"] = 1200, ["maxMana"] = 400, ["collisionRadius"] = 30 };
            var caster = battle.AddUnit("施法者", BattleUnitKind.Hero, 0, Vector2.zero, stats);
            var ally = battle.AddUnit("友方", BattleUnitKind.Hero, 0, new Vector2(155, 55), stats);
            var enemy = battle.AddUnit("敌方", BattleUnitKind.Hero, 1, new Vector2(295, 0), stats);

            void Step(int count)
            {
                for (int i = 0; i < count; i++) battle.Step();
            }

            void Cast(string id, BattleActor target = null, Vector2? point = null)
            {
                caster.Slots[id] = id;
                caster.SlotBooks[id] = SummonerSpells.Definitions.Value;
                battle.QueueSkill(caster, id, point ?? target?.Position ?? caster.Position, target);
                Step(1);
                run.Require(caster.Cooldown(id) > 0, id + " 已施放并进入冷却。");
            }

            float speed = caster.Stat("moveSpeed");
            caster.Facing = Vector2.up;
            Cast("sprint", point: caster.Position + Vector2.down * 300);
            run.Require(caster.Facing == Vector2.up && caster.Action?.Direction == Vector2.up &&
                battle.PlayEvents.Any(cue => cue.Actor == caster && cue.Direction == Vector2.up),
                "无指向疾行保持朝向，鼠标在身后也不改变施法光效方向。");
            run.Require(caster.Stat("moveSpeed") > speed, "疾行增加移速。");
            Step(156);
            run.Require(caster.Stat("moveSpeed") == speed, "疾行效果按时结束。");

            float attackSpeed = caster.Stat("attackSpeed"), power = caster.Stat("magicAttack");
            Cast("surge");
            run.Require(caster.Stat("attackSpeed") > attackSpeed && caster.Stat("magicAttack") > power,
                "潜能激发增加攻速和法强。");
            Step(4);

            Cast("guard");
            var ongoing = caster.Action;
            foreach (string status in new[] { "stun", "taunt", "silence", "airborne" })
                caster.Statuses.Add(new BattleStatus { Name = status, Source = enemy, Started = battle.Tick, Ends = battle.Tick + 90 });
            Cast("cleanse");
            run.Require(caster.Statuses.Count == 0 && caster.Stat("moveSpeed") > speed,
                "净化在眩晕、嘲讽、沉默和击飞下仍可用。");
            run.Require(ongoing != null && caster.Action == ongoing, "净化保留正在执行的动作。");
            Step(4);
            run.Require(caster.Shield > 0 && ally.Shield > 0 && enemy.Shield == 0, "守护仅给范围内友方加盾。");

            caster.Mana = 0;
            var before = battle.Tick + 301;
            foreach (string slot in SkillSlots) caster.Cooldowns[slot] = before;
            Cast("arcane");
            run.Require(caster.Mana >= 72 && SkillSlots.All(slot => caster.Cooldowns[slot] == before - 60),
                "奥术加速回蓝且每个技能精确减少 60 拍冷却。");
            Step(4);

            Cast("barrage", enemy);
            int hits = 0;
            for (int i = 0; i < 68; i++)
            {
                Step(1);
                hits += battle.HealthFeedback.Count(hit => hit.Recipient == enemy && hit.Kind == BattleFeedbackKind.Magic);
            }
            run.Require(hits == 4, "锁定弹幕准确命中四次。");
            Vector2 targetDirection = (enemy.Position - caster.Position).normalized;
            Cast("seal", enemy, caster.Position - targetDirection * 300);
            run.Require(caster.Action?.Target == enemy && caster.Action?.Direction == targetDirection &&
                caster.Facing == targetDirection, "指定单位的封印仍朝向已选目标。");
            run.Require(enemy.HasStatus("stun"), "封印先施加眩晕。");
            Step(21);
            run.Require(!enemy.HasStatus("stun") && enemy.HasStatus("slow"), "眩晕后接短暂减速。");

            var session = new MatchSession(stage, ShopCatalog.Empty,
                new[] { new MatchPlayerSelection(0, stage.Match.Seats[0].Id, character, isPlayer: true) },
                MatchDifficulty.Normal);
            session.EquipSummoners(SummonerSpells.Flash, SummonerSpells.Revive);
            var actor = session.Player.Actor;
            session.QueueSummoner(1, default, null);
            run.Require(session.ApplySummoner(_ => true) != null, "英灵召唤拒绝对存活者施放。");
            actor.SetHealth(0);
            session.QueueSummoner(1, default, null);
            run.Require(session.ApplySummoner(_ => true) == null && actor.Alive && actor.Position == session.Player.Spawn &&
                actor.Cooldown(SummonerSpells.SecondSlot) > 0, "英灵召唤在己方出生点复活并开始冷却。");
            yield break;
        }

        IEnumerator SelfTestSummonerChoices(SelfTestRun run, string scope)
        {
            yield return run.Click(run.Ui("F   传送"));
            yield return run.Wait(() => run.FindUi("Summoner option guard"), "打开第二召唤师技能选择。");
            yield return run.Shot(scope + " · 召唤师技能选择", "十种技能可在进场前选择");
            yield return run.Click(run.Ui("Summoner option guard"));
            run.Require(DesktopOptions.SummonerAt(1) == "guard", "确认 F 从传送改为守护。");
            yield return run.Click(run.Ui("F   守护"));
            yield return run.Click(run.Ui("Summoner option teleport"));
            run.Require(DesktopOptions.SummonerAt(1) == SummonerSpells.Teleport, "恢复默认传送。");
        }

        IEnumerator SelfTestFlash(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var actor = match.Player.Actor;
            Vector2 start = actor.Position;
            float range = actor.Skill(SummonerSpells.FirstSlot)?.Range ?? 0;
            var cast = SelfTestOpenFloors().FirstOrDefault(value =>
                world.IsStandable(start + Vector2.ClampMagnitude(value.Point - start, range)));
            run.Require(range == 500 && cast.Screen != default, "已装备闪现，指针方向存在有效落点。");
            yield return run.Move(cast.Screen);
            yield return run.Key(SelfTestBinding(GameplayBinding.Summoner1));
            yield return run.Wait(() => actor.Cooldown(SummonerSpells.FirstSlot) > 0,
                "真实 D 键施放闪现进入冷却。", 2);
            run.Require(Vector2.Distance(start, actor.Position) > 100 &&
                Vector2.Distance(start, actor.Position) <= range + 1, "闪现移动到有效范围内。");
            yield return run.Shot(scope + " 召唤师闪现", "释放后 D 槽显示冷却");
        }

        IEnumerator SelfTestRecall(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            run.Require(SelfTestOpenFloor(out _, out var pointer), "视野内存在能打断引导的地面。");
            yield return run.Key(SelfTestBinding(GameplayBinding.Recall));
            yield return run.Wait(() => match.Recalling, "真实 B 键开始回城引导。");
            yield return run.Click(pointer, right: true);
            yield return run.Wait(() => !match.Recalling, "右键点地打断回城。");
            orders.Clear();
            yield return run.Key(SelfTestBinding(GameplayBinding.Recall));
            yield return run.Wait(() => match.Recalling, "再次开始回城。");
            yield return run.Pause(.22f);
            yield return run.Shot(scope + " 回城读条", "B 键触发七秒引导");
            yield return run.Wait(() => !match.Recalling &&
                Vector2.Distance(match.Player.Actor.Position, match.Player.Spawn) < 5,
                "完成回城并到达自己的出生点。", 10);
        }

        IEnumerator SelfTestTeleport(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var session = match;
            var actor = session.Player.Actor;
            world.FocusCamera(actor.Position, true);
            yield return run.Pause();
            var candidates = SelfTestOpenFloors().ToArray();
            var anchorPoint = candidates.OrderByDescending(value => Vector2.Distance(actor.Position, value.Point)).FirstOrDefault();
            run.Require(anchorPoint.Screen != default, "镜头内有可摆放友方小兵的地面。");
            var anchor = session.Battle.AddUnit("传送自检靶", BattleUnitKind.Minion, actor.Team, anchorPoint.Point);
            var allowsDamage = session.Battle.DamageAllowed;
            try
            {
                // This case measures completed travel while the live game continues around the fixture.
                session.Battle.DamageAllowed = (source, target) => target != actor && target != anchor &&
                    (allowsDamage?.Invoke(source, target) ?? true);
                trial.SyncPresentation();
                yield return run.Wait(() => trial.TryReadoutPoints(anchor, out _, out _), "友方传送锚点已进入场景。");
                trial.TryReadoutPoints(anchor, out var feet, out var head);
                Vector2 screen = view.WorldToScreenPoint(Vector3.Lerp(feet, head, .45f));
                yield return run.Move(screen);
                var teleportKey = SelfTestBinding(GameplayBinding.Summoner2);
                long? previousArrival = session.LastTeleportArrival?.Tick;
                yield return run.Key(teleportKey);
                yield return run.Wait(() => session.TeleportAnchor == anchor && trial.TeleportColumnsInView == 2,
                    "真实 F 键开始引导，镜头内同时绘制出发和落点光柱。", 2);
                yield return run.Pause(.2f);
                yield return run.Shot(scope + " 召唤师传送", "F 键引导到友方小兵，蓝色出发光柱和金色落点光柱同时显示");
                yield return run.Key(teleportKey);
                yield return run.Wait(() => !session.Traveling && trial.TeleportColumnsInView == 0,
                    "再次按 F 取消，两端光柱清除。", 2);
                run.Require(session.LastTeleportArrival?.Tick == previousArrival, "取消引导不会产生落点。");

                actor.Cooldowns.Remove(SummonerSpells.SecondSlot);
                yield return run.Key(teleportKey);
                yield return run.Wait(() => session.TeleportAnchor == anchor && trial.TeleportColumnsInView == 2,
                    "重新引导时两端光柱重新显示。", 2);
                yield return run.Wait(() => !session.Traveling &&
                    trial.TeleportColumnsInView == 0 && session.LastTeleportArrival?.Tick != previousArrival &&
                    Vector2.Distance(actor.Position, anchor.Position) <= 183, "到达友方锚点附近并清除引导光柱。", 6);
            }
            finally
            {
                session.Battle.DamageAllowed = allowsDamage;
                session.CancelTravel();
                session.Battle.RemoveMapUnit(anchor);
                world.FollowPlayer();
            }
        }
    }
}

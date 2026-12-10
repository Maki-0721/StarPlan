using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestWard(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var session = match;
            var player = session.Player;
            yield return run.Wait(() => session.WardReady(player), "开局侦查眼可用");
            world.FocusCameraView(player.Actor.Position, true);
            yield return run.Pause(.2f);
            run.Require(SelfTestWardFloor(out var floor, out var cursor), "镜头内有在放置距离内的可站地面");

            MatchWard placed = null;
            try
            {
                yield return run.Move(cursor);
                yield return run.Key(SelfTestBinding(GameplayBinding.Ward));
                yield return run.Wait(() => wardPlacement && wardPreview != null, "真实按键打开侦查眼预览");
                run.Require(session.WardFor(player) == null, "预览没有提前放置眼");
                yield return run.Click(cursor);
                yield return run.Wait(() => (placed = session.WardFor(player)) != null, "真实左键放置侦查眼");
                run.Require(!wardPlacement && (placed.Actor.Position - floor).sqrMagnitude < 36f &&
                    session.WardCooldownLeft(player) > 0, "眼出现在选中位置并开始冷却");
                run.Require(session.SightSources(player.Team).Any(source => source.RevealsBrush &&
                    source.Position == placed.Actor.Position && source.Radius == MatchSession.WardSight),
                    "这个侦查眼进入己方正式迷雾视野源");
                foreach (var hero in catalog.Current.Heroes.Where(character => !character.Primitive))
                    SelfTestClearWard(run, hero);
                yield return run.Shot(scope + " · 侦查眼", "真实按键和左键放置，显示地面眼、小地图菱形和生效视野");
            }
            finally
            {
                CancelWardPlacement();
                if (placed != null) placed.Actor.SetHealth(0);
                world.FollowPlayer();
            }
        }

        bool SelfTestWardFloor(out Vector2 floor, out Vector2 cursor)
        {
            Vector2 origin = match.Player.Actor.Position;
            Vector2 right = world.CameraRight;
            Vector2 up = world.CameraUp;
            foreach (float distance in new[] { 330f, 210f, 135f })
                foreach (var direction in new[] { right, up, -right, -up, (right + up).normalized, (up - right).normalized })
                {
                    floor = origin + direction * distance;
                    if (!world.IsStandable(floor) || !match.CanSeePoint(match.Player.Team, floor)) continue;
                    Vector3 screen = view.WorldToScreenPoint(world.GroundPoint(floor));
                    if (screen.z <= 0 || screen.x < Screen.width * .21f || screen.x > Screen.width * .79f ||
                        screen.y < Screen.height * .30f || screen.y > Screen.height * .78f) continue;
                    cursor = screen;
                    return true;
                }
            floor = cursor = default;
            return false;
        }

        static void SelfTestClearWard(SelfTestRun run, HeroPack hero)
        {
            var battle = new BattleSession();
            var attacker = battle.AddHero(hero, 0, Vector2.zero);
            var eye = battle.AddUnit("侦查眼", BattleUnitKind.Ward, 1, Vector2.right * (attacker.AttackRange * .60f),
                new Dictionary<string, float> { ["maxHealth"] = MatchSession.WardHits, ["collisionRadius"] = 20 });
            var minion = battle.AddUnit("小兵", BattleUnitKind.Minion, 0, Vector2.zero);
            bool visible = false;
            battle.SelectionAllowed = (_, target) => target != eye || visible;
            run.Require(!battle.CanAttackTarget(attacker, eye), "视野外不可反眼 " + hero.Name);
            visible = true;
            run.Require(battle.CanAttackTarget(attacker, eye) && !battle.CanAttackTarget(minion, eye), "只有英雄可反眼 " + hero.Name);

            for (int hit = 1; hit <= MatchSession.WardHits; hit++)
            {
                for (int step = 0; step < 180 && (attacker.IsCasting || attacker.Cooldown(BattleActor.AttackSlot) > 0); step++)
                    battle.Step();
                battle.QueueAttack(attacker, eye.Position, eye);
                for (int step = 0; step < 60 && eye.Health > MatchSession.WardHits - hit; step++) battle.Step();
                run.Require(eye.Health == MatchSession.WardHits - hit, "每次普通攻击恰扣一格侦查眼 " + hero.Name);
                run.Require(battle.DeathEvents.All(death => death.Victim != eye), "反眼没有产生英雄击杀事件 " + hero.Name);
            }
        }
    }
}

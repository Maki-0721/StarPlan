using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        static IEnumerator SelfTestGearCombat(SelfTestRun run)
        {
            SelfTestCriticalEquipment(run);
            SelfTestSpellbladeEquipment(run);
            SelfTestManaGuardEquipment(run);
            yield break;
        }

        static void SelfTestCriticalEquipment(SelfTestRun run)
        {
            var battle = new BattleSession();
            var actor = SelfTestGearActor(battle, 0, 0);
            var target = SelfTestGearActor(battle, 1, 100);
            var tower = battle.AddUnit("Tower", BattleUnitKind.Tower, 1, Vector2.up * 100);
            var item = SelfTestGearItem("critical-onhit", @"[Stats]
criticalChance = 100
lifeSteal = 10

[Proc]
kind = onAttack
damage = magic
amount = 30");
            battle.SetEquipment(actor, 1, item);
            actor.SetHealth(300);
            actor.AttackBook = SelfTestGearBook(@"[Info]
attack = DoubleStrike

[Attack DoubleStrike]
state = Strike
range = 150

[State Strike]
time = 0.03333333

[Effect Strike.first]
trigger = key
type = damage
amount = 50

[Effect Strike.second]
trigger = key
type = damage
amount = 50");
            actor.AttackName = actor.AttackBook.StartAttack;

            battle.QueueAttack(actor, target.Position, target);
            battle.Step();
            run.Require(battle.HealthFeedback.Count == 2 && battle.HealthFeedback.All(hit =>
                hit.Recipient == target && hit.Critical && hit.Equipment == null &&
                hit.Kind == BattleFeedbackKind.Physical && GearNear(hit.Amount, 87.5f)) &&
                GearNear(target.Health, 825) && GearNear(actor.Health, 300),
                "100% 暴击的两段普攻各造成 87.5，基础暴伤为 175%，附伤与吸血等下一拍。");

            battle.Step();
            var proc = battle.HealthFeedback.FirstOrDefault(hit => hit.Equipment == item);
            run.Require(battle.HealthFeedback.Count == 2 && proc != null && proc.Recipient == target && !proc.Critical &&
                proc.Kind == BattleFeedbackKind.Magic && GearNear(proc.Amount, 30) &&
                GearNear(target.Health, 795) && GearNear(actor.Health, 317.5f),
                "同一次普攻打两段只触发一份附伤，附伤不暴击，吸血按实际普攻扣血计算。");
            battle.Step();
            run.Require(battle.HealthFeedback.Count == 0 && GearNear(actor.Health, 317.5f),
                "装备附伤不会再次触发同一装备或吸血。");

            battle.QueueAttack(actor, tower.Position, tower);
            battle.Step();
            run.Require(battle.HealthFeedback.Count == 2 && battle.HealthFeedback.All(hit =>
                hit.Recipient == tower && !hit.Critical && GearNear(hit.Amount, 50)),
                "对防御塔的普攻不会暴击。");
            battle.Step();
            run.Require(battle.HealthFeedback.Count == 0 && GearNear(actor.Health, 317.5f),
                "对防御塔触发不了装备附伤或吸血。");

            target.SetHealth(25);
            battle.QueueAttack(actor, target.Position, target);
            battle.Step();
            run.Require(!target.Alive && GearNear(actor.Health, 317.5f), "尾刀按已扣生命结算。");
            battle.Step();
            run.Require(GearNear(actor.Health, 320) && battle.HealthFeedback.Count == 1 &&
                battle.HealthFeedback[0].Kind == BattleFeedbackKind.Heal,
                "尾刀溢出的伤害不增加吸血，只从最后 25 点生命吸取 2.5。");
        }

        static void SelfTestSpellbladeEquipment(SelfTestRun run)
        {
            var battle = new BattleSession();
            var actor = SelfTestGearActor(battle, 0, 0);
            var target = SelfTestGearActor(battle, 1, 100);
            var spellblade = SelfTestGearItem("spellblade", @"[Stats]
magicAttack = 120
cooldownReduction = 25
spellVamp = 20

[Proc]
kind = spellblade
damage = magic
amount = 22 + 0.30 * self.magicAttack
cooldown = 2.5
window = 4");
            var active = SelfTestGearItem("active", @"[Active]
cooldown = 8
aim = none
target = self
type = heal
amount = 1");
            battle.SetEquipment(actor, 1, spellblade);
            battle.SetEquipment(actor, 2, active);
            var book = SelfTestGearBook(@"[Skill Q]
state = Cast
aim = unit
target = enemy
range = 150
cost = 10
cooldown = 8

[State Cast]
time = 0.03333333

[Effect Cast.hit]
trigger = key
type = damage
kind = magic
amount = 60");
            actor.Slots["Q"] = "Q";
            actor.SlotBooks["Q"] = book;

            void AttackWithoutProc(string reason)
            {
                float beforeAttack = target.Health;
                battle.QueueAttack(actor, target.Position, target);
                battle.Step();
                battle.Step();
                run.Require(GearNear(target.Health, beforeAttack - 100) && battle.HealthFeedback.Count == 0, reason);
            }

            AttackWithoutProc("装备战法后直接普攻不会触发战法。");
            actor.Mana = 0;
            battle.QueueSkill(actor, "Q", target.Position, target);
            battle.Step();
            run.Require(actor.Cooldown("Q") == 0 && battle.HealthFeedback.Count == 0, "法力不足的技能请求被拒绝。");
            AttackWithoutProc("失败的技能请求不会启动战法。");

            battle.QueueItem(actor, 2, actor.Position, actor);
            battle.Step();
            run.Require(battle.ItemUses.Count == 1 && GearNear(actor.ItemCooldown(2), 8),
                "主动装备真实起手，物品冷却保持原值。");
            AttackWithoutProc("主动装备不会启动战法。");

            actor.SetHealth(400);
            actor.Mana = 40;
            float previous = target.Health;
            battle.QueueSkill(actor, "Q", target.Position, target);
            battle.Step();
            run.Require(GearNear(actor.Mana, 30) && GearNear(actor.Cooldown("Q"), 6) &&
                GearNear(target.Health, previous - 60) && GearNear(actor.Health, 400),
                "成功技能耗法力并命中，25% 缩减把 8 秒技能冷却变为 6 秒。");
            battle.Step();
            run.Require(GearNear(actor.Health, 412) && battle.HealthFeedback.Count == 1 &&
                battle.HealthFeedback[0].Kind == BattleFeedbackKind.Heal, "技能实际伤害的 20% 在下一拍回复生命。");

            battle.QueueAttack(actor, target.Position, target);
            battle.Step();
            run.Require(GearNear(target.Health, previous - 160), "战法附伤尚未进入普攻这一拍。");
            battle.Step();
            var followup = battle.HealthFeedback.FirstOrDefault();
            run.Require(battle.HealthFeedback.Count == 1 && followup?.Equipment == spellblade && followup.Kind == BattleFeedbackKind.Magic &&
                !followup.Critical && GearNear(followup.Amount, 58) && GearNear(target.Health, previous - 218),
                "成功施放技能后，下次普攻触发一次 58 点法术附伤。");
            for (int tick = 0; tick < 75; tick++) battle.Step();
            AttackWithoutProc("已冷却但没有重新施法时不会再触发战法。");
        }

        static void SelfTestManaGuardEquipment(SelfTestRun run)
        {
            var battle = new BattleSession();
            var actor = SelfTestGearActor(battle, 0, 0);
            var target = SelfTestGearActor(battle, 1, 100);
            battle.SetEquipment(actor, 1, SelfTestGearItem("guard", @"[ManaGuard]
absorb = 25
reserve = 20
conversion = 2
returnRate = 10"));

            void Strike(float damage, float mana, string reason)
            {
                float before = actor.Health;
                battle.QueueWorldStrike(target, actor, 100);
                battle.Step();
                run.Require(GearNear(before - actor.Health, damage) && GearNear(actor.Mana, mana), reason);
            }

            Strike(75, 350, "法力护罩用 50 法力吸收 25 点伤害。");
            actor.Mana = 90;
            Strike(95, 80, "法力护罩在 20% 保留线前只消耗可用的 10 法力。");
            Strike(100, 80, "达到法力保留线时不再吸收伤害。");

            battle.QueueAttack(actor, target.Position, target);
            battle.Step();
            run.Require(GearNear(target.Health, 900) && GearNear(actor.Mana, 80),
                "普攻扣血当拍不提前返还法力。");
            battle.Step();
            run.Require(GearNear(actor.Mana, 90), "普攻实际造成 100 点伤害后下一拍返还 10 法力。");

            actor.Mana = 399;
            battle.QueueAttack(actor, target.Position, target);
            battle.Step();
            battle.Step();
            run.Require(GearNear(actor.Mana, 400), "伤害返还不超过最大法力值。");
        }

        static BattleActor SelfTestGearActor(BattleSession battle, int team, float x) =>
            battle.AddUnit("Equipment test", BattleUnitKind.Hero, team, new Vector2(x, 0),
                new Dictionary<string, float>
                {
                    ["maxHealth"] = 1000, ["maxMana"] = 400, ["physicalAttack"] = 100, ["attackSpeed"] = 30
                });

        static ShopItem SelfTestGearItem(string id, string source) =>
            ShopReader.ReadPublic(CnsDocument.ReadText(source, "selftest-" + id + ".cns"), id, id, null, null, null);

        static BattleBook SelfTestGearBook(string source) =>
            BattleReader.Read(CnsDocument.ReadText(source, "selftest-gear-skill.cns"), null, null, null);

        static bool GearNear(float actual, float expected) => Mathf.Abs(actual - expected) < .01f;
    }
}

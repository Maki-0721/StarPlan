using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        IEnumerator SelfTestHeroes(SelfTestRun run, string scope, IReadOnlyList<HeroPack> heroes)
        {
            var maps = catalog.Current.Maps.Where(item => item.Match == null).ToArray();
            var trainingMap = maps.FirstOrDefault(item => item.ScenePath == null) ?? maps.FirstOrDefault();
            run.Require(trainingMap != null, "当前包源没有可进入的试验场地图");
            foreach (var character in heroes.ToArray())
            {
                string title = scope + " · " + character.Name;
                yield return run.Case(title + " · 进试验场", SelfTestEnterHeroTrial(run, character, trainingMap));
                if (trial?.Player.Hero?.Id == character.Id)
                    yield return SelfTestHeroActions(run, title, trial.Dummy);
                if (trial != null)
                    yield return run.Case(title + " · 回大厅", SelfTestLeaveHeroTrial(run));
            }
        }

        IEnumerator SelfTestMatchHero(SelfTestRun run, string scope)
        {
            yield return SelfTestGameplayReady(run);
            var session = match.Battle;
            var actor = match.Player?.Actor;
            run.Require(actor?.Hero != null && ReferenceEquals(trial.Player, actor) && ReferenceEquals(trial.Session, session),
                "当前人物和战斗实例来自已载入的正式对局");
            Vector2 home = match.Player.Spawn;
            if (!world.IsStandable(home)) home = actor.Position;
            run.Require(world.IsStandable(home), "当前地图有可站立的试验位置");

            var ranks = new Dictionary<string, int>(actor.Ranks, PackFiles.NameComparer);
            var dummy = session.AddUnit("对局测试靶", BattleUnitKind.Hero, 1 - actor.Team, home,
                new Dictionary<string, float> { ["maxHealth"] = 50000, ["moveSpeed"] = 0 });
            try
            {
                foreach (string slot in SkillSlots)
                    if (actor.SkillRank(slot) < 1) actor.SetSkillRank(slot, 1);
                session.ResetUnit(actor, home, true);
                world.Zoom(8);
                world.FocusCameraView(home, true);
                yield return run.Pause(.4f);
                yield return SelfTestHeroActions(run, scope + " · " + actor.Hero.Name + " · 对局", dummy);
            }
            finally
            {
                actor.Ranks.Clear();
                foreach (var rank in ranks) actor.Ranks[rank.Key] = rank.Value;
                session.RemoveMapUnit(dummy);
                orders.Clear();
                if (world != null && trial?.Session == session) world.FollowPlayer();
            }
        }

        IEnumerator SelfTestEnterHeroTrial(SelfTestRun run, HeroPack character, MapPack trainingMap)
        {
            var current = catalog.Current.Heroes;
            int index = current.TakeWhile(item => item.Id != character.Id).Count(item => item.Name == character.Name);
            var button = SelfTestPackButton("charList", character.Name, index);
            if (!button)
            {
                yield return run.Click(run.Ui("全部"));
                yield return run.Pause();
                button = SelfTestPackButton("charList", character.Name, index);
            }
            run.Require(button, "人物卡不存在 " + character.Name);
            var card = (RectTransform)button.transform;
            yield return run.ScrollTo(card);
            yield return run.Click(SelfTestRun.ScreenCenter(card));
            yield return run.Wait(() => hero?.Id == character.Id, "人物选中 " + character.Name);

            int mapIndex = catalog.Current.Maps.TakeWhile(item => item.Id != trainingMap.Id)
                .Count(item => item.Name == trainingMap.Name);
            var mapCard = SelfTestPackButton("mapList", trainingMap.Name, mapIndex);
            run.Require(mapCard, "试验场地图卡不存在 " + trainingMap.Name);
            var mapBox = (RectTransform)mapCard.transform;
            yield return run.ScrollTo(mapBox);
            yield return run.Click(SelfTestRun.ScreenCenter(mapBox));
            yield return run.Wait(() => map?.Id == trainingMap.Id, "试验场地图选中");
            yield return run.Click(run.Ui("startButton"));
            yield return run.Wait(() => trial?.Player.Hero?.Id == character.Id && match == null && !working, "试验场载入", 25);
            world.Zoom(8);
            yield return run.Pause(.4f);
        }

        static Button SelfTestPackButton(string panelName, string packName, int index)
        {
            var panel = GameObject.Find(panelName);
            if (!panel) return null;
            return panel.GetComponentsInChildren<Button>().Where(button => button.name == packName).ElementAtOrDefault(index);
        }

        IEnumerator SelfTestHeroActions(SelfTestRun run, string title, BattleActor dummy)
        {
            var actor = trial.Player;
            var session = trial.Session;
            var home = actor.Position;
            var observer = world.Root.gameObject.AddComponent<SelfTestCombatReceipt>();
            var visited = new HashSet<string>(PackFiles.NameComparer);
            while (visited.Add(SelfTestHeroForm(actor)))
            {
                var variables = new Dictionary<string, float>(actor.Variables, PackFiles.NameComparer);
                var skills = Enumerable.Range(0, SkillSlots.Length).Where(index => actor.Skill(SkillSlots[index]) != null).ToArray();
                var switching = skills.Where(index => SelfTestSwitchesForm(actor, SkillSlots[index])).ToArray();
                string formTitle = switching.Length == 0 && visited.Count == 1 ? title :
                    title + " · " + (actor.Form?.Name ?? "形态 " + visited.Count);
                foreach (string missing in SkillSlots.Where(slot => actor.Skill(slot) == null))
                    run.Skip(formTitle + " · " + missing, "当前人物包未配置此技能位");

                yield return run.Case(formTitle + " · 普攻", SelfTestHeroAction(run, observer, formTitle, -1, home, variables, dummy));
                foreach (int index in skills.Except(switching).Concat(switching))
                    yield return run.Case(formTitle + " · " + SkillSlots[index],
                        SelfTestHeroAction(run, observer, formTitle, index, home, variables, dummy));
                if (switching.Length == 0 || trial?.Session != session) break;
            }
        }

        static bool SelfTestSwitchesForm(BattleActor actor, string slot)
        {
            var skill = actor.Skill(slot);
            return actor.SkillBook(slot).States.TryGetValue(skill.State, out var state) &&
                state.Effects.Any(effect => effect.Type == BattleEffectType.SetAttack || effect.Type == BattleEffectType.SetSkill);
        }

        static string SelfTestHeroForm(BattleActor actor) =>
            (actor.Form?.Name ?? "") + "|" + (actor.Attack?.Name ?? "") + "|" +
            string.Join("|", SkillSlots.Select(slot => actor.Skill(slot)?.Name ?? ""));

        IEnumerator SelfTestHeroAction(SelfTestRun run, SelfTestCombatReceipt observer, string title, int index,
            Vector2 home, IReadOnlyDictionary<string, float> variables, BattleActor dummy)
        {
            var actor = trial.Player;
            var session = trial.Session;
            bool attack = index < 0;
            string slot = attack ? BattleActor.AttackSlot : SkillSlots[index];
            var skill = attack ? actor.Attack : actor.Skill(slot);
            run.Require(attack || skill != null, "此形态已经没有技能 " + slot);

            // Restore the practice fixture before arming the observer. Stance and authored slot changes stay live.
            orders.Clear();
            CancelPendingCast();
            actor.Cooldowns.Clear();
            actor.TimedRuns.Clear();
            actor.Modifiers.Clear();
            actor.Marks.Clear();
            actor.Variables.Clear();
            foreach (var variable in variables) actor.Variables[variable.Key] = variable.Value;
            if (session.Projectiles is List<BattleProjectile> shots) shots.RemoveAll(item => item.Owner == actor);
            if (session.Areas is List<BattleArea> areas) areas.RemoveAll(item => item.Owner == actor);
            foreach (var summon in session.Actors.Where(item => item.Owner == actor).ToArray()) session.RemoveMapUnit(summon);
            session.ResetUnit(actor, home, true);
            actor.SetHealth(actor.MaxHealth * .58f);

            bool ally = !attack && skill.Target == BattleTarget.Ally;
            bool self = !attack && skill.Target == BattleTarget.Self;
            float range = attack ? actor.AttackRange : skill.Range;
            float distance = range > 0 ? Mathf.Min(range * .62f, 395f) :
                Mathf.Clamp((skill?.Radius ?? 0) * .5f, 70f, 135f);
            var aim = SelfTestPracticePoint(run, home, distance);
            var kind = SelfTestPracticeKind(skill?.UnitTypes ?? BattleUnitType.All);
            bool extra = !self && (ally || kind != BattleUnitKind.Hero);
            if (self || extra)
            {
                var away = SelfTestPracticePoint(run, home, Mathf.Max(230f, distance + 80f), true);
                session.ResetUnit(dummy, away, true);
            }
            var target = self ? actor : extra
                ? session.AddUnit(ally ? "试验队友" : "试验对手", kind, ally ? actor.Team : dummy.Team, aim,
                    new Dictionary<string, float> { ["maxHealth"] = match == null ? 1400 : dummy.MaxHealth })
                : dummy;
            if (!self)
            {
                session.ResetUnit(target, aim, true);
                target.SetHealth(target.MaxHealth * (ally ? .28f : .15f));
            }

            try
            {
                yield return run.Pause(.18f);
                if (match != null && !self)
                    yield return run.Wait(() => trial.Visible(target) && (!attack || session.CanAttackTarget(actor, target)),
                        "正式对局中目标可见并可进行这一招", 3f);
                Vector2 pointer = SelfTestAimPixel(run, target, aim, attack || skill.Aim == BattleAim.Unit, attack);
                yield return run.Move(pointer);
                observer.Arm(session, actor, skill, slot);
                if (attack) yield return run.Click(pointer, true);
                else
                {
                    var binding = GameplayBindings.Skill(index);
                    yield return run.Key(DesktopOptions.Copy().bindings[(int)binding]);
                    if (pendingCast == binding) yield return run.Click(pointer);
                }
                yield return run.Wait(() => observer.Accepted, "输入生效 " + (attack ? "普攻" : slot), 5);
                if (attack) orders.Clear();
                yield return run.Wait(() => observer.Effect, "战斗动作或效果 " + (attack ? "普攻" : slot), 5);
                string name = attack ? "普攻" : slot;
                string detail = string.IsNullOrWhiteSpace(skill?.DisplayName) ? name : skill.DisplayName;
                yield return run.Shot(title + " · " + name, detail + " · 第 " + observer.AcceptedTick + " 拍接受输入 · " + observer.EffectDescription);
            }
            finally
            {
                observer.Disarm();
                orders.Clear();
                if (extra) session.RemoveMapUnit(target);
            }
        }

        static BattleUnitKind SelfTestPracticeKind(BattleUnitType permitted)
        {
            if ((permitted & BattleUnitType.Hero) != 0) return BattleUnitKind.Hero;
            if ((permitted & BattleUnitType.Minion) != 0) return BattleUnitKind.Minion;
            if ((permitted & BattleUnitType.Monster) != 0) return BattleUnitKind.Monster;
            if ((permitted & BattleUnitType.Summon) != 0) return BattleUnitKind.Summon;
            return BattleUnitKind.Tower;
        }

        Vector2 SelfTestPracticePoint(SelfTestRun run, Vector2 home, float distance, bool opposite = false)
        {
            Vector2 right = world.CameraRight;
            Vector2 up = world.CameraUp;
            if (opposite) right = -right;
            foreach (var direction in new[] { right, (right + up * .38f).normalized, -right, up, -up })
            foreach (float scale in new[] { 1f, .78f, .56f })
            {
                Vector2 point = home + direction * distance * scale;
                if (world.IsStandable(point) && world.ClearSight(home, point) &&
                    (match == null || opposite || match.CanSeePoint(trial.Player.Team, point))) return point;
            }
            run.Require(false, "出战位置附近找不到可见且可站立的目标位置");
            return home;
        }

        Vector2 SelfTestAimPixel(SelfTestRun run, BattleActor target, Vector2 point, bool pickUnit, bool enemiesOnly)
        {
            if (pickUnit && trial.TryReadoutPoints(target, out var feet, out var head))
            {
                foreach (float height in new[] { .45f, .32f, .62f, .16f })
                {
                    Vector3 projected = view.WorldToScreenPoint(Vector3.Lerp(feet, head, height));
                    Vector2 groundPoint = point;
                    if (match != null) world.TryGroundUnderPointer(view.ScreenPointToRay(projected), out groundPoint);
                    if (SelfTestVisiblePixel(projected) && trial.PickTarget(view, projected, groundPoint, enemiesOnly) == target)
                        return projected;
                }
                run.Require(false, "准星无法命中试验目标 " + target.Name);
            }
            Vector3 ground = view.WorldToScreenPoint(world.GroundPoint(point));
            run.Require(SelfTestVisiblePixel(ground), "试验目标站位超出画面");
            return ground;
        }

        static bool SelfTestVisiblePixel(Vector3 pixel) =>
            pixel.z > 0 && pixel.x > 12 && pixel.x < Screen.width - 12 && pixel.y > 12 && pixel.y < Screen.height - 12;

        IEnumerator SelfTestLeaveHeroTrial(SelfTestRun run)
        {
            yield return run.Click(run.Ui("回大厅"));
            yield return run.Wait(() => trial == null && !working, "返回竞技大厅");
        }
    }

    // Fixed-step collection keeps one-tick casts visible to a coroutine which has to wait for desktop input.
    [DefaultExecutionOrder(1000)]
    internal sealed class SelfTestCombatReceipt : MonoBehaviour
    {
        BattleSession session;
        BattleActor actor;
        BattleSkill skill;
        BattleState form;
        string slot;
        long armedAt, actionEnds;
        internal long AcceptedTick { get; private set; }
        internal string EffectDescription { get; private set; }
        internal bool Accepted => AcceptedTick > 0;
        internal bool Effect => EffectDescription != null;

        internal void Arm(BattleSession battle, BattleActor player, BattleSkill expected, string inputSlot)
        {
            session = battle;
            actor = player;
            skill = expected;
            slot = inputSlot;
            form = player.Form;
            armedAt = battle.Tick;
            AcceptedTick = 0;
            EffectDescription = null;
        }

        internal void Disarm() => session = null;

        void FixedUpdate()
        {
            if (session == null || session.Tick <= armedAt) return;
            var action = actor.Action;
            if (!Accepted && (actor.Cooldown(slot) > 0 ||
                action != null && action.Started > armedAt && ReferenceEquals(action.Skill, skill)))
            {
                AcceptedTick = session.Tick;
                float duration = Mathf.Clamp(action?.State.Time ?? .24f, .24f, 2f);
                actionEnds = AcceptedTick + Mathf.CeilToInt(duration / BattleSession.TickSeconds);
            }
            if (!Accepted || Effect) return;

            string outcome = null;
            if (session.HealthFeedback.Any(item => item.Source == actor || item.Source?.Owner == actor)) outcome = "命中或治疗";
            else if (session.Projectiles.Any(item => item.Owner == actor)) outcome = "发射弹道";
            else if (session.Areas.Any(item => item.Owner == actor)) outcome = "产生领域";
            else if (session.Actors.Any(item => item.Owner == actor)) outcome = "召唤单位";
            else if (actor.Form != form) outcome = "切换形态";
            else if (session.PlayEvents.Any(item => item.Actor == actor && !string.IsNullOrEmpty(item.Vfx))) outcome = "施法光效";
            else if (session.Tick >= actionEnds && slot != BattleActor.AttackSlot) outcome = "技能状态已执行";
            if (outcome != null) EffectDescription = "第 " + session.Tick + " 拍" + outcome;
        }
    }
}

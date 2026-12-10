using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        GameplayBinding? pendingCast;
        Text castHint, fpsReadout;
        float fpsElapsed;
        int fpsFrames;

        bool UpdateAbilities(BattleSession battle, BattleActor actor, bool pointerOnUi)
        {
            // 按住 Ctrl 再按技能键升级该技能（Ctrl+Q / W / E / R），阵亡时也能加点；按住 Ctrl 期间不施法。
            if (match != null && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
            {
                for (int i = 0; i < SkillSlots.Length; i++)
                    if (DesktopOptions.Pressed(GameplayBindings.Skill(i))) LevelSkill(SkillSlots[i]);
                return false;
            }
            if (!actor.Alive)
            {
                CancelPendingCast();
                UpdateSummonerInput(battle, actor);
                return false;
            }
            if (pendingCast.HasValue && Input.GetMouseButtonDown(1))
            {
                CancelPendingCast();
                return true;
            }
            if (pendingCast.HasValue && Input.GetMouseButtonDown(0) && !pointerOnUi)
            {
                var action = pendingCast.Value;
                CancelPendingCast();
                QueueAbility(battle, actor, action);
            }
            for (int i = 0; i < SkillSlots.Length; i++)
                if (DesktopOptions.Pressed(GameplayBindings.Skill(i)))
                    UseAbility(battle, actor, GameplayBindings.Skill(i), actor.Skill(SkillSlots[i]));
            for (int i = 0; i < 6; i++)
                if (DesktopOptions.Pressed(GameplayBindings.Item(i)))
                    UseAbility(battle, actor, GameplayBindings.Item(i), actor.ItemSkill(i + 1));
            UpdateSummonerInput(battle, actor);
            return false;
        }

        void UpdateSummonerInput(BattleSession battle, BattleActor actor)
        {
            if (match == null) return;
            for (int i = 0; i < 2; i++)
            {
                var binding = GameplayBinding.Summoner1 + i;
                if (!DesktopOptions.Pressed(binding)) continue;
                var skill = actor.Skill(SummonerSpells.Slot(i));
                if (actor.Alive || skill?.Name == SummonerSpells.Revive)
                    UseAbility(battle, actor, binding, skill);
            }
        }

        void UseAbility(BattleSession battle, BattleActor actor, GameplayBinding action, BattleSkill skill)
        {
            if (skill == null) return;
            if (DesktopOptions.SmartCast || skill.Aim == BattleAim.None ||
                skill.Target == BattleTarget.Self && skill.Name != SummonerSpells.Flash ||
                action is GameplayBinding.Summoner1 or GameplayBinding.Summoner2 &&
                skill.Name == SummonerSpells.Teleport && match.Traveling && !match.Recalling)
            {
                CancelPendingCast();
                QueueAbility(battle, actor, action);
                return;
            }
            pendingCast = action;
            EnsureInputReadouts();
            castHint.text = (string.IsNullOrEmpty(skill.DisplayName) ? GameplayBindings.ActionName((int)action) :
                skill.DisplayName) + "    左键确认 / 右键取消";
            castHint.enabled = true;
        }

        void QueueAbility(BattleSession battle, BattleActor actor, GameplayBinding action)
        {
            Vector2 at;
            if (match == null) at = AimPoint(out _);
            else if (!world.TryGroundUnderPointer(view.ScreenPointToRay(Input.mousePosition), out at))
                at = actor.Position + actor.Facing * 100;
            if (action is GameplayBinding.Summoner1 or GameplayBinding.Summoner2)
            {
                int slot = action - GameplayBinding.Summoner1;
                var skill = actor.Skill(SummonerSpells.Slot(slot));
                BattleActor target = null;
                if (skill?.Aim == BattleAim.Unit)
                    target = skill.Name == SummonerSpells.Teleport
                        ? trial.PickTarget(view, Input.mousePosition, at, false,
                            candidate => candidate.Team == actor.Team &&
                                (candidate.IsStructure || candidate.Kind == BattleUnitKind.Minion))
                        : trial.PickTarget(view, Input.mousePosition, at, true,
                            candidate => candidate.Kind == BattleUnitKind.Hero);
                bool cancelling = skill?.Name == SummonerSpells.Teleport && match.Traveling && !match.Recalling;
                if (!cancelling && skill != null && actor.Cooldown(SummonerSpells.Slot(slot)) <= 0)
                {
                    match.CancelTravel();
                    if (skill.Name == SummonerSpells.Flash || skill.Name == SummonerSpells.Teleport)
                    {
                        orders.Clear();
                        move = Vector2.zero;
                        rightGesture = false;
                    }
                }
                match.QueueSummoner(slot, at, target);
            }
            else if (action >= GameplayBinding.Item1 && action <= GameplayBinding.Item6)
            {
                match?.CancelTravel();
                battle.QueueItem(actor, (int)(action - GameplayBinding.Item1) + 1, at,
                    trial.PickTarget(view, Input.mousePosition, at, false));
            }
            else
            {
                match?.CancelTravel();
                battle.QueueSkill(actor, SkillSlots[(int)(action - GameplayBinding.SkillQ)], at,
                    trial.PickTarget(view, Input.mousePosition, at, false));
            }
        }

        void CancelPendingCast()
        {
            pendingCast = null;
            if (castHint) castHint.enabled = false;
        }

        void UpdateFrameReadout()
        {
            if (match == null || working || !DesktopOptions.ShowFps)
            {
                if (fpsReadout && fpsReadout.enabled)
                {
                    fpsReadout.enabled = false;
                    fpsReadout.text = "";
                    fpsElapsed = 0;
                    fpsFrames = 0;
                }
                return;
            }
            EnsureInputReadouts();
            fpsReadout.enabled = true;
            fpsFrames++;
            fpsElapsed += Time.unscaledDeltaTime;
            if (fpsElapsed < .4f) return;
            fpsReadout.text = Mathf.RoundToInt(fpsFrames / fpsElapsed) + " FPS";
            fpsElapsed = 0;
            fpsFrames = 0;
        }

        void EnsureInputReadouts()
        {
            if (castHint) return;
            var stage = new GameObject("Input readouts", typeof(Canvas), typeof(CanvasScaler));
            stage.transform.SetParent(transform, false);
            var canvas = stage.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 21;
            var scaler = stage.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = .5f;
            var parent = stage.GetComponent<RectTransform>();
            castHint = MakeReadout(parent, "Cast confirmation", .27f, .774f, .73f, .821f, TextAnchor.MiddleCenter, 24);
            fpsReadout = MakeReadout(parent, "Frame rate", .865f, .014f, .983f, .047f, TextAnchor.MiddleRight, 20);
        }

        static Text MakeReadout(RectTransform parent, string name, float left, float top, float right, float bottom,
            TextAnchor align, int size)
        {
            var node = StarTheme.Node(parent, name, left, top, right, bottom);
            var caption = node.gameObject.AddComponent<Text>();
            caption.font = StarTheme.BodyFont;
            caption.color = StarTheme.Title;
            caption.fontSize = size;
            caption.alignment = align;
            caption.raycastTarget = false;
            caption.enabled = false;
            node.gameObject.AddComponent<Outline>().effectColor = StarTheme.Space;
            return caption;
        }
    }
}

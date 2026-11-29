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
            if (!actor.Alive)
            {
                CancelPendingCast();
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
            return false;
        }

        void UseAbility(BattleSession battle, BattleActor actor, GameplayBinding action, BattleSkill skill)
        {
            if (skill == null) return;
            if (DesktopOptions.SmartCast || skill.Aim == BattleAim.None || skill.Target == BattleTarget.Self)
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
            var target = trial.PickTarget(view, Input.mousePosition, at, false);
            if (action >= GameplayBinding.Item1 && action <= GameplayBinding.Item6)
                battle.QueueItem(actor, (int)(action - GameplayBinding.Item1) + 1, at, target);
            else
                battle.QueueSkill(actor, SkillSlots[(int)(action - GameplayBinding.SkillQ)], at, target);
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

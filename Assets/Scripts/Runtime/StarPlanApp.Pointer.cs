using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        WorldOrderFeedback orderFeedback;
        Vector2 rightPress, dragPoint;
        float nextDrag;
        bool rightGesture, rightDrag, haveDragPoint;

        void HandleRightButton(bool pointerOnUi)
        {
            if (!Application.isFocused || !trial.Player.Alive)
            {
                rightGesture = false;
                return;
            }
            bool click = Input.GetMouseButtonDown(1);
            if (click)
            {
                rightGesture = !pointerOnUi;
                rightDrag = haveDragPoint = false;
                rightPress = Input.mousePosition;
            }
            if (!rightGesture || pointerOnUi) return;
            Vector2 pointer = Input.mousePosition;
            if (!click)
            {
                rightDrag |= (pointer - rightPress).sqrMagnitude >= 5f * 5f;
                if (!rightDrag || Time.unscaledTime < nextDrag) return;
            }
            nextDrag = Time.unscaledTime + 1f / 30f;
            bool onGround = world.TryGroundUnderPointer(view.ScreenPointToRay(pointer), out var point);
            if (click)
            {
                Vector2 targetPoint = onGround ? point : Vector2.positiveInfinity;
                var enemy = trial.PickTarget(view, pointer, targetPoint, true);
                if (enemy != null && trial.Session.CanAttackTarget(trial.Player, enemy))
                {
                    orders.Enemy(enemy);
                    if (!enemy.IsStructure)
                    {
                        var feet = trial.TryReadoutPoints(enemy, out var renderedFeet, out _)
                            ? renderedFeet : world.GroundPoint(enemy.Position);
                        ShowOrderFeedback(feet, enemy);
                    }
                    return;
                }
            }
            if (!onGround || haveDragPoint && (point - dragPoint).sqrMagnitude < 6f * 6f) return;
            orders.Ground(point);
            dragPoint = point;
            haveDragPoint = true;
            if (click) ShowOrderFeedback(world.GroundPoint(point));
        }

        void ShowOrderFeedback(Vector3 point, BattleActor enemy = null)
        {
            if (!orderFeedback) orderFeedback = WorldOrderFeedback.Create(world.Root, trial);
            orderFeedback.Show(point, enemy);
        }
    }
}

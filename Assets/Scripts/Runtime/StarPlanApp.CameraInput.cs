using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        readonly MatchCameraEdgePan matchCameraEdge = new MatchCameraEdgePan();
        bool lockCameraToHero, minimapPreview;

        void UpdateGameplayCursor()
        {
            bool inPlay = Application.isFocused && !working && trial != null &&
                (match != null ? CanIssueCommands() : !shop.IsOpen);
            var mode = inPlay && !Screen.fullScreen && DesktopOptions.ConfineWindowCursor
                ? CursorLockMode.Confined : CursorLockMode.None;
            if (Cursor.lockState != mode) Cursor.lockState = mode;
        }

        void ResetCameraInput()
        {
            lockCameraToHero = minimapPreview = false;
            matchCameraEdge.Reset();
        }

        void FocusFromMinimap(Vector2 point, bool dragging)
        {
            if (!CanIssueCommands() || lockCameraToHero && !dragging) return;
            matchCameraEdge.Stop();
            minimapPreview = lockCameraToHero;
            world.FocusCameraView(point, dragging);
        }

        void UpdateBattleCamera(bool minimapDragging = false)
        {
            if (minimapPreview && !minimapDragging)
            {
                minimapPreview = false;
                RefollowCamera();
            }
            if (DesktopOptions.Pressed(GameplayBinding.CameraFollow)) RefollowCamera();
            if (DesktopOptions.Pressed(GameplayBinding.CameraLock))
            {
                if (lockCameraToHero || world.CameraLocked)
                {
                    lockCameraToHero = minimapPreview = false;
                    world.FocusCamera(world.CameraCenter, true);
                    matchCameraEdge.WaitForCenter();
                }
                else
                {
                    lockCameraToHero = true;
                    RefollowCamera();
                }
            }
            bool pointerInside = ClientPointer.TryRead(out var pointer, out var size);
            matchCameraEdge.Tick(world, pointer, size,
                pointerInside && DesktopOptions.EdgePanEnabled && !minimapDragging && !lockCameraToHero,
                DesktopOptions.CameraMoveSpeed, Time.unscaledDeltaTime);
        }

        void RefollowCamera()
        {
            world.FollowPlayer();
            matchCameraEdge.WaitForCenter();
        }

        void OnApplicationFocus(bool focused)
        {
            if (focused) return;
            Cursor.lockState = CursorLockMode.None;
            matchCameraEdge.Stop();
            CancelPendingCast();
        }
    }
}

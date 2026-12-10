using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        WardPlacementPreview wardPreview;
        bool wardPlacement;
        string wardNotice;
        float wardNoticeUntil;

        void ToggleWardPlacement()
        {
            if (CancelWardPlacement() || !CanIssueCommands()) return;
            if (!match.WardReady(match.Player))
            {
                WardNotice(match.WardCooldownLeft(match.Player) > 0 ? "侦查眼正在冷却" : "当前无法放置侦查眼");
                return;
            }
            CancelPendingCast();
            rightGesture = false;
            wardNotice = null;
            wardPlacement = true;
        }

        bool UpdateWardInput(bool pointerOnUi)
        {
            if (DesktopOptions.Pressed(GameplayBinding.Ward))
            {
                ToggleWardPlacement();
                return true;
            }
            if (!wardPlacement) return false;
            if (!Application.isFocused || !match.WardReady(match.Player) || Input.GetMouseButtonDown(1))
            {
                rightGesture = false;
                CancelWardPlacement();
                return true;
            }

            Vector2 point = default;
            bool hasGround = !pointerOnUi && world.TryGroundUnderPointer(view.ScreenPointToRay(Input.mousePosition), out point);
            bool inRange = hasGround && MatchSession.WardInRange(match.Player, point);
            bool valid = inRange && world.IsStandable(point);
            wardPreview ??= new WardPlacementPreview(world.Root);
            wardPreview.Show(world, match.Player.Actor.Position, hasGround ? point : (Vector2?)null, valid);
            if (!pointerOnUi && Input.GetMouseButtonDown(0))
            {
                if (valid && match.TryPlaceWard(match.Player, point, world.IsStandable, out _))
                {
                    match.CancelTravel();
                    orders.Clear();
                    CancelWardPlacement();
                    WardNotice("侦查眼已放置");
                }
                else WardNotice(hasGround && !inRange ? "超出侦查眼放置距离" : "请在可站立地面放置");
            }
            return true;
        }

        bool CancelWardPlacement()
        {
            if (!wardPlacement) return false;
            wardPlacement = false;
            wardNotice = null;
            wardPreview?.Hide();
            return true;
        }

        void WardNotice(string text)
        {
            wardNotice = text;
            wardNoticeUntil = Time.unscaledTime + 1.7f;
        }

        void RefreshWardHud()
        {
            string hint = Time.unscaledTime < wardNoticeUntil ? wardNotice : null;
            if (wardPlacement && string.IsNullOrEmpty(hint)) hint = "左键放置 · 右键取消";
            matchView.RefreshWardHud(match, wardPlacement, hint, ToggleWardPlacement);
        }

        void ResetWardPresentation()
        {
            CancelWardPlacement();
            wardNotice = null;
            wardNoticeUntil = 0;
            wardPreview?.Dispose();
            wardPreview = null;
        }
    }
}

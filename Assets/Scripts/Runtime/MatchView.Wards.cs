using System;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed partial class MatchView
    {
        Button wardButton;
        Image wardFill;
        Text wardKey, wardState, wardHint;

        internal void RefreshWardHud(MatchSession session, bool aiming, string hint, Action toggle)
        {
            if (session?.Player == null) return;
            if (!wardButton)
            {
                var slot = Fixed(hud, "Ward slot", .517f, .188f, 90, 45);
                wardFill = StarTheme.PanelImage(slot);
                wardFill.raycastTarget = true;
                wardButton = AttachButton(slot, toggle);
                wardKey = Label(slot, "", 16, .08f, .47f, .92f, .97f, TextAnchor.MiddleCenter, Gold);
                wardState = Label(slot, "", 13, .05f, .04f, .95f, .48f, TextAnchor.MiddleCenter, Muted);
                var tip = Fixed(hud, "Ward placement hint", .62f, .189f, 230, 34);
                wardHint = Label(tip, "", 17, 0, 0, 1, 1, TextAnchor.MiddleLeft, Gold);
            }

            var player = session.Player;
            int cooldown = session.WardCooldownLeft(player);
            var activeWard = session.WardFor(player);
            int life = activeWard == null ? 0 : MatchSession.WardSeconds(activeWard.ExpiresAt - session.Battle.Tick);
            wardKey.text = DesktopOptions.Label(GameplayBinding.Ward) + "  侦查眼";
            wardState.text = aiming ? "正在选落点" : life > 0 ? "剩余 " + life + "s" : cooldown > 0 ? "冷却 " + cooldown + "s" : "可放置";
            wardButton.interactable = aiming || session.WardReady(player);
            wardFill.color = aiming ? new Color(.23f, .32f, .51f, .98f) : Background;
            wardHint.text = hint ?? "";
        }
    }
}

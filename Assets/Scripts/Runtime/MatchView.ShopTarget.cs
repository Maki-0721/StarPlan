using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    // HUD 目标装备条：在商店入口下方常驻，显示目标和下一件该买的材料，点一下打开商店并选中目标。
    internal sealed partial class MatchView
    {
        static readonly Color TargetReady = new Color32(128, 219, 165, 255);
        RectTransform targetEntry;
        RawImage targetIcon;
        Text targetTitle, targetStep;
        string targetIconPath, shownTargetStep;

        void BuildShopTarget(System.Action openShop)
        {
            targetEntry = Fixed(hud, "Match shop target", .018f, .716f, 212, 58, 106, -98);
            var fill = StarTheme.PanelImage(targetEntry, StarTheme.SolidPanel, 12);
            var button = UiSound.AddButton(targetEntry, fill, openShop);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var well = Fixed(targetEntry, "Target icon", 0, .5f, 42, 42, 29, 0);
            StarTheme.PanelImage(well, Background, 6);
            targetIcon = Rect(well, "Target art", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            targetIcon.raycastTarget = false;
            targetIcon.enabled = false;
            targetTitle = Label(targetEntry, "", 16, .255f, .5f, .97f, .95f, TextAnchor.MiddleLeft, Gold);
            targetStep = Label(targetEntry, "", 14, .255f, .06f, .97f, .5f, TextAnchor.MiddleLeft, Muted);
            targetTitle.horizontalOverflow = targetStep.horizontalOverflow = HorizontalWrapMode.Overflow;
            targetTitle.resizeTextForBestFit = targetStep.resizeTextForBestFit = true;
            targetTitle.resizeTextMinSize = targetStep.resizeTextMinSize = 10;
            targetTitle.resizeTextMaxSize = 16;
            targetStep.resizeTextMaxSize = 14;
            targetEntry.gameObject.SetActive(false);
        }

        void RefreshShopTarget(ShopInventory inventory)
        {
            if (!targetEntry) return;
            var target = inventory?.Target;
            if (target != null && inventory.Holds(target)) inventory.Target = target = null;
            targetEntry.gameObject.SetActive(target != null);
            if (target == null) return;

            string path = target.IconPath;
            if (targetIconPath != path)
            {
                targetIconPath = path;
                _ = ApplyTexture(targetIcon, path, () => targetIconPath);
            }
            targetTitle.text = "目标 · " + target.Name;
            var (next, quote) = inventory.NextTargetStep();
            string step;
            bool ready = quote?.CanBuy == true;
            if (next == null || quote == null) step = "";
            else if (ready) step = (next == target ? "可合成 · " : "下一件 " + next.Name + " · ") + Number(quote.Cost) + " 金币";
            else if (quote.Reason == "金币不足")
                step = "下一件 " + next.Name + " · 还差 " + Number(quote.Cost - inventory.Gold) + " 金币";
            else step = quote.Reason;
            if (step == shownTargetStep) return;
            shownTargetStep = step;
            targetStep.text = step;
            targetStep.color = ready ? TargetReady : Muted;
        }

        static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }
}

using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed partial class MatchView
    {
        RectTransform deathRecapEntry, deathRecapOverlay;
        MatchDeathRecap displayedDeathRecap;

        internal bool DeathRecapOpen => deathRecapOverlay && deathRecapOverlay.gameObject.activeInHierarchy;

        void RefreshDeathRecap()
        {
            var record = match?.LastDeathRecap;
            bool available = record != null && hud.gameObject.activeInHierarchy && !IsResult;
            if (deathRecapOverlay && (!available || displayedDeathRecap != record)) CloseDeathRecap();
            if (available && !deathRecapEntry)
            {
                deathRecapEntry = Fixed(hud, "Death recap entry", .78f, .226f, 148, 42);
                PaintButton(deathRecapEntry, "死亡回顾", OpenDeathRecap, Panel, TitleColor, 19, 9);
            }
            if (deathRecapEntry) deathRecapEntry.gameObject.SetActive(available && !DeathRecapOpen);
        }

        void OpenDeathRecap()
        {
            var record = match?.LastDeathRecap;
            if (record == null || DeathRecapOpen || !hud.gameObject.activeInHierarchy || IsResult) return;
            displayedDeathRecap = record;
            deathRecapEntry.gameObject.SetActive(false);
            combatTooltip.Hide();
            deathRecapOverlay = Rect(hud, "Death recap overlay", 0, 0, 1, 1, Overlay);
            deathRecapOverlay.GetComponent<Image>().raycastTarget = true;
            // 面板高度跟着行数走：两三行时不再留出大半屏空白，超过八行才滚动。
            const int rowHeight = 53, header = 166, footer = 26, maxVisible = 8;
            int visible = Mathf.Clamp(record.Lines.Count, 1, maxVisible);
            var panel = Box(deathRecapOverlay, "Death recap panel", .5f, .5f, .5f, .5f);
            var frame = (RectTransform)panel.parent;
            frame.sizeDelta = new Vector2(1360, header + visible * rowHeight + footer);
            frame.anchoredPosition = new Vector2(0, 36);

            var titleBand = Band(panel, 20, 56);
            Label(titleBand, "死亡回顾", 32, .045f, 0, .6f, 1, TextAnchor.MiddleLeft, Gold, title: true);
            Button(titleBand, "关闭", .849f, .1f, .955f, .9f, () => CloseDeathRecap(), Panel, TextColor, 21);
            var summaryBand = Band(panel, 80, 40);
            Label(summaryBand, "最后一击  " + record.KillerName, 22, .045f, 0, .492f, 1, TextAnchor.MiddleLeft, Enemy);
            string summary = "总伤害  " + RecapDamage(record.TotalDamage) + "    ·    " +
                MatchTime(record.DeathTick * BattleSession.TickSeconds) + " 阵亡    ·    死亡前 " +
                MatchSession.DeathRecapWindowSeconds + " 秒";
            Label(summaryBand, summary, 18, .48f, 0, .953f, 1, TextAnchor.MiddleRight, TitleColor);

            var columns = Rect(Band(panel, 126, 36), "Damage columns", .045f, 0, .955f, 1);
            Label(columns, "来源", 17, .02f, 0, .21f, 1, TextAnchor.MiddleLeft, Muted);
            Label(columns, "普攻或技能", 17, .25f, 0, .55f, 1, TextAnchor.MiddleLeft, Muted);
            Label(columns, "类型", 17, .57f, 0, .67f, 1, TextAnchor.MiddleLeft, Muted);
            Label(columns, "实际伤害", 17, .67f, 0, .78f, 1, TextAnchor.MiddleRight, Muted);
            Label(columns, "死亡前", 17, .81f, 0, .979f, 1, TextAnchor.MiddleRight, Muted);

            var viewport = Rect(Band(panel, header, visible * rowHeight), "Damage rows viewport", .045f, 0, .955f, 1, Color.clear);
            viewport.GetComponent<Image>().raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var rows = Rect(viewport, "Damage rows", 0, 1, 1, 1);
            rows.pivot = new Vector2(.5f, 1);
            rows.sizeDelta = new Vector2(0, Mathf.Max(1, record.Lines.Count) * rowHeight);
            rows.anchoredPosition = Vector2.zero;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = rows;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 60; // 约一格一行伤害。
            if (record.Lines.Count == 0)
                Label(rows, "这一段时间没有记录到生命损失。", 21, .02f, 0, .98f, 1, TextAnchor.MiddleLeft, Muted);
            for (int i = 0; i < record.Lines.Count; i++)
                DrawDeathDamageRow(rows, record, record.Lines[i], i, rowHeight);
        }

        void DrawDeathDamageRow(RectTransform rows, MatchDeathRecap record, DeathRecapLine damage, int index, int height)
        {
            bool killer = damage.SourceId == record.KillerId;
            var fill = killer ? new Color(.22f, .125f, .196f, .91f) : index % 2 == 0
                ? new Color(.104f, .136f, .243f, .96f) : new Color(.08f, .104f, .19f, .96f);
            var row = Rect(rows, "Damage recap line", 0, 1, 1, 1, fill);
            row.sizeDelta = new Vector2(0, height - 3);
            row.anchoredPosition = new Vector2(0, -(index + .5f) * height);
            Label(row, damage.SourceName, 19, .019f, 0, .204f, 1, TextAnchor.MiddleLeft, killer ? Enemy : TextColor);

            string path = damage.IconPath;
            bool hasIcon = !string.IsNullOrEmpty(path);
            if (hasIcon)
            {
                var icon = Fixed(row, "Damage icon", .225f, .5f, 32, 32).gameObject.AddComponent<RawImage>();
                icon.raycastTarget = false;
                _ = ApplyTexture(icon, path, () => path);
            }
            // 「普通攻击 / 普攻」「防御塔攻击 / 防御塔」这类重复的小字不再显示，只给技能、装备、被动留分类。
            string category = damage.Category ?? "";
            bool showCategory = category.Length > 0 && !damage.ActionName.Contains(category) &&
                !(category == "普攻" && damage.ActionName == "普通攻击");
            Label(row, damage.ActionName, 19, .25f, showCategory ? .3f : 0, .555f, showCategory ? .98f : 1,
                TextAnchor.MiddleLeft, TitleColor);
            if (showCategory) Label(row, category, 13, .25f, .02f, .555f, .42f, TextAnchor.MiddleLeft, Muted);
            var (kind, color) = damage.Kind switch
            {
                BattleFeedbackKind.Magic => ("法术", Primary),
                BattleFeedbackKind.True => ("真实", Gold),
                _ => ("物理", Enemy)
            };
            Label(row, kind, 17, .57f, 0, .661f, 1, TextAnchor.MiddleLeft, color);
            Label(row, RecapDamage(damage.Amount), 20, .671f, 0, .78f, 1, TextAnchor.MiddleRight, color);
            long sinceLast = record.DeathTick - damage.LastTick;
            string time = RecapSeconds(sinceLast) + " 秒";
            if (damage.Hits > 1)
                time = RecapSeconds(record.DeathTick - damage.FirstTick) + "–" + RecapSeconds(sinceLast) + " 秒 · " + damage.Hits + " 次";
            Label(row, time, 15, .794f, 0, .978f, 1, TextAnchor.MiddleRight, Muted);
        }

        static RectTransform Band(RectTransform panel, float top, float height)
        {
            var band = Rect(panel, "Recap band", 0, 1, 1, 1);
            band.offsetMin = new Vector2(0, -top - height);
            band.offsetMax = new Vector2(0, -top);
            return band;
        }

        static string RecapDamage(float value) => value.ToString("N0", CultureInfo.InvariantCulture);
        static string RecapSeconds(long ticks) => (ticks * BattleSession.TickSeconds).ToString("0.0", CultureInfo.InvariantCulture);

        internal bool CloseDeathRecap()
        {
            if (!deathRecapOverlay) return false;
            deathRecapOverlay.gameObject.SetActive(false);
            Object.Destroy(deathRecapOverlay.gameObject);
            deathRecapOverlay = null;
            displayedDeathRecap = null;
            if (deathRecapEntry) deathRecapEntry.gameObject.SetActive(match?.LastDeathRecap != null && !IsResult);
            return true;
        }
    }
}

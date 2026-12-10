using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class MatchStatsPanel
    {
        static readonly (string Key, string Caption, string Unit)[] Fields =
        {
            ("physicalAttack", "物攻", ""), ("magicAttack", "法强", ""), ("armor", "护甲", ""),
            ("magicResist", "魔抗", ""), ("attackSpeed", "攻速", ""), ("criticalChance", "暴击", "%"),
            ("moveSpeed", "移速", ""), ("cooldownReduction", "冷却缩减", "%"),
            ("lifeSteal", "吸血", "%"), ("spellVamp", "法术吸血", "%"),
            ("armorPen", "物理穿透", ""), ("armorPenPercent", "物理穿透率", "%"),
            ("magicPen", "法术穿透", ""), ("magicPenPercent", "法术穿透率", "%"),
            ("healthRegen", "生命回复", ""), ("manaRegen", "法力回复", ""),
            ("criticalDamage", "暴击伤害", "%")
        };
        readonly RectTransform panel;
        readonly Text[] compact = new Text[6];
        readonly Text[] detail = new Text[Fields.Length];
        readonly Text[] figures = new Text[Fields.Length];

        internal bool IsOpen => panel.gameObject.activeSelf;

        internal MatchStatsPanel(RectTransform hud, Font font)
        {
            var strip = StarTheme.Node(hud, "Combat stats strip", .018f, .896f, .219f, .972f);
            StarTheme.PanelImage(strip, StarTheme.Panel, 13);
            for (int i = 0; i < compact.Length; i++)
            {
                float x = .044f + i % 3 * .316f;
                float y = .075f + i / 3 * .43f;
                compact[i] = Text(strip, font, "", 15, x, y, x + .30f, y + .39f);
            }
            panel = StarTheme.Node(hud, "Combat stats page", .018f, .188f, .231f, .631f);
            StarTheme.PanelImage(panel, StarTheme.SolidPanel, 12);
            Text(panel, StarTheme.TitleFont, "战斗属性", 27, .055f, .018f, .61f, .095f).color = StarTheme.Title;
            Text(panel, font, "基础 + 装备", 15, .59f, .018f, .947f, .095f, TextAnchor.MiddleRight)
                .color = StarTheme.Muted;
            for (int i = 0; i < Fields.Length; i++)
            {
                float y = .11f + i * .051f;
                detail[i] = Text(panel, font, Fields[i].Caption, 15, .061f, y, .53f, y + .046f);
                figures[i] = Text(panel, font, "", 15, .52f, y, .942f, y + .046f, TextAnchor.MiddleRight);
            }
            Hide();
        }

        internal void Toggle(BattleActor actor)
        {
            if (IsOpen) { Hide(); return; }
            UiSound.SetPanel(panel, true);
            Refresh(actor);
        }

        internal void Hide() => panel.gameObject.SetActive(false);

        internal void Refresh(BattleActor actor)
        {
            if (actor == null) return;
            for (int i = 0; i < compact.Length; i++)
            {
                var entry = Fields[i];
                compact[i].text = entry.Caption + " " + CombatDescriptions.Stat(actor.Stat(entry.Key)) + entry.Unit;
            }
            if (!IsOpen) return;
            for (int i = 0; i < Fields.Length; i++)
            {
                var entry = Fields[i];
                float basis = actor.BaseStat(entry.Key);
                float equipped = 0;
                foreach (var gear in actor.Inventory)
                    if (gear?.Item.Stats.TryGetValue(entry.Key, out float bonus) == true) equipped += bonus;
                figures[i].text = CombatDescriptions.Stat(basis) + entry.Unit + "  " +
                    CombatDescriptions.Tint((equipped < 0 ? "− " : "+ ") +
                        CombatDescriptions.Stat(Mathf.Abs(equipped)) + entry.Unit, CombatDescriptions.Green);
            }
        }

        static Text Text(RectTransform parent, Font font, string value, int size, float x1, float y1,
            float x2, float y2, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var rect = StarTheme.Node(parent, value, x1, y1, x2, y2);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = font ?? StarTheme.BodyFont;
            label.text = value;
            label.color = StarTheme.Ink;
            label.fontSize = size;
            label.alignment = alignment;
            label.raycastTarget = false;
            return label;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class CombatTooltip : MonoBehaviour
    {
        RectTransform canvas, panel;
        Text body;
        CombatTooltipSource hovered;
        float refresh;

        internal static CombatTooltip Create(RectTransform canvas, Font font)
        {
            var node = StarTheme.Node(canvas, "Combat tooltip", 0, 0, 0, 0);
            node.pivot = new Vector2(0, 1);
            node.sizeDelta = new Vector2(415, 128);
            StarTheme.PanelImage(node, StarTheme.SolidPanel, 12);
            var text = StarTheme.Node(node, "Tooltip text", 0, 0, 1, 1);
            text.offsetMin = new Vector2(17, 13);
            text.offsetMax = new Vector2(-17, -13);
            var tooltip = node.gameObject.AddComponent<CombatTooltip>();
            tooltip.canvas = canvas;
            tooltip.panel = node;
            tooltip.body = text.gameObject.AddComponent<Text>();
            tooltip.body.font = font ?? StarTheme.BodyFont;
            tooltip.body.fontSize = 17;
            tooltip.body.color = StarTheme.Ink;
            tooltip.body.alignment = TextAnchor.UpperLeft;
            tooltip.body.raycastTarget = false;
            node.gameObject.SetActive(false);
            return tooltip;
        }

        internal void Bind(RectTransform target, Func<string> content)
        {
            // Ensure transparent rings/labels still have an actual hit area.
            var hit = target.GetComponent<Graphic>();
            if (!hit)
            {
                hit = target.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
            }
            hit.raycastTarget = true;
            target.gameObject.AddComponent<CombatTooltipSource>().Bind(this, content);
        }

        internal void Show(CombatTooltipSource source)
        {
            hovered = source;
            string text = source.Content();
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            panel.SetAsLastSibling();
            panel.gameObject.SetActive(true);
            Refresh(text);
        }

        internal void End(CombatTooltipSource source)
        {
            if (hovered == source) Hide();
        }

        internal void Hide()
        {
            hovered = null;
            panel.gameObject.SetActive(false);
        }

        void Refresh(string text)
        {
            refresh = Time.unscaledTime + .18f;
            if (!string.Equals(body.text, text, StringComparison.Ordinal))
            {
                body.text = text;
                panel.sizeDelta = new Vector2(Mathf.Min(415, canvas.rect.width - 22),
                    Mathf.Min(canvas.rect.height - 22, Mathf.Max(56, body.preferredHeight + 31)));
            }
            Position();
        }

        void Update()
        {
            if (!hovered || !hovered.isActiveAndEnabled) { Hide(); return; }
            if (Time.unscaledTime >= refresh)
            {
                string text = hovered.Content();
                if (string.IsNullOrEmpty(text)) { Hide(); return; }
                Refresh(text);
            }
            else Position();
        }

        void Position()
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, Input.mousePosition, null, out var pointer)) return;
            var bounds = canvas.rect;
            var size = panel.sizeDelta;
            float left = pointer.x + 20;
            float top = pointer.y + size.y + 16;
            if (left + size.x > bounds.xMax - 10) left = pointer.x - size.x - 20;
            if (top > bounds.yMax - 9 && pointer.y - size.y > bounds.yMin) top = pointer.y - 15;
            left = Mathf.Clamp(left, bounds.xMin + 11, bounds.xMax - size.x - 11);
            top = Mathf.Clamp(top, bounds.yMin + size.y + 9, bounds.yMax - 9);
            panel.anchoredPosition = new Vector2(left - bounds.xMin, top - bounds.yMax);
        }
    }

    internal sealed class CombatTooltipSource : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        CombatTooltip owner;
        Func<string> content;

        internal void Bind(CombatTooltip tooltip, Func<string> get)
        {
            owner = tooltip;
            content = get;
        }

        internal string Content() => content?.Invoke();
        public void OnPointerEnter(PointerEventData eventData) => owner.Show(this);
        public void OnPointerExit(PointerEventData eventData) => owner.End(this);
        void OnDisable() { if (owner) owner.End(this); }
    }

    internal static class CombatDescriptions
    {
        internal const string Gold = "#F3D98B", Green = "#80DBA5";
        static readonly string[] Links = { "onHit", "onDamage", "onKill", "onDeath", "onEnter", "onExit", "onEnd", "inside" };
        static readonly StringComparer Names = PackFiles.NameComparer;

        internal static string Stat(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        internal static string Tint(string text, string color) => "<color=" + color + ">" + text + "</color>";

        internal static string Item(ShopItem item, string key, BattleActor actor)
        {
            if (item == null) return null;
            var text = new StringBuilder(Tint(item.Name, Gold));
            if (key != null) text.Append("　[").Append(key).Append("]");
            string tier = item.Consumable ? "消耗品" : item.Tier switch
            {
                ShopTier.Component => "中件", ShopTier.Complete => "成装", _ => "基础装"
            };
            text.Append("\n").Append(tier).Append(" · 价格 ").Append(item.Price).Append(" 金币");
            foreach (var pair in item.Stats)
                text.Append("\n").Append(ShopCatalog.StatName(pair.Key)).Append("  ")
                    .Append(Tint((pair.Value < 0 ? "−" : "+") + Stat(Mathf.Abs(pair.Value)) +
                        (ShopCatalog.IsPercentStat(pair.Key) ? "%" : ""), Green));
            if (!string.IsNullOrWhiteSpace(item.Description)) text.Append("\n\n").Append(item.Description);
            else if (item.Passives.Count != 0) text.Append("\n被动装备");
            if (item.Active != null) text.Append("\n\n").Append(Skill(item.Battle, item.Active, key, 1, actor, false));
            return text.ToString();
        }

        internal static string Skill(BattleBook book, BattleSkill skill, string key, int rank, BattleActor owner = null,
            bool useSkillCooldown = true)
        {
            if (skill == null || book == null) return null;
            var text = new StringBuilder(Tint(skill.DisplayName ?? skill.Name, Gold));
            if (!string.IsNullOrWhiteSpace(key)) text.Append("　[").Append(key).Append("]");
            text.Append("　").Append(rank).Append(" 级\n");
            var cooldownOwner = useSkillCooldown ? owner : null;
            string meta = Meta(skill, rank, cooldownOwner);
            text.Append(meta);
            if (!string.IsNullOrWhiteSpace(skill.Description)) text.Append("\n\n").Append(skill.Description);

            var chain = Effects(book, skill.State).ToArray();
            var current = Numbers(chain, book, owner, rank).ToArray();
            if (current.Length > 0) text.Append("\n").Append(string.Join("\n", current));
            string metaNext = Meta(skill, rank + 1, cooldownOwner);
            var next = Numbers(chain, book, owner, rank + 1).ToArray();
            var nextChanges = next.Where(value => !current.Contains(value)).ToArray();
            if (metaNext != meta || nextChanges.Length > 0)
            {
                text.Append("\n\n").Append(Tint("下一级", Gold));
                if (metaNext != meta) text.Append("\n").Append(metaNext);
                if (nextChanges.Length > 0) text.Append("\n").Append(string.Join("\n", nextChanges));
            }
            return text.ToString();
        }

        static string Meta(BattleSkill skill, int rank, BattleActor owner) =>
            "冷却 " + Stat(owner?.SkillCooldown(skill.CooldownAt(rank)) ?? skill.CooldownAt(rank)) +
            " 秒　耗蓝 " + Stat(skill.CostAt(rank)) + "　距离 " +
            (skill.Range > 0 ? Stat(skill.Range * .01f) + " 米" : "原地");

        static IEnumerable<BattleEffect> Effects(BattleBook book, string name)
        {
            if (name == null || !book.States.TryGetValue(name, out var state)) yield break;
            var seen = new HashSet<string>(Names);
            var next = new Queue<BattleEffect>(state.Effects);
            while (next.Count > 0)
            {
                var effect = next.Dequeue();
                if (!seen.Add(effect.Name)) continue;
                yield return effect;
                foreach (string link in Links)
                    foreach (string child in effect.References(link))
                        if (book.Effects.TryGetValue(child, out var named)) next.Enqueue(named);
            }
        }

        static IEnumerable<string> Numbers(IEnumerable<BattleEffect> chain, BattleBook book, BattleActor actor, int rank)
        {
            foreach (var effect in chain)
            {
                string label = effect.Type switch
                {
                    BattleEffectType.Damage => effect.Text("kind", "physical").ToLowerInvariant() switch
                    {
                        "magic" => "法术伤害", "true" => "真实伤害", _ => "物理伤害"
                    },
                    BattleEffectType.Heal => "治疗",
                    BattleEffectType.Shield => "护盾",
                    _ => null
                };
                if (label == null) continue;
                bool conditional = false;
                float value = effect.Evaluate("amount", Resolve, rank: rank) + effect.Evaluate("scale", Resolve, rank: rank);
                if (effect.Type == BattleEffectType.Damage)
                    value *= effect.Evaluate("multiplier", Resolve, 1, rank);
                string scaling = RankedText(effect.Text("scale"), rank);
                string extra = string.IsNullOrEmpty(scaling) ? "" : "（" + Friendly(scaling) + "）";
                if (conditional) yield return label + "随目标或命中变化" + extra;
                else if (value != 0) yield return label + " " + Tint(Stat(value), Green) + extra;

                float Resolve(string name)
                {
                    if (Names.Equals(name, "skillRank")) return rank;
                    if (name.StartsWith("skillRank", StringComparison.OrdinalIgnoreCase) && name.Length > 9)
                        return actor?.SkillRank(name.Substring(9)) ?? 1;
                    if (name.StartsWith("self.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(5);
                    if (name.StartsWith("target.", StringComparison.OrdinalIgnoreCase) ||
                        Names.Equals(name, "distance") || Names.Equals(name, "damageDealt") || Names.Equals(name, "behind"))
                    {
                        conditional = true;
                        return 0;
                    }
                    if (actor != null)
                    {
                        if (Names.Equals(name, "health")) return actor.Health;
                        if (actor.Variables.TryGetValue(name, out var variable)) return variable;
                        return actor.Stat(name);
                    }
                    if (Names.Equals(name, "level")) return 1;
                    if (book.Variables.TryGetValue(name, out float valueAtOne)) return valueAtOne;
                    return book.Stats.TryGetValue(name, out valueAtOne) ? valueAtOne : BattleActor.Default(name);
                }
            }
        }

        static string RankedText(string value, int rank)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string[] parts = value.Split(',');
            return parts[BattleRanks.Index(rank, parts.Length)].Trim();
        }

        static string Friendly(string text) => text.Replace("physicalAttack", "物攻").Replace("magicAttack", "法强")
            .Replace("maxHealth", "最大生命").Replace("maxMana", "最大法力").Replace("*", " × ");
    }
}

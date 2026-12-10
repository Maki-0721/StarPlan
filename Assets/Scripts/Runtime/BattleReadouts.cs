using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class BattleReadouts : IDisposable
    {
        const float PopupSeconds = .85f;
        const float PopupRise = 43f;
        const float PopupRow = 26f;
        static readonly Color32 Ally = new Color32(61, 191, 126, 255);
        internal static bool DamageNumbersEnabled { get; set; } = true;

        sealed class Bar
        {
            internal RectTransform Root;
            internal RectTransform Health;
            internal RectTransform Shield;
        }

        sealed class Popup
        {
            internal Text Label;
            internal BattleActor Recipient;
            internal Vector3 World;
            internal Color Color;
            internal float Started;
            internal int Lane;
            internal float Baseline;
            internal bool Damage;

            internal float Progress(float time) => (time - Started) / PopupSeconds;
            internal float Height(float time) => Baseline + PopupRise * Progress(time);
        }

        readonly RectTransform layer;
        readonly Camera camera;
        readonly Font font;
        readonly TrainingWorld world;
        readonly BattleTrial trial;
        readonly Dictionary<BattleActor, Bar> bars = new Dictionary<BattleActor, Bar>();
        readonly List<Popup> popups = new List<Popup>();
        readonly HashSet<BattleActor> active = new HashSet<BattleActor>();

        internal BattleReadouts(RectTransform layer, Camera camera, Font font, TrainingWorld world, BattleTrial trial)
        {
            this.layer = layer;
            this.camera = camera;
            this.font = font;
            this.world = world;
            this.trial = trial;
        }

        internal void Collect()
        {
            foreach (var feedback in trial.Session.HealthFeedback)
            {
                bool damage = feedback.Kind != BattleFeedbackKind.Heal;
                if (feedback.Amount <= 0 || (damage && !DamageNumbersEnabled) || !trial.Visible(feedback.Recipient)) continue;
                Vector3 ground = world.GroundPoint(feedback.Position);
                var at = trial.TryReadoutPoints(feedback.Recipient, out var feet, out var head)
                    ? ground + (head - feet) : ground + Vector3.up * 1.55f;
                var node = Rect("Combat float", layer);
                node.sizeDelta = new Vector2(150, 38);
                var label = node.gameObject.AddComponent<Text>();
                label.font = font;
                label.fontSize = feedback.Critical ? 27 : 24;
                label.fontStyle = FontStyle.Bold;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                label.supportRichText = false;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.text = (feedback.Critical ? "暴击 " : feedback.Kind == BattleFeedbackKind.Heal ? "+" : "") +
                    feedback.Amount.ToString("0", CultureInfo.InvariantCulture);
                var outline = node.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color32(21, 26, 29, 235);
                outline.effectDistance = new Vector2(1.25f, -1.25f);
                float now = Time.unscaledTime;
                float baseline = 19f;
                int lane = 0;
                foreach (var existing in popups)
                {
                    if (existing.Recipient != feedback.Recipient || existing.Progress(now) >= 1) continue;
                    lane = Mathf.Max(lane, existing.Lane + 1);
                    baseline = Mathf.Max(baseline, existing.Height(now) + PopupRow);
                }
                // Reuse proven free rows during sustained hits so the stack stays on screen.
                if (baseline >= 19 + PopupRow * 5)
                {
                    baseline = 19;
                    float next;
                    do
                    {
                        next = baseline;
                        foreach (var existing in popups)
                        {
                            if (existing.Recipient != feedback.Recipient || existing.Progress(now) >= 1) continue;
                            float row = existing.Height(now);
                            if (Mathf.Abs(row - next) < PopupRow) next = row + PopupRow;
                        }
                        if (next <= baseline) break;
                        baseline = next;
                    } while (true);
                }
                popups.Add(new Popup
                {
                    Label = label,
                    Recipient = feedback.Recipient,
                    World = at,
                    Color = feedback.Critical ? new Color32(255, 218, 120, 255) : FeedbackColor(feedback.Kind),
                    Started = now,
                    Lane = lane,
                    Baseline = baseline,
                    Damage = damage
                });
            }
        }

        internal void Render()
        {
            active.Clear();
            foreach (var actor in trial.Session.Actors)
            {
                if (!actor.Alive || !trial.Visible(actor) ||
                    !trial.TryReadoutPoints(actor, out _, out var head) || !Project(head, out Vector2 position)) continue;
                active.Add(actor);
                if (!bars.TryGetValue(actor, out var bar))
                {
                    bar = AddBar(actor.Team == trial.Player.Team);
                    bars.Add(actor, bar);
                }
                bar.Root.anchoredPosition = position;
                float total = Mathf.Max(1f, actor.MaxHealth);
                float health = Mathf.Clamp01(actor.Health / total);
                float shield = Mathf.Clamp01(actor.Shield / total);
                float shieldStart = Mathf.Min(health, 1f - shield);
                Fill(bar.Health, 0, health);
                Fill(bar.Shield, shieldStart, shieldStart + shield);
            }
            foreach (var actor in bars.Keys.Where(actor => !active.Contains(actor)).ToArray())
            {
                Object.Destroy(bars[actor].Root.gameObject);
                bars.Remove(actor);
            }

            for (int i = popups.Count - 1; i >= 0; i--)
            {
                var popup = popups[i];
                float now = Time.unscaledTime;
                float progress = popup.Progress(now);
                if (progress >= 1 || (popup.Damage && !DamageNumbersEnabled))
                {
                    Object.Destroy(popup.Label.gameObject);
                    popups.RemoveAt(i);
                    continue;
                }
                if (popup.Recipient.Alive && trial.Visible(popup.Recipient) && trial.TryReadoutPoints(popup.Recipient, out _, out var head))
                    popup.World = head;
                float horizontal = (popup.Lane % 3) switch { 1 => -15, 2 => 15, _ => 0 };
                popup.Label.enabled = Project(popup.World, out var basePosition);
                popup.Label.rectTransform.anchoredPosition = basePosition + new Vector2(horizontal, popup.Height(now));
                var color = popup.Color;
                color.a = 1f - Mathf.InverseLerp(.48f, 1, progress);
                popup.Label.color = color;
            }
        }

        Bar AddBar(bool ally)
        {
            var root = Rect("Unit health", layer);
            root.sizeDelta = new Vector2(66, 9);
            Image(root, new Color32(7, 10, 28, 232));
            var health = Rect("Health fill", root);
            Image(health, ally ? Ally : StarTheme.Red);
            var shield = Rect("Shield fill", root);
            Image(shield, new Color32(249, 249, 249, 255));
            return new Bar { Root = root, Health = health, Shield = shield };
        }

        static void Fill(RectTransform rect, float start, float end)
        {
            rect.anchorMin = new Vector2(start, 0);
            rect.anchorMax = new Vector2(end, 1);
            rect.offsetMin = new Vector2(start == 0 ? 1 : 0, 1);
            rect.offsetMax = new Vector2(end == 1 ? -1 : 0, -1);
            rect.gameObject.SetActive(end > start);
        }

        bool Project(Vector3 worldPosition, out Vector2 position)
        {
            var screen = camera.WorldToScreenPoint(worldPosition);
            if (screen.z <= 0 || screen.x < 0 || screen.y < 0 || screen.x > Screen.width || screen.y > Screen.height)
            {
                position = default;
                return false;
            }
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen, null, out position);
        }

        static Color FeedbackColor(BattleFeedbackKind kind) => kind switch
        {
            BattleFeedbackKind.Physical => new Color32(255, 164, 86, 255),
            BattleFeedbackKind.Magic => new Color32(126, 189, 255, 255),
            BattleFeedbackKind.Heal => new Color32(125, 241, 158, 255),
            _ => Color.white
        };

        static RectTransform Rect(string name, RectTransform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            return rect;
        }

        static void Image(RectTransform rect, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        public void Dispose()
        {
            foreach (var bar in bars.Values) Object.Destroy(bar.Root.gameObject);
            foreach (var popup in popups) Object.Destroy(popup.Label.gameObject);
            bars.Clear();
            popups.Clear();
        }
    }
}

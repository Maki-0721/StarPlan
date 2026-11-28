using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    public enum LayoutAnchor
    {
        TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight
    }

    public readonly struct LayoutBounds
    {
        public const LayoutAnchor ReadButtonAnchor = LayoutAnchor.BottomLeft;
        public const float ReadButtonX = 30.2f, ReadButtonY = 3.7f, ReadButtonW = 6.4f, ReadButtonH = 6.4f;

        public float X { get; }
        public float Y { get; }
        public float W { get; }
        public float H { get; }

        public bool IsFullyVisible => W > 0 && H > 0 && X >= 0 && Y >= 0 && X + W <= 100.0001f && Y + H <= 100.0001f;

        public static LayoutBounds DefaultReadButton => FromAnchor(ReadButtonAnchor, ReadButtonX, ReadButtonY, ReadButtonW, ReadButtonH);

        LayoutBounds(float x, float y, float w, float h)
        {
            X = x;
            Y = y;
            W = w;
            H = h;
        }

        public static LayoutBounds FromAnchor(LayoutAnchor anchor, float x, float y, float w, float h)
        {
            bool left = anchor == LayoutAnchor.TopLeft || anchor == LayoutAnchor.Left || anchor == LayoutAnchor.BottomLeft;
            bool right = anchor == LayoutAnchor.TopRight || anchor == LayoutAnchor.Right || anchor == LayoutAnchor.BottomRight;
            bool top = anchor == LayoutAnchor.TopLeft || anchor == LayoutAnchor.Top || anchor == LayoutAnchor.TopRight;
            bool bottom = anchor == LayoutAnchor.BottomLeft || anchor == LayoutAnchor.Bottom || anchor == LayoutAnchor.BottomRight;

            float leftEdge = left ? x : right ? 100 - x - w : 50 + x - w * .5f;
            float topEdge = top ? y : bottom ? 100 - y - h : 50 + y - h * .5f;
            return new LayoutBounds(leftEdge, topEdge, w, h);
        }
    }

    public sealed class LobbyLayoutElement
    {
        public LayoutAnchor? Anchor { get; internal set; }
        public float? X { get; internal set; }
        public float? Y { get; internal set; }
        public float? W { get; internal set; }
        public float? H { get; internal set; }
        public bool? Visible { get; internal set; }
        public string Text { get; internal set; }
        public Color? TextColor { get; internal set; }
        public Color? Color { get; internal set; }
        public string ImagePath { get; internal set; }
        public float? FontSize { get; internal set; }

        internal bool HasBounds => Anchor.HasValue || X.HasValue || Y.HasValue || W.HasValue || H.HasValue;

        internal void ClearBounds()
        {
            Anchor = null;
            X = Y = W = H = null;
        }

        internal static LobbyLayoutElement Merge(LobbyLayoutElement common, LobbyLayoutElement overrides)
        {
            if (common == null) return overrides;
            if (overrides == null) return common;
            return new LobbyLayoutElement
            {
                Anchor = overrides.Anchor ?? common.Anchor,
                X = overrides.X ?? common.X,
                Y = overrides.Y ?? common.Y,
                W = overrides.W ?? common.W,
                H = overrides.H ?? common.H,
                Visible = overrides.Visible ?? common.Visible,
                Text = overrides.Text ?? common.Text,
                TextColor = overrides.TextColor ?? common.TextColor,
                Color = overrides.Color ?? common.Color,
                ImagePath = overrides.ImagePath ?? common.ImagePath,
                FontSize = overrides.FontSize ?? common.FontSize
            };
        }
    }

    internal sealed class LayoutData
    {
        readonly Dictionary<string, LobbyLayoutElement> common;
        readonly Dictionary<string, LobbyLayoutElement> desktop;

        internal LayoutData(Dictionary<string, LobbyLayoutElement> common, Dictionary<string, LobbyLayoutElement> desktop)
        {
            this.common = common;
            this.desktop = desktop;
        }

        internal LobbyLayoutElement Element(string name, bool forDesktop)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (forDesktop && desktop.TryGetValue(name, out var overrides)) return overrides;
            return common.TryGetValue(name, out var element) ? element : null;
        }
    }
}


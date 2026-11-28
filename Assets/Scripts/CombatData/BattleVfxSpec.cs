using System;
using System.Collections.Generic;

namespace StarPlan
{
    public sealed class BattleVfxSpec
    {
        public string Kind { get; }
        public string Color { get; }
        public string Attach { get; }
        public string TexturePath { get; }
        public string PropPath { get; }
        public string PackageRoot { get; }
        public string PropAnim { get; }
        public float Scale { get; }
        public float PropScale { get; }
        public float? Time { get; }
        public float? Radius { get; }
        public float? InnerRadius { get; }
        public float? Width { get; }
        public float? Height { get; }
        public float? TrailLength { get; }
        public float? Angle { get; }
        public float? Rotation { get; }
        public float? Opacity { get; }
        public float? EdgeBrightness { get; }
        public float? PropTime { get; }
        public float? PropForward { get; }
        public float? PropYaw { get; }
        public float? PropSpin { get; }
        public int? Count { get; }

        internal static readonly string[] Numbers =
        {
            "vfxScale", "vfxTime", "vfxRadius", "vfxInnerRadius", "vfxWidth", "vfxHeight", "vfxTrailLength",
            "vfxAngle", "vfxRotation", "vfxOpacity", "vfxEdgeBrightness", "vfxCount", "propTime", "propScale",
            "propForward", "propYaw", "propSpin"
        };

        internal BattleVfxSpec(BattleEffect effect, IReadOnlyDictionary<string, float> values, string fallbackRoot)
        {
            Kind = effect.Text("vfx");
            Color = effect.VisualColor;
            Attach = effect.VisualAttach;
            TexturePath = effect.VisualTexture;
            PropPath = effect.VisualProp;
            PackageRoot = effect.VisualAssetRoot ?? fallbackRoot;
            PropAnim = effect.VisualPropAnim;
            Scale = Math.Max(0, Read("vfxScale") ?? 1);
            PropScale = Math.Max(0, Read("propScale") ?? 1);
            Time = Read("vfxTime");
            Radius = Read("vfxRadius");
            InnerRadius = Read("vfxInnerRadius");
            Width = Read("vfxWidth");
            Height = Read("vfxHeight");
            TrailLength = Read("vfxTrailLength");
            Angle = Read("vfxAngle");
            Rotation = Read("vfxRotation");
            Opacity = Read("vfxOpacity");
            EdgeBrightness = Read("vfxEdgeBrightness");
            PropTime = Read("propTime");
            PropForward = Read("propForward");
            PropYaw = Read("propYaw");
            PropSpin = Read("propSpin");
            float? count = Read("vfxCount");
            if (count.HasValue) Count = (int)Math.Min(int.MaxValue, Math.Max(0, Math.Round(count.Value)));

            float? Read(string key) => values.TryGetValue(key, out float value) ? value : (float?)null;
        }
    }
}

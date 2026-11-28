using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class BattleVfxTextures : IDisposable
    {
        internal enum Mask { Glow, Star, Dust, Arc, Rune, Ring, Shock, Beam, Pillar, Noise, Flare, Spark }

        static readonly string[] Names =
        {
            "glow_soft", "star_particle", "stardust", "slash_arc", "rune_circle", "ring_thin",
            "shock_ring", "beam_strip", "pillar_strip", "noise_tile", "flare_flipbook", "spark_flipbook"
        };
        readonly Texture2D[] defaults = new Texture2D[Names.Length];
        readonly Dictionary<string, Task<Texture2D>> custom = new Dictionary<string, Task<Texture2D>>(StringComparer.Ordinal);
        readonly List<Texture2D> generated = new List<Texture2D>();
        bool disposed;

        internal void WarmDefaults()
        {
            for (int i = 0; i < Names.Length; i++) Get((Mask)i);
        }

        internal async Task<IReadOnlyList<Texture2D>> PrepareAsync(IEnumerable<string> paths)
        {
            WarmDefaults();
            var ready = new List<Texture2D>(defaults);
            foreach (string path in paths)
            {
                if (disposed) break;
                if (!custom.TryGetValue(path, out var task)) custom[path] = task = Read(path);
                var texture = await task;
                if (texture) ready.Add(texture);
            }
            return ready;
        }

        internal Texture2D Get(Mask mask, string path = null)
        {
            if (path != null)
            {
                if (!custom.TryGetValue(path, out var task)) custom[path] = task = Read(path);
                if (task.Status == TaskStatus.RanToCompletion && task.Result) return task.Result;
            }
            int index = (int)mask;
            if (defaults[index]) return defaults[index];
            var texture = Resources.Load<Texture2D>("Vfx/" + Names[index]);
            if (!texture)
            {
                texture = Make(mask, Names[index]);
                generated.Add(texture);
            }
            return defaults[index] = texture;
        }

        async Task<Texture2D> Read(string path)
        {
            var texture = await StarHeroPreview.ReadImage(path);
            if (!disposed || !texture) return texture;
            Object.Destroy(texture);
            return null;
        }

        internal static bool IsFlipbook(Mask mask) => mask == Mask.Flare || mask == Mask.Spark;

        static Texture2D Make(Mask mask, string name)
        {
            const int cell = 64;
            int tiles = IsFlipbook(mask) ? 4 : 1;
            int size = cell * tiles;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x % cell + .5f) * (2f / cell) - 1;
                float v = (y % cell + .5f) * (2f / cell) - 1;
                float progress = (x / cell + (tiles - 1 - y / cell) * tiles) / 15f;
                float alpha = Sample(mask, u, v, progress);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255));
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Procedural " + name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        static float Crest(float distance, float center, float width) => Mathf.Clamp01(1 - Mathf.Abs(distance - center) / width);
        static float Peak(float x, float y) => Mathf.Pow(Mathf.Clamp01(1 - Mathf.Abs(x) * 1.1f - Mathf.Abs(y) * 1.1f), 5);

        static float Sample(Mask mask, float x, float y, float progress)
        {
            float r = Mathf.Sqrt(x * x + y * y);
            float border = Mathf.Clamp01((.98f - r) * 6f);
            float angle = Mathf.Atan2(y, x);
            float cross = Mathf.Max(Peak(x * 4, y), Peak(x, y * 4));
            switch (mask)
            {
                case Mask.Star: return border * (cross * 2.8f + Mathf.Pow(Mathf.Clamp01(1 - r), 6) * .62f);
                case Mask.Ring: return Crest(r, .84f, .042f) + Crest(r, .78f, .045f) * .31f;
                case Mask.Shock: return Crest(r, .81f, .12f) * (.7f + .3f * Mathf.Cos(angle * 9));
                case Mask.Rune:
                    float ticks = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 12)), 12);
                    float points = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 4)), 10);
                    return Crest(r, .91f, .025f) + .52f * Crest(r, .69f, .028f) + ticks * Crest(r, .81f, .066f) +
                        points * Crest(r, .59f, .08f) + .54f * Crest(r, .39f + .09f * Mathf.Cos(angle * 6), .026f);
                case Mask.Arc: return Crest(r, .69f, .23f) * (1 - Mathf.Abs(x)) * Mathf.Clamp01((y + .12f) * 5f);
                case Mask.Beam: return Mathf.Pow(Mathf.Clamp01(1 - Mathf.Abs(y)), 3);
                case Mask.Pillar: return Mathf.Pow(Mathf.Clamp01(1 - Mathf.Abs(x)), 4) * (1 - y) * .5f;
                case Mask.Flare: return border * (cross + Crest(r, .22f + .57f * progress, .11f)) * (1 - progress);
                case Mask.Spark: return border * (cross + Crest(r, .34f + .38f * progress, .08f) * .61f) * (1 - progress);
                case Mask.Dust:
                case Mask.Noise:
                    return border * (.48f + .22f * Mathf.Sin(x * 51 + y * 23) * Mathf.Cos(y * 47 - x * 19));
                default: return Mathf.Pow(Mathf.Clamp01(1 - r), 2.5f);
            }
        }

        public void Dispose()
        {
            disposed = true;
            foreach (var texture in generated) if (texture) Object.Destroy(texture);
            foreach (var task in custom.Values)
                if (task.Status == TaskStatus.RanToCompletion && task.Result) Object.Destroy(task.Result);
        }
    }
}

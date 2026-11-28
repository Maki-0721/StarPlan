using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal static class StarTheme
    {
        internal static readonly Color32 Space = new Color32(7, 10, 28, 255);
        internal static readonly Color32 Gold = new Color32(243, 217, 139, 255);
        internal static readonly Color32 Title = new Color32(246, 231, 184, 255);
        internal static readonly Color32 Ink = new Color32(238, 240, 255, 255);
        internal static readonly Color32 Muted = new Color32(167, 174, 207, 255);
        internal static readonly Color32 Blue = new Color32(142, 197, 255, 255);
        internal static readonly Color32 Red = new Color32(255, 156, 156, 255);
        internal static readonly Color32 Panel = new Color32(17, 19, 52, 148);
        internal static readonly Color32 Border = new Color32(243, 217, 139, 77);
        internal static readonly Color32 SolidPanel = new Color32(17, 19, 52, 255);

        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        static readonly Dictionary<(int, int), Sprite> panels = new Dictionary<(int, int), Sprite>();
        static Font heading;
        static Font body;
        static Sprite disk;

        internal static Font BodyFont => body ? body : body = Resources.Load<Font>("Fonts/NotoSansSC-Regular");
        internal static Font TitleFont => heading ? heading :
            heading = Resources.Load<Font>("Fonts/NotoSerifSC-Bold") ?? BodyFont;

        internal static RectTransform Node(RectTransform parent, string name, float left, float top, float right, float bottom)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(left, 1 - bottom);
            rect.anchorMax = new Vector2(right, 1 - top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        internal static RectTransform Square(RectTransform slot)
        {
            var square = Node(slot, "Square", 0, 0, 1, 1);
            square.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            return square;
        }

        internal static Sprite Art(string name)
        {
            if (sprites.TryGetValue(name, out var sprite)) return sprite;
            var resource = Resources.Load<Texture2D>("StarUI/" + name);
            if (resource)
                sprite = Sprite.Create(resource, new Rect(0, 0, resource.width, resource.height),
                    new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
            else
                sprite = name == "bg_nebula" || name == "mode_arena" ? Nebula() :
                    name.Contains("ring") || name.Contains("astrolabe") ? GeometryRing() : GeometryStar();
            sprites.Add(name, sprite);
            return sprite;
        }

        internal static Image Image(RectTransform node, string artName, Color? tint = null)
        {
            var image = node.gameObject.AddComponent<Image>();
            image.sprite = Art(artName);
            image.color = tint ?? Color.white;
            image.raycastTarget = false;
            return image;
        }

        internal static void PaintBackground(RectTransform node)
        {
            Image(Node(node, "Nebula", 0, 0, 1, 1), "bg_nebula");
            Node(node, "Stars", 0, 0, 1, 1).gameObject.AddComponent<LobbyStars>();
        }

        internal static Image PanelImage(RectTransform node, Color? color = null, float radius = 14)
        {
            var fill = node.gameObject.AddComponent<Image>();
            fill.sprite = PanelSprite(Mathf.RoundToInt(radius), 0);
            fill.type = UnityEngine.UI.Image.Type.Sliced;
            fill.color = color ?? Panel;
            fill.raycastTarget = false;
            var edge = Node(node, "Gold hairline", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            edge.sprite = PanelSprite(Mathf.RoundToInt(radius), 1);
            edge.type = UnityEngine.UI.Image.Type.Sliced;
            edge.color = Border;
            edge.raycastTarget = false;
            return fill;
        }

        internal static Sprite RoundFill(int radius) => PanelSprite(radius, 0);
        internal static Sprite RoundBorder(int radius) => PanelSprite(radius, 1);
        internal static Sprite GoldGradient(int radius) => PanelSprite(radius, 2);
        internal static Sprite GoldGlow(int radius) => PanelSprite(radius, 3);
        internal static Image Star(RectTransform node) => Image(node, "star_gold");

        internal static void Corners(RectTransform parent)
        {
            var first = Node(parent, "Left corner ornament", 0, 0, 0, 0);
            first.pivot = new Vector2(0, 1);
            first.sizeDelta = new Vector2(50, 50);
            first.anchoredPosition = new Vector2(-2, 2);
            Image(first, "panel_corner", new Color(1, 1, 1, .86f));
            var last = Node(parent, "Right corner ornament", 1, 1, 1, 1);
            last.pivot = new Vector2(0, 1);
            last.sizeDelta = new Vector2(50, 50);
            last.anchoredPosition = new Vector2(2, -2);
            Image(last, "panel_corner", new Color(1, 1, 1, .70f));
            last.localRotation = Quaternion.Euler(0, 0, 180);
            last.pivot = new Vector2(0, 1);
        }

        internal static Sprite Disk
        {
            get
            {
                if (!disk) disk = Raster(512, (x, y) => new Color(1, 1, 1,
                    Mathf.Clamp01((1 - new Vector2(x, y).magnitude) * 256)));
                return disk;
            }
        }

        internal static void RoundMask(RectTransform node)
        {
            var image = node.gameObject.AddComponent<Image>();
            image.sprite = Disk;
            image.raycastTarget = false;
            node.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        }

        internal static void Rotation(Component node, float signedPeriod) =>
            node.gameObject.AddComponent<StarOrbit>().Period = signedPeriod;

        internal static void Pulse(Graphic node, float minimum = .48f) =>
            node.gameObject.AddComponent<StarPulse>().Configure(node, minimum);

        internal static void Astrolabe(RectTransform parent, bool roomyInner = false)
        {
            Rotation(Image(Node(parent, "Astrolabe outer", 0, 0, 1, 1), "astrolabe_outer"), 90);
            Rotation(Image(Node(parent, "Astrolabe middle", .055f, .055f, .945f, .945f), "astrolabe_mid"), -40);
            float inset = roomyInner ? 0 : .10f;
            Image(Node(parent, "Astrolabe inner", inset, inset, 1 - inset, 1 - inset), "astrolabe_inner");
        }

        internal static void Constellation(RectTransform parent) => parent.gameObject.AddComponent<StarConstellation>();

        internal static string Role(string role) => role?.ToLowerInvariant() switch
        {
            "marksman" => "射手", "fighter" => "战士", "mage" => "法师", "jungle" => "打野",
            "tank" => "坦克", "support" => "辅助", "assassin" => "刺客", _ => role ?? ""
        };

        static Sprite PanelSprite(int radius, int style)
        {
            radius = Mathf.Clamp(radius, 2, 52);
            if (panels.TryGetValue((radius, style), out var existing)) return existing;
            int spread = style == 3 ? 13 : 0;
            int edge = radius + spread + 2;
            int size = edge * 2 + 3;
            var texture = Texture(size);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float ceiling = radius + spread;
                float dx = Mathf.Max(ceiling - x - .5f, x + .5f - (size - ceiling), 0);
                float dy = Mathf.Max(ceiling - y - .5f, y + .5f - (size - ceiling), 0);
                float distance = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                float alpha = Mathf.Clamp01(.5f - distance);
                Color tint = Color.white;
                if (style == 1) alpha -= Mathf.Clamp01(-.5f - distance);
                if (style == 2)
                    tint = Color.Lerp(new Color32(193, 146, 74, 255), new Color32(255, 236, 178, 255), y / (float)(size - 1));
                if (style == 3)
                {
                    tint = Gold;
                    float falloff = Mathf.Clamp01(1 - Mathf.Max(0, distance) / spread);
                    alpha = falloff * falloff * .42f;
                }
                tint.a = alpha;
                pixels[y * size + x] = tint;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            existing = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100, 0,
                SpriteMeshType.FullRect, new Vector4(edge, edge, edge, edge));
            panels.Add((radius, style), existing);
            return existing;
        }

        static uint StableHash(string id)
        {
            unchecked
            {
                uint value = 2166136261;
                foreach (char c in id ?? "") value = (value ^ c) * 16777619;
                return value;
            }
        }

        internal static Sprite Planet(string id)
        {
            uint palette = StableHash(id) % 6;
            string key = "planet/" + palette;
            if (sprites.TryGetValue(key, out var existing)) return existing;
            Color light = Color.Lerp(Blue, Gold, palette / 5f);
            Color shade = Color.Lerp(new Color32(14, 23, 65, 255), light, .15f);
            var sun = new Vector3(-.58f, .61f, .57f).normalized;
            return sprites[key] = Raster(128, (x, y) =>
            {
                float radius = new Vector2(x, y).magnitude;
                float z = Mathf.Sqrt(Mathf.Max(0, 1 - radius * radius));
                float illumination = Mathf.Clamp01(Vector3.Dot(new Vector3(x, y, z), sun));
                Color color = Color.Lerp(shade, light, Mathf.SmoothStep(0, 1, illumination));
                color = Color.Lerp(color, Title, Mathf.Pow(illumination, 20) * .24f);
                color.a = Mathf.Clamp01(.5f + (1 - radius) * 64);
                return color;
            });
        }

        internal static void MapNebula(RectTransform parent, string id)
        {
            uint hash = StableHash(id);
            var spot = Node(parent, "Map nebula", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            spot.texture = Art("bg_nebula").texture;
            spot.uvRect = new Rect((hash & 255) / 255f * .56f, ((hash >> 8) & 255) / 255f * .58f, .44f, .42f);
            spot.raycastTarget = false;
        }

        static Sprite Nebula() => Raster(192, (x, y) =>
        {
            float cloud = Mathf.Exp(-3f * ((x + .75f) * (x + .75f) + (y - .5f) * (y - .5f)));
            float mist = Mathf.Exp(-4f * ((x - .63f) * (x - .63f) + (y - .22f) * (y - .22f)));
            return Color.Lerp(Color.Lerp(Space, new Color32(110, 72, 190, 255), cloud * .38f),
                new Color32(199, 125, 186, 255), mist * .34f);
        });

        static Sprite GeometryRing() => Raster(128, (x, y) =>
        {
            float r = new Vector2(x, y).magnitude;
            Color color = Gold;
            color.a = Mathf.Clamp01(1.4f - Mathf.Abs(r - .89f) * 70);
            return color;
        });

        static Sprite GeometryStar() => Raster(64, (x, y) =>
        {
            Color color = Gold;
            color.a = Mathf.Clamp01((.91f - Mathf.Pow(Mathf.Abs(x), .60f) -
                Mathf.Pow(Mathf.Abs(y), .60f)) * 18);
            return color;
        });

        static Sprite Raster(int size, Func<float, float, Color> shade)
        {
            var texture = Texture(size);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = shade(2 * (x + .5f) / size - 1, 2 * (y + .5f) / size - 1);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                100, 0, SpriteMeshType.FullRect);
        }

        static Texture2D Texture(int size) => new Texture2D(size, size, TextureFormat.RGBA32, false)
        { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
    }

    internal sealed class StarOrbit : MonoBehaviour
    {
        internal float Period;
        void Update()
        {
            if (Period != 0) transform.localRotation = Quaternion.Euler(0, 0, Time.unscaledTime * 360 / Period);
        }
    }

    internal sealed class StarPulse : MonoBehaviour
    {
        Graphic art;
        Color tint;
        float min;
        internal void Configure(Graphic graphic, float minimum) { art = graphic; tint = art.color; min = minimum; }
        void Update()
        {
            if (!art) return;
            Color color = tint;
            color.a *= Mathf.Lerp(min, 1, .5f + .5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2 / 3));
            art.color = color;
        }
    }

    internal sealed class StarConstellation : MaskableGraphic
    {
        static readonly Vector2[] Path =
        {
            new Vector2(.05f,.30f), new Vector2(.26f,.72f), new Vector2(.44f,.43f),
            new Vector2(.63f,.52f), new Vector2(.76f,.18f), new Vector2(.97f,.63f)
        };
        protected override void Awake() { base.Awake(); raycastTarget = false; }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            for (int i = 0; i < Path.Length; i++)
            {
                Vector2 point = new Vector2(rect.xMin + rect.width * Path[i].x, rect.yMin + rect.height * Path[i].y);
                float radius = i == 1 || i == 4 ? 4 : 2.7f;
                Quad(mesh, point - Vector2.right * radius, point + Vector2.up * radius,
                    point + Vector2.right * radius, point - Vector2.up * radius, StarTheme.Gold);
                if (i == 0) continue;
                Vector2 last = new Vector2(rect.xMin + rect.width * Path[i - 1].x, rect.yMin + rect.height * Path[i - 1].y);
                Vector2 along = point - last;
                Vector2 perpendicular = new Vector2(-along.y, along.x).normalized * .6f;
                Quad(mesh, last - perpendicular, last + perpendicular, point + perpendicular, point - perpendicular,
                    new Color32(243, 217, 139, 102));
            }
        }

        static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero); mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero); mesh.AddVert(d, tint, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}

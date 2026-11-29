using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class SplashBackdrop
    {
        static Texture2D vignetteTexture;
        readonly RectTransform root;
        readonly RawImage splash;
        readonly AspectRatioFitter aspect;
        readonly bool soften;
        Texture2D source;
        RenderTexture softened;

        internal SplashBackdrop(RectTransform parent, bool soften = false)
        {
            this.soften = soften;
            root = StarTheme.Node(parent, "Fullscreen splash background", 0, 0, 1, 1);
            var picture = StarTheme.Node(root, "Background illustration", 0, 0, 1, 1);
            splash = picture.gameObject.AddComponent<RawImage>();
            splash.color = soften ? new Color(.54f, .54f, .57f, 1) : new Color(.84f, .84f, .89f, 1);
            splash.raycastTarget = false;
            aspect = picture.gameObject.AddComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            var edge = StarTheme.Node(root, "Background vignette", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            edge.texture = Vignette();
            edge.raycastTarget = false;
            Set(null);
        }

        internal void Set(Texture2D art)
        {
            splash.texture = soften && art ? Soften(art) : art;
            if (art) aspect.aspectRatio = (float)art.width / art.height;
            else ReleaseSoftened();
            root.gameObject.SetActive(art);
        }

        internal void Dispose()
        {
            splash.texture = null;
            ReleaseSoftened();
        }

        Texture Soften(Texture2D art)
        {
            if (source == art && softened && softened.IsCreated()) return softened;

            int width = Mathf.Max(1, art.width / 4), height = Mathf.Max(1, art.height / 4);
            if (!softened || softened.width != width || softened.height != height)
            {
                ReleaseSoftened();
                softened = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
                {
                    name = "Soft lobby illustration",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
            }

            // Two half-size bilinear passes soften the art once when the source changes.
            var half = RenderTexture.GetTemporary(Mathf.Max(1, art.width / 2), Mathf.Max(1, art.height / 2),
                0, RenderTextureFormat.ARGB32);
            half.filterMode = FilterMode.Bilinear;
            var active = RenderTexture.active;
            try
            {
                Graphics.Blit(art, half);
                Graphics.Blit(half, softened);
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(half);
            }
            source = art;
            return softened;
        }

        void ReleaseSoftened()
        {
            source = null;
            if (!softened) return;
            softened.Release();
            Object.Destroy(softened);
            softened = null;
        }

        static Texture2D Vignette()
        {
            if (vignetteTexture) return vignetteTexture;
            const int side = 64;
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float u = (float)x / (side - 1);
                    float v = (float)y / (side - 1);
                    float distance = new Vector2((u - .63f) * 1.75f, (v - .5f) * 1.45f).magnitude;
                    float alpha = Mathf.SmoothStep(0, .60f, Mathf.InverseLerp(.23f, 1.08f, distance));
                    pixels[y * side + x] = new Color32(7, 9, 28, (byte)Mathf.RoundToInt(alpha * 255));
                }
            vignetteTexture = new Texture2D(side, side, TextureFormat.RGBA32, false)
            {
                name = "Splash edge shading",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            vignetteTexture.SetPixels32(pixels);
            vignetteTexture.Apply(false, true);
            return vignetteTexture;
        }
    }
}

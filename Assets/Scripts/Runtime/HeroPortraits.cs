using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class HeroPortraits : IDisposable
    {
        readonly struct Portrait
        {
            internal readonly Texture2D Texture;
            internal readonly bool Generated, Splash;
            internal Portrait(Texture2D texture, bool generated, bool splash = false)
            {
                Texture = texture;
                Generated = generated;
                Splash = splash;
            }
        }

        const int Layer = 31;
        const int Resolution = 384;
        readonly Dictionary<(HeroPack, SkinPack), Task<Portrait>> images =
            new Dictionary<(HeroPack, SkinPack), Task<Portrait>>();
        readonly SemaphoreSlim renderSlot = new SemaphoreSlim(1, 1);
        readonly List<(HeroPack, SkinPack)> stale = new List<(HeroPack, SkinPack)>();
        GameObject stage;
        Camera camera;
        RenderTexture target;
        int generation;
        bool disposed;

        internal void Forget(HeroPack hero = null)
        {
            if (hero == null)
            {
                generation++;
                foreach (var loading in images.Values) _ = Free(loading);
                images.Clear();
                return;
            }
            foreach (var key in images.Keys)
                if (key.Item1 == hero) stale.Add(key);
            foreach (var key in stale)
            {
                _ = Free(images[key]);
                images.Remove(key);
            }
            stale.Clear();
        }

        async Task<Portrait> Read(HeroPack hero, SkinPack skin, int request)
        {
            var texture = await StarHeroPreview.ReadImage(hero.SplashFor(skin));
            if (texture) return new Portrait(texture, false, true);
            if (!IsCurrent(request)) return default;
            texture = await StarHeroPreview.ReadImage(skin?.PortraitPath);
            if (!texture && hero.PortraitPath != skin?.PortraitPath && IsCurrent(request))
                texture = await StarHeroPreview.ReadImage(hero.PortraitPath);
            if (texture) return new Portrait(texture, false);
            string path = skin?.Cube == true ? null : skin?.ModelPath ?? hero.ModelPath;
            if (path == null || !IsCurrent(request)) return default;
            await renderSlot.WaitAsync();
            try
            {
                if (!IsCurrent(request)) return default;
                texture = await Capture(path, hero, skin, request);
                return new Portrait(texture, true);
            }
            catch (Exception error)
            {
                if (IsCurrent(request))
                    Debug.LogWarning("[StarPlan] 无法生成模型头像 — " + Path.GetFileName(path) + "：" + error.GetType().Name);
                return default;
            }
            finally { renderSlot.Release(); }
        }

        bool IsCurrent(int request) => !disposed && request == generation;

        async Task<Texture2D> Capture(string path, HeroPack hero, SkinPack skin, int request)
        {
            EnsureStage();
            var model = new GameObject("Portrait model").transform;
            model.SetParent(stage.transform, false);
            GltfImport loaded = null;
            HeroAppearance appearance = null;
            try
            {
                string root = skin?.ModelPath != null ? skin.PackageRoot : hero.PackageRoot;
                loaded = await PackModel.LoadAsync(path, root, model, true);
                if (!model || !IsCurrent(request)) return null;
                foreach (var node in model.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = Layer;
                var nodes = new ModelNodes(model, skin?.HiddenModelNodes ?? hero.HiddenModelNodes);
                var battle = hero.Battle;
                BattleState state = null;
                if (battle.StartState != null && battle.States.TryGetValue(battle.StartState, out state))
                    nodes.Apply(new[] { state });
                appearance = await HeroAppearance.ApplyAsync(model, hero, skin);
                if (!model || !IsCurrent(request)) return null;
                float yaw = hero.ModelYawFor(skin);
                model.localRotation = Quaternion.Euler(0, yaw, 0);
                new PackAnimationPlayer(model, hero.Animations, skin?.Animations, yaw).Loop("idle", state?.Idle, true);
                return PositionCamera(model, hero.PortraitYawFor(skin)) ? Render() : null;
            }
            finally
            {
                if (model)
                {
                    model.gameObject.SetActive(false);
                    Object.Destroy(model.gameObject);
                }
                appearance?.Dispose();
                loaded?.Dispose();
            }
        }

        bool PositionCamera(Transform model, float yaw)
        {
            Bounds bounds = default;
            bool found = false;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>())
            {
                if (!renderer.enabled || renderer.forceRenderingOff) continue;
                if (!found) bounds = renderer.bounds;
                else bounds.Encapsulate(renderer.bounds);
                found = true;
            }
            float height = bounds.size.y;
            if (!found || height <= .001f || float.IsNaN(height) || float.IsInfinity(height)) return false;
            var chest = new BattleVfxRig(model).Find("chest");
            var focus = new Vector3(chest ? chest.position.x : bounds.center.x, bounds.min.y + height * .745f, bounds.center.z);
            float distance = Mathf.Max(3, bounds.size.magnitude * 2);
            var from = Quaternion.Euler(0, yaw, 0) * new Vector3(.20f, .045f, 1).normalized;
            camera.transform.SetPositionAndRotation(focus + from * distance, Quaternion.LookRotation(-from, Vector3.up));
            camera.farClipPlane = distance * 2;
            camera.orthographicSize = height * .34f;
            return true;
        }

        Texture2D Render()
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false)
            {
                name = "Generated hero portrait",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            try
            {
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, Resolution, Resolution), 0, 0, false);
                image.Apply(false, true);
                return image;
            }
            catch
            {
                Object.Destroy(image);
                throw;
            }
            finally { RenderTexture.active = previous; }
        }

        void EnsureStage()
        {
            if (stage) return;
            stage = new GameObject("Hero portrait capture");
            stage.transform.position = new Vector3(-3400, 1700, -3400);
            var lens = new GameObject("Hero portrait camera", typeof(Camera));
            lens.transform.SetParent(stage.transform, false);
            camera = lens.GetComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.cullingMask = 1 << Layer;
            camera.nearClipPlane = .03f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            target = new RenderTexture(Resolution, Resolution, 16, RenderTextureFormat.ARGB32) { name = "Hero portrait capture" };
            camera.targetTexture = target;
            AddLight(new Vector3(-.3f, -.4f, -1), new Color(1, .91f, .79f), 1.5f);
            AddLight(new Vector3(.65f, -.2f, -.55f), new Color(.66f, .76f, 1), 1f);
        }

        void AddLight(Vector3 direction, Color color, float intensity)
        {
            var node = new GameObject("Hero portrait light", typeof(Light));
            node.transform.SetParent(stage.transform, false);
            node.transform.localRotation = Quaternion.LookRotation(direction, Vector3.up);
            var lamp = node.GetComponent<Light>();
            lamp.type = LightType.Directional;
            lamp.cullingMask = 1 << Layer;
            lamp.shadows = LightShadows.None;
            lamp.color = color;
            lamp.intensity = intensity;
        }

        internal async void Apply(RawImage view, Image sky, Text glyph, HeroPack hero, SkinPack skin,
            Func<bool> current = null, float aspect = 1)
        {
            if (disposed || hero == null) return;
            var key = (hero, skin);
            if (!images.TryGetValue(key, out var load)) images.Add(key, load = Read(hero, skin, generation));
            var art = await load;
            if (disposed || !view || !art.Texture || current?.Invoke() == false ||
                !images.TryGetValue(key, out var latest) || latest != load) return;
            view.texture = art.Texture;
            view.uvRect = art.Splash ? StarHeroPreview.SplashCrop(art.Texture, aspect, hero.SplashFocusFor(skin)) :
                StarHeroPreview.CenterCrop(art.Texture, aspect);
            view.enabled = true;
            if (sky) sky.enabled = art.Generated;
            if (glyph) glyph.enabled = false;
        }

        static async Task Free(Task<Portrait> work)
        {
            var art = await work;
            if (art.Texture) Object.Destroy(art.Texture);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Forget();
            if (camera) camera.targetTexture = null;
            if (target) { target.Release(); Object.Destroy(target); }
            if (stage) Object.Destroy(stage);
        }
    }

    internal sealed class HeroPortraitBadge
    {
        readonly Image planet, sky;
        readonly Text glyph;
        readonly RawImage art;
        Material fallen;
        int revision;

        internal HeroPortraitBadge(RectTransform slot, int textSize, string artNode = "Portrait art")
        {
            var circle = StarTheme.Node(slot, "Portrait mask", .06f, .06f, .94f, .94f);
            StarTheme.RoundMask(circle);
            planet = StarTheme.Node(circle, "Portrait planet", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            planet.raycastTarget = false;
            sky = StarTheme.Image(StarTheme.Node(circle, "Portrait starfield", 0, 0, 1, 1), "bg_nebula");
            glyph = StarTheme.Node(circle, "Portrait initial", 0, 0, 1, 1).gameObject.AddComponent<Text>();
            glyph.font = StarTheme.TitleFont ?? StarTheme.BodyFont;
            glyph.fontSize = textSize;
            glyph.color = StarTheme.Title;
            glyph.alignment = TextAnchor.MiddleCenter;
            glyph.verticalOverflow = VerticalWrapMode.Overflow;
            glyph.raycastTarget = false;
            art = StarTheme.Node(circle, artNode, 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            art.raycastTarget = false;
            StarTheme.Image(StarTheme.Node(slot, "Portrait rim", -.05f, -.05f, 1.05f, 1.05f), "skill_ring");
            Clear();
        }

        internal void Set(HeroPortraits cache, HeroPack hero, SkinPack skin)
        {
            Clear();
            string name = skin?.Name ?? hero.Name;
            int version = revision;
            glyph.text = string.IsNullOrEmpty(name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(name);
            planet.sprite = StarTheme.Planet(skin?.Id ?? hero.Id);
            cache.Apply(art, sky, glyph, hero, skin, () => revision == version);
        }

        internal void Clear()
        {
            revision++;
            art.texture = null;
            art.enabled = sky.enabled = false;
            glyph.enabled = true;
        }

        internal void SetFallen(Material grayscale)
        {
            if (fallen == grayscale) return;
            fallen = grayscale;
            art.material = planet.material = sky.material = grayscale;
            art.color = planet.color = sky.color = grayscale ? new Color32(183, 183, 183, 255) : Color.white;
            glyph.color = grayscale ? new Color32(185, 185, 185, 255) : StarTheme.Title;
        }
    }
}

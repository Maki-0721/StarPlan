using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class StarHeroPreview : IDisposable
    {
        const int PreviewLayer = 30;
        const int Resolution = 512;
        static int stageIndex;
        readonly Image fill;
        readonly RawImage portrait, model;
        readonly Text initial;
        Texture2D portraitTexture;
        GameObject stage, current;
        Camera camera;
        RenderTexture target;
        GltfImport modelAsset;
        HeroAppearance modelAppearance;
        HeroPack hero;
        SkinPack skin;
        float angle;
        bool dragging, disposed;
        int selectionVersion;

        internal RectTransform Root { get; }

        internal StarHeroPreview(RectTransform parent, bool interactive = false)
        {
            Root = StarTheme.Node(parent, "Hero star preview", 0, 0, 1, 1);
            var circle = StarTheme.Square(Root);
            circle.name = "Hero astrolabe";
            StarTheme.Astrolabe(circle);
            var portraitFrame = StarTheme.Node(circle, "Round hero portrait", .17f, .17f, .83f, .83f);
            StarTheme.RoundMask(portraitFrame);
            fill = StarTheme.Node(portraitFrame, "Portrait tint", 0, 0, 1, 1).gameObject.AddComponent<Image>();
            fill.raycastTarget = interactive;
            initial = StarTheme.Node(portraitFrame, "Hero initial", .10f, .10f, .90f, .90f).gameObject.AddComponent<Text>();
            initial.font = StarTheme.TitleFont;
            initial.color = StarTheme.Title;
            initial.fontSize = 118;
            initial.resizeTextForBestFit = true;
            initial.resizeTextMinSize = 24;
            initial.resizeTextMaxSize = 150;
            initial.alignment = TextAnchor.MiddleCenter;
            initial.raycastTarget = false;
            portrait = StarTheme.Node(portraitFrame, "Portrait art", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            portrait.raycastTarget = interactive;
            model = StarTheme.Node(portraitFrame, "Live hero model", 0, 0, 1, 1).gameObject.AddComponent<RawImage>();
            model.raycastTarget = interactive;
            model.enabled = false;
            portrait.enabled = false;

            var driver = Root.gameObject.AddComponent<StarHeroPreviewInput>();
            driver.Initialize(this, interactive);
            Root.gameObject.SetActive(false);
        }

        internal void Set(HeroPack nextHero, SkinPack nextSkin = null)
        {
            if (disposed || ReferenceEquals(hero, nextHero) && ReferenceEquals(skin, nextSkin)) return;
            hero = nextHero;
            skin = nextHero == null ? null : nextSkin;
            int version = ++selectionVersion;
            ReleaseArt();
            angle = 0;
            dragging = false;
            Root.gameObject.SetActive(hero != null);
            if (hero != null)
            {
                initial.text = string.IsNullOrEmpty(hero.Name) ? "?" : StringInfo.GetNextTextElement(hero.Name);
                initial.enabled = true;
                fill.sprite = StarTheme.Planet(hero.Id);
                fill.color = Color.white;
                _ = LoadPortrait(hero, skin, version);
                if (skin?.Cube != true && (skin?.ModelPath ?? hero.ModelPath) != null)
                    _ = LoadModel(hero, skin, version);
            }
        }

        async Task LoadPortrait(HeroPack selected, SkinPack variation, int version)
        {
            string selectedImage = variation?.PortraitPath;
            Texture2D art = await ReadImage(selectedImage);
            if (!art && IsCurrent(version) && selected.PortraitPath != selectedImage)
                art = await ReadImage(selected.PortraitPath);
            if (!art) return;
            if (!IsCurrent(version) || current)
            {
                Object.Destroy(art);
                return;
            }
            portraitTexture = art;
            portrait.texture = art;
            var crop = CenterCrop(art, 1);
            portrait.uvRect = crop;
            portrait.enabled = true;
            initial.enabled = false;
        }

        async Task LoadModel(HeroPack selected, SkinPack variation, int version)
        {
            EnsureStage();
            var candidate = new GameObject("Hero turntable");
            candidate.transform.SetParent(stage.transform, false);
            candidate.transform.localPosition = Vector3.forward * 40;
            var content = new GameObject("Pack hero");
            content.transform.SetParent(candidate.transform, false);
            GltfImport loaded = null;
            HeroAppearance appearance = null;
            try
            {
                string path = variation?.ModelPath ?? selected.ModelPath;
                string root = variation?.ModelPath != null ? variation.PackageRoot : selected.PackageRoot;
                loaded = await PackModel.LoadAsync(path, root, content.transform, true);
                if (!IsCurrent(version)) return;
                foreach (var child in content.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = PreviewLayer;
                var nodes = new ModelNodes(content.transform, variation?.HiddenModelNodes ?? selected.HiddenModelNodes);
                var definitions = selected.Battle;
                BattleState initialState = null;
                if (definitions.StartState != null && definitions.States.TryGetValue(definitions.StartState, out initialState))
                    nodes.Apply(new[] { initialState });
                appearance = await HeroAppearance.ApplyAsync(content.transform, selected, variation);
                if (!IsCurrent(version)) return;
                candidate.transform.localPosition = Vector3.zero;
                SetIdleMotion(content.transform, selected, variation, initialState);
                if (!FrameModel(content.transform)) return;
                current = candidate;
                modelAsset = loaded;
                modelAppearance = appearance;
                loaded = null;
                appearance = null;
                candidate = null;
                fill.sprite = null;
                fill.color = new Color32(24, 26, 65, 130);
                model.enabled = true;
                portrait.enabled = false;
                initial.enabled = false;
                if (portraitTexture)
                {
                    Object.Destroy(portraitTexture);
                    portraitTexture = null;
                    portrait.texture = null;
                }
            }
            catch (Exception error)
            {
                if (IsCurrent(version))
                    Debug.LogWarning("[StarPlan] 预览模型无法显示，使用人物头像。 " + error.Message);
            }
            finally
            {
                if (candidate)
                {
                    candidate.SetActive(false);
                    Object.Destroy(candidate);
                }
                loaded?.Dispose();
                appearance?.Dispose();
            }
        }

        static void SetIdleMotion(Transform content, HeroPack actor, SkinPack appearance, BattleState initialState)
        {
            string action = string.IsNullOrEmpty(initialState?.Idle) ? "idle" : initialState.Idle;
            string clip = null;
            if (appearance != null) appearance.Animations.TryGetValue(action, out clip);
            if (clip == null) actor.Animations.TryGetValue(action, out clip);
            clip ??= action;
            foreach (var animation in content.GetComponentsInChildren<Animation>())
            {
                var motion = animation[clip];
                if (motion == null) continue;
                animation.cullingType = AnimationCullingType.AlwaysAnimate;
                motion.wrapMode = WrapMode.Loop;
                animation.Play(clip);
                animation.Sample();
            }
        }

        bool FrameModel(Transform content)
        {
            var renderers = content.GetComponentsInChildren<Renderer>()
                .Where(renderer => renderer.enabled && !renderer.forceRenderingOff).ToArray();
            if (renderers.Length == 0) return false;
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            float height = bounds.size.y;
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            float size = Mathf.Max(height, width);
            if (size <= .001f || float.IsInfinity(size) || float.IsNaN(size)) return false;
            float scale = 2.45f / size;
            content.localPosition = (stage.transform.position - bounds.center) * scale;
            content.localScale = Vector3.one * scale;
            return true;
        }

        void EnsureStage()
        {
            if (stage) return;
            stage = new GameObject("Isolated hero preview scene");
            stage.transform.position = new Vector3(-3000 - 24 * (stageIndex++ % 100), 1500, -3000);
            var cameraObject = new GameObject("Star preview camera", typeof(Camera));
            cameraObject.transform.SetParent(stage.transform, false);
            cameraObject.transform.localPosition = new Vector3(0, .34f, 5.8f);
            cameraObject.transform.localRotation = Quaternion.LookRotation(-cameraObject.transform.localPosition, Vector3.up);
            camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 1.52f;
            camera.nearClipPlane = .12f;
            camera.farClipPlane = 12;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.cullingMask = 1 << PreviewLayer;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            target = new RenderTexture(Resolution, Resolution, 16, RenderTextureFormat.ARGB32)
            { name = "Hero preview", filterMode = FilterMode.Bilinear };
            camera.targetTexture = target;
            model.texture = target;
            AddLight("Preview key light", new Vector3(-2, 2.5f, 3), new Color(1, .86f, .68f), 2.5f);
            AddLight("Preview fill light", new Vector3(2, .5f, 1.8f), new Color(.68f, .79f, 1), 2);
            AddLight("Preview back light", new Vector3(0, 1.25f, -2.3f), new Color(.74f, .62f, 1), 1.6f);
        }

        void AddLight(string name, Vector3 at, Color tint, float brightness)
        {
            var lamp = new GameObject(name, typeof(Light));
            lamp.transform.SetParent(stage.transform, false);
            lamp.transform.localPosition = at;
            var light = lamp.GetComponent<Light>();
            light.type = LightType.Point;
            light.cullingMask = 1 << PreviewLayer;
            light.color = tint;
            light.range = 9;
            light.intensity = brightness;
        }

        internal void Tick()
        {
            if (!current || !camera || !model.isActiveAndEnabled) return;
            if (!dragging) angle = Mathf.Repeat(angle + Time.unscaledDeltaTime * 9, 360);
            current.transform.localRotation = Quaternion.Euler(0, angle, 0);
            camera.Render();
        }

        internal void SetDragging(bool value) => dragging = value;
        internal void Drag(float x) => angle = Mathf.Repeat(angle - x * .65f, 360);

        bool IsCurrent(int version) => !disposed && version == selectionVersion;

        void ReleaseArt()
        {
            portrait.enabled = model.enabled = false;
            portrait.texture = null;
            if (portraitTexture) Object.Destroy(portraitTexture);
            portraitTexture = null;
            if (current)
            {
                current.SetActive(false);
                Object.Destroy(current);
            }
            current = null;
            modelAppearance?.Dispose();
            modelAppearance = null;
            modelAsset?.Dispose();
            modelAsset = null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ReleaseArt();
            if (camera) camera.targetTexture = null;
            if (target)
            {
                target.Release();
                Object.Destroy(target);
            }
            if (stage) Object.Destroy(stage);
            if (Root) Object.Destroy(Root.gameObject);
        }

        internal static async Task<Texture2D> ReadImage(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Texture2D texture = null;
            try
            {
                byte[] data = await Task.Run(() => File.ReadAllBytes(path));
                texture = new Texture2D(2, 2) { filterMode = FilterMode.Bilinear };
                if (ImageConversion.LoadImage(texture, data, true)) return texture;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is UnityException || error is ArgumentException) { }
            if (texture) Object.Destroy(texture);
            return null;
        }

        internal static Rect CenterCrop(Texture texture, float targetAspect)
        {
            float aspect = (float)texture.width / texture.height / targetAspect;
            return aspect >= 1 ? new Rect((1 - 1 / aspect) / 2, 0, 1 / aspect, 1) :
                new Rect(0, (1 - aspect) / 2, 1, aspect);
        }
    }

    internal sealed class StarHeroPreviewInput : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        StarHeroPreview preview;
        bool interactive;
        internal void Initialize(StarHeroPreview owner, bool drag)
        {
            preview = owner;
            interactive = drag;
        }

        void LateUpdate() => preview.Tick();
        void OnDisable() => preview?.SetDragging(false);
        public void OnBeginDrag(PointerEventData eventData)
        {
            if (interactive && eventData.button == PointerEventData.InputButton.Left) preview.SetDragging(true);
        }
        public void OnDrag(PointerEventData eventData)
        {
            if (interactive && eventData.button == PointerEventData.InputButton.Left) preview.Drag(eventData.delta.x);
        }
        public void OnEndDrag(PointerEventData eventData) => preview.SetDragging(false);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed partial class BattleVfx : IDisposable
    {
        enum Kind { None, Projectile, Slash, GroundRing, Impact, Pillar, Shield, Aura, HealSparkle, DashTrail, StunStars, Field, Beam }
        const int ParticleLimit = 32;

        sealed class Effect
        {
            internal BattleVfxSpec Spec;
            internal BattleActor Source, Target;
            internal Vector3 From, Position, Direction, LaunchPosition, LaunchOffset;
            internal Kind Kind;
            internal Color Color;
            internal float Started, Duration, PropDuration, Radius, Width, LastSample;
            internal int Revision, Tick, Samples, HistoryNext;
            internal bool AttachLaunch, Travelling, Seen;
            internal long SightTick;
            internal Vector3 TravelEnd;
            internal float TravelArc, InitialTravel, LastArc, NextArc;
            internal BattlePlayEvent PendingSound;
            internal readonly Vector3[] History = new Vector3[ParticleLimit];
            internal Transform Prop;
        }

        sealed class Batch : IDisposable
        {
            readonly GameObject root;
            readonly MeshRenderer renderer;
            readonly Material material;
            readonly Mesh mesh;
            readonly List<Vector3> vertices = new List<Vector3>(256);
            readonly List<Vector2> uv = new List<Vector2>(256);
            readonly List<Color32> colors = new List<Color32>(256);
            readonly List<int> triangles = new List<int>(384);

            internal Batch(Transform parent, Texture texture, Shader shader)
            {
                root = new GameObject("Effect batch " + texture.name, typeof(MeshFilter), typeof(MeshRenderer));
                root.transform.SetParent(parent, false);
                root.layer = parent.gameObject.layer;
                renderer = root.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
                material = new Material(shader) { mainTexture = texture };
                renderer.sharedMaterial = material;
                mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
                mesh.MarkDynamic();
                root.GetComponent<MeshFilter>().sharedMesh = mesh;
            }

            internal void Clear()
            {
                vertices.Clear();
                uv.Clear();
                colors.Clear();
                triangles.Clear();
            }

            internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Rect rect)
            {
                int i = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                uv.Add(new Vector2(rect.xMin, rect.yMin)); uv.Add(new Vector2(rect.xMax, rect.yMin));
                uv.Add(new Vector2(rect.xMax, rect.yMax)); uv.Add(new Vector2(rect.xMin, rect.yMax));
                Color32 rgba = color;
                colors.Add(rgba); colors.Add(rgba); colors.Add(rgba); colors.Add(rgba);
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 3);
            }

            internal void Flush()
            {
                renderer.enabled = vertices.Count != 0;
                if (vertices.Count == 0) return;
                mesh.Clear(false);
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(triangles, 0);
            }

            internal void Warm(Vector3 center, int layer)
            {
                root.layer = layer;
                Clear();
                Quad(center - Vector3.right - Vector3.up, center + Vector3.right - Vector3.up,
                    center + Vector3.right + Vector3.up, center - Vector3.right + Vector3.up, Color.white, new Rect(0, 0, 1, 1));
                Flush();
            }

            internal void FinishWarm(int layer)
            {
                root.layer = layer;
                Clear();
                Flush();
            }

            public void Dispose()
            {
                if (root) Object.Destroy(root);
                Object.Destroy(mesh);
                Object.Destroy(material);
            }
        }

        readonly TrainingWorld world;
        readonly BattleTrial trial;
        readonly Transform parent;
        readonly Shader shader;
        readonly BattleVfxTextures textures = new BattleVfxTextures();
        readonly Dictionary<Texture, Batch> batches = new Dictionary<Texture, Batch>();
        readonly Dictionary<int, Effect> moving = new Dictionary<int, Effect>();
        readonly List<Effect> active = new List<Effect>();
        readonly Stack<Effect> pool = new Stack<Effect>();
        readonly List<int> expired = new List<int>();
        readonly Dictionary<string, Task<GltfImport>> propAssets = new Dictionary<string, Task<GltfImport>>(StringComparer.Ordinal);
        readonly Dictionary<string, Stack<Transform>> propPool = new Dictionary<string, Stack<Transform>>(StringComparer.Ordinal);
        Camera camera;
        int tick;
        bool disposed;

        internal BattleVfx(TrainingWorld world, Transform parent, BattleTrial trial)
        {
            this.world = world;
            this.parent = parent;
            this.trial = trial;
            shader = Resources.Load<Shader>("Shaders/StarPlanVfx");
            if (shader) textures.WarmDefaults();
        }

        static Kind Parse(string name) => !string.IsNullOrEmpty(name) && Enum.TryParse(name, true, out Kind kind) &&
            (int)kind >= (int)Kind.Projectile && (int)kind <= (int)Kind.Beam ? kind : Kind.None;

        internal void BeginTick() => tick++;

        internal bool Track(BattleProjectile shot)
        {
            var spec = shot.Visual;
            if (!shader || Parse(spec?.Kind) != Kind.Projectile) return false;
            Track(shot.Id, spec, shot.Owner, Kind.Projectile, shot.Position, shot.Direction, 0, shot.Width);
            if (spec.Height is float arc && arc > 0)
            {
                var effect = moving[shot.Id];
                float remaining = shot.Remaining;
                if (effect.InitialTravel <= 0)
                    effect.InitialTravel = remaining;
                float progress = Mathf.Clamp01(1 - remaining / Mathf.Max(.01f, effect.InitialTravel));
                effect.LastArc = effect.NextArc;
                effect.NextArc = 4 * progress * (1 - progress) * arc * .01f;
            }
            return true;
        }

        internal bool Track(BattleArea area)
        {
            var kind = Parse(area.Visual?.Kind);
            if (!shader || area.Global || (kind != Kind.Field && kind != Kind.GroundRing && kind != Kind.Aura)) return false;
            Track(area.Id, area.Visual, area.Owner, kind, area.Position, area.Direction, area.Radius, area.Width);
            return true;
        }

        void Track(int id, BattleVfxSpec spec, BattleActor source, Kind kind, Vector2 at, Vector2 facing, float radius, float width)
        {
            var point = world.GroundPoint(at);
            if (!moving.TryGetValue(id, out var effect))
            {
                moving[id] = effect = Take(spec, source, null, kind, point, facing, radius);
                effect.Width = Mathf.Max(0, width) * .01f;
                effect.AttachLaunch = kind == Kind.Projectile && source != null && trial.Visible(source) &&
                    spec.Attach != null && spec.Attach != "ground";
            }
            effect.From = effect.Position;
            effect.Position = point;
            effect.Direction = Direction(facing);
            effect.Tick = tick;
        }

        internal void EndTick()
        {
            expired.Clear();
            foreach (var pair in moving)
                if (pair.Value.Tick != tick) expired.Add(pair.Key);
            foreach (int id in expired)
            {
                Release(moving[id]);
                moving.Remove(id);
            }
        }

        internal bool Play(BattlePlayEvent cue)
        {
            var spec = cue.Visual;
            var kind = shader && !cue.PropOnly ? Parse(spec?.Kind) : Kind.None;
            if (kind == Kind.None && spec?.PropPath == null) return false;
            var effect = Take(spec, cue.Actor, cue.Target, kind, world.GroundPoint(cue.Position), cue.Direction, cue.Radius);
            effect.Duration = Mathf.Max(.03f, spec.Time ?? DefaultTime(kind));
            effect.PropDuration = spec.PropPath == null ? 0 : Mathf.Max(.03f, spec.PropTime ?? effect.Duration);
            active.Add(effect);
            if (spec.PropPath != null) _ = AttachProp(effect, effect.Revision);
            return true;
        }

        Effect Take(BattleVfxSpec spec, BattleActor source, BattleActor target, Kind kind, Vector3 position, Vector2 facing, float radius)
        {
            var effect = pool.Count > 0 ? pool.Pop() : new Effect();
            effect.Revision++;
            effect.Spec = spec;
            effect.Source = source;
            effect.Target = target;
            effect.Kind = kind;
            effect.Color = spec.Color == "team" && source != null ? source.Team switch
            {
                0 => (Color)StarTheme.Blue, 1 => (Color)StarTheme.Red, _ => (Color)StarTheme.Title
            } : spec.Color != null && ColorUtility.TryParseHtmlString(spec.Color, out var color) ? color :
                trial.VfxColor(source, spec.Kind ?? "", new Color32(246, 210, 125, 255));
            effect.Position = effect.From = position;
            effect.LaunchPosition = position;
            effect.LaunchOffset = Vector3.zero;
            effect.AttachLaunch = false;
            effect.SightTick = long.MinValue;
            effect.Direction = Direction(facing);
            effect.Radius = Mathf.Max(0, radius) * .01f;
            effect.Width = 0;
            effect.Started = Time.time;
            effect.Duration = effect.PropDuration = 0;
            effect.Samples = effect.HistoryNext = 0;
            effect.LastSample = float.NegativeInfinity;
            effect.Travelling = false;
            effect.InitialTravel = effect.LastArc = effect.NextArc = 0;
            effect.PendingSound = null;
            return effect;
        }

        static Vector3 Direction(Vector2 facing) => facing.sqrMagnitude > .0001f
            ? new Vector3(facing.x, 0, facing.y).normalized : Vector3.forward;

        static float DefaultTime(Kind kind) => kind switch
        {
            Kind.DashTrail => .6f,
            Kind.Shield or Kind.Aura or Kind.StunStars or Kind.Field => 1f,
            Kind.Projectile or Kind.Slash => .3f,
            _ => .5f
        };

        internal int TeleportColumnsInView { get; private set; }

        internal void Render(Camera view, float fraction, MatchSession match)
        {
            if (!view) return;
            camera = view;
            float now = Time.time;
            foreach (var batch in batches.Values) batch.Clear();
            foreach (var effect in moving.Values)
            {
                var at = Vector3.Lerp(effect.From, effect.Position, fraction);
                if (effect.AttachLaunch)
                {
                    effect.LaunchOffset = trial.VfxAnchor(effect.Source, effect.Spec.Attach) - effect.LaunchPosition - Vector3.up * .62f;
                    effect.AttachLaunch = false;
                }
                at += effect.LaunchOffset * Mathf.Clamp01(1 - Vector3.Distance(effect.LaunchPosition, at) / 2f);
                at += Vector3.up * Mathf.Lerp(effect.LastArc, effect.NextArc, fraction);
                if (InView(at)) Draw(effect, at, now - effect.Started, 0, true);
            }
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var effect = active[i];
                float elapsed = now - effect.Started;
                if (elapsed < 0) continue;
                if (effect.PendingSound != null)
                {
                    if (trial.IsEffectVisible(effect.Source, effect.PendingSound.Position))
                        trial.PlaySound(effect.PendingSound);
                    effect.PendingSound = null;
                }
                if (elapsed >= Mathf.Max(effect.Duration, effect.PropDuration))
                {
                    Release(effect);
                    active.RemoveAt(i);
                    continue;
                }
                bool visible = ActiveVisible(effect);
                if (effect.Prop)
                {
                    if (effect.Prop.gameObject.activeSelf != visible) effect.Prop.gameObject.SetActive(visible);
                    if (visible || elapsed >= effect.PropDuration) AnimateProp(effect, elapsed);
                }
                if (!visible || effect.Kind == Kind.None || elapsed >= effect.Duration) continue;
                float progress = Mathf.Clamp01(elapsed / effect.Duration);
                var at = effect.Travelling
                    ? Vector3.Lerp(effect.Position, effect.TravelEnd, progress) + Vector3.up * (4 * progress * (1 - progress) * effect.TravelArc)
                    : Center(effect);
                if (effect.Travelling && !trial.IsEffectVisible(effect.Source, TrainingWorld.PackPoint(at)))
                {
                    effect.Samples = effect.HistoryNext = 0;
                    continue;
                }
                if (InView(at) || effect.Kind == Kind.Beam && effect.Target != null &&
                    InView(trial.VfxAnchor(effect.Target, "chest")))
                    Draw(effect, at, elapsed, progress, effect.Travelling);
            }
            TeleportColumnsInView = shader && match != null ? DrawTeleport(match, fraction) : 0;
            foreach (var batch in batches.Values) batch.Flush();
        }

        bool ActiveVisible(Effect effect)
        {
            long tick = trial.Session.Tick;
            if (effect.SightTick == tick) return effect.Seen;
            effect.SightTick = tick;
            BattleActor attached = null;
            if (effect.Spec.Attach != "ground")
            {
                switch (effect.Kind)
                {
                    case Kind.DashTrail:
                    case Kind.Slash:
                    case Kind.Aura:
                    case Kind.Beam:
                        attached = effect.Source;
                        break;
                    default:
                        if (effect.Spec.Attach != null || effect.Kind == Kind.Shield ||
                            effect.Kind == Kind.HealSparkle || effect.Kind == Kind.StunStars)
                            attached = effect.Target ?? effect.Source;
                        break;
                }
            }
            effect.Seen = (attached == null || trial.Visible(attached)) &&
                (effect.Kind != Kind.Beam || effect.Target == null || trial.Visible(effect.Target)) &&
                trial.IsEffectVisible(effect.Source, TrainingWorld.PackPoint(effect.Position));
            return effect.Seen;
        }

        bool InView(Vector3 pos)
        {
            var point = camera.WorldToViewportPoint(pos);
            return point.z > 0 && point.x > -.28f && point.x < 1.28f && point.y > -.3f && point.y < 1.3f;
        }

        Vector3 Center(Effect effect)
        {
            string attach = effect.Spec.Attach;
            if (string.Equals(attach, "ground", StringComparison.OrdinalIgnoreCase)) return effect.Position;
            switch (effect.Kind)
            {
                case Kind.Shield:
                case Kind.HealSparkle:
                case Kind.StunStars:
                    return trial.VfxAnchor(effect.Target ?? effect.Source, attach ?? (effect.Kind == Kind.StunStars ? "head" : "chest"));
                case Kind.Slash:
                case Kind.Aura:
                case Kind.DashTrail:
                case Kind.Beam:
                    return trial.VfxAnchor(effect.Source, attach ?? "chest");
                default:
                    return attach == null ? effect.Position : trial.VfxAnchor(effect.Target ?? effect.Source, attach);
            }
        }

        Batch Layer(BattleVfxTextures.Mask mask, string path = null)
            => BatchFor(textures.Get(mask, path));

        Batch BatchFor(Texture texture)
        {
            if (!batches.TryGetValue(texture, out var batch)) batches[texture] = batch = new Batch(parent, texture, shader);
            return batch;
        }

        internal async Task PrewarmAsync(IEnumerable<BattleEffect[]> participants)
        {
            var books = participants.ToArray();
            var requests = books.SelectMany(book => book.Where(effect => effect.VisualProp != null)
                .GroupBy(effect => effect.VisualProp).Select(paths => paths.First()))
                .GroupBy(effect => effect.VisualProp);
            foreach (var group in requests)
            {
                if (disposed) return;
                string path = group.Key;
                if (!propPool.TryGetValue(path, out var available)) propPool[path] = available = new Stack<Transform>();
                try
                {
                    for (int left = group.Count() - available.Count; left > 0; left--)
                    {
                        var prop = await NewProp(path, group.First().VisualAssetRoot);
                        if (!prop) break;
                        available.Push(prop);
                    }
                }
                catch (Exception error)
                {
                    if (!disposed) PropWarning(path, error);
                }
            }

            if (!shader || disposed) return;
            var pictures = await textures.PrepareAsync(books.SelectMany(book => book)
                .Select(effect => effect.VisualTexture).Where(path => path != null).Distinct(StringComparer.Ordinal));
            if (disposed) return;
            var firstCopies = propPool.Values.Where(copies => copies.Count > 0).Select(copies => copies.Peek()).ToArray();
            WarmDraw(pictures, firstCopies);
            Debug.Log($"[StarPlan] 特效预热 — 贴图 {pictures.Count}，实体 {propPool.Values.Sum(copies => copies.Count)}");
        }

        void WarmDraw(IReadOnlyList<Texture2D> pictures, Transform[] modelSamples)
        {
            const int warmLayer = 29;
            var origin = new Vector3(0, -2048, 0);
            var cameraObject = new GameObject("Effect warm-up", typeof(Camera));
            var warm = cameraObject.GetComponent<Camera>();
            warm.enabled = false;
            warm.transform.SetPositionAndRotation(origin + new Vector3(0, 3, -13), Quaternion.Euler(12, 0, 0));
            warm.cullingMask = 1 << warmLayer;
            warm.clearFlags = CameraClearFlags.SolidColor;
            warm.backgroundColor = Color.black;
            warm.renderingPath = RenderingPath.Forward;
            var target = RenderTexture.GetTemporary(64, 64, 16);
            warm.targetTexture = target;
            var originalLayers = new Dictionary<GameObject, int>();
            var batchesToWarm = pictures.Where(picture => picture).Distinct().Select(BatchFor).ToArray();
            try
            {
                for (int i = 0; i < batchesToWarm.Length; i++)
                    batchesToWarm[i].Warm(origin + Vector3.forward * (i * .03f), warmLayer);
                foreach (var model in modelSamples)
                {
                    foreach (var item in model.GetComponentsInChildren<Transform>(true))
                    {
                        originalLayers[item.gameObject] = item.gameObject.layer;
                        item.gameObject.layer = warmLayer;
                    }
                    model.position = origin;
                    model.gameObject.SetActive(true);
                }
                warm.Render();
            }
            finally
            {
                foreach (var model in modelSamples)
                {
                    model.gameObject.SetActive(false);
                    model.localPosition = Vector3.zero;
                }
                foreach (var item in originalLayers) item.Key.layer = item.Value;
                foreach (var batch in batchesToWarm) batch.FinishWarm(parent.gameObject.layer);
                warm.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(cameraObject);
            }
        }

        async Task AttachProp(Effect effect, int revision)
        {
            var spec = effect.Spec;
            string path = spec.PropPath;
            try
            {
                if (!propPool.TryGetValue(path, out var available)) propPool[path] = available = new Stack<Transform>();
                Transform prop;
                if (available.Count == 0)
                {
                    prop = await NewProp(path, spec.PackageRoot);
                }
                else prop = available.Pop();
                if (!prop) return;
                if (disposed || effect.Revision != revision || Time.time - effect.Started >= effect.PropDuration)
                {
                    if (disposed) Object.Destroy(prop.gameObject);
                    else available.Push(prop);
                    return;
                }
                effect.Prop = prop;
                AnimateProp(effect, Time.time - effect.Started);
                prop.gameObject.SetActive(ActiveVisible(effect));
            }
            catch (Exception error)
            {
                if (!disposed) PropWarning(path, error);
            }
        }

        static void PropWarning(string path, Exception error) =>
            Debug.LogWarning("[StarPlan] 特效模型读取失败 — " + System.IO.Path.GetFileName(path) + " " + error.Message);

        async Task<Transform> NewProp(string path, string root)
        {
            if (!propAssets.TryGetValue(path, out var loading)) propAssets[path] = loading = OpenProp(path, root);
            var model = await loading;
            if (disposed || model == null) return null;
            var prop = new GameObject("Skill effect model").transform;
            prop.SetParent(parent, false);
            prop.gameObject.SetActive(false);
            bool ready = false;
            try
            {
                ready = await model.InstantiateMainSceneAsync(prop) && !disposed && prop;
                return ready ? prop : null;
            }
            finally { if (!ready && prop) Object.Destroy(prop.gameObject); }
        }

        async Task<GltfImport> OpenProp(string path, string root)
        {
            var model = await PackModel.OpenAsync(path, root, false);
            if (!disposed) return model;
            model.Dispose();
            return null;
        }

        void AnimateProp(Effect effect, float elapsed)
        {
            var prop = effect.Prop;
            if (elapsed >= effect.PropDuration)
            {
                ReturnProp(effect);
                return;
            }
            float t = Mathf.Clamp01(elapsed / effect.PropDuration);
            float scale = effect.Spec.PropScale;
            float yaw = Mathf.Atan2(effect.Direction.x, effect.Direction.z) * Mathf.Rad2Deg + (effect.Spec.PropYaw ?? 0);
            float height = 0;
            Vector3 at = effect.Spec.Attach == null || effect.Spec.Attach == "ground" ? effect.Position :
                trial.VfxAnchor(effect.Target ?? effect.Source, effect.Spec.Attach);
            at += effect.Direction * ((effect.Spec.PropForward ?? 0) * .01f);
            switch (effect.Spec.PropAnim)
            {
                case "spin": yaw += (effect.Spec.PropSpin ?? 120) * elapsed; break;
                case "drop": height = Mathf.Lerp(-.10f, 5, Mathf.Pow(1 - Mathf.Min(1, t * 2.8f), 2)); break;
                case "rise": height = Mathf.Lerp(-2.8f, 0, Mathf.SmoothStep(0, 1, t * 3f)); break;
                case "pulse": scale *= 1 + .13f * Mathf.Sin(elapsed * 10); break;
                case "orbit":
                    float orbit = (yaw + (effect.Spec.PropSpin ?? 225) * elapsed) * Mathf.Deg2Rad;
                    at = trial.VfxAnchor(effect.Source ?? effect.Target, "ground") +
                        new Vector3(Mathf.Sin(orbit), 0, Mathf.Cos(orbit)) * 1.25f;
                    height = 1.4f + .24f * Mathf.Sin(orbit * 2);
                    yaw = orbit * Mathf.Rad2Deg + 90;
                    break;
            }
            prop.SetPositionAndRotation(at + Vector3.up * height, Quaternion.Euler(0, yaw, 0));
            prop.localScale = Vector3.one * scale;
        }

        void ReturnProp(Effect effect)
        {
            if (!effect.Prop) return;
            effect.Prop.gameObject.SetActive(false);
            propPool[effect.Spec.PropPath].Push(effect.Prop);
            effect.Prop = null;
        }

        void Release(Effect effect)
        {
            ReturnProp(effect);
            effect.Revision++;
            effect.Spec = null;
            effect.Source = effect.Target = null;
            pool.Push(effect);
        }

        public void Dispose()
        {
            disposed = true;
            foreach (var batch in batches.Values) batch.Dispose();
            foreach (var load in propAssets.Values)
                if (load.Status == TaskStatus.RanToCompletion) load.Result?.Dispose();
            textures.Dispose();
        }
    }
}

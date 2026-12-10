using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class TrainingWorld : IDisposable
    {
        const int TerrainLayer = 28;
        const int ObstacleLayer = 27;
        const int GroundMask = 1 << TerrainLayer;
        internal const int ObstacleMask = 1 << ObstacleLayer;
        internal const int TerrainMask = GroundMask | ObstacleMask;
        const float Radius = 0.37f;
        const float Skin = 0.025f;
        const float Height = 1.45f;
        const float FloorNormal = 0.59f;
        internal const float Step = 1f / 30f;
        readonly GameObject root;
        readonly Camera camera;
        readonly TrialCamera followCamera;
        readonly Color cameraDefaultBackground;
        readonly Transform player;
        readonly Transform playerModel;
        readonly MapPack map;
        readonly HeroPack hero;
        readonly SkinPack skin;
        readonly bool formal;
        readonly List<GltfImport> models = new List<GltfImport>();
        readonly List<Material> materials = new List<Material>();
        HeroAppearance appearance;
        readonly GameObject[] crystals = new GameObject[2];
        AmbientMode previousAmbientMode;
        Color previousAmbientColor;
        bool lightingApplied;
        PackAnimationPlayer motion;
        ModelNodes modelNodes;
        Vector2 cameraMin;
        Vector2 cameraMax;
        Vector2 minimapMin;
        Vector2 minimapMax;
        Vector2 navigationMin;
        Vector2 navigationMax;
        Bounds collisionBounds;
        Vector2? cameraFocus;
        bool immediateCameraFocus;
        Vector3 previous;
        Vector3 position;
        Vector2 facing;
        float moveSpeed;
        bool playerAlive = true, forcedMotion;
        BattleState form;

        internal Vector3 Position => position;
        internal Transform Root => root.transform;
        internal Transform Player => player;
        internal float PlayerReadoutHeight { get; private set; }
        internal float UnitScale => map.UnitScale;
        internal Vector2 MapMin => navigationMin * 100;
        internal Vector2 MapMax => navigationMax * 100;
        internal Vector2 CameraMapMin => cameraMin * 100;
        internal Vector2 CameraMapMax => cameraMax * 100;
        internal Vector2 MinimapMin => minimapMin * 100;
        internal Vector2 MinimapMax => minimapMax * 100;
        internal Bounds CollisionBounds => collisionBounds;

        TrainingWorld(Camera camera, MapPack map, HeroPack hero, SkinPack skin, bool formal)
        {
            root = new GameObject("Loaded map");
            player = Child(root.transform, "Player");
            playerModel = Child(player, "Player model");
            this.camera = camera;
            followCamera = new TrialCamera(camera, map.CameraYaw);
            cameraDefaultBackground = camera.backgroundColor;
            this.map = map;
            this.hero = hero;
            this.skin = skin;
            this.formal = formal;
        }

        internal static async Task<TrainingWorld> LoadAsync(Camera camera, MapPack map, HeroPack hero, SkinPack skin = null, bool formal = false)
        {
            var world = new TrainingWorld(camera, map, hero, skin, formal);
            try
            {
                await world.BuildAsync();
                return world;
            }
            catch (Exception)
            {
                world.Dispose();
                throw;
            }
        }

        async Task BuildAsync()
        {
            var scenery = Child(root.transform, "Scenery");
            await BuildGeometryAsync(scenery);

            Physics.SyncTransforms();
            if (!Place(map.TeamASpawn, out var first) || !Place(map.TeamBSpawn, out var second))
                throw new InvalidDataException(map.SourceFile + " — 出生点下方没有可站立地面");

            Marker(first, "Team A spawn", new Color32(62, 167, 218, 255), false);
            Marker(second, "Team B spawn", new Color32(226, 119, 91, 255), false);
            if (!formal)
            {
                crystals[0] = Marker(map.TeamACrystal, "Team A crystal", new Color32(128, 193, 235, 255), true);
                crystals[1] = Marker(map.TeamBCrystal, "Team B crystal", new Color32(229, 149, 113, 255), true);
            }

            string model = skin?.Cube == true ? null : skin?.ModelPath ?? hero.ModelPath;
            float modelScale = hero.ModelScaleFor(skin) * UnitScale;
            playerModel.localScale = Vector3.one * modelScale;
            if (model != null)
            {
                float modelYaw = hero.ModelYawFor(skin);
                playerModel.localRotation = Quaternion.Euler(0, modelYaw, 0);
                string modelRoot = skin?.ModelPath != null ? skin.PackageRoot : hero.PackageRoot;
                string source = skin?.ModelPath != null ? skin.SourceFile : hero.SourceFile;
                models.Add(await LoadModel(model, modelRoot, source, playerModel, true));
                modelNodes = new ModelNodes(playerModel, skin?.HiddenModelNodes ?? hero.HiddenModelNodes);
                MeasurePlayerModel();
            }
            else
            {
                var center = new Vector3(0, 0.54f, 0);
                var size = new Vector3(0.88f, 1.08f, 0.88f);
                var block = Shape(PrimitiveType.Cube, playerModel, "Player placeholder", center, size,
                    new Color32(238, 204, 102, 255));
                var collider = player.gameObject.AddComponent<BoxCollider>();
                collider.center = center;
                collider.size = size;
                var visualCollider = block.GetComponent<Collider>();
                visualCollider.enabled = false;
                Object.Destroy(visualCollider);
                PlayerReadoutHeight = 1.25f * modelScale;
            }
            appearance = await HeroAppearance.ApplyAsync(playerModel, hero, skin, true);
            if (model != null)
                motion = new PackAnimationPlayer(playerModel, hero.Animations, skin?.Animations, hero.ModelYawFor(skin));

            previous = position = first;
            player.position = position;
            ApplyLighting();
            if (map.SkyboxPath != null || map.FlowNode != null)
            {
                sceneryEffects = new MapSceneryEffects(camera);
                await sceneryEffects.ApplyAsync(scenery, map);
            }
            LookAtPlayer(true);
            motion?.Move(null, 0f);
        }

        void ApplyLighting()
        {
            previousAmbientMode = RenderSettings.ambientMode;
            previousAmbientColor = RenderSettings.ambientLight;
            lightingApplied = true;

            bool night = map.LightPreset == MapLightPreset.Night;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = night ? new Color32(81, 92, 122, 255) : new Color32(146, 151, 150, 255);
            camera.backgroundColor = StarTheme.Space;

            Transform light = Child(root.transform, "Map main light");
            light.localRotation = Quaternion.Euler(46, -31, 0);
            var key = light.gameObject.AddComponent<Light>();
            key.type = LightType.Directional;
            key.color = night ? new Color32(187, 206, 245, 255) : new Color32(255, 248, 236, 255);
            key.intensity = night ? 0.58f : 0.92f;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.58f;
        }

        async Task BuildGeometryAsync(Transform scenery)
        {
            Bounds? visibleBounds = null;
            Bounds? physicsBounds = null;
            if (map.ScenePath != null || map.CollisionPath != null)
            {
                string visibleModel = map.ScenePath ?? map.CollisionPath;
                models.Add(await LoadModel(visibleModel, map.PackageRoot, map.SourceFile, scenery, false));

                Transform collision = scenery;
                if (map.ScenePath != null && map.CollisionPath != null)
                {
                    collision = Child(root.transform, "Collision");
                    models.Add(await LoadModel(map.CollisionPath, map.PackageRoot, map.SourceFile, collision, false));
                    foreach (var renderer in collision.GetComponentsInChildren<Renderer>())
                        renderer.enabled = false;
                }

                foreach (var mesh in collision.GetComponentsInChildren<MeshFilter>())
                {
                    if (!mesh.sharedMesh || IsBackdrop(mesh.transform, collision)) continue;
                    mesh.gameObject.layer = mesh.gameObject.name.StartsWith("Obstacle:", StringComparison.OrdinalIgnoreCase)
                        ? ObstacleLayer : TerrainLayer;
                    mesh.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
                }
                Physics.SyncTransforms();
                foreach (var collider in collision.GetComponentsInChildren<Collider>())
                    if (collider.gameObject.layer == TerrainLayer) physicsBounds = IncludeBounds(physicsBounds, collider.bounds);
                foreach (var renderer in scenery.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled || IsBackdrop(renderer.transform, scenery)) continue;
                    if (renderer.gameObject.layer != ObstacleLayer) renderer.gameObject.layer = TerrainLayer;
                    visibleBounds = IncludeBounds(visibleBounds, renderer.bounds);
                }
            }
            else
            {
                foreach (var box in map.Boxes)
                {
                    var node = Shape(PrimitiveType.Cube, scenery,
                        box.Walkable ? "Ground" : "Wall", box.Center, box.Size,
                        box.Walkable ? new Color32(107, 130, 111, 255) : new Color32(99, 105, 109, 255));
                    node.layer = box.Walkable ? TerrainLayer : ObstacleLayer;
                    if (box.Walkable) visibleBounds = IncludeBounds(visibleBounds, new Bounds(box.Center, box.Size));
                }
            }
            Bounds? geometry = physicsBounds ?? visibleBounds;
            collisionBounds = geometry ?? new Bounds(Vector3.zero, Vector3.one);
            var first = new Vector2(map.CameraMin.x, map.CameraMin.z);
            var last = new Vector2(map.CameraMax.x, map.CameraMax.z);
            cameraMin = Vector2.Min(first, last);
            cameraMax = Vector2.Max(first, last);
            minimapMin = cameraMin;
            minimapMax = cameraMax;
            navigationMin = cameraMin;
            navigationMax = cameraMax;
            if (geometry.HasValue)
            {
                Vector3 low = geometry.Value.min;
                Vector3 high = geometry.Value.max;
                if (low.x < high.x && low.z < high.z)
                {
                    minimapMin = new Vector2(low.x, low.z);
                    minimapMax = new Vector2(high.x, high.z);
                }
                Vector2 x = NavigationRange(cameraMin.x, cameraMax.x, low.x, high.x);
                Vector2 z = NavigationRange(cameraMin.y, cameraMax.y, low.z, high.z);
                navigationMin = new Vector2(x.x, z.x);
                navigationMax = new Vector2(x.y, z.y);
            }
        }

        static Bounds IncludeBounds(Bounds? combined, Bounds next)
        {
            if (!combined.HasValue) return next;
            Bounds bounds = combined.Value;
            bounds.Encapsulate(next);
            return bounds;
        }

        static Vector2 NavigationRange(float authoredMin, float authoredMax, float geometryMin, float geometryMax)
        {
            if (geometryMin >= geometryMax) return new Vector2(authoredMin, authoredMax);
            float min = Mathf.Max(authoredMin, geometryMin);
            float max = Mathf.Min(authoredMax, geometryMax);
            return min < max ? new Vector2(min, max) : new Vector2(geometryMin, geometryMax);
        }

        static async Task<GltfImport> LoadModel(string path, string packageRoot, string sourceFile,
            Transform parent, bool withAnimation)
        {
            try { return await PackModel.LoadAsync(path, packageRoot, parent, withAnimation); }
            catch (Exception error)
            {
                throw new InvalidDataException($"{sourceFile} — 无法载入 GLB：{Path.GetFileName(path)}", error);
            }
        }

        GameObject Marker(Vector3 requested, string name, Color color, bool crystal)
        {
            if (!Place(requested, out var position)) position = requested;
            var node = crystal
                ? Shape(PrimitiveType.Cube, root.transform, name, position + Vector3.up * (0.8f * UnitScale),
                    Vector3.one * (0.85f * UnitScale), color)
                : Shape(PrimitiveType.Cylinder, root.transform, name, position + Vector3.up * 0.025f,
                    new Vector3(1.2f, 0.025f, 1.2f), color);
            if (crystal) node.transform.rotation = Quaternion.Euler(25, 45, 25);
            Object.Destroy(node.GetComponent<Collider>());
            return node;
        }

        GameObject Shape(PrimitiveType type, Transform parent, string name, Vector3 at, Vector3 size, Color color)
        {
            var node = GameObject.CreatePrimitive(type);
            node.name = name;
            node.transform.SetParent(parent, false);
            node.transform.localPosition = at;
            node.transform.localScale = size;
            var material = new Material(Shader.Find("Standard")) { color = color };
            materials.Add(material);
            node.GetComponent<Renderer>().sharedMaterial = material;
            return node;
        }

        static Transform Child(Transform parent, string name)
        {
            var node = new GameObject(name).transform;
            node.SetParent(parent, false);
            return node;
        }

        bool Place(Vector3 requested, out Vector3 grounded)
        {
            if (GroundSurface(requested, out var surface))
            {
                grounded = surface.point;
                return surface.normal.y > FloorNormal && !BodyOverlaps(grounded, TerrainMask);
            }
            grounded = requested;
            return false;
        }

        bool GroundSurface(Vector3 at, out RaycastHit hit)
        {
            if (!formal)
                return Physics.Raycast(at + Vector3.up * .65f, Vector3.down, out hit,
                    1.35f, GroundMask, QueryTriggerInteraction.Ignore);
            at.y = collisionBounds.max.y + 2f;
            return Physics.Raycast(at, Vector3.down, out hit,
                collisionBounds.size.y + 4f, GroundMask, QueryTriggerInteraction.Ignore);
        }
        internal static Vector2 PackPoint(Vector3 metres) => new Vector2(metres.x, metres.z) * 100f;

        internal Vector3 GroundPoint(Vector2 point)
        {
            Vector3 metres = new Vector3(point.x * 0.01f, position.y, point.y * 0.01f);
            return GroundSurface(metres, out var surface) ? surface.point : metres;
        }

        internal bool TryGroundUnderPointer(Ray ray, out Vector2 point)
        {
            bool found = Physics.Raycast(ray, out var hit, 1000f, GroundMask, QueryTriggerInteraction.Ignore);
            point = found ? PackPoint(hit.point) : Vector2.zero;
            return found;
        }

        internal bool ClearSight(Vector2 from, Vector2 to)
        {
            Vector3 start = GroundPoint(from) + Vector3.up * .9f;
            Vector3 end = GroundPoint(to) + Vector3.up * .9f;
            return !Physics.Linecast(start, end, 1 << ObstacleLayer, QueryTriggerInteraction.Ignore);
        }

        internal bool WalkSegment(Vector2 from, Vector2 to) =>
            WalkGroundSegment(GroundPoint(from), GroundPoint(to));

        internal bool WalkGroundSegment(Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            return distance <= .001f ||
                !Physics.CapsuleCast(from + Vector3.up * (Radius + Skin), from + Vector3.up * (Height - Radius),
                    Radius, delta / distance, out _, distance, 1 << ObstacleLayer, QueryTriggerInteraction.Ignore);
        }

        internal bool CameraLocked => !cameraFocus.HasValue;
        internal Vector2 CameraCenter => PackPoint(followCamera.Center);
        internal Vector2 CameraViewCenter => CameraCenter + followCamera.GroundViewOffset * 100f;
        internal float CameraGroundY => followCamera.Center.y;
        internal Vector2 CameraRight => followCamera.GroundRight;
        internal Vector2 CameraUp => followCamera.GroundUp;
        internal Vector2 ScreenToGround(Vector2 direction) => followCamera.ToGroundDirection(direction);

        internal void FocusCamera(Vector2 point, bool immediate = false)
        {
            Vector2 lower = CameraMapMin, upper = CameraMapMax;
            cameraFocus = new Vector2(Mathf.Clamp(point.x, lower.x, upper.x), Mathf.Clamp(point.y, lower.y, upper.y));
            immediateCameraFocus = immediate;
        }

        internal void FocusCameraView(Vector2 point, bool immediate = false) =>
            FocusCamera(point - followCamera.GroundViewOffset * 100f, immediate);

        internal void PanCamera(Vector2 offset) => FocusCamera(CameraCenter + offset, true);

        internal void FollowPlayer()
        {
            cameraFocus = null;
            immediateCameraFocus = false;
        }

        internal bool IsStandable(Vector2 point) => IsStandable(point, out _);

        internal bool IsStandable(Vector2 point, out Vector3 grounded) =>
            Place(new Vector3(point.x * 0.01f, position.y, point.y * 0.01f), out grounded);

        internal Vector2 MoveActor(BattleActor actor, Vector2 at, Vector2 delta)
        {
            var from = GroundPoint(at);
            float span = Mathf.Max(1f, Vector3.Distance(map.CameraMin, map.CameraMax));
            Vector2 metres = Vector2.ClampMagnitude(delta * 0.01f, span);
            Vector3 next = MoveAxis(from, new Vector3(metres.x, 0, 0));
            next = MoveAxis(next, new Vector3(0, 0, metres.y));
            return PackPoint(next);
        }

        internal void TrackPlayer(Vector2 at, Vector2 direction, bool alive, BattleState state,
            bool forcedMotion = false, bool relocated = false)
        {
            previous = position;
            position = GroundPoint(at);
            facing = direction;
            moveSpeed = PlanarSpeed(position - previous);
            this.forcedMotion = forcedMotion;
            if (relocated || playerAlive != alive)
            {
                previous = position;
                moveSpeed = 0;
                motion?.Reset();
                if (!alive) motion?.Play("death");
                playerAlive = alive;
            }
            form = state;
            UpdatePlayerVisibility();
        }

        internal void ApplyModelStates(IEnumerable<BattleState> states)
        {
            if (modelNodes?.Apply(states) == true) MeasurePlayerModel();
        }

        void MeasurePlayerModel() =>
            PlayerReadoutHeight = ActorVisualBounds.ReadoutHeight(playerModel, player.position.y, 2.35f);

        internal void ShowCrystal(int team, bool active)
        {
            if (team >= 0 && team < crystals.Length && crystals[team])
                crystals[team].SetActive(active);
        }

        internal Transform CrystalView(int team) =>
            team >= 0 && team < crystals.Length && crystals[team] ? crystals[team].transform : null;

        internal void Zoom(float notches) => followCamera.Zoom(notches);

        Vector3 MoveAxis(Vector3 at, Vector3 delta)
        {
            float distance = delta.magnitude;
            if (distance < 0.0001f) return at;
            Vector3 direction = delta / distance;
            bool hitTerrain = BodyCast(at, direction, distance, TerrainMask, out var hit);
            float travel = hitTerrain ? Mathf.Max(0, hit.distance - Skin) : distance;
            bool placed = Place(at + direction * travel, out var grounded);
            if (!hitTerrain && placed) return grounded;
            if (TryFloorStep(at, direction, distance, out var stepped)) return stepped;
            return placed ? grounded : at;
        }

        bool TryFloorStep(Vector3 from, Vector3 direction, float distance, out Vector3 to)
        {
            to = from;
            if (!GroundSurface(from + direction * distance, out var floor) ||
                floor.normal.y <= FloorNormal || Mathf.Abs(floor.point.y - from.y) > Radius)
                return false;

            // When descending a short stair the grounded capsule temporarily overlaps the old tread.
            // Sweep above that tread while retaining the original blocker checks at walking height.
            if (BodyOverlaps(floor.point, ObstacleMask) ||
                BodyCast(from, direction, distance, ObstacleMask, out _))
                return false;
            Vector3 raised = from + Vector3.up * Radius;
            if (BodyOverlaps(raised, TerrainMask) ||
                BodyCast(raised, direction, distance, TerrainMask, out _) ||
                BodyOverlaps(raised + direction * distance, TerrainMask))
                return false;
            to = floor.point;
            return true;
        }

        static bool BodyOverlaps(Vector3 feet, int mask) =>
            Physics.CheckCapsule(feet + Vector3.up * (Radius + Skin), feet + Vector3.up * (Height - Radius),
                Radius, mask, QueryTriggerInteraction.Ignore);

        static bool BodyCast(Vector3 feet, Vector3 direction, float distance, int mask, out RaycastHit hit) =>
            Physics.CapsuleCast(feet + Vector3.up * (Radius + Skin), feet + Vector3.up * (Height - Radius),
                Radius, direction, out hit, distance, mask, QueryTriggerInteraction.Ignore);

        internal void Render()
        {
            float fraction = Mathf.Clamp01((float)((Time.timeAsDouble - Time.fixedTimeAsDouble) / Step));
            player.position = Vector3.Lerp(previous, position, fraction);
            Vector2 aim = motion?.Aim ?? Vector2.zero;
            bool aiming = aim.sqrMagnitude > .0001f;
            player.rotation = RenderHeading(player.rotation, aiming ? aim : facing, aiming);
            UpdatePlayerVisibility();
            if (playerAlive) motion?.Move(form, moveSpeed, forcedMotion);
            LookAtPlayer();
        }

        void LookAtPlayer(bool snap = false)
        {
            var focus = cameraFocus.HasValue ? GroundPoint(cameraFocus.Value) : player.position;
            followCamera.Follow(focus, cameraMin, cameraMax, snap, immediateCameraFocus);
            immediateCameraFocus = false;
        }

        internal static float PlanarSpeed(Vector3 delta) => Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z) / Step;

        internal static Quaternion RenderHeading(Quaternion current, Vector2 direction, bool aiming)
        {
            if (direction.sqrMagnitude <= .0001f) return current;
            var desired = Quaternion.LookRotation(new Vector3(direction.x, 0, direction.y), Vector3.up);
            // A half turn can finish inside the windup of a fast attack while still easing across render frames.
            return Quaternion.RotateTowards(current, desired, (aiming ? 1800f : 900f) * Time.deltaTime);
        }

        internal void PlayAnimation(string action, Vector2 direction)
        {
            if (playerAlive) motion?.Play(action, direction);
        }

        internal void RenderPlayerAccessories() => motion?.RenderAccessories();

        internal void PlayHitAnimation()
        {
            if (playerAlive) motion?.Hit();
        }

        void UpdatePlayerVisibility()
        {
            bool visible = playerAlive || motion?.Busy == true;
            if (player.gameObject.activeSelf != visible) player.gameObject.SetActive(visible);
        }

        MapSceneryEffects sceneryEffects;

        static bool IsBackdrop(Transform item, Transform scenery)
        {
            for (; item && item != scenery; item = item.parent)
                if (item.name.StartsWith("Backdrop:", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void Dispose()
        {
            if (camera)
            {
                camera.backgroundColor = cameraDefaultBackground;
            }
            if (lightingApplied)
            {
                RenderSettings.ambientLight = previousAmbientColor;
                RenderSettings.ambientMode = previousAmbientMode;
                lightingApplied = false;
            }
            sceneryEffects?.Dispose();
            if (root)
            {
                root.SetActive(false);
                Object.Destroy(root);
            }
            appearance?.Dispose();
            foreach (var model in models) model.Dispose();
            foreach (var material in materials) Object.Destroy(material);
        }
    }
}

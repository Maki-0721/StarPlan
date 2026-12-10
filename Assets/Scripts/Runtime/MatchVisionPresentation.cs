using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class MatchVisionPresentation : IDisposable
    {
        const int Resolution = 192;
        const float RefreshInterval = .1f;
        const int RefreshSlices = 5;

        readonly MatchSession session;
        readonly int team;
        readonly Vector2 minimum, cell;
        readonly Vector4 bounds;
        readonly Texture2D texture;
        readonly Color32[] pixels = new Color32[Resolution * Resolution];
        readonly bool[] occluders = new bool[Resolution * Resolution];
        readonly int[] wallCounts = new int[(Resolution + 1) * (Resolution + 1)];
        readonly byte[] light = new byte[Resolution * Resolution];
        readonly List<MatchSightSource> refreshSources = new List<MatchSightSource>(48);
        readonly List<MatchSightFootprint> refreshFootprints = new List<MatchSightFootprint>(32);
        readonly int[] brushes = new int[Resolution * Resolution];
        readonly List<MatchSightFootprint> nearby = new List<MatchSightFootprint>(12);
        readonly Material fogMaterial;
        readonly Material minimap;
        readonly CommandBuffer pass;
        Camera camera;
        bool usesDepth;
        float lastRefresh = float.NegativeInfinity;
        long paintedTick = -1;
        int nextSlice = RefreshSlices;

        internal MatchVisionPresentation(MatchSession session, TrainingWorld world, MatchMapProjection projection, Material minimap)
        {
            this.session = session;
            this.minimap = minimap;
            team = session.Player.Team;
            minimum = world.MinimapMin;
            Vector2 size = world.MinimapMax - minimum;
            cell = size / Resolution;
            bounds = new Vector4(minimum.x * .01f, minimum.y * .01f, 100f / size.x, 100f / size.y);
            texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, true)
            {
                name = "Live team vision",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var worldBounds = world.CollisionBounds;
            var halfBox = new Vector3(cell.x * .0018f, Mathf.Max(8, worldBounds.extents.y + 6), cell.y * .0018f);
            for (int z = 0; z < Resolution; z++)
            for (int x = 0; x < Resolution; x++)
            {
                int index = z * Resolution + x;
                Vector2 point = World(x, z);
                var centre = new Vector3(point.x * .01f, worldBounds.center.y, point.y * .01f);
                occluders[index] = Physics.CheckBox(centre, halfBox, Quaternion.identity,
                    TrainingWorld.ObstacleMask, QueryTriggerInteraction.Ignore);
                brushes[index] = session.BrushAt(point);
                pixels[index] = new Color32(0, brushes[index] != 0 ? (byte)255 : (byte)0, 0, 255);
            }

            BuildWallCounts();

            Shader shader = Resources.Load<Shader>("Shaders/StarPlanVision");
            if (shader && shader.isSupported)
            {
                fogMaterial = new Material(shader) { name = "Team fog pass" };
                fogMaterial.SetTexture("_VisionTex", texture);
                fogMaterial.SetVector("_VisionBounds", bounds);
                pass = new CommandBuffer { name = "Star Plan team fog" };
                if (session.Map.ScenePath == null && session.Map.CollisionPath == null)
                {
                    foreach (var surface in world.Root.GetComponentsInChildren<MeshRenderer>())
                        if ((TrainingWorld.TerrainMask & (1 << surface.gameObject.layer)) != 0)
                            pass.DrawRenderer(surface, fogMaterial, 0, 1);
                }
                else
                {
                    usesDepth = true;
                    pass.DrawProcedural(Matrix4x4.identity, fogMaterial, 0, MeshTopology.Triangles, 3);
                }
            }
            if (minimap)
            {
                minimap.SetTexture("_VisionTex", texture);
                minimap.SetVector("_VisionBounds", bounds);
                minimap.SetVector("_VisionMapCenter", Packed(projection.Center));
                minimap.SetVector("_VisionMapRight", Packed(projection.Right * projection.Diameter));
                minimap.SetVector("_VisionMapUp", Packed(projection.Up * projection.Diameter));
                minimap.SetFloat("_VisionEnabled", 1);
            }
            Refresh(Time.unscaledTime);
        }

        static Vector4 Packed(Vector2 centimetres) => new Vector4(centimetres.x * .01f, centimetres.y * .01f, 0, 0);

        internal void Track(Camera view, float groundY)
        {
            float now = Time.unscaledTime;
            if (nextSlice == RefreshSlices && now - lastRefresh >= RefreshInterval && paintedTick != session.Battle.Tick)
                StartRefresh(now);
            if (nextSlice < RefreshSlices) PaintSlice();
            if (!view || !fogMaterial) return;
            if (camera != view)
            {
                if (camera) camera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, pass);
                camera = view;
                camera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, pass);
            }
            // 整屏迷雾按深度图找真实表面，见 StarPlanVision.shader。
            if (usesDepth) view.depthTextureMode |= DepthTextureMode.Depth;

            Transform transform = view.transform;
            float halfHeight = Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
            var position = transform.position;
            fogMaterial.SetVector("_ViewOrigin", new Vector4(position.x, position.y, position.z, groundY));
            fogMaterial.SetVector("_ViewForward", transform.forward);
            fogMaterial.SetVector("_ViewRight", transform.right * (halfHeight * view.aspect));
            fogMaterial.SetVector("_ViewUp", transform.up * halfHeight);
        }

        void Refresh(float now)
        {
            StartRefresh(now);
            while (nextSlice < RefreshSlices) PaintSlice();
        }

        void StartRefresh(float now)
        {
            lastRefresh = now;
            paintedTick = session.Battle.Tick;
            nextSlice = 0;
            Array.Clear(light, 0, light.Length);
            refreshFootprints.Clear();
            refreshFootprints.AddRange(session.SightFootprints);
            refreshSources.Clear();
            refreshSources.AddRange(session.SightSources(team));
        }

        void PaintSlice()
        {
            // All slices share one logic snapshot. Actors still obey live sight every tick.
            for (int i = nextSlice; i < refreshSources.Count; i += RefreshSlices)
                Paint(refreshSources[i], refreshFootprints);
            if (++nextSlice != RefreshSlices) return;

            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i].r = light[i];
                if (light[i] != 0) pixels[i].b = 255;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
        }

        void Paint(MatchSightSource source, IReadOnlyList<MatchSightFootprint> footprints)
        {
            Vector2 at = source.Position;
            float radius = source.Radius;
            float radiusSquared = radius * radius;
            float feather = Mathf.Max(cell.x, cell.y) * 1.8f;
            float inner = Mathf.Max(0, radius - feather);
            float innerSquared = inner * inner;
            int sourceX = GridX(at.x), sourceZ = GridZ(at.y);
            int left = GridX(at.x - radius), right = GridX(at.x + radius);
            int bottom = GridZ(at.y - radius), top = GridZ(at.y + radius);

            nearby.Clear();
            for (int i = 0; i < footprints.Count; i++)
            {
                var blocker = footprints[i];
                float range = radius + blocker.Radius;
                float separation = (at - blocker.Position).sqrMagnitude;
                if (separation > blocker.Radius * blocker.Radius && separation <= range * range)
                    nearby.Add(blocker);
            }
            float firstX = World(left, bottom).x;
            float worldZ = World(left, bottom).y;
            for (int z = bottom; z <= top; z++, worldZ += cell.y)
            {
                float dz = worldZ - at.y;
                float dzSquared = dz * dz;
                float worldX = firstX;
                int index = z * Resolution + left;
                for (int x = left; x <= right; x++, index++, worldX += cell.x)
                {
                    if (light[index] == 255 || (brushes[index] != 0 && brushes[index] != source.Brush && !source.RevealsBrush)) continue;
                    float dx = worldX - at.x;
                    float distanceSquared = dx * dx + dzSquared;
                    if (distanceSquared > radiusSquared) continue;
                    int brightness = distanceSquared <= innerSquared ? 255 :
                        Mathf.RoundToInt(255 * Mathf.Clamp01((radius - Mathf.Sqrt(distanceSquared)) / feather));
                    if (brightness <= light[index] || !ClearGridSight(sourceX, sourceZ, x, z)) continue;
                    if (nearby.Count != 0 && !MatchSightFootprint.Clear(nearby, at, new Vector2(worldX, worldZ))) continue;
                    light[index] = (byte)brightness;
                }
            }
        }

        int GridX(float x) => Mathf.Clamp(Mathf.FloorToInt((x - minimum.x) / cell.x), 0, Resolution - 1);
        int GridZ(float z) => Mathf.Clamp(Mathf.FloorToInt((z - minimum.y) / cell.y), 0, Resolution - 1);
        Vector2 World(int x, int z) => minimum + new Vector2((x + .5f) * cell.x, (z + .5f) * cell.y);

        void BuildWallCounts()
        {
            const int stride = Resolution + 1;
            for (int z = 0; z < Resolution; z++)
            {
                int row = 0;
                for (int x = 0; x < Resolution; x++)
                {
                    if (occluders[z * Resolution + x]) row++;
                    wallCounts[(z + 1) * stride + x + 1] = wallCounts[z * stride + x + 1] + row;
                }
            }
        }

        // The old arena draws a wall's near face. A rectangle without walls needs no grid trace.
        bool ClearGridSight(int x, int z, int targetX, int targetZ)
        {
            const int stride = Resolution + 1;
            int left = Mathf.Min(x, targetX), right = Mathf.Max(x, targetX) + 1;
            int bottom = Mathf.Min(z, targetZ) * stride, top = (Mathf.Max(z, targetZ) + 1) * stride;
            if (wallCounts[top + right] - wallCounts[top + left] ==
                wallCounts[bottom + right] - wallCounts[bottom + left]) return true;

            int dx = Mathf.Abs(targetX - x), dz = Mathf.Abs(targetZ - z);
            int stepX = x < targetX ? 1 : -1, stepZ = z < targetZ ? 1 : -1;
            int error = dx - dz;
            while (x != targetX || z != targetZ)
            {
                int doubled = error * 2;
                if (doubled > -dz) { error -= dz; x += stepX; }
                if (doubled < dx) { error += dx; z += stepZ; }
                if (x == targetX && z == targetZ) return true;
                if (occluders[z * Resolution + x]) return false;
            }
            return true;
        }

        public void Dispose()
        {
            if (camera && pass != null) camera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, pass);
            pass?.Release();
            if (minimap)
            {
                minimap.SetFloat("_VisionEnabled", 0);
                minimap.SetTexture("_VisionTex", null);
            }
            Object.Destroy(texture);
            if (fogMaterial) Object.Destroy(fogMaterial);
        }
    }
}

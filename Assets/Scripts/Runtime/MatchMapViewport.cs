using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class MatchMapViewport : MaskableGraphic
    {
        const float HalfScreenSpan = .15f;
        MatchMapProjection projection;
        Rect footprint;
        bool visible;
        Vector3 lastPosition;
        Quaternion lastRotation;
        Matrix4x4 lastProjection;
        float lastGroundY;
        internal Vector2 ViewCenter { get; private set; }

        internal void Configure(MatchMapProjection mapProjection)
        {
            projection = mapProjection;
            visible = false;
            SetVerticesDirty();
        }

        internal void Track(Camera gameCamera, TrainingWorld world)
        {
            if (projection.Diameter <= 0 || !isActiveAndEnabled || !gameCamera || world == null) return;
            Transform view = gameCamera.transform;
            Vector3 position = view.position;
            Quaternion rotation = view.rotation;
            Matrix4x4 lens = gameCamera.projectionMatrix;
            float groundY = world.CameraGroundY;
            if (visible && position == lastPosition && rotation == lastRotation && lens == lastProjection && groundY == lastGroundY)
                return;
            lastPosition = position;
            lastRotation = rotation;
            lastProjection = lens;
            lastGroundY = groundY;

            var ground = new Plane(Vector3.up, new Vector3(0, groundY, 0));
            ViewCenter = MapPoint(gameCamera, ground, .5f, .5f);
            float width = Mathf.Abs(MapPoint(gameCamera, ground, .5f + HalfScreenSpan, .5f).x -
                MapPoint(gameCamera, ground, .5f - HalfScreenSpan, .5f).x);
            float height = Mathf.Abs(MapPoint(gameCamera, ground, .5f, .5f + HalfScreenSpan).y -
                MapPoint(gameCamera, ground, .5f, .5f - HalfScreenSpan).y);
            footprint = new Rect(ViewCenter - new Vector2(width, height) * .5f, new Vector2(width, height));
            visible = true;
            SetVerticesDirty();
        }

        Vector2 MapPoint(Camera camera, Plane ground, float x, float y)
        {
            Ray ray = camera.ViewportPointToRay(new Vector3(x, y));
            Vector3 point = ground.Raycast(ray, out float hit) ? ray.GetPoint(hit) : ray.GetPoint(camera.farClipPlane);
            return projection.MapUv(TrainingWorld.PackPoint(point));
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!visible) return;
            Rect rect = rectTransform.rect;
            Vector2 min = rect.min + Vector2.Scale(rect.size, footprint.min);
            Vector2 max = rect.min + Vector2.Scale(rect.size, footprint.max);
            const float stroke = .65f;
            Color32 gold = StarTheme.Gold;
            AddStrip(mesh, min.x - stroke, min.y - stroke, max.x + stroke, min.y + stroke, gold);
            AddStrip(mesh, min.x - stroke, max.y - stroke, max.x + stroke, max.y + stroke, gold);
            AddStrip(mesh, min.x - stroke, min.y + stroke, min.x + stroke, max.y - stroke, gold);
            AddStrip(mesh, max.x - stroke, min.y + stroke, max.x + stroke, max.y - stroke, gold);
        }

        static void AddStrip(VertexHelper mesh, float left, float bottom, float right, float top, Color32 color)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector2(left, bottom), color, Vector2.zero);
            mesh.AddVert(new Vector2(left, top), color, Vector2.zero);
            mesh.AddVert(new Vector2(right, top), color, Vector2.zero);
            mesh.AddVert(new Vector2(right, bottom), color, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
}

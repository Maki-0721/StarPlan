using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class MatchMapViewport : MaskableGraphic
    {
        static readonly Vector3[] ViewCorners =
        {
            new Vector3(0, 0), new Vector3(1, 0), new Vector3(1, 1), new Vector3(0, 1)
        };
        readonly Vector2[] corners = new Vector2[4];
        MatchMapProjection projection;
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
            var plane = new Plane(Vector3.up, new Vector3(0, groundY, 0));
            Vector3 forward = view.forward;
            bool allIntersect = true;
            for (int i = 0; i < ViewCorners.Length; i++)
            {
                Vector3 point = Project(gameCamera, ViewCorners[i], plane, position, forward, out bool intersects);
                corners[i] = projection.MapUv(TrainingWorld.PackPoint(point));
                allIntersect &= intersects;
            }
            // Unclipped diagonals meet where the screen-center ray hits the ground.
            ViewCenter = allIntersect && TryCenter(out var center) ? center :
                projection.MapUv(TrainingWorld.PackPoint(
                    Project(gameCamera, new Vector3(.5f, .5f), plane, position, forward, out _)));
            visible = true;
            SetVerticesDirty();
        }

        static Vector3 Project(Camera camera, Vector3 viewport, Plane plane, Vector3 cameraPosition,
            Vector3 forward, out bool intersects)
        {
            Ray ray = camera.ViewportPointToRay(viewport);
            float rayDepth = Vector3.Dot(ray.direction, forward);
            float originDepth = Vector3.Dot(ray.origin - cameraPosition, forward);
            float far = (camera.farClipPlane - originDepth) / rayDepth;
            intersects = plane.Raycast(ray, out float hit) && hit <= far;
            return ray.GetPoint(intersects ? hit : far);
        }

        bool TryCenter(out Vector2 center)
        {
            Vector2 first = corners[2] - corners[0], second = corners[3] - corners[1];
            float turn = Cross(first, second);
            center = Vector2.zero;
            if (Mathf.Abs(turn) < 1e-8f) return false;
            center = corners[0] + first * (Cross(corners[1] - corners[0], second) / turn);
            return true;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!visible) return;
            Rect rect = rectTransform.rect;
            const float halfStroke = .8f;
            Color32 stroke = StarTheme.Gold;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 first = Local(rect, corners[i]), last = Local(rect, corners[(i + 1) % corners.Length]);
                Vector2 delta = last - first;
                if (delta.sqrMagnitude < .001f) continue;
                Vector2 width = new Vector2(-delta.y, delta.x).normalized * halfStroke;
                int index = mesh.currentVertCount;
                mesh.AddVert(first - width, stroke, Vector2.zero);
                mesh.AddVert(first + width, stroke, Vector2.zero);
                mesh.AddVert(last + width, stroke, Vector2.zero);
                mesh.AddVert(last - width, stroke, Vector2.zero);
                mesh.AddTriangle(index, index + 1, index + 2);
                mesh.AddTriangle(index, index + 2, index + 3);
            }
        }

        static Vector2 Local(Rect rect, Vector2 point) =>
            rect.min + Vector2.Scale(rect.size, point);
    }
}

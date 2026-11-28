using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace StarPlan
{
    internal sealed class LobbyStars : MaskableGraphic
    {
        readonly List<Vector3> stars = new List<Vector3>();
        float nextUpdate;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
            var random = new System.Random(1073);
            for (int i = 0; i < 188; i++)
                stars.Add(new Vector3((float)random.NextDouble(), (float)random.NextDouble(), random.Next(3)));
        }

        void Update()
        {
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + .06f;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            float time = Time.unscaledTime;
            for (int i = 0; i < stars.Count; i++)
            {
                Vector3 star = stars[i];
                float offset = Mathf.Sin(time * Mathf.PI * 2 / 3 + i * 1.7f);
                byte alpha = (byte)(40 + star.z * 44 + offset * 26);
                float size = star.z == 2 ? 2.4f : star.z == 1 ? 1.5f : 1f;
                float x = Mathf.Lerp(rect.xMin, rect.xMax, star.x);
                float y = Mathf.Lerp(rect.yMin, rect.yMax, star.y);
                var tint = new Color32(233, 224, 255, alpha);
                int first = mesh.currentVertCount;
                mesh.AddVert(new Vector3(x, y), tint, Vector2.zero);
                mesh.AddVert(new Vector3(x, y + size), tint, Vector2.zero);
                mesh.AddVert(new Vector3(x + size, y + size), tint, Vector2.zero);
                mesh.AddVert(new Vector3(x + size, y), tint, Vector2.zero);
                mesh.AddTriangle(first, first + 1, first + 2);
                mesh.AddTriangle(first, first + 2, first + 3);
            }
        }
    }
}

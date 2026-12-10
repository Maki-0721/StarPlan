using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class WardPlacementPreview : IDisposable
    {
        readonly GameObject root;
        readonly Material material;
        readonly LineRenderer range, landing;
        Vector2 rangeCenter = Vector2.positiveInfinity;

        internal WardPlacementPreview(Transform parent)
        {
            root = new GameObject("Ward placement preview");
            root.transform.SetParent(parent, false);
            material = new Material(Shader.Find("Sprites/Default"));
            range = Ring("Ward range", 44, .035f);
            landing = Ring("Ward landing", 4, .075f);
            range.startColor = range.endColor = new Color(1f, .85f, .53f, .72f);
            Hide();
        }

        internal void Show(TrainingWorld world, Vector2 owner, Vector2? point, bool valid)
        {
            if ((rangeCenter - owner).sqrMagnitude >= 64)
            {
                rangeCenter = owner;
                for (int i = 0; i < range.positionCount; i++)
                {
                    float angle = i * Mathf.PI * 2 / range.positionCount;
                    var edge = owner + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * MatchSession.WardRange;
                    range.SetPosition(i, world.GroundPoint(edge) + Vector3.up * .085f);
                }
            }
            range.enabled = true;
            landing.enabled = point.HasValue;
            if (!point.HasValue) return;
            var spot = world.GroundPoint(point.Value) + Vector3.up * .10f;
            landing.SetPosition(0, spot + Vector3.right * .30f);
            landing.SetPosition(1, spot + Vector3.forward * .30f);
            landing.SetPosition(2, spot - Vector3.right * .30f);
            landing.SetPosition(3, spot - Vector3.forward * .30f);
            landing.startColor = landing.endColor = valid ? StarTheme.Gold : StarTheme.Red;
        }

        LineRenderer Ring(string name, int segments, float width)
        {
            var node = new GameObject(name);
            node.transform.SetParent(root.transform, false);
            var line = node.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.loop = true;
            line.useWorldSpace = true;
            line.positionCount = segments;
            line.startWidth = line.endWidth = width;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        internal void Hide() => range.enabled = landing.enabled = false;

        public void Dispose()
        {
            Object.Destroy(root);
            Object.Destroy(material);
        }
    }
}

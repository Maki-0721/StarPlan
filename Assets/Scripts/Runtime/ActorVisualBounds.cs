using UnityEngine;

namespace StarPlan
{
    internal static class ActorVisualBounds
    {
        internal static float ReadoutHeight(Transform model, float feet, float fallback)
        {
            float top = 0;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled || renderer.forceRenderingOff || !renderer.gameObject.activeSelf) continue;
                float height = renderer.bounds.max.y - feet;
                if (!float.IsNaN(height) && !float.IsInfinity(height)) top = Mathf.Max(top, height);
            }
            return top > .001f ? top * 1.08f : fallback;
        }
    }
}

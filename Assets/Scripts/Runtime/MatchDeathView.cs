using UnityEngine;

namespace StarPlan
{
    [RequireComponent(typeof(Camera))]
    internal sealed class MatchDeathView : MonoBehaviour
    {
        Material material;

        void Awake()
        {
            var shader = Resources.Load<Shader>("Shaders/StarPlanDeathGray");
            if (shader && shader.isSupported)
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            enabled = false;
        }

        internal void SetDead(bool dead) => enabled = dead && material;

        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination, material);
        }

        void OnDestroy()
        {
            if (material) Destroy(material);
        }
    }
}

using UnityEngine;

namespace StarPlan
{
    internal static class HeroFog
    {
        static readonly int Mode = Shader.PropertyToID("_StarPlanHeroFogMode");
        static readonly int Parameters = Shader.PropertyToID("_StarPlanHeroFogParams");
        static readonly int FogColor = Shader.PropertyToID("_StarPlanHeroFogColor");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Register()
        {
            Camera.onPreRender -= Apply;
            Camera.onPreRender += Apply;
        }

        static void Apply(Camera camera)
        {
            if (!RenderSettings.fog)
            {
                Shader.SetGlobalInt(Mode, 0);
                return;
            }

            FogMode fogMode = RenderSettings.fogMode;
            float density = RenderSettings.fogDensity;
            float end = RenderSettings.fogEndDistance;
            float inverseRange = 1f / Mathf.Max(.00001f, end - RenderSettings.fogStartDistance);
            Color fog = RenderSettings.fogColor;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) fog = fog.linear;
            // Unity's fog equations use base-2 exponentials.
            Shader.SetGlobalInt(Mode, fogMode == FogMode.Linear ? 1 : fogMode == FogMode.Exponential ? 2 : 3);
            Shader.SetGlobalVector(Parameters, new Vector4(density * 1.2011224f, density * 1.442695f,
                -inverseRange, end * inverseRange));
            Shader.SetGlobalVector(FogColor, new Vector4(fog.r, fog.g, fog.b, fog.a));
        }
    }
}

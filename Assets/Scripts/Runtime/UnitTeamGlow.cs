using System;
using System.Collections.Generic;
using UnityEngine;

namespace StarPlan
{
    internal sealed class UnitTeamGlow : IDisposable
    {
        static readonly Color Blue = new Color32(84, 165, 255, 255);
        static readonly Color Red = new Color32(255, 94, 113, 255);
        readonly Dictionary<(Material Source, int Team, UnitTeamGlowMode Mode), Material> variants =
            new Dictionary<(Material, int, UnitTeamGlowMode), Material>();
        Shader shader;

        internal void Apply(Transform model, int team, UnitTeamGlowMode mode)
        {
            if (mode == UnitTeamGlowMode.Off || team < 0 || team > 1) return;
            if (!shader) shader = Resources.Load<Shader>("Shaders/StarPlanUnitTeamGlow");
            if (!shader) return;
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                var assigned = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < assigned.Length; i++)
                {
                    var source = assigned[i];
                    if (!source || source.shader.name != "glTF/PbrMetallicRoughness") continue;
                    var key = (source, team, mode);
                    if (!variants.TryGetValue(key, out var variant))
                    {
                        variant = new Material(source)
                        {
                            shader = shader,
                            name = source.name + " · Team " + (team + 1),
                            renderQueue = source.renderQueue
                        };
                        variant.shaderKeywords = source.shaderKeywords;
                        variant.SetOverrideTag("RenderType", source.GetTag("RenderType", false));
                        variant.SetColor("_TeamGlowColor", team == 0 ? Blue : Red);
                        variant.SetFloat("_TeamGlowMode", mode == UnitTeamGlowMode.Pale ? 1 : 0);
                        variants.Add(key, variant);
                    }
                    assigned[i] = variant;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = assigned;
            }
        }

        public void Dispose()
        {
            foreach (var variant in variants.Values) UnityEngine.Object.Destroy(variant);
            variants.Clear();
        }
    }
}

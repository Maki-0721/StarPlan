using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class HeroAppearance : IDisposable
    {
        internal const string PaintedResource = "Shaders/StarPlanHeroPainted";
        readonly Dictionary<Material, Material> materials = new Dictionary<Material, Material>();
        readonly List<Texture2D> textures = new List<Texture2D>();

        internal static async Task<HeroAppearance> ApplyAsync(Transform model, HeroPack hero, SkinPack skin, bool strict = false)
        {
            var bindings = new Dictionary<string, (string Path, string Source)>(PackFiles.NameComparer);
            foreach (var item in hero.Textures) bindings[item.Key] = (item.Value, hero.SourceFile);
            if (skin != null)
                foreach (var item in skin.Textures) bindings[item.Key] = (item.Value, skin.SourceFile);

            HeroMaterialMode mode = hero.MaterialFor(skin);
            bool usesSurface = mode != HeroMaterialMode.Lit;
            if (!usesSurface && bindings.Count == 0) return null;

            var appearance = new HeroAppearance();
            try
            {
                Shader shader = usesSurface ? Resources.Load<Shader>(PaintedResource) : null;
                if (usesSurface && !shader) throw new InvalidOperationException("缺少内置人物着色器");
                var renderers = model.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in renderers)
                foreach (var material in renderer.sharedMaterials)
                {
                    if (!material || appearance.materials.ContainsKey(material)) continue;
                    appearance.materials.Add(material, usesSurface ? Surface(material, shader, mode) : new Material(material));
                }

                foreach (var item in bindings)
                    await appearance.ApplyTextureAsync(item.Key, item.Value.Path, item.Value.Source, strict);
                if (!model)
                {
                    appearance.Dispose();
                    return null;
                }

                foreach (var renderer in renderers)
                {
                    if (!renderer) continue;
                    var assigned = renderer.sharedMaterials;
                    for (int i = 0; i < assigned.Length; i++)
                        if (assigned[i] && appearance.materials.TryGetValue(assigned[i], out var copy))
                            assigned[i] = copy;
                    renderer.sharedMaterials = assigned;
                }
                return appearance;
            }
            catch
            {
                appearance.Dispose();
                throw;
            }
        }

        static Material Surface(Material source, Shader shader, HeroMaterialMode mode)
        {
            var target = new Material(shader) { name = source.name };
            if (mode == HeroMaterialMode.Toon) target.EnableKeyword("_HERO_TOON");
            string texture = Property(source, "baseColorTexture", "_BaseMap", "_MainTex");
            if (texture != null)
            {
                var map = source.GetTexture(texture);
                if (map) target.SetTexture("baseColorTexture", map);
                target.SetTextureScale("baseColorTexture", source.GetTextureScale(texture));
                target.SetTextureOffset("baseColorTexture", source.GetTextureOffset(texture));
                string rotation = texture + "_Rotation";
                if (source.HasProperty(rotation)) target.SetVector("baseColorTexture_Rotation", source.GetVector(rotation));
                string uv = texture + "_texCoord";
                if (source.HasProperty(uv)) target.SetFloat("baseColorTexture_texCoord", source.GetFloat(uv));
            }

            string factor = Property(source, "baseColorFactor", "_BaseColor", "_Color");
            if (factor != null) target.SetColor("baseColorFactor", source.GetColor(factor));
            string cutoff = Property(source, "alphaCutoff", "_Cutoff");
            if (cutoff != null) target.SetFloat("alphaCutoff", source.GetFloat(cutoff));

            string renderType = source.GetTag("RenderType", false);
            bool premultiplied = source.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON");
            bool blended = premultiplied || source.IsKeywordEnabled("_ALPHABLEND_ON") ||
                source.renderQueue >= (int)RenderQueue.Transparent || renderType == "Transparent";
            bool masked = source.IsKeywordEnabled("_ALPHATEST_ON") || renderType == "TransparentCutout" ||
                source.renderQueue == (int)RenderQueue.AlphaTest;
            if (blended)
            {
                target.EnableKeyword(premultiplied ? "_ALPHAPREMULTIPLY_ON" : "_ALPHABLEND_ON");
                target.SetInt("_SrcBlend", (int)(premultiplied ? BlendMode.One : BlendMode.SrcAlpha));
                target.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                target.SetInt("_ZWrite", 0);
                target.SetOverrideTag("RenderType", "Transparent");
                target.renderQueue = Math.Max(source.renderQueue, (int)RenderQueue.Transparent);
            }
            else if (masked)
            {
                target.EnableKeyword("_ALPHATEST_ON");
                target.SetOverrideTag("RenderType", "TransparentCutout");
                target.renderQueue = Math.Max(source.renderQueue, (int)RenderQueue.AlphaTest);
            }
            return target;
        }

        static string Property(Material material, params string[] names) =>
            names.FirstOrDefault(name => material.HasProperty(name));

        async Task ApplyTextureAsync(string key, string path, string source, bool strict)
        {
            var properties = key.ToLowerInvariant() switch
            {
                "basecolor" => (gltf: "baseColorTexture", standard: "_MainTex", keyword: ""),
                "normal" => (gltf: "normalTexture", standard: "_BumpMap", keyword: "_NORMALMAP"),
                "emission" => (gltf: "emissiveTexture", standard: "_EmissionMap", keyword: "_EMISSION"),
                _ => (gltf: key, standard: key, keyword: "")
            };
            var targets = materials.Values.Select(material => (Material: material, Property: Property(material, properties.gltf, properties.standard)))
                .Where(entry => entry.Property != null).ToArray();
            if (targets.Length == 0) return;

            Texture2D texture = null;
            try
            {
                byte[] data = await Task.Run(() => File.ReadAllBytes(path));
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(texture, data, true)) throw new InvalidDataException("无效贴图");
                foreach (var item in targets)
                {
                    item.Material.SetTexture(item.Property, texture);
                    if (properties.keyword.Length != 0) item.Material.EnableKeyword(properties.keyword);
                }
                textures.Add(texture);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is UnityException)
            {
                if (texture) Object.Destroy(texture);
                if (strict) throw new InvalidDataException($"{source} — 无法载入贴图：{Path.GetFileName(path)}", error);
            }
        }

        public void Dispose()
        {
            foreach (var material in materials.Values) Object.Destroy(material);
            foreach (var texture in textures) Object.Destroy(texture);
            materials.Clear();
            textures.Clear();
        }
    }
}

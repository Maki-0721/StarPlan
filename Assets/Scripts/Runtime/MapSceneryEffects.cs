using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class MapSceneryEffects : IDisposable
    {
        readonly Camera camera;
        readonly CameraClearFlags clearFlags;
        readonly List<Material> surfaces = new List<Material>();
        Skybox skybox;
        Material previousSky;
        Texture2D panorama;
        bool attachedSkybox;

        internal MapSceneryEffects(Camera camera)
        {
            this.camera = camera;
            clearFlags = camera.clearFlags;
        }

        internal async Task ApplyAsync(Transform scenery, MapPack map)
        {
            if (map.FlowNode != null) ApplyFlow(scenery, map.FlowNode, map.FlowSpeed);
            if (map.SkyboxPath == null) return;
            var shader = Resources.Load<Shader>("Shaders/StarPlanMapSky");
            panorama = await StarHeroPreview.ReadImage(map.SkyboxPath);
            if (!shader || !panorama || !camera)
            {
                Debug.LogWarning("[StarPlan] 天空全景无法显示：" + map.SourceFile);
                return;
            }

            panorama.wrapModeU = TextureWrapMode.Repeat;
            panorama.wrapModeV = TextureWrapMode.Clamp;
            var material = new Material(shader) { mainTexture = panorama };
            surfaces.Add(material);
            skybox = camera.GetComponent<Skybox>();
            if (!skybox)
            {
                skybox = camera.gameObject.AddComponent<Skybox>();
                attachedSkybox = true;
            }
            previousSky = skybox.material;
            skybox.material = material;
            camera.clearFlags = CameraClearFlags.Skybox;
        }

        void ApplyFlow(Transform scenery, string nodeName, float speed)
        {
            var node = scenery.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(item => string.Equals(item.name, nodeName, StringComparison.Ordinal));
            var shader = Resources.Load<Shader>("Shaders/StarPlanMapFlow");
            if (!node || !shader)
            {
                Debug.LogWarning("[StarPlan] 找不到流动材质的节点：" + nodeName);
                return;
            }

            foreach (var renderer in node.GetComponentsInChildren<Renderer>())
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (!source) continue;
                    string tex = source.HasProperty("baseColorTexture") ? "baseColorTexture" : "_MainTex";
                    if (!source.HasProperty(tex) || !source.GetTexture(tex)) continue;
                    var animated = new Material(shader)
                    {
                        mainTexture = source.GetTexture(tex),
                        mainTextureScale = source.GetTextureScale(tex),
                        mainTextureOffset = source.GetTextureOffset(tex),
                        color = source.HasProperty("baseColorFactor") ? source.GetColor("baseColorFactor") : Color.white
                    };
                    animated.SetFloat("_Speed", speed);
                    surfaces.Add(animated);
                    materials[i] = animated;
                }
                renderer.sharedMaterials = materials;
            }
        }

        public void Dispose()
        {
            if (camera) camera.clearFlags = clearFlags;
            if (skybox)
            {
                skybox.material = previousSky;
                if (attachedSkybox) Object.Destroy(skybox);
            }
            foreach (var surface in surfaces) Object.Destroy(surface);
            if (panorama) Object.Destroy(panorama);
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StarPlan
{
    internal sealed class BattleVfxRig
    {
        readonly Transform weapon, rightHand, leftHand, chest;

        internal BattleVfxRig(Transform model, string weaponNode = null)
        {
            Transform customWeapon = null;
            foreach (var bone in model.GetComponentsInChildren<Transform>(true))
            {
                string name = bone.name;
                if (string.Equals(name, weaponNode, StringComparison.Ordinal)) customWeapon = bone;
                int namespaceEnd = name.LastIndexOf(':');
                if (namespaceEnd >= 0) name = name.Substring(namespaceEnd + 1);
                name = name.Replace("_", "").Replace("-", "").Replace(" ", "").ToLowerInvariant();
                if (!weapon && (name == "weapon" || EndsWith(name, "weaponr", "weaponsocket", "socketweapon", "weaponmount")))
                    weapon = bone;
                if (!rightHand && EndsWith(name, "handr", "rhand", "righthand", "wristr", "rightwrist")) rightHand = bone;
                if (!leftHand && EndsWith(name, "handl", "lhand", "lefthand", "wristl", "leftwrist")) leftHand = bone;
                if (!chest && EndsWith(name, "chest", "spine2", "spine02", "spine03")) chest = bone;
            }
            if (customWeapon) weapon = customWeapon;
        }

        static bool EndsWith(string name, params string[] suffixes)
        {
            foreach (string suffix in suffixes)
                if (name.EndsWith(suffix, StringComparison.Ordinal)) return true;
            return false;
        }

        internal Transform Find(string mount) => mount switch
        {
            "weapon" => weapon ? weapon : rightHand,
            "hand_r" => rightHand,
            "hand_l" => leftHand,
            "chest" => chest,
            _ => null
        };
    }

    internal sealed class BattleGhosts : IDisposable
    {
        readonly Shader shader = Resources.Load<Shader>("Shaders/StarPlanVfxGhost");
        readonly Dictionary<Material, Material> variants = new Dictionary<Material, Material>();
        readonly Dictionary<BattleActor, Dictionary<Renderer, Material[]>> active =
            new Dictionary<BattleActor, Dictionary<Renderer, Material[]>>();

        internal void Apply(BattleActor actor, Transform root)
        {
            if (!shader || !root) return;
            if (!actor.Alive || !actor.HasStatus("invisible")) { End(actor); return; }
            if (active.ContainsKey(actor)) return;
            var previous = new Dictionary<Renderer, Material[]>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var originals = renderer.sharedMaterials;
                var replacements = new Material[originals.Length];
                for (int i = 0; i < originals.Length; i++) replacements[i] = Fade(originals[i]);
                previous.Add(renderer, originals);
                renderer.sharedMaterials = replacements;
            }
            active.Add(actor, previous);
        }

        internal void End(BattleActor actor)
        {
            if (!active.TryGetValue(actor, out var original)) return;
            foreach (var pair in original) if (pair.Key) pair.Key.sharedMaterials = pair.Value;
            active.Remove(actor);
        }

        Material Fade(Material source)
        {
            if (!source) return source;
            if (variants.TryGetValue(source, out var variant)) return variant;
            variant = new Material(shader);
            string texture = Property(source, "baseColorTexture", "_MainTex");
            if (texture != null)
            {
                variant.mainTexture = source.GetTexture(texture);
                variant.mainTextureScale = source.GetTextureScale(texture);
                variant.mainTextureOffset = source.GetTextureOffset(texture);
            }
            string color = Property(source, "baseColorFactor", "_Color");
            var tint = color == null ? Color.white : source.GetColor(color);
            tint = Color.Lerp(tint, new Color(.36f, .78f, .82f), .32f);
            tint.a = .36f;
            variant.color = tint;
            variants.Add(source, variant);
            return variant;
        }

        static string Property(Material material, string first, string second) =>
            material.HasProperty(first) ? first : material.HasProperty(second) ? second : null;

        public void Dispose()
        {
            foreach (var unit in active.Values)
                foreach (var pair in unit) if (pair.Key) pair.Key.sharedMaterials = pair.Value;
            foreach (var material in variants.Values) Object.Destroy(material);
        }
    }
}

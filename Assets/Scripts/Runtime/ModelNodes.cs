using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal sealed class ModelNodes
    {
        readonly IReadOnlyList<string> defaultHidden;
        readonly Dictionary<string, Renderer[]> byName;
        readonly Dictionary<Renderer, bool> original;
        readonly HashSet<Renderer> hidden = new HashSet<Renderer>();

        internal ModelNodes(Transform model, IReadOnlyList<string> defaultHidden)
        {
            this.defaultHidden = defaultHidden;
            original = model.GetComponentsInChildren<Renderer>(true)
                .ToDictionary(renderer => renderer, renderer => renderer.forceRenderingOff);
            byName = model.GetComponentsInChildren<Transform>(true)
                .GroupBy(node => node.name, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.SelectMany(Renderers).Distinct().ToArray(),
                    StringComparer.Ordinal);
            Apply(Array.Empty<BattleState>());
        }

        static Renderer[] Renderers(Transform node)
        {
            // An importer can place one mesh on a node that also has separate mesh children.
            // Hide the attached mesh alone, and use descendants for nodes that only group meshes.
            var attached = node.GetComponents<Renderer>();
            return attached.Length != 0 ? attached : node.GetComponentsInChildren<Renderer>(true);
        }

        internal bool Apply(IEnumerable<BattleState> states)
        {
            hidden.Clear();
            Set(defaultHidden, true);
            foreach (var state in states)
            {
                Set(state.ShownModelNodes, false);
                Set(state.HiddenModelNodes, true);
            }
            bool changed = false;
            foreach (var entry in original)
            {
                var renderer = entry.Key;
                bool off = entry.Value || hidden.Contains(renderer);
                if (!renderer || renderer.forceRenderingOff == off) continue;
                renderer.forceRenderingOff = off;
                changed = true;
            }
            return changed;
        }

        void Set(IReadOnlyList<string> names, bool off)
        {
            foreach (string name in names)
            {
                if (!byName.TryGetValue(name, out var renderers)) continue;
                foreach (var renderer in renderers)
                {
                    if (off) hidden.Add(renderer);
                    else hidden.Remove(renderer);
                }
            }
        }
    }
}

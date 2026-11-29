using UnityEngine;
using UnityEngine.Rendering;

namespace StarPlan
{
    internal sealed class WorldOrderFeedback : MonoBehaviour
    {
        static readonly Color Gold = new Color32(255, 216, 122, 255);
        static readonly Color Red = new Color32(255, 83, 104, 255);
        const float Duration = .43f;
        const float RadiusScale = 1.5f;
        const int Segments = 40;

        LineRenderer ring, halo;
        Material material;
        BattleTrial trial;
        BattleActor target;
        float started;
        float radius;

        internal static WorldOrderFeedback Create(Transform parent, BattleTrial trial)
        {
            var node = new GameObject("World order feedback");
            node.transform.SetParent(parent, false);
            node.transform.rotation = Quaternion.Euler(90, 0, 0);
            var cue = node.AddComponent<WorldOrderFeedback>();
            cue.trial = trial;
            cue.material = new Material(Shader.Find("Sprites/Default"));
            cue.halo = cue.MakeRing("Order halo");
            cue.ring = cue.MakeRing("Order ring");
            return cue;
        }

        internal void Show(Vector3 at, BattleActor enemy = null)
        {
            target = enemy;
            started = Time.unscaledTime;
            radius = .62f;
            transform.position = at + Vector3.up * .07f;
            Draw(0);
        }

        void LateUpdate()
        {
            if (!ring.enabled) return;
            float progress = (Time.unscaledTime - started) / Duration;
            if (progress >= 1f || target != null && (!target.Alive || !trial.Visible(target) ||
                !FollowTarget()))
            {
                ring.enabled = halo.enabled = false;
                target = null;
                return;
            }
            Draw(progress);
        }

        bool FollowTarget()
        {
            if (!trial.TryReadoutPoints(target, out var feet, out var head)) return false;
            transform.position = feet + Vector3.up * .07f;
            radius = Mathf.Max(.44f, (head.y - feet.y) * .34f);
            return true;
        }

        void Draw(float progress)
        {
            float fade = 1f - progress;
            float size = radius * RadiusScale * Mathf.Lerp(1f, target == null ? .37f : .76f, 1f - fade * fade);
            transform.localScale = new Vector3(size, size, 1);
            var color = target == null ? Gold : Red;
            color.a = Mathf.Lerp(fade * fade, fade, .22f);
            ring.startColor = ring.endColor = color;
            color.a *= .33f;
            halo.startColor = halo.endColor = color;
            ring.widthMultiplier = .065f * Mathf.Lerp(.65f, 1f, fade);
            halo.widthMultiplier = ring.widthMultiplier * 2.9f;
            ring.enabled = halo.enabled = true;
        }

        LineRenderer MakeRing(string name)
        {
            var node = new GameObject(name);
            node.transform.SetParent(transform, false);
            var line = node.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.loop = true;
            line.useWorldSpace = false;
            line.alignment = LineAlignment.TransformZ;
            line.startWidth = line.endWidth = 1f;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.positionCount = Segments;
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * Mathf.PI * 2 / Segments;
                line.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0));
            }
            line.enabled = false;
            return line;
        }

        void OnDestroy()
        {
            if (material) Destroy(material);
        }
    }
}

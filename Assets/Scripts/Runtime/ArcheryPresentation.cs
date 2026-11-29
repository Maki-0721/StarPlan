using UnityEngine;
using UnityEngine.Rendering;

namespace StarPlan
{
    // Presentation is assembled from the bow hand, draw hand and actor aim.
    internal sealed class ArcheryPresentation
    {
        const int LimbPoints = 17;
        static readonly Color Cyan = new Color32(81, 171, 245, 207);
        static readonly Color Pearl = new Color32(199, 229, 255, 235);
        static Material material;

        readonly Transform actor, left, right;
        readonly float height;
        readonly LineRenderer limbs, core, stringLine, shaft, point;
        readonly Vector3[] curve = new Vector3[LimbPoints];

        internal ArcheryPresentation(Transform model)
        {
            var rig = new BattleVfxRig(model);
            left = rig.Find("hand_l");
            right = rig.Find("hand_r");
            actor = model.parent ? model.parent : model;
            if (!left || !right) return;
            height = ActorVisualBounds.ReadoutHeight(model, actor.position.y, 1.9f) / 1.08f;
            limbs = Line(model, "Bow limbs", LimbPoints, .033f, Cyan);
            core = Line(model, "Bow limb inlay", LimbPoints, .008f, Pearl);
            stringLine = Line(model, "Bowstring", 3, .006f, Pearl);
            shaft = Line(model, "Nocked arrow", 2, .010f, Pearl);
            point = Line(model, "Arrowhead", 3, .012f, Cyan);
        }

        internal void Hide()
        {
            if (!limbs) return;
            SetBowVisible(false);
            shaft.enabled = point.enabled = false;
        }

        internal void Render(HumanoidMotions.Archery bow, float time, float weight, bool released)
        {
            if (!limbs) return;
            bool show = weight > .015f;
            SetBowVisible(show);
            if (!show)
            {
                shaft.enabled = point.enabled = false;
                return;
            }

            float pitch = bow.Elevation * Mathf.Deg2Rad;
            Vector3 line = actor.forward * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch);
            Vector3 up = Vector3.Cross(line, actor.right).normalized;
            Vector3 grip = left.position + line * (height * .020f);
            float draw = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(bow.Release * .45f, bow.Release, time));
            float rebound = Mathf.SmoothStep(1, 0, Mathf.InverseLerp(bow.Release, bow.Release + .07f, time));
            float flex = released ? rebound : draw;
            for (int i = 0; i < LimbPoints; i++)
            {
                float t = 2f * i / (LimbPoints - 1) - 1f;
                float arc = t * t * (-.110f - .018f * flex) + .028f * Mathf.Pow(Mathf.Abs(t), 8);
                curve[i] = grip + up * (t * .238f * height) + line * (arc * height);
            }
            limbs.SetPositions(curve);
            core.SetPositions(curve);
            bool nocked = time >= bow.Release * .43f;
            Vector3 midpoint = (curve[0] + curve[LimbPoints - 1]) * .5f;
            Vector3 nock = right.position + actor.right * (height * .009f);
            Vector3 stringCenter = !nocked ? midpoint : released ? Vector3.Lerp(midpoint, nock, rebound) : nock;
            stringLine.SetPosition(0, curve[0]);
            stringLine.SetPosition(1, stringCenter);
            stringLine.SetPosition(2, curve[LimbPoints - 1]);

            bool holdArrow = !released && time >= bow.Release * .18f;
            shaft.enabled = point.enabled = holdArrow;
            if (!holdArrow) return;
            Vector3 shaftDirection = nocked ? Vector3.Lerp(line, (grip - nock).normalized, .85f).normalized :
                Vector3.Slerp(Vector3.up, line, Mathf.InverseLerp(bow.Release * .18f, bow.Release * .43f, time));
            Vector3 tip = nock + shaftDirection * (height * .40f);
            shaft.SetPosition(0, nock);
            shaft.SetPosition(1, tip);
            Vector3 barb = tip - shaftDirection * (.042f * height);
            point.SetPosition(0, barb + up * (.012f * height));
            point.SetPosition(1, tip);
            point.SetPosition(2, barb - up * (.012f * height));
        }

        void SetBowVisible(bool visible) => limbs.enabled = core.enabled = stringLine.enabled = visible;

        LineRenderer Line(Transform host, string name, int count, float width, Color color)
        {
            var node = new GameObject(name);
            node.transform.SetParent(host, false);
            var line = node.AddComponent<LineRenderer>();
            if (!material)
            {
                material = new Material(Resources.Load<Shader>("Shaders/StarPlanVfx")) { name = "Archery light" };
                material.hideFlags = HideFlags.HideAndDontSave;
            }
            line.sharedMaterial = material;
            line.positionCount = count;
            line.useWorldSpace = true;
            line.startWidth = line.endWidth = height * width;
            line.startColor = line.endColor = color;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            return line;
        }
    }
}

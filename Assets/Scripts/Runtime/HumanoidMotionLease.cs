using UnityEngine;

namespace StarPlan
{
    internal sealed class HumanoidMotionLease : MonoBehaviour
    {
        HumanoidMotions.ClipSet set;

        internal void Bind(HumanoidMotions.ClipSet value)
        {
            set = value;
            set.Users++;
            set.UsedAt = Time.realtimeSinceStartupAsDouble;
        }

        void OnDestroy()
        {
            if (set == null) return;
            set.Users--;
            set.UsedAt = Time.realtimeSinceStartupAsDouble;
            HumanoidMotions.Trim();
        }
    }
}

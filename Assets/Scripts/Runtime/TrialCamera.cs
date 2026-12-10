using UnityEngine;

namespace StarPlan
{
    internal sealed class TrialCamera
    {
        const float DefaultDistance = 32f;
        const float NearDistance = 20f;
        const float FarDistance = 65f;
        const float Pitch = 55f;
        const float LookHeight = 1.8f;
        const float FollowTime = 1f / 6f;
        const float ZoomPerNotch = 2.5f;

        readonly Camera camera;
        readonly Quaternion view;
        Vector3 velocity;
        Vector3 center;
        float distanceVelocity;
        float currentDistance = DefaultDistance;
        float distance = DefaultDistance;
        internal Vector3 Center => center;
        internal Vector2 GroundRight { get; }
        internal Vector2 GroundUp { get; }
        internal Vector2 GroundViewOffset { get; }

        internal TrialCamera(Camera camera, float yaw)
        {
            this.camera = camera;
            view = Quaternion.Euler(Pitch, yaw, 0);
            Quaternion ground = Quaternion.Euler(0, yaw, 0);
            Vector3 right = ground * Vector3.right;
            Vector3 up = ground * Vector3.forward;
            GroundRight = new Vector2(right.x, right.z).normalized;
            GroundUp = new Vector2(up.x, up.z).normalized;
            GroundViewOffset = GroundUp * (LookHeight / Mathf.Tan(Pitch * Mathf.Deg2Rad));
            camera.orthographic = false;
            camera.fieldOfView = 45f;
            camera.nearClipPlane = .2f;
            camera.farClipPlane = 400f;
        }

        internal void Zoom(float notches) =>
            distance = Mathf.Clamp(distance - notches * ZoomPerNotch, NearDistance, FarDistance);

        internal void Follow(Vector3 focus, Vector2 minimum, Vector2 maximum, bool snap, bool immediate = false)
        {
            focus.x = Mathf.Clamp(focus.x, minimum.x, maximum.x);
            focus.z = Mathf.Clamp(focus.z, minimum.y, maximum.y);
            if (snap)
            {
                center = focus;
                currentDistance = distance;
                velocity = Vector3.zero;
                distanceVelocity = 0;
            }
            else
            {
                if (immediate)
                {
                    center = focus;
                    velocity = Vector3.zero;
                }
                else if (Time.deltaTime > 0)
                    center = Vector3.SmoothDamp(center, focus, ref velocity, FollowTime);
                if (Time.deltaTime > 0)
                    currentDistance = Mathf.SmoothDamp(currentDistance, distance, ref distanceVelocity, FollowTime);
                float x = Mathf.Clamp(center.x, minimum.x, maximum.x);
                float z = Mathf.Clamp(center.z, minimum.y, maximum.y);
                if (center.x != x) velocity.x = 0;
                if (center.z != z) velocity.z = 0;
                center.x = x;
                center.z = z;
            }
            Vector3 eye = center + Vector3.up * LookHeight + view * Vector3.back * currentDistance;
            camera.transform.SetPositionAndRotation(eye, view);
            CoverViewWithShadows();
        }

        // 阴影范围跟镜头走：画质里的固定阴影距离（高 40 米）比镜头看到的最远地面近，
        // 画面远的那半没有阴影，分界线会随镜头移动。这里按画面上沿那条视线落到地面的深度来定阴影距离。
        void CoverViewWithShadows()
        {
            if (QualitySettings.shadows == ShadowQuality.Disable) return;
            float halfFov = camera.fieldOfView * .5f;
            float height = currentDistance * Mathf.Sin(Pitch * Mathf.Deg2Rad) + LookHeight;
            float farDepth = height / Mathf.Sin((Pitch - halfFov) * Mathf.Deg2Rad) * Mathf.Cos(halfFov * Mathf.Deg2Rad);
            QualitySettings.shadowDistance = farDepth + 8f;
        }

        internal Vector2 ToGroundDirection(Vector2 screenDirection) =>
            GroundRight * screenDirection.x + GroundUp * screenDirection.y;
    }
}

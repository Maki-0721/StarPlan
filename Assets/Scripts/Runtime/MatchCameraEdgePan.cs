using UnityEngine;

namespace StarPlan
{
    internal sealed class MatchCameraEdgePan
    {
        const float Distance = 10f;
        const float UnitsPerSecond = 1550f;
        const float Acceleration = 7300f;
        Vector2 velocity;
        bool waitForCenter;

        internal void WaitForCenter()
        {
            waitForCenter = true;
            Stop();
        }

        internal void Stop() => velocity = Vector2.zero;

        internal void Reset()
        {
            waitForCenter = false;
            Stop();
        }

        internal void Tick(TrainingWorld world, Vector2 pointer, Vector2 size, bool allowed, float speed, float delta)
        {
            Vector2 direction = Direction(pointer, size);
            if (direction == Vector2.zero) waitForCenter = false;
            if (!allowed || waitForCenter || direction == Vector2.zero)
            {
                Stop();
                return;
            }

            delta = Mathf.Min(delta, .05f);
            velocity = Vector2.MoveTowards(velocity, direction * UnitsPerSecond * speed, Acceleration * speed * delta);
            if (velocity.sqrMagnitude > 0)
                world.PanCamera(world.ScreenToGround(velocity) * delta);
        }

        static Vector2 Direction(Vector2 pointer, Vector2 size)
        {
            if (pointer.x < 0 || pointer.y < 0 || pointer.x >= size.x || pointer.y >= size.y) return Vector2.zero;
            float horizontal = pointer.x < Distance ? -1 : pointer.x >= size.x - Distance ? 1 : 0;
            float vertical = pointer.y < Distance ? -1 : pointer.y >= size.y - Distance ? 1 : 0;
            return new Vector2(horizontal, vertical).normalized;
        }
    }
}

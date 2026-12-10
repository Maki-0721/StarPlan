using UnityEngine;
using Mask = StarPlan.BattleVfxTextures.Mask;

namespace StarPlan
{
    internal sealed partial class BattleVfx
    {
        static readonly Rect FullUv = new Rect(0, 0, 1, 1);
        static readonly Vector3 Up = Vector3.up;
        static readonly Color TeleportOrigin = new Color32(106, 190, 255, 255);
        static readonly Color TeleportDestination = new Color32(255, 191, 101, 255);

        int DrawTeleport(MatchSession match, float fraction)
        {
            var caster = match.Player.Actor;
            var anchor = match.TeleportAnchor;
            if (anchor != null)
            {
                float seconds = (match.Battle.Tick + fraction) * BattleSession.TickSeconds;
                float charge = Mathf.SmoothStep(.42f, 1f, match.TeleportProgress * 6);
                int origin = DrawTeleportColumn(caster, caster, TeleportOrigin, 5.5f, 1.18f, seconds, charge) ? 1 : 0;
                int destination = DrawTeleportColumn(caster, anchor, TeleportDestination, 7.1f, 1.48f, seconds, charge) ? 1 : 0;
                return origin + destination;
            }

            if (match.LastTeleportArrival is { } arrival)
            {
                float phase = (match.Battle.Tick - arrival.Tick + fraction) * BattleSession.TickSeconds / .5f;
                if (phase < 1 && trial.IsEffectVisible(caster, arrival.Position))
                {
                    var foot = world.GroundPoint(arrival.Position) + Up * .08f;
                    if (InView(foot))
                    {
                        Flat(Mask.Shock, null, foot, 1.05f + phase * 2.1f, phase * 95,
                            Alpha(TeleportDestination, (1 - phase) * .86f));
                        Billboard(Layer(Mask.Flare), foot + Up * .72f, .90f + phase * .35f, 0,
                            Alpha(Color.Lerp(TeleportDestination, Color.white, .6f), (1 - phase) * .74f), FrameUv(phase));
                    }
                }
            }
            return 0;
        }

        bool DrawTeleportColumn(BattleActor caster, BattleActor endpoint, Color tint,
            float height, float radius, float seconds, float charge)
        {
            if (!endpoint.Alive || !trial.Visible(endpoint) || !trial.IsEffectVisible(caster, endpoint.Position))
                return false;
            var point = trial.TryReadoutPoints(endpoint, out var feet, out _) ? TrainingWorld.PackPoint(feet) : endpoint.Position;
            var foot = world.GroundPoint(point) + Up * .08f;
            var top = foot + Up * (height * Mathf.Lerp(.64f, 1, charge));
            if (!InView(foot) && !InView(top)) return false;

            float light = charge * (.86f + .12f * Mathf.Sin(seconds * 7));
            Color core = Alpha(Color.Lerp(tint, Color.white, .68f), light);
            var pillar = Layer(Mask.Pillar);
            Ribbon(pillar, foot, top, radius * .64f, Alpha(tint, light * .76f), false, true);
            Ribbon(pillar, foot, top, radius * .19f, core, false, true);
            Flat(Mask.Rune, null, foot, radius, seconds * 78, Alpha(tint, light * .86f));
            Flat(Mask.Ring, null, foot + Up * .012f, radius * .71f, -seconds * 45, Alpha(core, .73f));
            Flat(Mask.Glow, null, foot - Up * .015f, radius * 1.23f, 0, Alpha(tint, light * .34f));
            Orbit(foot + Up * .56f, radius * .76f, seconds * 3, 5, .095f, Alpha(core, .78f), .36f);
            return true;
        }

        void Draw(Effect effect, Vector3 at, float elapsed, float phase, bool persistent)
        {
            var spec = effect.Spec;
            float scale = spec.Scale;
            if (scale <= 0) return;
            float radius = Metres(spec.Radius, effect.Radius > .65f ? effect.Radius : 1.15f) * scale;
            float opacity = Mathf.Clamp01(spec.Opacity ?? .92f);
            float rotation = (spec.Rotation ?? 28) * elapsed;
            float end = persistent ? 1 : Mathf.Clamp01((1 - phase) * 4);
            Color tint = Alpha(effect.Color, opacity * end);
            Color core = Alpha(Color.Lerp(effect.Color, Color.white, .60f), opacity * end);
            string art = spec.TexturePath;
            switch (effect.Kind)
            {
                case Kind.Projectile:
                    Projectile(effect, at + Up * .62f, elapsed, tint, core, persistent);
                    break;
                case Kind.Slash:
                    Slash(effect, at - Up * .18f, radius, phase, tint, core);
                    break;
                case Kind.GroundRing:
                    at += Up * .06f;
                    Flat(art == null ? Mask.Ring : Mask.Glow, art, at, radius, rotation, tint);
                    Flat(Mask.Ring, null, at + Up * .008f, Metres(spec.InnerRadius, radius * .79f / scale) * scale,
                        -rotation, Alpha(core, .43f));
                    break;
                case Kind.Impact:
                    at += Up * .54f;
                    var burst = Layer(Mask.Flare, art);
                    Billboard(burst, at, radius * (.56f + phase * .82f), .06f, core,
                        art == null ? FrameUv(phase) : FullUv);
                    Flat(Mask.Shock, null, at - Up * .47f, radius * (.48f + phase * .77f), rotation, Alpha(tint, .68f));
                    Particles(effect, at, radius, phase, Count(spec, 11), tint, false);
                    break;
                case Kind.Pillar:
                    Pillar(effect, at, radius, phase, tint, core);
                    break;
                case Kind.Shield:
                    Shield(effect, at, radius, elapsed, tint, core);
                    break;
                case Kind.Aura:
                    Flat(Mask.Rune, art, at - Up * .64f, radius, rotation, Alpha(tint, .58f));
                    Orbit(at - Up * .15f, radius * .92f, elapsed * 2.8f, Count(spec, 7), .13f * scale, core, .22f);
                    break;
                case Kind.HealSparkle:
                    at -= Up * .54f;
                    Flat(Mask.Glow, null, at, radius, rotation, Alpha(tint, .40f * (1 - phase)));
                    Particles(effect, at, radius, phase, Count(spec, 12), core, true);
                    break;
                case Kind.DashTrail:
                    Afterimages(effect, at, elapsed, tint, core);
                    break;
                case Kind.StunStars:
                    Orbit(at + Up * .16f, radius * .42f, elapsed * 4.2f, Count(spec, 4), .19f * scale, core, .11f);
                    break;
                case Kind.Field:
                    at += Up * .074f;
                    Flat(Mask.Rune, art, at, radius, rotation, tint);
                    Flat(Mask.Rune, null, at + Up * .011f, Metres(spec.InnerRadius, radius * .58f / scale) * scale,
                        -rotation * .64f, Alpha(core, .56f));
                    Flat(Mask.Glow, null, at - Up * .015f, radius * .85f, rotation, Alpha(tint, .16f));
                    break;
                case Kind.Beam:
                    Beam(effect, at, radius, tint, core);
                    break;
            }
        }

        void Projectile(Effect effect, Vector3 at, float elapsed, Color tint, Color core, bool flying)
        {
            var spec = effect.Spec;
            float scale = spec.Scale;
            float width = Metres(spec.Width, Mathf.Max(.22f, effect.Width * .64f)) * scale;
            float length = Metres(spec.TrailLength, 1.95f) * scale;
            if (flying)
            {
                Vector3 launch = effect.LaunchPosition + effect.LaunchOffset + Up * .62f;
                // A new trail starts at its launch socket and grows as the projectile flies.
                length = Mathf.Min(length, Mathf.Max(0, Vector3.Dot(at - launch, effect.Direction)));
            }
            Vector3 tail = at - effect.Direction * length;
            Ribbon(Layer(Mask.Beam), tail, at, width * .78f, Alpha(tint, .57f), false);
            Ribbon(Layer(Mask.Beam), Vector3.Lerp(tail, at, .22f), at, width * .22f, core, false);
            int stars = Mathf.Min(Count(spec, 5), Mathf.CeilToInt(length / Mathf.Max(.08f, width * .6f)));
            for (int i = 0; i < stars; i++)
            {
                float offset = (i + 1f) / (stars + 1) * length;
                Vector3 center = at - effect.Direction * offset +
                    Vector3.Cross(Up, effect.Direction) * Mathf.Sin(i * 7 + elapsed * 12) * width * .64f;
                Billboard(Layer(Mask.Star), center, width * (.37f - .22f * i / stars), elapsed * .8f, Alpha(core, .72f), FullUv);
            }
            Billboard(Layer(Mask.Glow), at, width * 1.45f, 0, Alpha(tint, .68f), FullUv);
            Billboard(Layer(Mask.Star, spec.TexturePath), at, width, elapsed * 1.2f, core, FullUv);
        }

        void Slash(Effect effect, Vector3 at, float radius, float phase, Color tint, Color core)
        {
            const int segments = 18;
            float angle = Mathf.Clamp(effect.Spec.Angle ?? 122, 10, 360);
            float start = -angle * .5f + phase * 31;
            float width = Metres(effect.Spec.Width, radius * .24f / effect.Spec.Scale) * effect.Spec.Scale;
            var layer = Layer(Mask.Beam);
            for (int i = 0; i < segments; i++)
            {
                float t = i / (float)segments;
                Vector3 left = Quaternion.AngleAxis(start + t * angle, Up) * effect.Direction;
                Vector3 right = Quaternion.AngleAxis(start + (i + 1f) / segments * angle, Up) * effect.Direction;
                float fade = Mathf.Sin((t * .83f + .10f) * Mathf.PI);
                layer.Quad(at + left * (radius - width * fade), at + right * (radius - width * fade),
                    at + right * (radius + width * fade), at + left * (radius + width * fade), Alpha(tint, .74f * fade), FullUv);
                Ribbon(layer, at + left * radius, at + right * radius, width * .2f, Alpha(core, fade), true);
            }
            float yaw = Mathf.Atan2(effect.Direction.x, effect.Direction.z) * Mathf.Rad2Deg;
            Flat(Mask.Arc, effect.Spec.TexturePath, at, radius * 1.24f, yaw, Alpha(tint, .37f));
        }

        void Pillar(Effect effect, Vector3 at, float radius, float phase, Color tint, Color core)
        {
            float height = Metres(effect.Spec.Height, 4.3f) * effect.Spec.Scale;
            float width = Metres(effect.Spec.Width, .52f) * effect.Spec.Scale;
            int count = Count(effect.Spec, 1);
            if (count == 0) return;
            Flat(Mask.Shock, null, at + Up * .06f, radius * (.68f + phase * .25f), phase * 70, Alpha(tint, .66f));
            var outer = Layer(Mask.Pillar, effect.Spec.TexturePath);
            var inner = Layer(Mask.Pillar);
            var star = Layer(Mask.Star);
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.39996f + effect.Started * .27f;
                float scatter = radius * .83f * Mathf.Sqrt(i / (float)count);
                float progress = Mathf.Clamp01(phase - .23f * i / count);
                float strength = i == 0 ? 1 : Mathf.Clamp01((phase - .20f * i / count) * 8);
                var foot = at + new Vector3(Mathf.Cos(angle) * scatter, .06f, Mathf.Sin(angle) * scatter);
                var end = foot + Up * (height * (1 - progress * .13f - .27f * i / count));
                Ribbon(outer, foot, end, width * 2f, Alpha(tint, .57f * strength), false, true);
                Ribbon(inner, foot, end, width * .52f, Alpha(core, strength), false, true);
                Billboard(star, Vector3.Lerp(foot, end, .19f), width * (.62f + progress * .45f), progress,
                    Alpha(core, .73f * strength), FullUv);
            }
        }

        void Shield(Effect effect, Vector3 at, float radius, float elapsed, Color tint, Color core)
        {
            float edge = Mathf.Clamp(effect.Spec.EdgeBrightness ?? 1, 0, 2);
            Billboard(Layer(Mask.Glow, effect.Spec.TexturePath), at, radius, 0, Alpha(tint, .15f), FullUv);
            Billboard(Layer(Mask.Ring), at, radius * .87f, elapsed * .52f, Alpha(tint, .59f * edge), FullUv);
            Billboard(Layer(Mask.Rune), at, radius, -elapsed * .29f, Alpha(core, .29f * edge), FullUv);
            Flat(Mask.Ring, null, at - Up * .68f, radius * .92f, elapsed * 24, Alpha(tint, .62f * edge));
            Orbit(at, radius * .72f, elapsed * 2, Count(effect.Spec, 4), .09f * effect.Spec.Scale, core, radius * .48f);
        }

        void Afterimages(Effect effect, Vector3 at, float elapsed, Color tint, Color core)
        {
            int count = Count(effect.Spec, 9);
            if (count == 0) return;
            if (elapsed >= effect.LastSample + .027f)
            {
                effect.History[effect.HistoryNext] = at;
                effect.HistoryNext = (effect.HistoryNext + 1) % count;
                effect.Samples = Mathf.Min(count, effect.Samples + 1);
                effect.LastSample = elapsed;
            }
            Vector3 previous = at;
            float scale = effect.Spec.Scale;
            for (int i = 0; i < effect.Samples; i++)
            {
                int index = (effect.HistoryNext + count - 1 - i) % count;
                Vector3 center = effect.History[index];
                float fade = 1 - i / (float)count;
                Billboard(Layer(Mask.Dust, effect.Spec.TexturePath), center, fade * .63f * scale, i * .29f,
                    Alpha(tint, fade * .62f), FullUv);
                Ribbon(Layer(Mask.Beam), previous, center, fade * scale * .19f, Alpha(core, fade * .51f), false);
                previous = center;
            }
        }

        void Beam(Effect effect, Vector3 at, float radius, Color tint, Color core)
        {
            Vector3 end = effect.Target == null ? at + effect.Direction * radius : trial.VfxAnchor(effect.Target, "chest");
            float width = Metres(effect.Spec.Width, .20f) * effect.Spec.Scale;
            Ribbon(Layer(Mask.Beam, effect.Spec.TexturePath), at, end, width * 1.35f, Alpha(tint, .70f), false);
            Ribbon(Layer(Mask.Beam), at, end, width * .38f, core, false);
            Billboard(Layer(Mask.Star), end, width * 2.3f, 0, core, FullUv);
        }

        void Particles(Effect effect, Vector3 at, float radius, float phase, int count, Color tint, bool rising)
        {
            var layer = Layer(Mask.Star, rising ? effect.Spec.TexturePath : null);
            var spark = rising ? null : Layer(Mask.Spark);
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.39996f + effect.Started * .38f;
                float spread = (.29f + (i % 5) * .14f) * radius;
                float height = rising ? (.17f + phase * (1.05f + i % 4 * .26f)) : Mathf.Sin(phase * Mathf.PI) * (.3f + i % 4 * .17f);
                float distance = rising ? spread * (1 - phase * .47f) : spread * (phase * .98f + .22f);
                Vector3 center = at + new Vector3(Mathf.Cos(angle) * distance, height, Mathf.Sin(angle) * distance);
                float size = (.11f + i % 3 * .022f) * effect.Spec.Scale;
                var color = Alpha(tint, .65f + i % 3 * .16f);
                if (spark != null && i % 3 == 0) Billboard(spark, center, size * 1.8f, angle, color, FrameUv(phase));
                else Billboard(layer, center, size, angle + phase, color, FullUv);
            }
        }

        void Orbit(Vector3 at, float radius, float radians, int count, float size, Color tint, float rise)
        {
            var layer = Layer(Mask.Star);
            for (int i = 0; i < count; i++)
            {
                float a = radians + Mathf.PI * 2 * i / count;
                Vector3 center = at + new Vector3(radius * Mathf.Cos(a), rise * Mathf.Sin(a * 1.3f), radius * Mathf.Sin(a));
                Billboard(layer, center, size, a * .48f, tint, FullUv);
            }
        }

        static int Count(BattleVfxSpec spec, int fallback) => Mathf.Clamp(spec.Count ?? fallback, 0, ParticleLimit);
        static float Metres(float? units, float fallback) => units.HasValue ? Mathf.Max(0, units.Value) * .01f : fallback;
        static Color Alpha(Color color, float strength) { color.a *= Mathf.Clamp01(strength); return color; }

        static Rect FrameUv(float phase)
        {
            int frame = Mathf.Min(15, (int)(phase * 16));
            return new Rect(frame % 4 * .25f, (3 - frame / 4) * .25f, .25f, .25f);
        }

        void Flat(Mask mask, string path, Vector3 at, float radius, float rotation, Color color)
        {
            Quaternion yaw = Quaternion.Euler(0, rotation, 0);
            Plane(Layer(mask, path), at, yaw * Vector3.right * radius, yaw * Vector3.forward * radius, color, FullUv);
        }

        void Billboard(Batch batch, Vector3 at, float radius, float radians, Color color, Rect uv)
        {
            Vector3 right = camera.transform.right;
            Vector3 up = camera.transform.up;
            float sine = Mathf.Sin(radians), cosine = Mathf.Cos(radians);
            Plane(batch, at, (right * cosine + up * sine) * radius, (up * cosine - right * sine) * radius, color, uv);
        }

        static void Plane(Batch batch, Vector3 at, Vector3 x, Vector3 y, Color color, Rect uv) =>
            batch.Quad(at - x - y, at + x - y, at + x + y, at - x + y, color, uv);

        void Ribbon(Batch batch, Vector3 start, Vector3 end, float width, Color color, bool flat, bool vertical = false)
        {
            var delta = end - start;
            if (delta.sqrMagnitude < .00001f || width <= 0) return;
            var across = Vector3.Cross(flat ? Up : camera.transform.forward, delta).normalized * width;
            if (vertical) batch.Quad(start - across, start + across, end + across, end - across, color, FullUv);
            else batch.Quad(start - across, end - across, end + across, start + across, color, FullUv);
        }
    }
}

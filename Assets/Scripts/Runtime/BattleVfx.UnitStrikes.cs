using UnityEngine;

namespace StarPlan
{
    internal sealed partial class BattleVfx
    {
        internal void Strike(BattlePlayEvent cue, UnitAttackVisual art)
        {
            var actor = cue.Actor;
            var target = cue.Target;
            Vector2 facing = target.Position - cue.Position;
            float flight = 0;
            if (art.LaunchVisual != null && shader && Parse(art.LaunchVisual.Kind) == Kind.Projectile && art.Flight > 0)
            {
                flight = art.Flight;
                var origin = trial.VfxAnchor(actor, art.LaunchVisual.Attach ?? "chest") - Vector3.up * .62f;
                var end = world.GroundPoint(target.Position);
                var shot = Take(art.LaunchVisual, actor, target, Kind.Projectile, origin, facing, 0);
                shot.Travelling = true;
                shot.TravelEnd = end;
                shot.TravelArc = art.Arc;
                shot.Duration = flight;
                active.Add(shot);
                PlayStrikeSound(art.Launch, cue, cue.Position, facing);
            }
            else if (art.Launch != null)
            {
                var launch = Cue(art.Launch, art.LaunchVisual, cue, cue.Position, facing);
                Play(launch);
                trial.PlaySound(launch);
            }

            else trial.PlaySound(cue);

            if (art.Impact == null) return;
            var impact = Cue(art.Impact, art.ImpactVisual, cue, target.Position, facing);
            if (flight <= 0)
            {
                if (trial.IsEffectVisible(actor, impact.Position))
                {
                    Play(impact);
                    trial.PlaySound(impact);
                }
                return;
            }
            var kind = shader ? Parse(art.ImpactVisual?.Kind) : Kind.None;
            if (art.ImpactVisual == null && string.IsNullOrWhiteSpace(impact.Sound)) return;
            // The empty visual also schedules a sound-only impact without changing the combat tick.
            var effect = Take(art.ImpactVisual ?? new BattleVfxSpec(art.Impact, EmptyValues, impact.SoundAssetRoot),
                actor, target, kind, world.GroundPoint(target.Position), facing, 0);
            effect.Started += flight;
            effect.Duration = kind == Kind.None ? .04f : Mathf.Max(.04f, art.ImpactVisual.Time ?? DefaultTime(kind));
            effect.PendingSound = impact;
            active.Add(effect);
        }

        static readonly System.Collections.Generic.Dictionary<string, float> EmptyValues =
            new System.Collections.Generic.Dictionary<string, float>();

        void PlayStrikeSound(BattleEffect effect, BattlePlayEvent cue, Vector2 at, Vector2 facing)
        {
            if (effect != null) trial.PlaySound(Cue(effect, null, cue, at, facing));
        }

        static BattlePlayEvent Cue(BattleEffect effect, BattleVfxSpec visual, BattlePlayEvent original, Vector2 at, Vector2 facing) =>
            new BattlePlayEvent(original.Actor, original.Target, at, null, effect.Text("vfx"), null,
                0, visual, facing, soundEffect: effect);
    }
}

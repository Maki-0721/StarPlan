using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace StarPlan
{
    internal sealed class PackAnimationPlayer
    {
        static readonly Dictionary<string, string[]> Aliases = new Dictionary<string, string[]>(PackFiles.NameComparer)
        {
            ["idle"] = new[] { "idle", "standingidle", "stand" },
            ["run"] = new[] { "run", "running", "jog", "jogging", "walk", "walking" },
            ["attack"] = new[] { "attack", "shoot", "shooting", "bowshoot", "fire", "slash", "slashing", "swing", "strike", "cast", "casting" },
            ["shoot"] = new[] { "shoot", "shooting", "bowshoot", "fire", "attack" },
            ["slash"] = new[] { "slash", "slashing", "swing", "strike", "melee", "attack" },
            ["cast"] = new[] { "cast", "casting", "spellcast", "magiccast", "spell" },
            ["skill1"] = new[] { "skill1", "skillq", "q" },
            ["skill2"] = new[] { "skill2", "skillw", "w" },
            ["skill3"] = new[] { "skill3", "skille", "e" },
            ["skill4"] = new[] { "skill4", "skillr", "r" },
            ["hit"] = new[] { "hit", "hitreact", "hitreaction", "gethit", "hurt", "damaged", "stagger", "impactreaction" },
            ["death"] = new[] { "death", "die", "dying", "dead", "defeat", "defeated", "knockout" }
        };
        static readonly char[] Digits = "0123456789".ToCharArray();

        sealed class Clip
        {
            internal readonly string Name, Key, BaseKey, Words;

            internal Clip(string name)
            {
                Name = name;
                var words = new StringBuilder(" ");
                char previous = ' ';
                foreach (char character in name)
                {
                    if (!char.IsLetterOrDigit(character))
                    {
                        if (words[words.Length - 1] != ' ') words.Append(' ');
                    }
                    else
                    {
                        if (char.IsUpper(character) && char.IsLower(previous)) words.Append(' ');
                        words.Append(char.ToLowerInvariant(character));
                    }
                    previous = character;
                }
                if (words[words.Length - 1] != ' ') words.Append(' ');
                Words = words.ToString();
                Key = Words.Replace(" ", "");
                BaseKey = Key.TrimEnd(Digits);
            }

            internal int MatchRank(string alias)
            {
                if (Key == alias) return 3;
                if (Words.IndexOf(" " + alias + " ", StringComparison.Ordinal) >= 0) return 2;
                return alias.Length >= 3 && !char.IsDigit(alias[alias.Length - 1]) &&
                    BaseKey.EndsWith(alias, StringComparison.Ordinal) ? 1 : 0;
            }
        }

        sealed class Track
        {
            internal readonly Animation Animation;
            internal readonly List<Clip> Clips = new List<Clip>();
            internal readonly Dictionary<string, string> Resolved = new Dictionary<string, string>(PackFiles.NameComparer);
            internal readonly Transform UpperBody;
            readonly Dictionary<string, ActionClip> actionClips = new Dictionary<string, ActionClip>(StringComparer.Ordinal);
            ActionClip active;
            internal AnimationState LoopState, RunState;
            internal AnimationState Action => active?.State;
            internal HumanoidMotions.Archery Bow;
            internal bool HasRunClip, Released;
            bool attack, dying;
            float endsAt, fadeSeconds, fadeEndsAt, bowDeadline;

            internal float ActionDeadline
            {
                get
                {
                    if (active == null) return 0;
                    if (fadeEndsAt > 0) return fadeEndsAt;
                    return Bow.Valid && !Released ? bowDeadline + fadeSeconds : endsAt;
                }
            }

            sealed class ActionClip
            {
                internal readonly AnimationState State;
                internal bool Mixed;

                internal ActionClip(AnimationState state) => State = state;
            }

            internal Track(Animation animation, bool useHumanoid)
            {
                Animation = animation;
                Animation.animatePhysics = false;
                if (useHumanoid)
                {
                    Animation.cullingType = AnimationCullingType.AlwaysAnimate;
                    var bones = animation.GetComponentsInChildren<Transform>(true);
                    UpperBody = bones.FirstOrDefault(bone => NormalBone(bone.name) == "waist") ??
                        bones.FirstOrDefault(bone => NormalBone(bone.name) == "spine") ??
                        bones.FirstOrDefault(bone => NormalBone(bone.name) is "spine01" or "spine1");
                }
                foreach (AnimationState state in animation)
                    if (!state.name.StartsWith(HumanoidMotions.ClipPrefix, StringComparison.Ordinal)) Clips.Add(new Clip(state.name));
            }

            static string NormalBone(string name)
            {
                string key = name.Substring(name.LastIndexOf(':') + 1).ToLowerInvariant().Replace("_", "").Replace("-", "");
                if (key.StartsWith("mixamorig", StringComparison.Ordinal)) return key.Substring(9);
                if (!key.StartsWith("bip", StringComparison.Ordinal)) return key;
                int index = 3;
                while (index < key.Length && char.IsDigit(key[index])) index++;
                return index > 3 ? key.Substring(index) : key;
            }

            ActionClip GetActionClip(string source, string alias)
            {
                if (actionClips.TryGetValue(alias, out var clip)) return clip;
                Animation.AddClip(Animation[source].clip, alias);
                var state = Animation[alias];
                state.layer = 1;
                state.wrapMode = WrapMode.ClampForever;
                clip = new ActionClip(state);
                actionClips.Add(alias, clip);
                return clip;
            }

            internal void StartAction(string source, bool attack, bool death, float now)
            {
                var next = GetActionClip(source, "__StarPlan.Action." + source);
                if (next.State.enabled)
                {
                    // Replaying an active clip needs a second state so its old pose can fade out.
                    var alternate = GetActionClip(source, "__StarPlan.ActionOverlap." + source);
                    if (!alternate.State.enabled || alternate.State.weight < next.State.weight)
                        next = alternate;
                    if (next.State.enabled) Animation.Stop(next.State.name);
                }
                active = next;
                var state = next.State;
                this.attack = attack;
                dying = death;
                Released = false;
                Bow = HumanoidMotions.BowFor(source);
                SetMixing(!death && (attack || HasRunClip));

                float duration = state.length;
                fadeSeconds = Mathf.Min(BlendSeconds, duration * .3f);
                endsAt = now + duration;
                bowDeadline = Bow.Valid ? Mathf.Max(endsAt, now + Bow.Release + BowReleaseGrace) : 0;
                fadeEndsAt = 0;
                state.time = 0;
                state.speed = 1;
                Animation.CrossFade(state.name, fadeSeconds, PlayMode.StopSameLayer);
            }

            internal void UpdateAction(float now, bool forcedMotion)
            {
                var action = Action;
                if (action == null || dying) return;
                SetMixing(!forcedMotion && (attack || HasRunClip));

                if (fadeEndsAt > 0)
                {
                    if (now >= fadeEndsAt) ClearAction();
                    return;
                }
                if (Bow.Valid && !Released && now < bowDeadline)
                {
                    if (action.time >= Bow.Release)
                    {
                        // Stay at the end of the draw until the authored release event arrives.
                        action.time = Mathf.Max(0, Bow.Release - .0001f);
                        action.speed = 0;
                    }
                    return;
                }

                float remaining = endsAt - now;
                if (remaining > fadeSeconds) return;
                // A late render frame still gets a fade instead of cutting a weighted pose.
                float fade = Mathf.Clamp(remaining, Mathf.Min(MinTailFade, fadeSeconds), fadeSeconds);
                Animation.Blend(action.name, 0, fade);
                fadeEndsAt = now + fade;
            }

            internal void ReleaseBow(float now)
            {
                if (!Bow.Valid || Released || fadeEndsAt > 0 || now > bowDeadline) return;
                var action = Action;
                if (action == null) return;
                action.time = Bow.Release;
                action.speed = 1;
                endsAt = now + Mathf.Max(0, action.length - Bow.Release);
                Released = true;
            }

            void SetMixing(bool upperOnly)
            {
                if (active == null || !UpperBody || active.Mixed == upperOnly) return;
                if (upperOnly) active.State.AddMixingTransform(UpperBody, true);
                else active.State.RemoveMixingTransform(UpperBody);
                active.Mixed = upperOnly;
            }

            internal void ClearAction()
            {
                if (active == null) return;
                foreach (var clip in actionClips.Values)
                    if (clip.State.enabled) Animation.Stop(clip.State.name);
                active = null;
                Bow = default;
                Released = false;
                fadeEndsAt = 0;
            }

            internal string Named(string name)
            {
                if (string.IsNullOrEmpty(name)) return null;
                if (Animation[name] != null) return name;
                return Clips.FirstOrDefault(clip => PackFiles.NameComparer.Equals(clip.Name, name))?.Name;
            }

            internal string Semantic(string action)
            {
                if (!Aliases.TryGetValue(action, out var aliases)) return null;
                string best = null;
                int rank = 0;
                foreach (string alias in aliases)
                foreach (var clip in Clips)
                {
                    int match = clip.MatchRank(alias);
                    if (match == 3) return clip.Name;
                    if (match <= rank) continue;
                    rank = match;
                    best = clip.Name;
                }
                return best;
            }

            internal string Shared(string action)
            {
                if (PackFiles.NameComparer.Equals(action, "attack")) action = "slash";
                string name = HumanoidMotions.ClipPrefix + action.ToLowerInvariant();
                return Animation[name] == null ? null : name;
            }
        }

        const float BlendSeconds = .14f;
        const float MinTailFade = .035f;
        const float BowReleaseGrace = .20f;
        const float GaitResponse = .075f;
        const float RunStartSpeed = .06f, RunStopSpeed = .03f;
        readonly Track[] tracks;
        readonly IReadOnlyDictionary<string, string> hero, skin;
        readonly float nominalRunSpeed;
        readonly ArcheryPresentation archery;
        string priorAction, priorPreferred;
        Vector2 aim;
        bool running;
        float until, gaitRate;

        internal PackAnimationPlayer(Transform model, IReadOnlyDictionary<string, string> hero,
            IReadOnlyDictionary<string, string> skin = null, float centerYaw = 0, bool useHumanoid = true)
        {
            this.hero = hero;
            this.skin = skin;
            var animations = model.GetComponentsInChildren<Animation>(true);
            if (useHumanoid && HumanoidMotions.Attach(model, animations.FirstOrDefault(), centerYaw, hero, skin) is Animation motion &&
                animations.Length == 0) animations = new[] { motion };
            tracks = animations.Select(animation => new Track(animation, useHumanoid)).ToArray();
            nominalRunSpeed = Mathf.Max(.35f, ActorVisualBounds.ReadoutHeight(model, model.position.y, 1.85f) * 1.8f);
            if (useHumanoid && tracks.Any(track => track.Animation.Cast<AnimationState>().Any(state =>
                HumanoidMotions.BowFor(state.name).Valid)))
                archery = new ArcheryPresentation(model);
        }

        internal bool Busy => Time.time < until;
        internal Vector2 Aim => Busy ? aim : Vector2.zero;

        internal void Reset()
        {
            until = gaitRate = 0;
            running = false;
            aim = Vector2.zero;
            priorAction = priorPreferred = null;
            foreach (var track in tracks) track.ClearAction();
            archery?.Hide();
        }

        internal void Move(BattleState form, float metresPerSecond, bool forcedMotion = false)
        {
            bool wasRunning = running;
            running = !forcedMotion && metresPerSecond > (wasRunning ? RunStopSpeed : RunStartSpeed);
            float targetRate = running ? Mathf.Min(metresPerSecond / nominalRunSpeed, 2.65f) : 0;
            if (forcedMotion || (!wasRunning && running) || Mathf.Abs(gaitRate - targetRate) < .0001f)
                gaitRate = targetRate;
            else gaitRate = Mathf.Lerp(gaitRate, targetRate, 1 - Mathf.Exp(-Time.deltaTime / GaitResponse));

            Loop(running ? "run" : "idle", running ? form?.Run : form?.Idle);
            float previousDeadline = until;
            until = 0;
            float now = Time.time;
            foreach (var track in tracks)
            {
                var gait = track.RunState;
                if (gait != null && (track.HasRunClip || (gait != track.LoopState && gait.enabled)))
                    gait.speed = gaitRate;
                track.UpdateAction(now, forcedMotion);
                until = Mathf.Max(until, track.ActionDeadline);
            }
            if (previousDeadline > 0 && until == 0) archery?.Hide();
        }

        internal void RenderAccessories()
        {
            if (archery == null || !Busy) return;
            foreach (var track in tracks)
            {
                if (track.Action == null || !track.Bow.Valid) continue;
                archery.Render(track.Bow, track.Action.time, track.Action.weight, track.Released);
                return;
            }
            archery.Hide();
        }

        internal void Loop(string action, string preferred = null, bool preview = false)
        {
            bool changed = action != priorAction || preferred != priorPreferred;
            priorAction = action;
            priorPreferred = preferred;
            foreach (var track in tracks)
            {
                var motion = track.Animation;
                var previous = track.LoopState;
                if (changed)
                {
                    string name = Resolve(track, preferred) ?? Resolve(track, action);
                    track.HasRunClip = action == "run" && name != null;
                    name ??= Resolve(track, "idle");
                    track.LoopState = name == null ? null : motion[name];
                    if (track.LoopState != null)
                    {
                        track.LoopState.wrapMode = WrapMode.Loop;
                        if (track.HasRunClip) track.RunState = track.LoopState;
                        else track.LoopState.speed = 1;
                    }
                }
                var loop = track.LoopState;
                if (loop == null || !motion.isActiveAndEnabled) continue;
                bool playing = motion.IsPlaying(loop.name);
                if (preview && (changed || !playing))
                {
                    motion.Play(loop.name);
                    motion.Sample();
                }
                // A requested clip may still be fading out from a previous request.
                else if (previous != loop || !playing)
                    motion.CrossFade(loop.name, BlendSeconds, PlayMode.StopSameLayer);
            }
        }

        internal void Play(string action, Vector2 direction = default)
        {
            if (string.IsNullOrWhiteSpace(action)) return;
            if (PackFiles.NameComparer.Equals(action, "releaseBow"))
            {
                until = 0;
                float release = Time.time;
                foreach (var track in tracks)
                {
                    track.ReleaseBow(release);
                    until = Mathf.Max(until, track.ActionDeadline);
                }
                return;
            }

            bool upperBody = PackFiles.NameComparer.Equals(action, "attack");
            bool death = PackFiles.NameComparer.Equals(action, "death");
            float now = Time.time;
            float deadline = 0;
            bool played = false;
            foreach (var track in tracks)
            {
                string source = Resolve(track, action);
                if (source != null && track.Animation[source].length > 0)
                {
                    track.StartAction(source, upperBody, death, now);
                    played = true;
                }
                deadline = Mathf.Max(deadline, track.ActionDeadline);
            }
            if (!played) return;
            aim = direction;
            until = deadline;
            archery?.Hide();
        }

        internal void Hit()
        {
            if (!Busy) Play("hit");
        }

        string Resolve(Track track, string action)
        {
            if (string.IsNullOrWhiteSpace(action)) return null;
            if (track.Resolved.TryGetValue(action, out var name)) return name;
            name = Mapped(track, skin, action) ?? Mapped(track, hero, action) ?? track.Named(action);
            if (name == null && PackFiles.NameComparer.Equals(action, "attack"))
                name = Mapped(track, skin, "shoot") ?? Mapped(track, skin, "slash") ??
                    Mapped(track, hero, "shoot") ?? Mapped(track, hero, "slash");
            name ??= track.Semantic(action);
            if (name == null && action.StartsWith("skill", StringComparison.OrdinalIgnoreCase))
                name = Resolve(track, "cast");
            name ??= track.Shared(action);
            track.Resolved.Add(action, name);
            return name;
        }

        static string Mapped(Track track, IReadOnlyDictionary<string, string> names, string action)
        {
            if (names == null || !names.TryGetValue(action, out var mapped)) return null;
            string exact = track.Named(mapped);
            if (exact != null || string.IsNullOrWhiteSpace(mapped) || PackFiles.NameComparer.Equals(action, mapped)) return exact;
            return track.Semantic(mapped) ?? track.Shared(mapped);
        }
    }
}

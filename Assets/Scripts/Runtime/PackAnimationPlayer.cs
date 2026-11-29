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
            internal string LoopName;
            internal AnimationState Action;
            internal HumanoidMotions.Archery Bow;
            internal bool Mixed, Fading;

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

            static string NormalBone(string name) =>
                name.Substring(name.LastIndexOf(':') + 1).ToLowerInvariant().Replace("_", "").Replace("-", "");

            internal AnimationState ActionState(string source)
            {
                string alias = "__StarPlan.Action." + source;
                var state = Animation[alias];
                if (state != null) return state;
                Animation.AddClip(Animation[source].clip, alias);
                state = Animation[alias];
                state.layer = 1;
                state.wrapMode = WrapMode.ClampForever;
                return state;
            }

            internal void SetMixing(bool upperOnly)
            {
                if (Action == null || !UpperBody || Mixed == upperOnly) return;
                if (upperOnly) Action.AddMixingTransform(UpperBody, true);
                else Action.RemoveMixingTransform(UpperBody);
                Mixed = upperOnly;
            }

            internal void ClearAction()
            {
                if (Action == null) return;
                SetMixing(false);
                Animation.Stop(Action.name);
                Action = null;
                Bow = default;
                Fading = false;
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
        readonly Track[] tracks;
        readonly IReadOnlyDictionary<string, string> hero, skin;
        readonly float nominalRunSpeed;
        readonly ArcheryPresentation archery;
        string priorAction, priorPreferred;
        Vector2 aim;
        bool dying, released;
        float until;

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
            until = 0;
            aim = Vector2.zero;
            priorAction = priorPreferred = null;
            foreach (var track in tracks) track.ClearAction();
            archery?.Hide();
        }

        internal void Move(BattleState form, float metresPerSecond)
        {
            bool run = metresPerSecond > .035f;
            if (!Busy)
            {
                foreach (var track in tracks) track.ClearAction();
                archery?.Hide();
            }
            Loop(run ? "run" : "idle", run ? form?.Run : form?.Idle);
            foreach (var track in tracks)
            {
                if (run && track.LoopName != null)
                    track.Animation[track.LoopName].speed = Mathf.Clamp(metresPerSecond / nominalRunSpeed, .14f, 2.65f);
                if (track.Action == null) continue;
                if (track.Bow.Valid && !released && track.Action.time >= track.Bow.Release)
                {
                    // The cast's authored release signal and projectile launch share one battle tick.
                    track.Action.time = Mathf.Max(0, track.Bow.Release - .0001f);
                    track.Action.speed = 0;
                }
                if (track.Fading || dying || Time.time < until - BlendSeconds) continue;
                track.Animation.Blend(track.Action.name, 0, BlendSeconds);
                track.Fading = true;
            }
        }

        internal void RenderAccessories()
        {
            if (archery == null || !Busy) return;
            foreach (var track in tracks)
            {
                if (track.Action == null || !track.Bow.Valid) continue;
                archery.Render(track.Bow, track.Action.time, track.Action.weight, released);
                return;
            }
        }

        internal void Loop(string action, string preferred = null, bool preview = false)
        {
            if (action == priorAction && preferred == priorPreferred) return;
            priorAction = action;
            priorPreferred = preferred;
            foreach (var track in tracks)
            {
                string name = Resolve(track, preferred) ?? Resolve(track, action) ?? Resolve(track, "idle");
                if (name == null) continue;
                var motion = track.Animation;
                track.LoopName = name;
                motion[name].speed = 1;
                motion[name].wrapMode = WrapMode.Loop;
                if (preview)
                {
                    motion.Play(name);
                    motion.Sample();
                }
                else if (!motion.IsPlaying(name)) motion.CrossFade(name, BlendSeconds, PlayMode.StopSameLayer);
            }
        }

        internal void Play(string action, Vector2 direction = default)
        {
            if (string.IsNullOrWhiteSpace(action)) return;
            if (PackFiles.NameComparer.Equals(action, "releaseBow"))
            {
                ReleaseBow();
                return;
            }

            bool upperBody = PackFiles.NameComparer.Equals(action, "attack");
            float duration = 0;
            foreach (var track in tracks)
            {
                string source = Resolve(track, action);
                if (source == null) continue;
                track.SetMixing(false);
                var state = track.ActionState(source);
                track.Action = state;
                track.SetMixing(upperBody);
                track.Bow = HumanoidMotions.BowFor(source);
                track.Fading = false;
                state.time = 0;
                state.speed = 1;
                track.Animation.CrossFade(state.name, BlendSeconds, PlayMode.StopSameLayer);
                duration = Mathf.Max(duration, state.length);
            }
            if (duration <= 0) return;
            dying = PackFiles.NameComparer.Equals(action, "death");
            aim = direction;
            released = false;
            until = Time.time + duration;
            archery?.Hide();
        }

        void ReleaseBow()
        {
            if (released || !Busy) return;
            foreach (var track in tracks)
            {
                if (track.Action == null || !track.Bow.Valid) continue;
                track.Action.time = track.Bow.Release;
                track.Action.speed = 1;
                until = Mathf.Max(until, Time.time + track.Action.length - track.Bow.Release);
            }
            released = true;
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

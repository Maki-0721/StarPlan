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

            internal Track(Animation animation)
            {
                Animation = animation;
                foreach (AnimationState state in animation)
                    if (!state.name.StartsWith(HumanoidMotions.ClipPrefix, StringComparison.Ordinal)) Clips.Add(new Clip(state.name));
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

        readonly Track[] tracks;
        readonly IReadOnlyDictionary<string, string> hero, skin;
        string priorAction, priorPreferred;
        float until;

        internal PackAnimationPlayer(Transform model, IReadOnlyDictionary<string, string> hero,
            IReadOnlyDictionary<string, string> skin = null, float centerYaw = 0, bool useHumanoid = true)
        {
            this.hero = hero;
            this.skin = skin;
            var animations = model.GetComponentsInChildren<Animation>(true);
            if (useHumanoid && HumanoidMotions.Attach(model, animations.FirstOrDefault(), centerYaw, hero, skin) is Animation motion &&
                animations.Length == 0) animations = new[] { motion };
            tracks = animations.Select(animation => new Track(animation)).ToArray();
        }

        internal bool Busy => Time.time < until;

        internal void Reset()
        {
            until = 0;
            priorAction = priorPreferred = null;
        }

        internal void Move(BattleState form, bool run) => Loop(run ? "run" : "idle", run ? form?.Run : form?.Idle);

        internal void Loop(string action, string preferred = null, bool preview = false)
        {
            if (Busy || action == priorAction && preferred == priorPreferred) return;
            priorAction = action;
            priorPreferred = preferred;
            foreach (var track in tracks)
            {
                string name = Resolve(track, preferred) ?? Resolve(track, action) ?? Resolve(track, "idle");
                if (name == null) continue;
                var motion = track.Animation;
                motion[name].wrapMode = WrapMode.Loop;
                if (preview)
                {
                    motion.cullingType = AnimationCullingType.AlwaysAnimate;
                    motion.Play(name);
                    motion.Sample();
                }
                else if (!motion.IsPlaying(name)) motion.CrossFade(name, .12f);
            }
        }

        internal void Play(string action)
        {
            if (string.IsNullOrWhiteSpace(action)) return;
            float duration = 0;
            foreach (var track in tracks)
            {
                string name = Resolve(track, action);
                if (name == null) continue;
                var motion = track.Animation;
                var state = motion[name];
                state.wrapMode = WrapMode.Once;
                motion.CrossFade(name, .08f);
                state.time = 0;
                duration = Mathf.Max(duration, state.length);
            }
            if (duration == 0) return;
            priorAction = priorPreferred = null;
            until = Time.time + duration;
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

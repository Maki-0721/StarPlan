using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace StarPlan
{
    internal static class HumanoidMotions
    {
        internal const string ClipPrefix = "__StarPlan.Humanoid.";
        const int CachedRigs = 12;
        static bool checkedResource;
        static Data library;
        static readonly Dictionary<string, ClipSet> cache = new Dictionary<string, ClipSet>(StringComparer.Ordinal);

        [Serializable]
        sealed class Data
        {
            public string[] bones;
            public float[] directions;
            public Motion[] clips;
        }

        [Serializable]
        sealed class Motion
        {
            public string name;
            public float fps;
            public int frames;
            public float[] deltas;
            public float[] height;
            public float[] rightGrip;
            public float[] leftGrip;
            public float bowRelease;
            public float bowElevation;
            public bool onDemand;
        }

        internal readonly struct Archery
        {
            internal readonly float Release, Elevation;
            internal bool Valid => Release > 0;

            internal Archery(float release, float elevation)
            {
                Release = release;
                Elevation = elevation;
            }
        }

        internal static Archery BowFor(string name)
        {
            if (library == null || string.IsNullOrEmpty(name) || !name.StartsWith(ClipPrefix, StringComparison.Ordinal))
                return default;
            foreach (var motion in library.clips)
                if (motion.bowRelease > 0 && name.AsSpan(ClipPrefix.Length).SequenceEqual(motion.name.AsSpan()))
                    return new Archery(motion.bowRelease, motion.bowElevation);
            return default;
        }

        internal sealed class ClipSet
        {
            internal readonly List<AnimationClip> Clips = new List<AnimationClip>();
            internal int Users;
            internal double UsedAt;
        }

        sealed class Joint
        {
            internal Transform Bone;
            internal string Path;
            internal int Source, Parent = -1;
            internal Quaternion Rest, ParentRelative, Correction = Quaternion.identity;
            internal Vector3 RestPoint, OffsetFromParent;
            internal bool Contact;
            internal int Hand;
        }

        static readonly Dictionary<string, string[]> BoneNames = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["hips"] = new[] { "hip", "hips", "pelvis" },
            ["spine"] = new[] { "waist", "spine", "spine01", "spine1" },
            ["chest"] = new[] { "spine01", "chest", "spine1", "spine02" },
            ["upperchest"] = new[] { "spine02", "upperchest", "spine2", "spine03", "spine3" },
            ["neck"] = new[] { "necktwist01", "neck", "neck01" },
            ["head"] = new[] { "head" },
            ["leftshoulder"] = new[] { "lclavicle", "leftshoulder", "claviclel", "lshoulder" },
            ["leftupperarm"] = new[] { "lupperarm", "leftupperarm", "leftarm", "upperarml" },
            ["leftlowerarm"] = new[] { "lforearm", "leftlowerarm", "leftforearm", "lowerarml" },
            ["lefthand"] = new[] { "lhand", "lefthand", "handl", "leftwrist" },
            ["rightshoulder"] = new[] { "rclavicle", "rightshoulder", "clavicler", "rshoulder" },
            ["rightupperarm"] = new[] { "rupperarm", "rightupperarm", "rightarm", "upperarmr" },
            ["rightlowerarm"] = new[] { "rforearm", "rightlowerarm", "rightforearm", "lowerarmr" },
            ["righthand"] = new[] { "rhand", "righthand", "handr", "rightwrist" },
            ["leftupperleg"] = new[] { "lthigh", "leftupperleg", "leftupleg", "thighl" },
            ["leftlowerleg"] = new[] { "lcalf", "leftlowerleg", "leftleg", "calfl" },
            ["leftfoot"] = new[] { "lfoot", "leftfoot", "footl" },
            ["lefttoes"] = new[] { "ltoebase", "lefttoes", "lefttoebase", "balll" },
            ["rightupperleg"] = new[] { "rthigh", "rightupperleg", "rightupleg", "thighr" },
            ["rightlowerleg"] = new[] { "rcalf", "rightlowerleg", "rightleg", "calfr" },
            ["rightfoot"] = new[] { "rfoot", "rightfoot", "footr" },
            ["righttoes"] = new[] { "rtoebase", "righttoes", "righttoebase", "ballr" }
        };

        static readonly string[] Required =
        {
            "hips", "head", "leftupperarm", "leftlowerarm", "rightupperarm", "rightlowerarm",
            "leftupperleg", "leftlowerleg", "rightupperleg", "rightlowerleg", "leftfoot", "rightfoot"
        };

        static readonly Dictionary<string, string> Segments = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["leftupperarm"] = "leftlowerarm", ["leftlowerarm"] = "lefthand",
            ["rightupperarm"] = "rightlowerarm", ["rightlowerarm"] = "righthand",
            ["leftupperleg"] = "leftlowerleg", ["leftlowerleg"] = "leftfoot", ["leftfoot"] = "lefttoes",
            ["rightupperleg"] = "rightlowerleg", ["rightlowerleg"] = "rightfoot", ["rightfoot"] = "righttoes"
        };

        internal static Animation Attach(Transform model, Animation embedded, float yaw,
            IReadOnlyDictionary<string, string> hero, IReadOnlyDictionary<string, string> skinActions)
        {
            var skins = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length == 0 || !Load()) return null;
            // Put both sets of clips on the same Animation to let Unity crossfade without two writers.
            Transform scope = embedded ? embedded.transform : model;
            var bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var skin in skins)
            foreach (var transform in skin.bones)
            {
                if (!transform || !transform.IsChildOf(scope)) continue;
                string name = Normalize(transform.name);
                if (name.Length != 0 && !bones.ContainsKey(name)) bones.Add(name, transform);
            }
            var joints = new List<Joint>();
            var mapped = new Dictionary<string, Joint>(StringComparer.Ordinal);
            var used = new HashSet<Transform>();
            for (int i = 0; i < library.bones.Length; i++)
            {
                string name = Normalize(library.bones[i]);
                if (!BoneNames.TryGetValue(name, out var aliases)) continue;
                var bone = aliases.Select(alias => bones.TryGetValue(alias, out var found) ? found : null)
                    .FirstOrDefault(candidate => candidate && !used.Contains(candidate));
                if (!bone) continue;
                used.Add(bone);
                var joint = new Joint { Bone = bone, Path = PathFrom(scope, bone), Source = i,
                    Rest = RotationFrom(scope, bone), RestPoint = PositionFrom(scope, bone),
                    Contact = name.EndsWith("foot", StringComparison.Ordinal) || name.EndsWith("toes", StringComparison.Ordinal),
                    Hand = name == "righthand" ? 1 : name == "lefthand" ? -1 : 0 };
                mapped[name] = joint;
                joints.Add(joint);
            }
            if (Required.Any(name => !mapped.ContainsKey(name))) return null;

            Quaternion modelToBody = Quaternion.Euler(0, yaw, 0) * RotationFrom(model, scope);
            Quaternion bodyToScope = Quaternion.Inverse(modelToBody);
            Vector3 upInScope = bodyToScope * Vector3.up;
            var hips = mapped["hips"];
            float height = Vector3.Dot(mapped["head"].RestPoint - mapped["leftfoot"].RestPoint, upInScope);
            if (height <= .01f) return null;

            // The source track order need not match the target hierarchy.
            joints.Sort((left, right) => left.Path.Count(c => c == '/').CompareTo(right.Path.Count(c => c == '/')));
            var byBone = joints.Select((joint, i) => (joint, i)).ToDictionary(entry => entry.joint.Bone, entry => entry.i);
            foreach (var joint in joints)
            {
                Transform ancestor = joint.Bone.parent;
                while (ancestor != scope && !byBone.ContainsKey(ancestor)) ancestor = ancestor.parent;
                if (byBone.TryGetValue(ancestor, out int index))
                {
                    joint.Parent = index;
                    var parent = joints[index];
                    joint.OffsetFromParent = Quaternion.Inverse(parent.Rest) * (joint.RestPoint - parent.RestPoint);
                }
                joint.ParentRelative = RotationFrom(ancestor, joint.Bone.parent);
            }
            AlignBindStance(bodyToScope, mapped);
            Vector3 hipLocalUp = VectorIn(scope, hips.Bone.parent, upInScope);
            Vector3 hipLocalSide = VectorIn(scope, hips.Bone.parent, bodyToScope * Vector3.right);

            var mappedActions = new HashSet<string>(PackFiles.NameComparer);
            if (hero != null) mappedActions.UnionWith(hero.Values);
            if (skinActions != null) mappedActions.UnionWith(skinActions.Values);
            var motions = library.clips.Where(clip => !clip.onDemand || mappedActions.Contains(clip.name)).ToArray();
            var key = new StringBuilder();
            foreach (var clip in motions) key.Append(clip.name).Append('|');
            Append(key, bodyToScope);
            Append(key, height);
            Append(key, hipLocalUp);
            Append(key, hips.Bone.localPosition);
            foreach (var joint in joints)
            {
                key.Append(joint.Path).Append('|').Append(joint.Source).Append('|').Append(joint.Parent).Append('|');
                Append(key, joint.Rest);
                Append(key, joint.ParentRelative);
                Append(key, joint.Correction);
                Append(key, joint.RestPoint);
            }
            string signature = key.ToString();
            if (!cache.TryGetValue(signature, out var set))
            {
                set = new ClipSet();
                foreach (var entry in motions)
                    set.Clips.Add(Build(entry, joints, hips, height, bodyToScope, upInScope, hipLocalUp, hipLocalSide));
                cache.Add(signature, set);
            }
            var animation = embedded ? embedded : scope.gameObject.AddComponent<Animation>();
            if (!embedded) animation.playAutomatically = false;
            foreach (var clip in set.Clips) animation.AddClip(clip, clip.name);
            scope.gameObject.AddComponent<HumanoidMotionLease>().Bind(set);
            Trim();
            return animation;
        }

        internal static IEnumerable<string> AvailableNames() =>
            Load() ? library.clips.Select(clip => clip.name) : Array.Empty<string>();

        static bool Load()
        {
            if (checkedResource) return library != null;
            checkedResource = true;
            var asset = Resources.Load<TextAsset>("Animations/HumanoidMotions");
            if (!asset) return false;
            try
            {
                var loaded = JsonUtility.FromJson<Data>(asset.text);
                if (loaded?.bones == null || loaded.bones.Length == 0 || loaded.clips == null || loaded.clips.Length == 0)
                    return false;
                if (loaded.clips.Any(entry => entry == null || string.IsNullOrWhiteSpace(entry.name) ||
                    entry.frames < 2 || entry.fps <= 0 || entry.deltas?.Length != entry.frames * loaded.bones.Length * 4))
                    return false;
                library = loaded;
                return true;
            }
            catch (ArgumentException error)
            {
                Debug.LogWarning("[StarPlan] 通用动作数据读取失败 — " + error.Message);
                return false;
            }
        }

        static void AlignBindStance(Quaternion bodyToScope, Dictionary<string, Joint> mapped)
        {
            if (library.directions == null || library.directions.Length != library.bones.Length * 3) return;
            foreach (var segment in Segments)
            {
                if (!mapped.TryGetValue(segment.Key, out var joint) || !mapped.TryGetValue(segment.Value, out var next))
                    continue;
                int offset = joint.Source * 3;
                var source = bodyToScope * new Vector3(library.directions[offset], library.directions[offset + 1],
                    library.directions[offset + 2]);
                var target = next.RestPoint - joint.RestPoint;
                if (source.sqrMagnitude < .00001f || target.sqrMagnitude < .00001f) continue;
                joint.Correction = Quaternion.FromToRotation(target, source);
            }
            Inherit("lefthand", "leftlowerarm");
            Inherit("righthand", "rightlowerarm");
            Inherit("lefttoes", "leftfoot");
            Inherit("righttoes", "rightfoot");

            void Inherit(string part, string mainSegment)
            {
                if (mapped.TryGetValue(part, out var end) && mapped.TryGetValue(mainSegment, out var parent))
                    end.Correction = parent.Correction;
            }
        }

        static AnimationClip Build(Motion motion, List<Joint> joints, Joint hips, float height, Quaternion bodyToScope,
            Vector3 upInScope, Vector3 hipLocalUp, Vector3 hipLocalSide)
        {
            var clip = new AnimationClip { name = ClipPrefix + motion.name, frameRate = motion.fps, legacy = true };
            Quaternion scopeToBody = Quaternion.Inverse(bodyToScope);
            var scopePose = new Quaternion[joints.Count];
            var bodyPoints = new Vector3[joints.Count];
            var hipHeights = new float[motion.frames];
            var hipSway = new float[motion.frames];
            bool idle = motion.name.EndsWith("idle", StringComparison.OrdinalIgnoreCase);
            var bow = new Archery(motion.bowRelease, motion.bowElevation);
            var bowJoints = bow.Valid ? new BowJoints(joints) : default;
            Vector3 rightInScope = bodyToScope * Vector3.right;
            float floor = joints.Where(joint => joint.Contact).Min(joint => Vector3.Dot(joint.RestPoint, upInScope));
            bool guideRight = motion.rightGrip?.Length == motion.frames * 3;
            bool guideLeft = motion.leftGrip?.Length == motion.frames * 3;
            Vector3 restBlade = bodyToScope * Vector3.down;
            var frames = new Quaternion[joints.Count][];
            for (int j = 0; j < frames.Length; j++) frames[j] = new Quaternion[motion.frames];
            for (int sample = 0; sample < motion.frames; sample++)
            {
                float lift = motion.height?.Length == motion.frames ? motion.height[sample] * height : 0;
                float phase = sample * (2 * Mathf.PI / (motion.frames - 1));
                float breath = idle ? Mathf.Sin(phase) : 0;
                if (idle)
                {
                    lift += breath * height * .0035f;
                    hipSway[sample] = Mathf.Sin(phase) * height * .006f;
                }
                var hipShift = upInScope * lift + rightInScope * hipSway[sample];
                float lowest = float.PositiveInfinity;
                for (int j = 0; j < joints.Count; j++)
                {
                    var joint = joints[j];
                    int offset = (sample * library.bones.Length + joint.Source) * 4;
                    var delta = new Quaternion(motion.deltas[offset], motion.deltas[offset + 1], motion.deltas[offset + 2],
                        motion.deltas[offset + 3]);
                    Quaternion pose = bodyToScope * delta * scopeToBody * joint.Correction;
                    var grip = joint.Hand > 0 && guideRight ? motion.rightGrip :
                        joint.Hand < 0 && guideLeft ? motion.leftGrip : null;
                    if (grip != null)
                    {
                        int next = sample * 3;
                        Vector3 guide = bodyToScope * new Vector3(grip[next], grip[next + 1], grip[next + 2]);
                        // Guided accessories point down in the target's bind pose.
                        pose = Quaternion.FromToRotation(pose * restBlade, guide) * pose;
                    }
                    string bone = library.bones[joint.Source];
                    if (idle && (bone == "spine" || bone == "chest" || bone == "upperChest"))
                        pose = Quaternion.AngleAxis(breath * .80f, rightInScope) * pose;
                    if (bow.Valid && (bone == "spine" || bone == "chest" || bone == "upperChest" ||
                        bone.EndsWith("Shoulder", StringComparison.Ordinal)))
                    {
                        float elapsed = sample / motion.fps;
                        float tension = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, bow.Release * .7f, elapsed)) *
                            (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(bow.Release + .07f,
                                (motion.frames - 1) / motion.fps, elapsed)));
                        pose = Quaternion.AngleAxis(30f * tension, upInScope) * pose;
                    }
                    scopePose[j] = pose * joint.Rest;
                }
                if (bow.Valid && bowJoints.Valid)
                {
                    for (int j = 0; j < joints.Count; j++)
                        bodyPoints[j] = JointPoint(joints, j, hips, hipShift, scopePose, bodyPoints);
                    AimBow(bow, bowJoints, sample / motion.fps, height, bodyToScope, joints, scopePose, bodyPoints);
                }
                for (int j = 0; j < joints.Count; j++)
                {
                    var joint = joints[j];
                    Quaternion parent = joint.Parent < 0 ? joint.ParentRelative : scopePose[joint.Parent] * joint.ParentRelative;
                    var pose = Quaternion.Normalize(Quaternion.Inverse(parent) * scopePose[j]);
                    if (sample > 0 && Quaternion.Dot(pose, frames[j][sample - 1]) < 0)
                        pose = new Quaternion(-pose.x, -pose.y, -pose.z, -pose.w);
                    frames[j][sample] = pose;
                    Vector3 point = JointPoint(joints, j, hips, hipShift, scopePose, bodyPoints);
                    bodyPoints[j] = point;
                    if (joint.Contact) lowest = Mathf.Min(lowest, Vector3.Dot(point, upInScope));
                }
                // Keep stage-level shoes from sinking on rigs with a longer thigh or a different bind stance.
                hipHeights[sample] = lift + Mathf.Max(0, floor - lowest);
            }
            var values = new float[motion.frames];
            for (int j = 0; j < joints.Count; j++)
            for (int axis = 0; axis < 4; axis++)
            {
                for (int sample = 0; sample < motion.frames; sample++) values[sample] = frames[j][sample][axis];
                clip.SetCurve(joints[j].Path, typeof(Transform), "localRotation." + "xyzw"[axis], Curve(values, motion.fps));
            }
            var restPosition = hips.Bone.localPosition;
            for (int axis = 0; axis < 3; axis++)
            {
                for (int sample = 0; sample < motion.frames; sample++)
                    values[sample] = restPosition[axis] + hipLocalUp[axis] * hipHeights[sample] + hipLocalSide[axis] * hipSway[sample];
                clip.SetCurve(hips.Path, typeof(Transform), "localPosition." + "xyz"[axis], Curve(values, motion.fps));
            }
            return clip;
        }

        static Vector3 JointPoint(List<Joint> joints, int index, Joint hips, Vector3 hipShift, Quaternion[] poses, Vector3[] points)
        {
            var joint = joints[index];
            Vector3 point = joint.Parent < 0 ? joint.RestPoint :
                points[joint.Parent] + poses[joint.Parent] * joint.OffsetFromParent;
            return joint == hips ? point + hipShift : point;
        }

        readonly struct BowJoints
        {
            internal readonly int Head, Left, LeftElbow, LeftHand, Right, RightElbow, RightHand;
            internal bool Valid => Head >= 0 && Left >= 0 && LeftElbow >= 0 && LeftHand >= 0 &&
                Right >= 0 && RightElbow >= 0 && RightHand >= 0;

            internal BowJoints(List<Joint> joints)
            {
                int Index(string name) => joints.FindIndex(joint => library.bones[joint.Source] == name);
                Head = Index("head");
                Left = Index("leftUpperArm");
                LeftElbow = Index("leftLowerArm");
                LeftHand = Index("leftHand");
                Right = Index("rightUpperArm");
                RightElbow = Index("rightLowerArm");
                RightHand = Index("rightHand");
            }
        }

        static void AimBow(Archery bow, BowJoints arms, float elapsed, float height, Quaternion bodyToScope,
            List<Joint> joints, Quaternion[] poses, Vector3[] points)
        {
            float phase = elapsed / bow.Release;
            float raise = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.03f, .43f, phase));
            float draw = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.43f, 1f, phase));
            float loose = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(bow.Release, bow.Release + .07f, elapsed));
            float recover = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(bow.Release + .07f, bow.Release + .17f, elapsed));
            Vector3 right = bodyToScope * Vector3.right;
            Vector3 up = bodyToScope * Vector3.up;
            Vector3 forward = bodyToScope * Vector3.forward;
            float angle = bow.Elevation * Mathf.Deg2Rad;
            Vector3 aim = forward * Mathf.Cos(angle) + up * Mathf.Sin(angle);
            Vector3 head = points[arms.Head];
            Vector3 restFacing = Vector3.Cross(joints[arms.Right].RestPoint - joints[arms.Left].RestPoint, up).normalized;
            // 骨架的左右名字可能是镜像的（R_ 在身体左边），叉乘会得到朝后的方向，
            // 抬弓时头会被转 180° 看向身后。以身体朝向为准纠正正负。
            if (Vector3.Dot(restFacing, forward) < 0) restFacing = -restFacing;
            if (restFacing.sqrMagnitude > .5f)
            {
                Quaternion restToPose = poses[arms.Head] * Quaternion.Inverse(joints[arms.Head].Rest);
                Quaternion look = Quaternion.FromToRotation(restToPose * restFacing, aim);
                poses[arms.Head] = Quaternion.Slerp(Quaternion.identity, look, raise * (1 - recover)) * poses[arms.Head];
            }

            // The bow arm progressively extends while the string hand travels from the quiver, to the bow, to the cheek.
            float reach = joints[arms.LeftElbow].OffsetFromParent.magnitude + joints[arms.LeftHand].OffsetFromParent.magnitude;
            Vector3 leftAim = points[arms.Left] + (aim + right * .20f + up * .075f).normalized * (reach * (.60f + .38f * draw));
            Vector3 leftGoal = Vector3.Lerp(points[arms.LeftHand], leftAim, raise * (1 - recover));
            Vector3 bowHand = SolveArm(joints, poses, points, arms.Left, arms.LeftElbow, arms.LeftHand, leftGoal, -right - up * .30f);

            Vector3 quiver = head + height * (.125f * right - .095f * up - .16f * forward);
            Vector3 nock = bowHand - aim * (.075f * height) + right * (.030f * height);
            Vector3 cheek = head + height * (.078f * right + .038f * up + .025f * forward);
            Vector3 pull = Vector3.Lerp(nock, cheek, draw) + height * loose * (-.095f * aim + .070f * right);
            float reachBack = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, .21f, phase));
            float bringArrow = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.23f, .43f, phase));
            Vector3 rightGoal = Vector3.Lerp(Vector3.Lerp(points[arms.RightHand], quiver, reachBack), pull, bringArrow);
            rightGoal = Vector3.Lerp(rightGoal, points[arms.RightHand], recover);
            SolveArm(joints, poses, points, arms.Right, arms.RightElbow, arms.RightHand, rightGoal, right + up * .25f);
        }

        static Vector3 SolveArm(List<Joint> joints, Quaternion[] poses, Vector3[] points,
            int upper, int elbow, int wrist, Vector3 goal, Vector3 pole)
        {
            Vector3 shoulder = points[upper];
            Vector3 aim = goal - shoulder;
            float first = joints[elbow].OffsetFromParent.magnitude;
            float second = joints[wrist].OffsetFromParent.magnitude;
            if (first < .001f || second < .001f || aim.sqrMagnitude < .000001f) return points[wrist];
            float distance = Mathf.Clamp(aim.magnitude, Mathf.Abs(first - second) + .0001f, (first + second) * .997f);
            Vector3 axis = aim.normalized;
            float advance = (first * first - second * second + distance * distance) / (2 * distance);
            Vector3 side = Vector3.ProjectOnPlane(pole, axis).normalized;
            if (side.sqrMagnitude < .5f) side = Vector3.ProjectOnPlane(points[elbow] - shoulder, axis).normalized;
            if (side.sqrMagnitude < .5f) return points[wrist];
            Vector3 bend = advance * axis + Mathf.Sqrt(Mathf.Max(0, first * first - advance * advance)) * side;
            Vector3 end = shoulder + axis * distance;
            poses[upper] = Quaternion.FromToRotation(poses[upper] * joints[elbow].OffsetFromParent, bend) * poses[upper];
            Vector3 previousForearm = poses[elbow] * joints[wrist].OffsetFromParent;
            var twist = Quaternion.FromToRotation(previousForearm, end - shoulder - bend);
            poses[elbow] = twist * poses[elbow];
            poses[wrist] = twist * poses[wrist];
            return end;
        }

        static AnimationCurve Curve(float[] values, float fps)
        {
            var keys = new Keyframe[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                float before = i > 0 ? (values[i] - values[i - 1]) * fps : 0;
                float after = i + 1 < values.Length ? (values[i + 1] - values[i]) * fps : 0;
                keys[i] = new Keyframe(i / fps, values[i], before, after);
            }
            return new AnimationCurve(keys);
        }

        static Quaternion RotationFrom(Transform root, Transform node)
        {
            var rotation = Quaternion.identity;
            for (; node && node != root; node = node.parent) rotation = node.localRotation * rotation;
            return rotation;
        }

        static Vector3 PositionFrom(Transform root, Transform node)
        {
            var position = Vector3.zero;
            for (; node && node != root; node = node.parent)
                position = node.localPosition + node.localRotation * Vector3.Scale(node.localScale, position);
            return position;
        }

        static Vector3 VectorIn(Transform root, Transform node, Vector3 value)
        {
            var matrix = Matrix4x4.identity;
            for (; node && node != root; node = node.parent)
                matrix = Matrix4x4.TRS(Vector3.zero, node.localRotation, node.localScale) * matrix;
            return matrix.inverse.MultiplyVector(value);
        }

        static string PathFrom(Transform root, Transform node)
        {
            var names = new Stack<string>();
            for (; node && node != root; node = node.parent) names.Push(node.name);
            return string.Join("/", names);
        }

        static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            int prefix = value.LastIndexOf(':');
            var name = new StringBuilder();
            for (int i = prefix + 1; i < value.Length; i++)
                if (char.IsLetterOrDigit(value[i])) name.Append(char.ToLowerInvariant(value[i]));
            string key = name.ToString();
            return key.StartsWith("mixamorig", StringComparison.Ordinal) ? key.Substring(9) : key;
        }

        static void Append(StringBuilder key, Quaternion value)
        {
            Append(key, value.x); Append(key, value.y); Append(key, value.z); Append(key, value.w);
        }

        static void Append(StringBuilder key, Vector3 value)
        {
            Append(key, value.x); Append(key, value.y); Append(key, value.z);
        }

        static void Append(StringBuilder key, float value) => key.Append(value.ToString("R", CultureInfo.InvariantCulture)).Append('|');

        internal static void Trim()
        {
            while (cache.Count > CachedRigs)
            {
                var oldest = cache.Where(entry => entry.Value.Users == 0).OrderBy(entry => entry.Value.UsedAt).FirstOrDefault();
                if (oldest.Value == null) break;
                cache.Remove(oldest.Key);
                foreach (var clip in oldest.Value.Clips) UnityEngine.Object.Destroy(clip);
            }
        }
    }
}

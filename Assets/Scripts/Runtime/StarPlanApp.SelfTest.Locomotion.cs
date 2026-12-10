using System.Collections;
using UnityEngine;

namespace StarPlan
{
    internal sealed partial class StarPlanApp
    {
        static IEnumerator SelfTestLocomotion(SelfTestRun run)
        {
            var rig = new GameObject("Locomotion regression rig");
            var leg = new GameObject("Leg").transform;
            var torso = new GameObject("Bip01_Spine").transform;
            leg.SetParent(rig.transform, false);
            torso.SetParent(rig.transform, false);
            var idle = SelfTestMotionClip("idle", 1, 0, 0, 0);
            var running = SelfTestMotionClip("run", 1, 0, 1, 0);
            var cast = SelfTestMotionClip("skill1", 8, 3, 3, 1);
            var quickCast = SelfTestMotionClip("skill2", .2f, 2, 2, 1);
            try
            {
                var animation = rig.AddComponent<Animation>();
                animation.playAutomatically = false;
                foreach (var clip in new[] { idle, running, cast, quickCast }) animation.AddClip(clip, clip.name);
                var motion = new PackAnimationPlayer(rig.transform, null);

                motion.Move(null, 3);
                yield return run.Wait(() => animation.IsPlaying("run") && leg.localPosition.y > .08f &&
                    leg.localPosition.y < 1.05f, "普通移动已采到生效的跑步腿部关键帧。", 2);
                motion.Play("skill1");
                motion.Move(null, 3);
                yield return run.Wait(() => torso.localPosition.x > .9f && leg.localPosition.y < 1.05f,
                    "奔跑中施法已应用上半身姿势，并且下肢仍使用跑步。", 2);
                float firstStride = leg.localPosition.y;
                yield return run.Pause(.12f);
                run.Require(motion.Busy && torso.localPosition.x > .9f &&
                    Mathf.Abs(leg.localPosition.y - firstStride) > .02f, "长施法期间下肢继续迈步。");

                motion.Move(null, 0);
                yield return run.Wait(() => leg.localPosition.y > 2.8f && torso.localPosition.x > .9f,
                    "原地施法仍保留完整的施法姿势。", 2);
                motion.Move(null, 3);
                yield return run.Wait(() => leg.localPosition.y < 1.05f && torso.localPosition.x > .9f,
                    "从原地施法转为步行时，下肢恢复而施法继续。", 2);
                motion.Move(null, 6, forcedMotion: true);
                yield return run.Wait(() => leg.localPosition.y > 2.8f && animation.IsPlaying("idle"),
                    "突进或腾空期间不把位移当作正常跑步。", 2);
                motion.Move(null, 3);
                yield return run.Wait(() => leg.localPosition.y < 1.05f && torso.localPosition.x > .9f,
                    "强制位移后恢复下肢跑步。", 2);

                animation.Stop("run");
                run.Require(!animation.IsPlaying("run"), "已经实际停止了正在请求的跑步剪辑。");
                motion.Move(null, 3);
                yield return run.Wait(() => animation.IsPlaying("run") && leg.localPosition.y > .08f,
                    "对同一个跑步剪辑的连续请求也能恢复停播。", 2);

                motion.Reset();
                run.Require(!motion.Busy && !animation.IsPlaying("__StarPlan.Action.skill1"),
                    "瞬移落地清理旧施法层。");
                motion.Move(null, 3);
                yield return run.Wait(() => animation.IsPlaying("run") && torso.localPosition.x < .1f,
                    "瞬移重置后的普通移动重新使用跑步姿势。", 2);

                var runState = animation["run"];
                yield return run.Wait(() => runState.weight > .95f, "跑步循环先达到完整权重。", 2);
                motion.Move(null, 0);
                yield return run.Wait(() => runState.weight is > .12f and < .9f,
                    "采到跑步正在向待机淡出的中间帧。", 2);
                float interruptedWeight = runState.weight;
                motion.Move(null, 3);
                yield return null;
                run.Require(runState.enabled && runState.weight >= interruptedWeight - .015f,
                    "跑停反转后已存在的跑步层立即停止淡出。");
                yield return run.Wait(() => runState.weight > .95f,
                    "同一个跑步循环不必先停播便重新回到完整权重。", 2);

                motion.Play("skill2");
                var shortAction = animation["__StarPlan.Action.skill2"];
                run.Require(shortAction != null, "短施法已创建可采样的动作层。");
                float peak = 0;
                bool faded = false;
                double deadline = Time.realtimeSinceStartupAsDouble + 2;
                while ((motion.Busy || shortAction.enabled) && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    motion.Move(null, 3);
                    yield return null;
                    if (!shortAction.enabled) continue;
                    peak = Mathf.Max(peak, shortAction.weight);
                    faded |= peak > .9f && shortAction.weight is > .03f and < .85f;
                }
                run.Require(peak > .9f && faded && !shortAction.enabled,
                    "0.20 秒短施法达到完整动作权重，再有可采样的淡出过程。");

                motion.Play("skill1");
                var original = animation["__StarPlan.Action.skill1"];
                yield return run.Wait(() => original.weight > .85f && original.time > .18f,
                    "重播前采到首段动作的非起始姿态。", 2);
                float originalTime = original.time;
                motion.Play("skill1");
                var overlap = animation["__StarPlan.ActionOverlap.skill1"];
                run.Require(overlap != null && original.enabled && original.time >= originalTime,
                    "重播先淡出原状态，不将有权重的姿态直接跳回第一帧。");
                yield return run.Wait(() => overlap.weight > .9f && original.weight < .1f,
                    "同剪辑重播在两个独立状态间完成交叉淡化。", 2);
                motion.Reset();
            }
            finally
            {
                Object.Destroy(rig);
                Object.Destroy(idle);
                Object.Destroy(running);
                Object.Destroy(cast);
                Object.Destroy(quickCast);
            }
        }

        static AnimationClip SelfTestMotionClip(string name, float length, float legStart, float legEnd, float torso)
        {
            var clip = new AnimationClip { name = name, legacy = true };
            clip.SetCurve("Leg", typeof(Transform), "localPosition.y", AnimationCurve.Linear(0, legStart, length, legEnd));
            clip.SetCurve("Bip01_Spine", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, torso, length, torso));
            return clip;
        }
    }
}

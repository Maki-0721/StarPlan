"""Extract an in-place, humanoid-only animation subset of Quaternius UAL Standard."""

from bisect import bisect_right
from functools import lru_cache
from pathlib import Path
import argparse
from dataclasses import dataclass
import json
import math
import struct


SOURCE_BONES = {
    "hips": "DEF-hips",
    "spine": "DEF-spine.001",
    "chest": "DEF-spine.002",
    "upperChest": "DEF-spine.003",
    "neck": "DEF-neck",
    "head": "DEF-head",
}
for side, suffix in (("left", "L"), ("right", "R")):
    for target, source in (
        ("Shoulder", "shoulder"), ("UpperArm", "upper_arm"), ("LowerArm", "forearm"),
        ("Hand", "hand"), ("UpperLeg", "thigh"), ("LowerLeg", "shin"),
        ("Foot", "foot"), ("Toes", "toe"),
    ):
        SOURCE_BONES[side + target] = f"DEF-{source}.{suffix}"

CLIPS = {
    "idle": "Idle_Loop",
    "run": "Jog_Fwd_Loop",
    "shoot": "Pistol_Shoot",
    "slash": "Sword_Attack",
    "cast": "Spell_Simple_Shoot",
    "hit": "Hit_Chest",
    "death": "Death01",
    "swordidle": "Idle_Loop",
    "swordrun": "Jog_Fwd_Loop",
    "swordcast": "Spell_Simple_Shoot",
    "swordcut": "Sword_Attack",
}

SWORD_CUT_TIMES = ((0, 0), (.166667, .433333), (.266667, .80), (.433333, 1.30))
SWORD_GUIDE = {
    "swordidle": ((0, (.83, -.52, .17)),),
    "swordrun": ((0, (.78, -.37, -.50)),),
    "swordcast": ((0, (.78, -.60, .16)),),
    "swordcut": ((0, (.83, -.52, .17)), (.067, (.83, .48, .25)),
                 (.166667, (.15, .06, .99)), (.264, (-.92, -.04, .40)),
                 (.33, (0, -.29, 1)), (.433333, (.83, -.52, .17))),
}


@dataclass(frozen=True)
class Skill:
    spans: tuple
    arms: str = ""
    grip: str = ""
    height: float = 1
    yaw: tuple = ()
    bow: tuple = ()


# Each span gives the end time of the game-facing clip and the interval in the CC0 source.
# Horizontal movement comes from the skill data. The remaining poses are blended in place.
SKILLS = {
    "bowshot": Skill(((.39, "Idle_Loop", .06, .45),), bow=(.20, 6)),
    "bowrelease": Skill(((.39, "Idle_Loop", .08, .47),), bow=(.20, 9)),
    "backroll": Skill(((.37, "Roll", 1.458, 0),)),
    "netthrow": Skill(((.30, "Interact", .10, .85),), "net"),
    "skyvolley": Skill(((.49, "Idle_Loop", .12, .61),), bow=(.30, 46)),
    "chargingslash": Skill(((.22, "Sprint_Loop", .06, .49), (.43, "Sword_Attack", .26, .71)), grip="charge"),
    "swordguard": Skill(((.24, "Punch_Enter", .05, .65),), grip="guard"),
    "swordwhirl": Skill(((.37, "Sword_Attack", .14, .90),), grip="whirl",
                        yaw=((0, 0), (.05, 16), (.19, 172), (.30, 322), (.37, 360))),
    "jumpchop": Skill(((.19, "Jump_Start", .32, .80), (.34, "Jump_Loop", .12, .48),
                       (.53, "Sword_Attack", .20, .67), (.67, "Jump_Land", .22, .73)), "chop", "chop", .32),
    "staffbolt": Skill(((.27, "Spell_Simple_Shoot", .01, .45),), "stafflaunch", "staffbolt"),
    "staffburst": Skill(((.33, "Spell_Simple_Enter", 0, .49), (.56, "Spell_Simple_Shoot", .06, .50)),
                         "staffshot", "staffburst"),
    "staffward": Skill(((.20, "Punch_Enter", .13, .69),), grip="staffward"),
    "staffvortex": Skill(((.18, "Spell_Simple_Enter", .08, .48), (.40, "Spell_Simple_Shoot", .04, .41)),
                         "gather", "staffvortex"),
    "staffidle": Skill(((2.5, "Idle_Loop", 0, 2.5),), "staffhold", "staffidle"),
    "pounce": Skill(((.14, "Jump_Start", .40, .91), (.25, "Jump_Loop", .08, .37),
                     (.41, "Punch_Cross", .12, .53)), "pounce", height=.58),
    "howl": Skill(((.20, "Idle_Talking_Loop", .22, .99),), "howl"),
    "clawrend": Skill(((.27, "Sword_Attack", .18, .51),), "claw"),
    "huntstance": Skill(((.18, "Punch_Enter", .08, .68), (.32, "Crouch_Idle_Loop", .30, .62)), height=.63),
    "shieldbash": Skill(((.34, "Punch_Jab", .06, .71),), "bash"),
    "taunt": Skill(((.34, "Idle_Talking_Loop", .07, 1.17),), "beckon"),
    "shieldcharge": Skill(((.27, "Sprint_Loop", .06, .55), (.47, "Push_Loop", .19, .72)), "ram"),
    "rallywall": Skill(((.23, "Spell_Simple_Enter", 0, .48), (.50, "Push_Loop", .09, .74)), "wall"),
    "raiseheal": Skill(((.34, "Spell_Simple_Enter", .03, .50),), "raise"),
    "lightward": Skill(((.33, "Spell_Simple_Enter", .13, .47),), "ward"),
    "groundlight": Skill(((.40, "Interact", .14, .94),), "ground"),
    "massrevive": Skill(((.32, "Spell_Simple_Enter", .03, .50), (.58, "Spell_Simple_Idle_Loop", .04, .56)), "revive"),
    "fastdash": Skill(((.29, "Sprint_Loop", .03, .56), (.51, "Punch_Cross", .08, .64)), "dash"),
    "veil": Skill(((.29, "Crouch_Idle_Loop", .28, 1.12),)),
    "backstab": Skill(((.36, "Punch_Cross", .08, .74),), "thrust"),
    "executecut": Skill(((.43, "Sword_Attack", .17, .95),), "execute"),
}

# At peak, target arm directions in character space. Between start and peak the source pose is
# guided toward these directions. It blends back naturally during the final recovery.
ARM_GUIDES = {
    "net": (.16, {"rightUpperArm": (.39, -.25, .90), "rightLowerArm": (-.15, -.39, .91)}),
    "skybow": (.28, {"leftUpperArm": (-.24, .72, .65), "leftLowerArm": (-.08, .70, .71),
                      "rightUpperArm": (.84, .42, .34), "rightLowerArm": (-.82, .42, .22)}),
    "chop": (.27, {"rightUpperArm": (.36, .90, .23), "rightLowerArm": (-.13, .91, .39),
                    "leftUpperArm": (-.53, .34, .69), "leftLowerArm": (.12, .73, .63)}),
    "stafflaunch": (.13, {"leftUpperArm": (-.43, -.12, .90), "leftLowerArm": (.12, .22, .96)}),
    "staffshot": (.43, {"leftUpperArm": (-.45, -.17, .89), "leftLowerArm": (.12, .24, .96)}),
    "staffhold": (None, {"leftUpperArm": (-.75, -.16, .51), "leftLowerArm": (.01, .57, .81)}),
    "gather": (.21, {"leftUpperArm": (-.39, .24, .89), "leftLowerArm": (.46, .33, .78),
                      "rightUpperArm": (.38, -.05, .92), "rightLowerArm": (-.58, .21, .77)}),
    "pounce": (.19, {"leftUpperArm": (-.48, -.21, .85), "leftLowerArm": (.23, .10, .95),
                      "rightUpperArm": (.42, -.17, .89), "rightLowerArm": (-.20, .17, .95)}),
    "howl": (.09, {"leftUpperArm": (-.76, -.49, -.25), "rightUpperArm": (.76, -.49, -.25)}),
    "claw": (.14, {"rightUpperArm": (.45, .03, .88), "rightLowerArm": (-.44, -.15, .87)}),
    "bash": (.15, {"leftUpperArm": (-.42, -.09, .92), "leftLowerArm": (.30, .29, .90),
                    "rightUpperArm": (.53, -.45, .41)}),
    "ram": (.29, {"leftUpperArm": (-.41, -.18, .91), "leftLowerArm": (.27, .31, .91),
                   "rightUpperArm": (.51, -.44, .46)}),
    "beckon": (.15, {"rightUpperArm": (.29, .08, .93), "rightLowerArm": (-.12, .55, .81)}),
    "wall": (.26, {"leftUpperArm": (-.54, .35, .75), "rightUpperArm": (.54, .35, .75),
                    "leftLowerArm": (.17, .50, .84), "rightLowerArm": (-.17, .50, .84)}),
    "raise": (.16, {"rightUpperArm": (.23, .91, .24), "rightLowerArm": (-.12, .94, .34)}),
    "ward": (.14, {"leftUpperArm": (-.59, -.32, .72), "leftLowerArm": (.44, .53, .72),
                    "rightUpperArm": (.54, -.43, .67), "rightLowerArm": (-.54, .61, .64)}),
    "ground": (.19, {"rightUpperArm": (.30, -.63, .72), "rightLowerArm": (-.19, -.67, .69)}),
    "revive": (.32, {"leftUpperArm": (-.49, .69, .51), "leftLowerArm": (.13, .88, .42),
                      "rightUpperArm": (.49, .69, .51), "rightLowerArm": (-.13, .88, .42)}),
    "dash": (.11, {"leftUpperArm": (-.30, -.58, -.71), "rightUpperArm": (.26, -.49, -.82)}),
    "thrust": (.16, {"rightUpperArm": (.30, -.09, .92), "rightLowerArm": (-.12, -.03, .99)}),
    "execute": (.24, {"rightUpperArm": (.43, .64, .61), "rightLowerArm": (-.43, .38, .80),
                      "leftUpperArm": (-.65, -.42, .53)}),
}

GRIP_GUIDES = {
    "charge": ("right", ((0, (.84, -.35, -.37)), (.23, (.88, .32, .27)),
                         (.31, (.12, .01, .99)), (.43, (-.73, -.13, .65)))),
    "guard": ("right", ((0, (.83, -.52, .17)), (.09, (.75, .59, .14)), (.24, (.78, .51, .25)))),
    "whirl": ("right", ((0, (.73, -.45, .48)), (.17, (.93, .21, .22)),
                        (.29, (.90, .12, -.24)), (.37, (.82, -.53, .14)))),
    "chop": ("right", ((0, (.80, -.50, .21)), (.27, (.19, .98, .10)),
                       (.40, (.23, .69, .68)), (.48, (.12, -.53, .84)), (.67, (.83, -.47, .21)))),
    "staffbolt": ("left", ((0, (-.70, -.64, -.16)), (.13, (-.43, -.76, .49)), (.27, (-.70, -.62, -.14)))),
    "staffburst": ("left", ((0, (-.70, -.64, -.16)), (.25, (-.93, -.28, -.12)),
                            (.46, (-.45, -.77, .43)), (.56, (-.66, -.69, -.15)))),
    "staffward": ("left", ((0, (-.73, -.66, .18)), (.13, (-.64, -.54, .55)), (.20, (-.64, -.70, .21)))),
    "staffvortex": ("left", ((0, (-.70, -.66, -.13)), (.19, (-.89, -.37, .13)),
                             (.25, (-.60, -.48, .60)), (.40, (-.74, -.59, .17)))),
    "staffidle": ("left", ((0, (-.04, -.998, .04)),)),
}

CHOP_LANDING = {"rightUpperArm": (.34, -.43, .78), "rightLowerArm": (-.31, -.59, .74),
                "leftUpperArm": (-.57, -.44, .62), "leftLowerArm": (.33, -.58, .74)}

HEIGHT_OFFSETS = {
    "backroll": ((0, 0), (.167, 0), (.20, .18), (.233, -.05), (.267, -.16),
                 (.30, -.49), (.333, -.09), (.37, 0)),
    "jumpchop": ((0, -.18), (.067, -.16), (.10, -.13), (.14, -.07), (.17, 0),
                 (.40, 0), (.467, -.11), (.53, -.075), (.67, 0)),
}

CHAIN = [
    ("hips", "spine", "chest", "upperChest", "neck", "head"),
    *(
        tuple(side + joint for joint in ("Shoulder", "UpperArm", "LowerArm", "Hand"))
        for side in ("left", "right")
    ),
    *(
        tuple(side + joint for joint in ("UpperLeg", "LowerLeg", "Foot", "Toes"))
        for side in ("left", "right")
    ),
]
NEXT_BONE = {start: end for chain in CHAIN for start, end in zip(chain, chain[1:])}
IDENTITY = (0, 0, 0, 1)
ZERO = (0, 0, 0)


def normalized(vector):
    norm = math.sqrt(sum(value * value for value in vector))
    return tuple(value / norm for value in vector) if norm > 1e-8 else vector


def multiply(a, b):
    x, y, z, w = a
    u, v, s, t = b
    return (
        w*u + x*t + y*s - z*v, w*v - x*s + y*t + z*u,
        w*s + x*v - y*u + z*t, w*t - x*u - y*v - z*s,
    )


def inverse(quaternion):
    x, y, z, w = quaternion
    return -x, -y, -z, w


def rotate(quaternion, vector):
    return multiply(multiply(quaternion, (*vector, 0)), inverse(quaternion))[:3]


def difference(a, b):
    return tuple(x - y for x, y in zip(a, b))


def swing(start, goal):
    ax, ay, az = normalized(start)
    bx, by, bz = normalized(goal)
    dot = ax * bx + ay * by + az * bz
    if dot < -.999:
        return normalized((-az, 0, ax, 0)) if abs(ay) < .95 else (1, 0, 0, 0)
    return normalized((ay*bz - az*by, az*bx - ax*bz, ax*by - ay*bx, 1 + dot))


def interpolate(a, b, fraction, rotation=False):
    if rotation and sum(x * y for x, y in zip(a, b)) < 0:
        b = tuple(-value for value in b)
    value = tuple(x * (1 - fraction) + y * fraction for x, y in zip(a, b))
    return normalized(value) if rotation else value


def timed_value(points, time):
    for (start, value), (end, next_value) in zip(points, points[1:]):
        if time <= end:
            factor = max(0, (time - start) / (end - start))
            return interpolate(value, next_value, factor) if isinstance(value, tuple) else value * (1-factor) + next_value * factor
    return points[-1][1]


def fraction(value):
    return max(0, min(1, value))


def ease(value):
    value = fraction(value)
    return value * value * (3 - 2 * value)


def angle_axis(degrees, axis):
    half = math.radians(degrees) * .5
    return (*(value * math.sin(half) for value in axis), math.cos(half))


def unity_vector(vector):
    return (-vector[0], vector[1], vector[2])


def unity_rotation(rotation):
    x, y, z, w = rotation
    return x, -y, -z, w


class Library:
    def __init__(self, path):
        self.data = json.loads(path.read_text(encoding="utf-8"))
        self.buffer = (path.parent / self.data["buffers"][0]["uri"]).read_bytes()
        self.nodes = self.data["nodes"]
        self.indices = {node["name"]: index for index, node in enumerate(self.nodes)}
        self.parents = {
            child: index for index, node in enumerate(self.nodes) for child in node.get("children", [])
        }
        self.bones = {key: self.indices[value] for key, value in SOURCE_BONES.items()}
        self.rest = self.globals({})
        self.directions = {}
        for key, index in self.bones.items():
            child = self.bones.get(NEXT_BONE.get(key))
            self.directions[key] = normalized(difference(self.rest[child][0], self.rest[index][0])) if child else ZERO
        self.height = self.rest[self.bones["head"]][0][1] - self.rest[self.bones["leftFoot"]][0][1]
        assert self.height > .5, "Source humanoid must be upright in its bind pose"
        assert self.rest[self.bones["rightHand"]][0][0] > self.rest[self.bones["leftHand"]][0][0]
        assert self.directions["leftFoot"][2] > 0, "Source must face canonical +Z"

    @lru_cache(maxsize=None)
    def accessor(self, index):
        info = self.data["accessors"][index]
        if info["componentType"] != 5126 or "sparse" in info:
            raise ValueError("The source animation must use ordinary float glTF accessors")
        view = self.data["bufferViews"][info["bufferView"]]
        components = {"SCALAR": 1, "VEC3": 3, "VEC4": 4}[info["type"]]
        offset = view.get("byteOffset", 0) + info.get("byteOffset", 0)
        stride = view.get("byteStride", components * 4)
        return [struct.unpack_from("<" + "f" * components, self.buffer, offset + row * stride)
                for row in range(info["count"])]

    def globals(self, overrides):
        @lru_cache(maxsize=None)
        def world(index):
            node = self.nodes[index]
            position = unity_vector(overrides.get((index, "translation"), node.get("translation", ZERO)))
            rotation = unity_rotation(overrides.get((index, "rotation"), node.get("rotation", IDENTITY)))
            if index not in self.parents:
                return position, rotation
            parent_position, parent_rotation = world(self.parents[index])
            offset = rotate(parent_rotation, position)
            return tuple(x + y for x, y in zip(parent_position, offset)), multiply(parent_rotation, rotation)

        return {index: world(index) for index in self.bones.values()}

    @lru_cache(maxsize=None)
    def tracks(self, source):
        animation = next(item for item in self.data["animations"] if item["name"] == source)
        curves = []
        for channel in animation["channels"]:
            target = channel["target"]
            if target["path"] not in ("rotation", "translation"):
                continue
            sampler = animation["samplers"][channel["sampler"]]
            keys = [point[0] for point in self.accessor(sampler["input"])]
            values = self.accessor(sampler["output"])
            interpolation = sampler.get("interpolation", "LINEAR")
            if interpolation not in ("LINEAR", "STEP"):
                raise ValueError("Unexpected source key interpolation")
            curves.append(((target["node"], target["path"]), keys, values, interpolation))
        start = min(keys[0] for _, keys, _, _ in curves)
        length = max(keys[-1] for _, keys, _, _ in curves) - start
        return curves, start, length

    def sample(self, source, elapsed):
        curves, start, length = self.tracks(source)
        time = start + min(length, max(0, elapsed))
        overrides = {}
        for target, keys, values, method in curves:
            j = min(len(keys) - 1, max(0, bisect_right(keys, time) - 1))
            value = values[j]
            if j + 1 < len(keys) and method == "LINEAR":
                factor = max(0, (time - keys[j]) / (keys[j + 1] - keys[j]))
                value = interpolate(value, values[j + 1], factor, target[1] == "rotation")
            overrides[target] = value
        return self.globals(overrides)

    def clip(self, name, source, fps):
        _, _, length = self.tracks(source)
        duration = SWORD_CUT_TIMES[-1][0] if name == "swordcut" else length
        frames = max(2, round(duration * fps) + 1)
        deltas, height = [], []
        hips = self.bones["hips"]
        for frame in range(frames):
            elapsed = min(duration, frame / fps)
            pose = self.sample(source, timed_value(SWORD_CUT_TIMES, elapsed) if name == "swordcut" else elapsed)
            phase = frame / (frames - 1)
            for key, index in self.bones.items():
                delta = multiply(pose[index][1], inverse(self.rest[index][1]))
                if name == "shoot":
                    delta = self.bow_pose(key, delta, phase)
                deltas.extend(round(part, 6) for part in normalized(delta))
            height.append(round((pose[hips][0][1] - self.rest[hips][0][1]) / self.height, 6))
        clip = {"name": name, "fps": fps, "frames": frames, "deltas": deltas, "height": height}
        if name in SWORD_GUIDE:
            clip["rightGrip"] = [round(component, 6) for i in range(frames)
                                for component in normalized(timed_value(SWORD_GUIDE[name], i/fps))]
        return clip

    def skill(self, name, skill, fps):
        duration = skill.spans[-1][0]
        frames = max(2, round(duration * fps) + 1)
        hips = self.bones["hips"]
        deltas, height, grips = [], [], []
        for frame in range(frames):
            elapsed = min(duration, frame / fps)
            pose = self.sample_spans(skill.spans, elapsed)
            yaw = angle_axis(timed_value(skill.yaw, elapsed), (0, 1, 0)) if skill.yaw else IDENTITY
            for key, index in self.bones.items():
                delta = multiply(pose[index][1], inverse(self.rest[index][1]))
                delta = self.skill_pose(skill.arms, key, delta, elapsed, duration)
                deltas.extend(round(part, 6) for part in normalized(multiply(yaw, delta)))
            offset = timed_value(HEIGHT_OFFSETS[name], elapsed) if name in HEIGHT_OFFSETS else 0
            height.append(round((pose[hips][0][1] - self.rest[hips][0][1]) * skill.height / self.height + offset, 6))
            if skill.grip:
                _, steps = GRIP_GUIDES[skill.grip]
                guide = normalized(timed_value(steps, elapsed))
                grips.extend(round(part, 6) for part in rotate(yaw, guide))
        result = {"name": name, "fps": fps, "frames": frames, "deltas": deltas, "height": height, "onDemand": True}
        if skill.grip:
            side, _ = GRIP_GUIDES[skill.grip]
            result[side + "Grip"] = grips
        if skill.bow:
            result["bowRelease"], result["bowElevation"] = skill.bow
        return result

    def sample_spans(self, spans, elapsed):
        start = 0
        for i, (end, source, first, last) in enumerate(spans):
            if elapsed <= end:
                progress = fraction((elapsed - start) / (end - start))
                pose = self.sample(source, first + (last - first) * progress)
                if i + 1 == len(spans) or elapsed < end - .055:
                    return pose
                _, following, begin, _ = spans[i + 1]
                incoming = self.sample(following, begin)
                mix = ease((elapsed - end + .055) / .055)
                return {bone: (interpolate(point, incoming[bone][0], mix),
                               interpolate(rotation, incoming[bone][1], mix, True))
                        for bone, (point, rotation) in pose.items()}
            start = end
        raise ValueError("Action time outside source spans")

    def skill_pose(self, style, bone, delta, elapsed, duration):
        if style == "bow":
            return self.bow_pose(bone, delta, elapsed / duration)
        if style not in ARM_GUIDES:
            return delta
        peak, points = ARM_GUIDES[style]
        weight = .95 if peak is None else .92 * ease(
            elapsed / peak if elapsed < peak else (duration - elapsed) / (duration - peak))
        if style == "howl" and bone in ("neck", "head"):
            return multiply(angle_axis(-28 * weight, (1, 0, 0)), delta)
        if bone not in points:
            return delta
        direction = points[bone]
        if style == "chop":
            direction = interpolate(direction, CHOP_LANDING[bone], ease((elapsed - .33) / .15))
            weight = .94 * ease(min(elapsed / .22, (duration - elapsed) / .13))
        current = rotate(delta, self.directions[bone])
        return multiply(swing(current, interpolate(current, normalized(direction), weight)), delta)

    def bow_pose(self, bone, delta, phase):
        # Repose the two-handed shooting source around a left-hand bow and right-hand draw.
        release = max(0, min(1, (phase - .29) / .20))
        weight = .70 + .25 * math.sin(math.pi * phase)
        desired = {
            "leftUpperArm": (-.11, .13, 1),
            "leftLowerArm": (.04, .03, 1),
            "rightUpperArm": (.86, .04 + .11 * release, .35 - .45 * release),
            "rightLowerArm": (-.90 + .27 * release, .19, .18 - .42 * release),
        }.get(bone)
        if desired is None:
            return delta
        current = rotate(delta, self.directions[bone])
        correction = swing(current, interpolate(current, normalized(desired), weight))
        return multiply(correction, delta)


def add_attack_poses(result):
    clips = {clip["name"]: clip for clip in result["clips"]}
    bones = result["bones"]
    directions = result["directions"]
    directions = {bone: directions[index*3:index*3+3] for index, bone in enumerate(bones)}
    fps = 30

    def resample(name, reference, last_frame, sample_at, arms=None, grip=None, recover_from=None):
        source = clips[reference]
        deltas, height, grips = [], [], []
        for frame in range(last_frame + 1):
            if recover_from is not None and frame > recover_from:
                first = int(sample_at(recover_from))
                last = source["frames"] - 1
                blend = ease((frame - recover_from) / (last_frame - recover_from))
            else:
                sample = min(source["frames"] - 1, sample_at(frame))
                first = int(sample)
                last = min(first + 1, source["frames"] - 1)
                blend = sample - first
            for index, bone in enumerate(bones):
                lower = (first * len(bones) + index) * 4
                upper = (last * len(bones) + index) * 4
                pose = interpolate(source["deltas"][lower:lower+4], source["deltas"][upper:upper+4], blend, True)
                if arms and bone in arms:
                    current = rotate(pose, directions[bone])
                    desired = normalized(timed_value(arms[bone], frame))
                    pose = multiply(swing(current, interpolate(current, desired, .96)), pose)
                deltas.extend(round(value, 6) for value in normalized(pose))
            height.append(round((1-blend)*source["height"][first] + blend*source["height"][last], 6))
            if grip:
                grips.extend(round(value, 6) for value in normalized(timed_value(grip, frame)))
        motion = {"name": name, "fps": fps, "frames": last_frame + 1,
                  "deltas": deltas, "height": height, "onDemand": True}
        if grip:
            motion["rightGrip"] = grips
        result["clips"].append(motion)

    # Raise the hanging light, offer it forward at the release, then lower it by the handle.
    resample("lanternbolt", "idle", 11, lambda frame: 8 + frame, arms={
        "rightUpperArm": ((0, (.48, -.86, .10)), (2, (.48, -.58, .65)), (5, (.52, -.18, .83)),
                          (6, (.49, -.24, .83)), (11, (.48, -.86, .10))),
        "rightLowerArm": ((0, (.36, -.62, .70)), (2, (-.15, .69, .71)), (5, (-.24, .26, .94)),
                          (6, (-.19, .20, .96)), (11, (.36, -.62, .70))),
    }, grip=((0, (0, -1, 0)), (3, (.08, -.99, -.11)), (5, (0, -.98, -.16)),
             (7, (0, -.994, .10)), (11, (0, -1, 0))))

    # The normal strike has a later impact than the faster shield skill.
    shield_beats = ((0, 0), (3, 2), (7, 5), (8, 6), (11, 10))
    resample("shieldstrike", "shieldbash", 11, lambda frame: timed_value(shield_beats, frame))

    # The daggers cross the target at frame five. Blend the follow-through back
    # to the resting pose without replaying the source sword's second flourish.
    dagger_beats = ((0, 0), (2, 4), (3, 8), (4, 11.5), (5, 13), (6, 13.65), (7, 15))
    resample("daggercut", "slash", 11, lambda frame: timed_value(dagger_beats, frame), recover_from=7)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    arguments = parser.parse_args()
    library = Library(arguments.source)
    result = {
        "bones": list(library.bones),
        "directions": [round(part, 6) for vector in library.directions.values() for part in vector],
        "clips": [library.clip(name, source, 30) for name, source in CLIPS.items()] +
                 [library.skill(name, action, 60 if action.bow else 30) for name, action in SKILLS.items()],
    }
    add_attack_poses(result)
    arguments.output.parent.mkdir(parents=True, exist_ok=True)
    arguments.output.write_text(json.dumps(result, separators=(",", ":")), encoding="utf-8")
    for clip in result["clips"]:
        print(f'{clip["name"]:5} {clip["frames"]:3} frames')


if __name__ == "__main__":
    main()

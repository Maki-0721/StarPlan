"""MiniMax-Music3 曲目的后期处理。游戏里的主菜单曲和选人曲用它做成，之后又裁了结尾。

用法：
  python -I finalize.py <输入目录> <输出目录>
      把 starplan3_<名字>_s<种子>_*.flac 处理成 <名字>_s<种子>.ogg。
  python -I finalize.py medley <输出.ogg> <段落1.ogg> <段落2.ogg> ...
      几段曲子各自自然收尾，每段后面跟 20 秒静音，接成一首循环曲。
      游戏现在的开场、战斗和团战曲另用 Stable Audio 3 生成，见 stable-audio-tracks.json。

处理：去首尾静音 → 统一响度（峰值不超过 -1 dBFS）→ 循环曲把结尾 2 秒等功率叠化到开头；
开场曲和战斗段落只加淡出。libsndfile 一次写长 Vorbis 会崩，所以分块写。
"""
import re
import sys
from pathlib import Path

import numpy as np
import soundfile as sf

ONCE = {"match_opening", "match"}
# 响度（RMS dBFS）。开场和战斗压低，团战切进来才有抬升感。
LOUDNESS = {"match": -28.0, "match_opening": -24.0}
GAP_SECONDS = 20.0
# 有的段落在中途已经自然收尾、又重新起头，只留第一段（去首尾静音之后的秒数）。
CUT = {("match", "39157"): 55.0}
PATTERN = re.compile(r"starplan3_(?P<name>[a-z_]+)_s(?P<seed>\d+)_\d+\.flac$")


def trim(audio, rate, threshold_db=-50.0):
    level = np.max(np.abs(audio), axis=1)
    loud = np.nonzero(level > 10 ** (threshold_db / 20))[0]
    if loud.size == 0:
        return audio
    return audio[max(0, loud[0] - int(0.02 * rate)):min(len(audio), loud[-1] + int(0.05 * rate))]


def normalize(audio, target_rms_db=-20.0, peak_db=-1.0):
    rms = np.sqrt(np.mean(audio ** 2))
    if rms <= 0:
        return audio
    audio = audio * (10 ** (target_rms_db / 20) / rms)
    peak, limit = np.max(np.abs(audio)), 10 ** (peak_db / 20)
    return audio * (limit / peak) if peak > limit else audio


def loop(audio, rate, seconds=2.0):
    overlap = min(int(seconds * rate), len(audio) // 4)
    fade = np.linspace(0.0, 1.0, overlap)[:, None]
    body = audio[overlap:].copy()
    body[-overlap:] = audio[-overlap:] * np.cos(fade * np.pi / 2) + audio[:overlap] * np.sin(fade * np.pi / 2)
    return body


def fade_tail(audio, rate, seconds=1.5):
    audio = audio.copy()
    count = min(int(seconds * rate), len(audio))
    audio[-count:] *= np.linspace(1.0, 0.0, count)[:, None]
    head = min(int(0.02 * rate), len(audio))
    audio[:head] *= np.linspace(0.0, 1.0, head)[:, None]
    return audio


def write(output, audio, rate):
    with sf.SoundFile(output, "w", rate, 2, format="OGG", subtype="VORBIS") as handle:
        for start in range(0, len(audio), 16384):
            handle.write(audio[start:start + 16384].astype(np.float32))


def takes(source, target):
    target.mkdir(parents=True, exist_ok=True)
    for path in sorted(source.glob("starplan3_*.flac")):
        match = PATTERN.match(path.name)
        if not match:
            continue
        name = match["name"]
        audio, rate = sf.read(path, always_2d=True, dtype="float64")
        if audio.shape[1] == 1:
            audio = np.repeat(audio, 2, axis=1)
        audio = trim(audio, rate)
        cut = CUT.get((name, match["seed"]))
        if cut:
            audio = trim(audio[:int(cut * rate)], rate)
        audio = normalize(audio, LOUDNESS.get(name, -20.0))
        audio = fade_tail(audio, rate) if name in ONCE else loop(audio, rate)
        output = target / f"{name}_s{match['seed']}.ogg"
        write(output, audio, rate)
        print(f"{output.name}: {len(audio) / rate:.1f} s  from {path.name}")


def medley(output, parts):
    pieces, rate = [], None
    for part in parts:
        audio, part_rate = sf.read(part, always_2d=True, dtype="float64")
        if rate not in (None, part_rate):
            sys.exit(f"{part}: sample rate {part_rate} differs from {rate}")
        rate = part_rate
        pieces += [audio, np.zeros((int(GAP_SECONDS * rate), audio.shape[1]))]
    audio = np.concatenate(pieces)
    write(output, audio, rate)
    print(f"{Path(output).name}: {len(audio) / rate:.1f} s, {len(parts)} parts, {GAP_SECONDS:.0f} s gap after each")


if __name__ == "__main__":
    if sys.argv[1] == "medley":
        medley(sys.argv[2], sys.argv[3:])
    else:
        takes(Path(sys.argv[1]), Path(sys.argv[2]))

"""Compose Star Plan's original battle cues from notes and synthesized instruments."""

from pathlib import Path
import subprocess
import sys
import wave

import numpy as np


RATE = 44_100
TAU = 2 * np.pi
CHORDS = {
    "Dm": (50, 57, 62, 65, 69),
    "Bb": (46, 53, 58, 62, 65),
    "F": (41, 53, 57, 60, 65),
    "C": (48, 55, 60, 64, 67),
    "Gm": (43, 55, 58, 62, 67),
    "Am": (45, 52, 57, 60, 64),
    "A": (45, 52, 55, 61, 64),
}
ATTACK_RELEASE = {
    "strings": (.083, .22),
    "cello": (.036, .14),
    "spiccato": (.021, .093),
    "horn": (.099, .19),
    "harp": (.004, .13),
    "bell": (.005, .19),
    "drum": (.004, .056),
    "cymbal": (.046, .20),
}
rng = np.random.default_rng(83923)


def sample(time):
    return round(time * RATE)


def render_note(instrument, note, duration):
    attack, release = ATTACK_RELEASE[instrument]
    t = np.arange(sample(duration + release), dtype=np.float64) / RATE
    envelope = np.minimum(1, t / attack) * np.clip(1 - (t - duration) / release, 0, 1)
    pitch = 440 * 2 ** ((note - 69) / 12)
    phase = TAU * pitch * t + rng.uniform(0, TAU)
    if instrument in ("strings", "cello", "spiccato"):
        phase += .11 * np.sin(TAU * (4.6 + rng.random()) * t)
        sound = np.zeros_like(t)
        for harmonic in range(1, 8):
            weight = (1 if harmonic != 3 else 1.28) / harmonic ** 1.44
            sound += weight * np.sin(harmonic * phase + .36 * harmonic)
        if instrument == "strings":
            sound = .72 * sound + .28 * np.sin(1.003 * phase + .7)
            envelope *= .76 + .24 * np.sin(np.minimum(1, t / max(.18, duration)) * np.pi / 2)
        elif instrument == "spiccato":
            envelope *= np.exp(-3.2 * t)
        else:
            sound += .19 * np.sin(2 * phase + .2)
    elif instrument == "horn":
        phase += .075 * np.sin(TAU * 4.3 * t)
        bloom = np.minimum(1, t / .29)
        sound = np.sin(phase) + (.26 + .13 * bloom) * np.sin(2 * phase + .21)
        sound += (.10 + .13 * bloom) * np.sin(3 * phase + .64)
        sound += .05 * np.sin(5 * phase) + .04 * np.sin(6 * phase)
    elif instrument in ("harp", "bell"):
        sound = np.sin(phase)
        if instrument == "bell":
            for ratio, gain, decay in ((2.01, .33, 3.3), (2.72, .26, 5.8), (4.04, .09, 7.6)):
                sound += gain * np.sin(ratio * phase) * np.exp(-decay * t)
            envelope *= np.exp(-1.6 * t)
        else:
            sound += .38 * np.sin(2 * phase) * np.exp(-7 * t)
            sound += .14 * np.sin(3.003 * phase) * np.exp(-13 * t)
            envelope *= np.exp(-3.8 * t)
    elif instrument == "drum":
        drop = 8.6 * (1 - np.exp(-17 * t))
        sound = np.sin(phase + drop) + .37 * np.sin(1.483 * phase + 1.6 * drop) * np.exp(-5 * t)
        sound += .09 * rng.standard_normal(len(t)) * np.exp(-33 * t)
        envelope *= np.exp(-3.2 * t)
    else:
        sound = np.zeros_like(t)
        for partial in np.geomspace(410, 9700, 23):
            sound += np.sin(TAU * partial * t + rng.uniform(0, TAU)) / 9
        envelope *= (1 - np.exp(-13 * t)) * np.exp(-2.15 * t)
    return envelope * sound


def put(mix, instrument, note, at, duration, gain, pan=0):
    start = sample(at)
    signal = render_note(instrument, note, duration)
    count = min(len(mix) - start, len(signal))
    if count <= 0:
        return
    signal = gain * signal[:count]
    stereo = np.sqrt((1 - pan) * .5), np.sqrt((1 + pan) * .5)
    mix[start:start + count, 0] += signal * stereo[0]
    mix[start:start + count, 1] += signal * stereo[1]


def room(dry):
    mixed = dry.copy()
    reflections = ((.037, .11), (.053, .10), (.104, .09), (.171, .062), (.228, .051),
                   (.311, .033), (.394, .025), (.521, .014), (.637, .009))
    for index, (delay, gain) in enumerate(reflections):
        frames = sample(delay)
        reflected = dry[:-frames] if index % 2 else dry[:-frames, ::-1]
        mixed[frames:] += reflected * gain
    return mixed


def opening():
    pulse = .60
    progression = ("Dm", "Bb", "F", "C", "Gm", "Bb", "Dm", "A",
                   "Dm", "F", "C", "Gm", "Bb", "Dm", "Gm", "A",
                   "Dm", "Bb", "Gm", "A", "Dm")
    melody = ((69, 72, 74), (74, 72, 70), (69, 65, 67), (67, 69, 64),
              (67, 70, 74), (77, 74, 70), (69, 65, 62), (64, 67, 69),
              (74, 76, 77), (72, 69, 65), (67, 72, 76), (74, 70, 67),
              (69, 70, 74), (77, 74, 69), (67, 70, 74), (76, 73, 69),
              (74, 69, 65), (65, 70, 74), (74, 70, 67), (64, 67, 73), (74, 69, 62))
    dry = np.zeros((sample(len(progression) * 4 * pulse + 1.2), 2), dtype=np.float32)
    for index, chord_id in enumerate(progression):
        at = index * 4 * pulse
        root, fifth, low, mid, upper = CHORDS[chord_id]
        gain = .25 + .11 * (index > 7)
        put(dry, "cello", root - 12, at, 3.65 * pulse, gain * .49, -.11)
        for part, note in enumerate((low, mid, upper)):
            put(dry, "strings", note, at + part * .034, 3.8 * pulse, gain * .31, -.48 + .45 * part)
        for beat, note in enumerate((root + 12, fifth + 12, low + 12, upper + 12, mid + 12, fifth + 12)):
            drift = .012 * np.sin(index + beat * 2)
            put(dry, "harp", note, at + (beat * .5 + .18) * pulse + drift, .73, gain * (.36 if beat % 3 == 0 else .24), .32)
        for beat, note, length in zip((.28, 1.50, 2.50), melody[index], (1.08, .83, 1.20)):
            put(dry, "horn" if 4 <= index < 8 or index >= 14 else "strings",
                note, at + beat * pulse, length * pulse, gain * .52, -.22)
        if index % 4 == 0:
            put(dry, "bell", upper + 12, at + .16, 1.20, .034, .55)
    return room(dry)


def wave_cue():
    dry = np.zeros((sample(2.68), 2), dtype=np.float32)
    for beat, note in enumerate((50, 57, 62, 65, 69)):
        at = beat * .155
        put(dry, "spiccato", note, at, .20, .25 + beat * .019, -.36 + .17 * beat)
        put(dry, "harp", note + 12, at + .018, .61, .055, .29)
    for note, pan, gain in ((50, -.35, .20), (57, .31, .18), (62, -.20, .21), (65, .38, .15)):
        put(dry, "horn", note, .81, 1.03, gain, pan)
    put(dry, "drum", 35, .81, 1.02, .48)
    put(dry, "cymbal", 0, .79, 1.17, .12, .23)
    put(dry, "bell", 74, .82, 1.41, .087, -.32)
    return room(dry)


def battle_loop():
    pulse = 60 / 112
    progression = (
        "Dm", "Bb", "F", "C", "Dm", "Gm", "Bb", "A",
        "Dm", "Gm", "F", "Bb", "Dm", "Bb", "Gm", "A",
        "Bb", "C", "F", "Dm", "Gm", "Bb", "Gm", "A",
        "Dm", "Bb", "F", "C", "Gm", "Dm", "Bb", "A",
        "Dm", "F", "C", "Dm", "Bb", "Gm", "Bb", "A",
    )
    period = len(progression) * 4 * pulse
    dry = np.zeros((sample(period + 1.4), 2), dtype=np.float32)
    rhythm = (0, .51, 1.15, 1.51, 2.0, 2.77, 3.04, 3.50)
    melodies = (
        (69, 72, 74, 76, 77, 74, 70, 69),
        (74, 77, 79, 76, 74, 70, 67, 69),
        (77, 79, 81, 77, 74, 77, 79, 76),
        (74, 72, 69, 67, 70, 69, 65, 64),
        (69, 72, 76, 74, 77, 79, 74, 73),
    )
    for index, chord_id in enumerate(progression):
        section, phrase = divmod(index, 8)
        at = index * 4 * pulse
        root, fifth, low, mid, upper = CHORDS[chord_id]
        weight = (.85, 1, .77, .94, 1.04)[section]
        for part, note in enumerate((low, mid, upper)):
            put(dry, "strings", note, at + part * .022, 3.73 * pulse, .073 * weight, -.45 + .43 * part)
        for beat, note in enumerate((root - 12, root, fifth - 12, root - 12)):
            put(dry, "cello", note, at + beat * pulse, (.71 if beat % 2 else .82) * pulse,
                (.139 if beat in (0, 3) else .099) * weight, -.13)
        notes = (low, fifth, mid, upper, low, fifth, mid, upper) if phrase % 2 == 0 else (
            mid, fifth, low, upper, mid, fifth, low, upper)
        for beat, note, pan in zip(rhythm, notes, (-.36, .06, .33, -.33, .32, -.16, .26, -.26)):
            put(dry, "spiccato", note + (12 if section == 2 else 0), at + beat * pulse,
                .28 * pulse, (.081 if beat in (0, 2.0) else .056) * weight, pan)
        melody = melodies[section]
        note = melody[phrase]
        lead = "strings" if section == 2 else "horn"
        put(dry, lead, note, at + .15 * pulse, (2.08 if phrase % 2 == 0 else 1.72) * pulse,
            .162 * weight, -.22)
        put(dry, "strings", (upper if phrase % 2 == 0 else mid) + 12, at + 2.05 * pulse,
            1.37 * pulse, .077 * weight, .43)
        if phrase % 2 and section != 2:
            put(dry, "horn", melody[(phrase + 1) % 8] - 12, at + 2.49 * pulse, .83 * pulse, .079, .15)
        for beat in ((0, 2.74) if section != 2 else (0,)):
            put(dry, "drum", root - 12, at + beat * pulse, .69, (.19 if beat == 0 else .083) * weight, .03)
        if phrase in (0, 4):
            put(dry, "cymbal", 0, at + .025, 1.15, .045 * weight, .32)
        if section == 2 or phrase == 7:
            for i, note in enumerate((root + 12, mid + 12, upper + 12, fifth + 12)):
                put(dry, "harp", note, at + (.32 + i * .66) * pulse, .64, .047, .47)
    with_room = room(dry)
    wrap = sample(period)
    loop = with_room[:wrap].copy()
    loop[:len(with_room) - wrap] += with_room[wrap:]
    return loop


def encode(target, music, title):
    temporary = target.with_suffix(".wav")
    with wave.open(str(temporary), "wb") as track:
        track.setnchannels(2)
        track.setsampwidth(2)
        track.setframerate(RATE)
        headroom = 31_000 / max(1, float(np.max(np.abs(music))))
        track.writeframes((music * headroom).astype("<i2").tobytes())
    try:
        measure = subprocess.run(
            ["ffmpeg", "-hide_banner", "-nostats", "-i", str(temporary),
             "-af", "volumedetect,ebur128", "-f", "null", "-"], capture_output=True, text=True, check=True,
        ).stderr
        integrated = float(measure.rsplit("I:", 1)[-1].split()[0])
        peak = float(measure.rsplit("max_volume:", 1)[-1].split()[0])
        gain = min(-22.0 - integrated, -2.5 - peak)
        subprocess.run(
            ["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", str(temporary),
             "-af", f"volume={gain:.2f}dB", "-c:a", "libvorbis", "-q:a", "5", "-metadata", f"title={title}",
             "-metadata", "artist=Star Plan", "-metadata", "license=CC0-1.0", str(target)], check=True,
        )
        print(f"{target.name}: {len(music) / RATE:.2f}s, gain {gain:+.1f} dB, {target.stat().st_size:,} bytes")
    finally:
        temporary.unlink()


def main():
    output = Path(sys.argv[1])
    output.mkdir(parents=True, exist_ok=True)
    encode(output / "match_opening.ogg", opening(), "Harbor Vigil")
    encode(output / "match_wave.ogg", wave_cue(), "First Rank")
    encode(output / "match.ogg", battle_loop(), "March of Constellations")


if __name__ == "__main__":
    main()

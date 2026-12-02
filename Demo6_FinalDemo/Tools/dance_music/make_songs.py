"""
Composes the DANCE REVOLUTION songs (original music, synthesised from scratch) and writes their step
charts from the same note data, so every arrow lands on a real beat or melody note.

  python3 Tools/dance_music/make_songs.py            # all songs
  python3 Tools/dance_music/make_songs.py pixel      # one song

Writes Assets/ViRArcade/Resources/Dance/<id>.wav (mono 32 kHz) and <id>.json (title, BPM, charts).
Lanes: 0 LEFT, 1 DOWN, 2 UP, 3 RIGHT.
"""
import json, os, sys, wave
import numpy as np
from scipy.signal import butter, lfilter

SR = 32000
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "ViRArcade", "Resources", "Dance"))
LEFT, DOWN, UP, RIGHT = 0, 1, 2, 3


def hz(m): return 440.0 * 2 ** ((m - 69) / 12)


def lp(x, f, order=2):
    b, a = butter(order, min(f, SR * 0.45) / (SR / 2), "low"); return lfilter(b, a, x)


def hp(x, f, order=2):
    b, a = butter(order, f / (SR / 2), "high"); return lfilter(b, a, x)


def env(n, a=0.005, d=0.2, s=0.6, r=0.05):
    t = np.arange(n) / SR
    e = np.minimum(1, t / max(a, 1e-4))
    e = np.where(t > a, s + (1 - s) * np.exp(-(t - a) / max(d, 1e-4)), e)
    rel = int(r * SR)
    if rel > 0 and rel < n: e[-rel:] *= np.linspace(1, 0, rel)
    return e


def osc(kind, f, n, detune=0.0, duty=0.5):
    t = np.arange(n) / SR
    ph = (t * f * (1 + detune)) % 1
    if kind == "saw": return 2 * ph - 1
    if kind == "square": return np.where(ph < duty, 1.0, -1.0)
    if kind == "tri": return 4 * np.abs(ph - 0.5) - 1
    return np.sin(2 * np.pi * ph)


class Song:
    def __init__(self, id, title, artist, bpm, bars, color, stars):
        self.id, self.title, self.artist, self.bpm, self.color, self.stars = id, title, artist, bpm, color, stars
        self.beat = 60 / bpm
        self.bar = self.beat * 4
        self.length = bars * self.bar + 2.5
        self.n = int(self.length * SR)
        self.mix = np.zeros(self.n)
        self.rng = np.random.default_rng(abs(hash(id)) % 2**32)
        # musical events for the charts
        self.kicks, self.snares, self.melody, self.accents = [], [], [], []
        self.sections = []  # (start, end, energy 0..2)

    def add(self, sig, t0, gain=1.0):
        i = int(t0 * SR)
        if i >= self.n or i < 0: return
        sig = sig[: self.n - i]
        self.mix[i:i + len(sig)] += sig * gain

    # ---------------------------------------------------------------- drums
    def kick(self, t0, g=1.0, mark=True):
        n = int(0.35 * SR); t = np.arange(n) / SR
        f = 48 + 120 * np.exp(-t * 35)
        s = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 9)
        s += 0.3 * np.exp(-t * 300) * self.rng.standard_normal(n)
        self.add(np.tanh(s * 1.8), t0, 0.85 * g)
        if mark: self.kicks.append(t0)

    def snare(self, t0, g=1.0, mark=True):
        n = int(0.25 * SR); t = np.arange(n) / SR
        noise = hp(self.rng.standard_normal(n), 1500) * np.exp(-t * 18)
        tone = np.sin(2 * np.pi * 190 * t) * np.exp(-t * 30)
        self.add(noise * 0.55 + tone * 0.45, t0, 0.5 * g)
        if mark: self.snares.append(t0)

    def clap(self, t0, g=1.0):
        n = int(0.2 * SR); t = np.arange(n) / SR
        x = hp(self.rng.standard_normal(n), 900)
        e = np.exp(-t * 25) + 0.6 * np.exp(-np.maximum(0, t - 0.012) * 25) * (t > 0.012)
        self.add(x * e, t0, 0.32 * g)

    def hat(self, t0, g=1.0, open_=False):
        n = int((0.22 if open_ else 0.05) * SR); t = np.arange(n) / SR
        x = hp(self.rng.standard_normal(n), 7000)
        self.add(x * np.exp(-t * (14 if open_ else 80)), t0, 0.22 * g)

    def crash(self, t0, g=1.0):
        n = int(1.8 * SR); t = np.arange(n) / SR
        x = hp(self.rng.standard_normal(n), 4000)
        self.add(x * np.exp(-t * 2.4), t0, 0.2 * g)
        self.accents.append(t0)

    def riser(self, t0, length, g=1.0):
        n = int(length * SR); t = np.arange(n) / SR
        x = self.rng.standard_normal(n)
        x = hp(x, 400) * (t / length) ** 2.5
        self.add(x, t0, 0.25 * g)

    # ---------------------------------------------------------------- tonal
    def tone(self, t0, m, length, kind="saw", g=1.0, cutoff=4000, a=0.005, d=0.15, s=0.5, r=0.05, detune=0.0, voices=1, duty=0.5, vib=0.0):
        n = int(length * SR)
        if n <= 0: return
        x = np.zeros(n)
        f = hz(m)
        for v in range(voices):
            dt = (v - (voices - 1) / 2) * detune
            if vib > 0:
                tt = np.arange(n) / SR
                ph = np.cumsum(f * (1 + dt) * (1 + vib * np.sin(2 * np.pi * 5.5 * tt) * np.minimum(1, tt / 0.25))) / SR
                w = 2 * (ph % 1) - 1 if kind == "saw" else np.where(ph % 1 < duty, 1.0, -1.0) if kind == "square" else np.sin(2 * np.pi * ph)
            else:
                w = osc(kind, f, n, dt, duty)
            x += w
        x /= voices
        if cutoff < SR * 0.45: x = lp(x, cutoff)
        self.add(x * env(n, a, d, s, r), t0, g)

    def chord(self, t0, notes, length, **kw):
        for m in notes: self.tone(t0, m, length, **kw)


# ---------------------------------------------------------------- arrangement helpers

def drums_four(s, b0, bars, energy, offbeat_open=False, claps=False, fill=True):
    B = s.beat
    for bar in range(bars):
        t = b0 + bar * s.bar
        for k in range(4):
            s.kick(t + k * B, mark=True)
            if k in (1, 3):
                if claps:
                    s.clap(t + k * B); s.snare(t + k * B, 0.5, mark=False); s.snares.append(t + k * B)
                else:
                    s.snare(t + k * B)
            if energy >= 1:
                s.hat(t + k * B + B / 2, open_=offbeat_open)
                if energy >= 2: s.hat(t + k * B, 0.6)
        if fill and bar == bars - 1 and energy >= 1:
            for k in range(4): s.snare(t + 3 * B + k * B / 4, 0.5 + k * 0.15, mark=False)


def breakbeat(s, b0, bars):
    B = s.beat
    pat_k = [0, 1.5, 2.5]
    pat_s = [1, 3, 3.75]
    for bar in range(bars):
        t = b0 + bar * s.bar
        for p in pat_k: s.kick(t + p * B)
        for p in pat_s: s.snare(t + p * B, 0.9 if p != 3.75 else 0.5, mark=p != 3.75)
        for k in range(8): s.hat(t + k * B / 2, 0.8 if k % 2 else 0.5)


def bassline(s, b0, bars, roots, pattern, kind="saw", cutoff=900, g=0.45, octave_jump=False):
    """pattern: list of (beat_offset, length_beats, semitone)."""
    B = s.beat
    for bar in range(bars):
        r = roots[bar % len(roots)]
        for off, ln, st in pattern:
            m = r + st
            if octave_jump and off % 1 == 0.5: m += 12
            s.tone(b0 + bar * s.bar + off * B, m, ln * B * 0.92, kind=kind, cutoff=cutoff, a=0.003, d=0.12, s=0.55, r=0.02, g=g)


def pads(s, b0, bars, chords, g=0.16, kind="saw", cutoff=2200):
    for bar in range(bars):
        s.chord(b0 + bar * s.bar, chords[bar % len(chords)], s.bar, kind=kind, cutoff=cutoff, a=0.15, d=2, s=0.8, r=0.2, detune=0.006, voices=3, g=g)


def arp(s, b0, bars, chords, step=0.25, g=0.12, kind="square", cutoff=5000, octave=12, pattern=(0, 1, 2, 1)):
    B = s.beat
    for bar in range(bars):
        ch = chords[bar % len(chords)]
        steps = int(4 / step)
        for k in range(steps):
            m = ch[pattern[k % len(pattern)] % len(ch)] + octave
            s.tone(b0 + bar * s.bar + k * step * B, m, step * B * 0.8, kind=kind, cutoff=cutoff, a=0.002, d=0.06, s=0.25, r=0.02, g=g, duty=0.25)


def melody(s, b0, bars, motif, chords_root=None, g=0.2, kind="saw", cutoff=3500, transpose=0, mark=True, vib=0.004, voices=2):
    """motif: list of bars, each a list of (beat_offset, length_beats, midi or None). Repeats over `bars`."""
    B = s.beat
    for bar in range(bars):
        for off, ln, m in motif[bar % len(motif)]:
            if m is None: continue
            t = b0 + bar * s.bar + off * B
            s.tone(t, m + transpose, ln * B * 0.95, kind=kind, cutoff=cutoff, a=0.01, d=0.3, s=0.7, r=0.06, g=g, vib=vib, voices=voices, detune=0.004)
            if mark: s.melody.append((t, m + transpose, ln * B))


# ---------------------------------------------------------------- the songs

def neon_sunrise():
    s = Song("neon_sunrise", "NEON SUNRISE", "ARCADIUM SOUND", 112, 34, "pink", 1)
    Am, F, C, G = [57, 60, 64], [53, 57, 60], [48, 52, 55], [55, 59, 62]
    ch = [Am, F, C, G]; roots = [45, 41, 48, 43]
    motif = [
        [(0, 1, 76), (1, 0.5, 74), (1.5, 0.5, 72), (2, 1.5, 76), (3.5, 0.5, 79)],
        [(0, 1.5, 77), (1.5, 0.5, 76), (2, 1, 72), (3, 1, 69)],
        [(0, 1, 72), (1, 1, 76), (2, 1.5, 79), (3.5, 0.5, 76)],
        [(0, 2, 74), (2, 1, 71), (3, 1, 74)],
    ]
    t = 0
    pads(s, t, 4, ch, g=0.18); s.riser(t + 2 * s.bar, 2 * s.bar); s.sections.append((t, t + 4 * s.bar, 0)); t += 4 * s.bar
    s.crash(t)
    for part, energy in (("A", 1), ("B", 2), ("A", 1), ("B", 2)):
        bars = 8 if part == "A" else 8
        pads(s, t, bars, ch, g=0.14)
        drums_four(s, t, bars, energy)
        bassline(s, t, bars, roots, [(k * 0.5, 0.5, 0) for k in range(8)], octave_jump=True)
        if part == "B": melody(s, t, bars, motif); arp(s, t, bars, ch, g=0.06, kind="saw")
        else: arp(s, t, bars, ch, g=0.09)
        s.sections.append((t, t + bars * s.bar, energy)); t += bars * s.bar
        s.crash(t, 0.8)
    pads(s, t, 2, [[57, 60, 64, 69]], g=0.22); s.kick(t, mark=False)
    return s


def pixel_heart():
    s = Song("pixel_heart", "PIXEL HEART", "ARCADIUM SOUND", 128, 36, "cyan", 2)
    C, Gc, Am, F = [60, 64, 67], [55, 59, 62], [57, 60, 64], [53, 57, 60]
    ch = [C, Gc, Am, F]; roots = [48, 43, 45, 41]
    motif = [
        [(0, 0.5, 79), (0.5, 0.5, 79), (1, 0.5, 76), (1.5, 0.5, 79), (2, 1, 84), (3, 0.5, 83), (3.5, 0.5, 79)],
        [(0, 0.5, 79), (0.5, 0.5, 74), (1, 1, 74), (2, 0.5, 71), (2.5, 0.5, 74), (3, 1, 79)],
        [(0, 0.5, 76), (0.5, 0.5, 76), (1, 0.5, 72), (1.5, 0.5, 76), (2, 1, 81), (3, 0.5, 79), (3.5, 0.5, 76)],
        [(0, 1, 77), (1, 0.5, 76), (1.5, 0.5, 74), (2, 2, 72)],
    ]
    t = 0
    arp(s, t, 4, ch, step=0.25, g=0.12, kind="square", pattern=(0, 1, 2, 3)); s.sections.append((t, t + 4 * s.bar, 0)); t += 4 * s.bar
    s.crash(t)
    for part, energy in (("A", 1), ("B", 2), ("A", 1), ("B", 2)):
        bars = 8
        drums_four(s, t, bars, energy)
        bassline(s, t, bars, roots, [(0, 0.5, 0), (0.5, 0.5, 12), (1, 0.5, 0), (1.5, 0.5, 12), (2, 0.5, 0), (2.5, 0.5, 12), (3, 0.5, 7), (3.5, 0.5, 12)], kind="tri", cutoff=3000, g=0.5)
        arp(s, t, bars, ch, step=0.25, g=0.07, kind="square", pattern=(0, 1, 2, 3))
        melody(s, t, bars, motif, None, g=0.13, kind="square", cutoff=6000, transpose=0 if part == "A" else 0, vib=0.006, voices=1)
        if part == "B": melody(s, t, bars, motif, None, g=0.06, kind="square", cutoff=6000, transpose=12, mark=False, voices=1)
        s.sections.append((t, t + bars * s.bar, energy)); t += bars * s.bar
        s.crash(t, 0.8)
    s.tone(t, 72, 1.5, kind="square", g=0.15); s.tone(t, 84, 1.5, kind="square", g=0.08)
    return s


def starlight_groove():
    s = Song("starlight_groove", "STARLIGHT GROOVE", "ARCADIUM SOUND", 118, 34, "lemon", 2)
    Dm7, G7, Em7, A7 = [62, 65, 69, 72], [59, 62, 65, 67], [64, 67, 71, 74], [61, 64, 67, 69]
    ch = [Dm7, G7, Dm7, G7, Em7, A7, Dm7, A7]; roots = [38, 43, 38, 43, 40, 45, 38, 45]
    motif = [
        [(0.5, 0.5, 74), (1, 0.5, 77), (1.5, 1, 76), (3, 0.5, 74), (3.5, 0.5, 72)],
        [(0, 1, 74), (1.5, 0.5, 71), (2, 0.5, 72), (2.5, 1.5, 74)],
        [(0.5, 0.5, 77), (1, 0.5, 81), (1.5, 1, 79), (3, 0.5, 77), (3.5, 0.5, 76)],
        [(0, 2, 77), (2.5, 0.5, 76), (3, 1, 73)],
    ]
    t = 0
    pads(s, t, 4, ch, g=0.12, kind="saw", cutoff=1600); s.sections.append((t, t + 4 * s.bar, 0))
    bassline(s, t + 2 * s.bar, 2, roots, [(0, 0.5, 0), (0.5, 0.5, 12), (1.5, 0.5, 12), (2, 0.5, 0), (2.5, 0.5, 12), (3.5, 0.5, 10)], kind="saw", cutoff=1400)
    t += 4 * s.bar
    s.crash(t)
    for part, energy in (("A", 1), ("B", 2), ("A", 1), ("B", 2)):
        bars = 8
        drums_four(s, t, bars, energy, offbeat_open=True, claps=True)
        bassline(s, t, bars, roots, [(0, 0.5, 0), (0.5, 0.5, 12), (1.5, 0.5, 12), (2, 0.5, 0), (2.5, 0.5, 12), (3.5, 0.5, 10)], kind="saw", cutoff=1400, g=0.5)
        # funky stabs on the off-beats
        for bar in range(bars):
            for off in (0.5, 1.5, 2.75):
                s.chord(t + bar * s.bar + off * s.beat, ch[bar % len(ch)], s.beat * 0.22, kind="square", cutoff=2800, a=0.002, d=0.06, s=0.2, r=0.02, g=0.05, duty=0.3)
        if part == "B": melody(s, t, bars, motif, None, g=0.17, kind="saw", cutoff=3000)
        else: pads(s, t, bars, ch, g=0.08, cutoff=1400)
        s.sections.append((t, t + bars * s.bar, energy)); t += bars * s.bar
        s.crash(t, 0.8)
    s.chord(t, [62, 65, 69, 72, 76], 2.0, kind="saw", cutoff=2500, a=0.01, d=1, s=0.5, r=0.5, voices=2, detune=0.005, g=0.12)
    return s


def turbo_drift():
    s = Song("turbo_drift", "TURBO DRIFT", "ARCADIUM SOUND", 140, 40, "mint", 3)
    Em, C, D, Bm = [52, 55, 59], [48, 52, 55], [50, 54, 57], [47, 50, 54]
    ch = [Em, C, D, Bm]; roots = [40, 36, 38, 35]
    motif = [
        [(0, 0.5, 76), (0.5, 0.5, 79), (1, 0.5, 83), (1.5, 0.5, 79), (2, 0.5, 76), (2.5, 0.5, 74), (3, 1, 71)],
        [(0, 0.5, 72), (0.5, 0.5, 76), (1, 0.5, 79), (1.5, 0.5, 76), (2, 1, 84), (3, 0.5, 83), (3.5, 0.5, 79)],
        [(0, 0.5, 74), (0.5, 0.5, 78), (1, 0.5, 81), (1.5, 0.5, 78), (2, 0.5, 74), (2.5, 0.5, 78), (3, 1, 86)],
        [(0, 1, 83), (1, 0.5, 81), (1.5, 0.5, 78), (2, 2, 79)],
    ]
    t = 0
    arp(s, t, 4, ch, step=0.25, g=0.1, kind="saw", cutoff=2500, pattern=(0, 2, 1, 2)); s.riser(t + 2 * s.bar, 2 * s.bar)
    s.sections.append((t, t + 4 * s.bar, 0)); t += 4 * s.bar
    s.crash(t)
    for part, energy in (("A", 1), ("B", 2), ("A", 1), ("B", 2)):
        bars = 9 if part == "A" else 9
        if part == "A": breakbeat(s, t, bars)
        else: drums_four(s, t, bars, 2)
        bassline(s, t, bars, roots, [(k * 0.5, 0.5, 0 if k % 4 != 3 else 7) for k in range(8)], kind="saw", cutoff=1100, g=0.48)
        arp(s, t, bars, ch, step=0.25, g=0.07, kind="saw", cutoff=4000, pattern=(0, 2, 1, 2))
        melody(s, t, bars, motif, None, g=0.15, kind="saw", cutoff=4200 if part == "B" else 2600)
        s.sections.append((t, t + bars * s.bar, energy)); t += bars * s.bar
        s.crash(t, 0.8)
    s.kick(t, mark=False); s.chord(t, [52, 59, 64, 71], 2.0, kind="saw", cutoff=2000, a=0.01, d=1, s=0.4, r=0.6, voices=2, detune=0.006, g=0.12)
    return s


SONGS = {"neon": neon_sunrise, "pixel": pixel_heart, "starlight": starlight_groove, "turbo": turbo_drift}


# ---------------------------------------------------------------- charts

def in_section(s, t):
    for a, b, e in s.sections:
        if a <= t < b: return e
    return -1


def make_chart(s, level):
    """level 0 easy, 1 normal, 2 hard. Returns sorted list of (time, lane)."""
    B = s.beat
    start = s.sections[0][1]                      # no arrows during the intro
    end = s.sections[-1][1]
    min_gap = [B * 2 * 0.98, B * 0.98, B * 0.49][level]
    cand = []
    # Beat skeleton
    for t in sorted(set(s.kicks) | set(s.snares)):
        if not (start - 0.01 <= t < end): continue
        beat_idx = round((t - start) / B)
        if level == 0 and beat_idx % 2 != 0: continue
        cand.append((t, "beat", None))
    # Melody notes (normal: chorus only, on beats/half-beats; hard: everything)
    if level >= 1:
        for t, m, ln in s.melody:
            if not (start <= t < end): continue
            if level == 1 and in_section(s, t) < 2: continue
            cand.append((t, "mel", m))
    cand.sort(key=lambda c: c[0])

    notes, last_t, last_lane, last_pitch, same = [], -9.0, -1, None, 0
    rng = np.random.default_rng(len(s.id) * 7 + level)
    for t, kind, m in cand:
        if t - last_t < min_gap - 1e-3: continue
        if kind == "mel" and last_pitch is not None:
            lane = UP if m > last_pitch + 2 else DOWN if m < last_pitch - 2 else (RIGHT if last_lane == LEFT else LEFT)
        else:
            # walk around the pad: left/right on beats, up/down on the backbeat
            beat_idx = round((t - s.sections[0][1]) / B)
            lane = [LEFT, UP, RIGHT, DOWN][beat_idx % 4] if level else [LEFT, RIGHT, UP, DOWN][(beat_idx // 2) % 4]
            if rng.random() < 0.3: lane = [LEFT, DOWN, UP, RIGHT][rng.integers(0, 4)]
        if lane == last_lane:
            same += 1
            if same >= (1 if level == 0 else 2): lane = (lane + 1 + rng.integers(0, 3)) % 4; same = 0
        else: same = 0
        notes.append((round(t, 4), int(lane)))
        if m is not None: last_pitch = m
        last_t, last_lane = t, lane
    # Hard: jumps (left + right together) on every crash
    if level == 2:
        for a in s.accents:
            if start <= a < end:
                notes = [n for n in notes if abs(n[0] - a) > 1e-3]
                notes += [(round(a, 4), LEFT), (round(a, 4), RIGHT)]
        notes.sort()
    return notes


def write(s):
    os.makedirs(OUT, exist_ok=True)
    x = s.mix
    x = hp(x, 30, 1)
    x = np.tanh(x * 1.4) / np.tanh(1.4)
    fade = np.clip((s.length - np.arange(s.n) / SR) / 2.0, 0, 1)
    x *= fade
    x /= np.max(np.abs(x)) * 1.08
    with wave.open(os.path.join(OUT, s.id + ".wav"), "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((x * 32767).astype(np.int16).tobytes())
    data = {"id": s.id, "title": s.title, "artist": s.artist, "bpm": s.bpm, "length": round(s.length, 3),
            "color": s.color, "stars": s.stars, "preview": round(s.sections[2][0], 3)}
    for level, name in enumerate(("easy", "normal", "hard")):
        notes = make_chart(s, level)
        data[name] = {"t": [n[0] for n in notes], "l": [n[1] for n in notes]}
    with open(os.path.join(OUT, s.id + ".json"), "w") as f:
        json.dump(data, f, indent=1)
    print(f"{s.title:18s} {s.bpm} BPM  {s.length:5.1f}s  easy {len(data['easy']['t'])}  normal {len(data['normal']['t'])}  hard {len(data['hard']['t'])}")


if __name__ == "__main__":
    picks = sys.argv[1:] or list(SONGS)
    for k in picks: write(SONGS[k]())

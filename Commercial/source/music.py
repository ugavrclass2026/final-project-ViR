"""30 s synthwave bed for the ViR Arcade ad. 120 BPM, A minor (Am F C G). Writes music.wav (44.1 kHz stereo)."""
import numpy as np, wave, sys

SR = 44100
DUR = float(sys.argv[2]) if len(sys.argv) > 2 else 30.0
BPM = 120
BEAT = 60 / BPM
N = int(SR * DUR)
t_all = np.arange(N) / SR
L = np.zeros(N); R = np.zeros(N)
rng = np.random.default_rng(7)

def add(sig, start, pan=0.0, gain=1.0):
    i = int(start * SR)
    if i >= N: return
    sig = sig[: N - i] * gain
    L[i:i + len(sig)] += sig * (1 - max(0, pan))
    R[i:i + len(sig)] += sig * (1 + min(0, pan))

def env(n, a=0.005, d=0.1, s=0.0, r=0.05, hold=None):
    t = np.arange(n) / SR
    e = np.where(t < a, t / a, np.exp(-(t - a) / max(d, 1e-4)) * (1 - s) + s)
    if hold is not None:
        rel = np.clip((t - hold) / r, 0, 1)
        e = e * (1 - rel)
    return e

def saw(f, n, detune=0.0):
    t = np.arange(n) / SR
    return 2 * ((t * f * (1 + detune)) % 1) - 1

def lowpass(x, cutoff):
    a = np.exp(-2 * np.pi * cutoff / SR)
    y = np.zeros_like(x); prev = 0.0
    # vectorised one-pole via lfilter-like recursion in chunks
    for k in range(len(x)):
        prev = (1 - a) * x[k] + a * prev
        y[k] = prev
    return y

def lp_fast(x, cutoff):
    # cheap: moving average approximating a low-pass (fast enough for long pads)
    w = max(1, int(SR / cutoff / 2))
    k = np.ones(w) / w
    return np.convolve(x, k, mode="same")

def note(n):  # MIDI -> Hz
    return 440 * 2 ** ((n - 69) / 12)

def kick(t0, g=1.0):
    n = int(0.45 * SR); t = np.arange(n) / SR
    f = 45 + 110 * np.exp(-t * 28)
    ph = 2 * np.pi * np.cumsum(f) / SR
    s = np.sin(ph) * np.exp(-t * 7)
    s += 0.25 * np.exp(-t * 200) * rng.standard_normal(n) * 0.3
    add(np.tanh(s * 1.6), t0, gain=0.9 * g)

def snare(t0, g=1.0):
    n = int(0.3 * SR); t = np.arange(n) / SR
    noise = lp_fast(rng.standard_normal(n), 7000) * np.exp(-t * 16)
    tone = np.sin(2 * np.pi * 185 * t) * np.exp(-t * 25)
    s = noise * 0.7 + tone * 0.5
    add(s, t0, pan=0.0, gain=0.42 * g)
    # gated "80s" room
    add(lp_fast(rng.standard_normal(int(0.18 * SR)), 5000) * 0.12, t0 + 0.01, gain=g)

def hat(t0, g=1.0, open_=False):
    n = int((0.25 if open_ else 0.05) * SR); t = np.arange(n) / SR
    x = rng.standard_normal(n)
    x = x - lp_fast(x, 6000)  # high-pass-ish
    add(x * np.exp(-t * (12 if open_ else 70)), t0, pan=0.3, gain=0.16 * g)

def crash(t0, g=1.0):
    n = int(2.2 * SR); t = np.arange(n) / SR
    x = rng.standard_normal(n); x = x - lp_fast(x, 3000)
    add(x * np.exp(-t * 2.2), t0, pan=-0.2, gain=0.22 * g)
    add(x[::-1][:n] * 0 + x * np.exp(-t * 2.4), t0 + 0.003, pan=0.3, gain=0.12 * g)

def riser(t0, length, g=1.0):
    n = int(length * SR); t = np.arange(n) / SR
    x = rng.standard_normal(n)
    out = np.zeros(n); seg = n // 24
    for k in range(24):  # sweep the brightness up
        c = 300 + 9000 * (k / 23) ** 2
        a, b = k * seg, (k + 1) * seg if k < 23 else n
        out[a:b] = lp_fast(x[a:b], c)
    add(out * (t / length) ** 2, t0, gain=0.5 * g)

def impact(t0, g=1.0):
    n = int(1.6 * SR); t = np.arange(n) / SR
    s = np.sin(2 * np.pi * (38 + 60 * np.exp(-t * 6)) * t) * np.exp(-t * 2.5)
    add(np.tanh(s * 2), t0, gain=0.8 * g)
    crash(t0, g)

chords = [  # Am F C G (MIDI), 2 bars each = 4 s ... we use 1 bar each (2 s)
    [57, 60, 64], [53, 57, 60], [48, 52, 55], [55, 59, 62],
]
roots = [45, 41, 48, 43]

def pad(t0, notes, length, g=1.0):
    n = int(length * SR)
    s = np.zeros(n)
    for m in notes:
        for d in (-0.004, 0.0, 0.005):
            s += saw(note(m + 12), n, d)
    s = lp_fast(s, 2200) * env(n, a=0.25, d=10, s=1, r=0.3, hold=length - 0.3)
    add(s / 9, t0, pan=-0.3, gain=0.35 * g)
    add(s / 9, t0 + 0.012, pan=0.3, gain=0.35 * g)

def bass(t0, m, g=1.0):
    n = int(BEAT / 2 * 0.9 * SR)
    s = saw(note(m), n) + 0.5 * np.sin(2 * np.pi * note(m - 12) * np.arange(n) / SR)
    s = lp_fast(s, 900) * env(n, a=0.003, d=0.12, s=0.5, r=0.02, hold=n / SR - 0.02)
    add(s, t0, gain=0.38 * g)

def arp(t0, m, g=1.0):
    n = int(BEAT / 4 * 0.8 * SR)
    s = saw(note(m + 24), n, 0.002) + 0.6 * saw(note(m + 24), n, -0.003)
    s = lp_fast(s, 3500) * env(n, a=0.002, d=0.07, s=0.2, r=0.02, hold=n / SR - 0.02)
    pan = 0.45 * np.sin(t0 * 3)
    add(s, t0, pan=pan, gain=0.12 * g)
    add(s * 0.35, t0 + BEAT * 0.75, pan=-pan, gain=0.12 * g)  # echo

def lead(t0, m, length, g=1.0):
    n = int(length * SR); t = np.arange(n) / SR
    vib = 1 + 0.006 * np.sin(2 * np.pi * 5.5 * t) * np.clip(t / 0.3, 0, 1)
    ph = np.cumsum(note(m) * vib) / SR
    s = 2 * (ph % 1) - 1
    s = lp_fast(s, 3000) * env(n, a=0.02, d=5, s=1, r=0.12, hold=length - 0.12)
    add(s, t0, pan=0.1, gain=0.16 * g)
    add(s * 0.4, t0 + 0.375, pan=-0.4, gain=0.16 * g)

# ---------------------------------------------------------------- arrangement
# 0-2: intro (pad + riser), 2: DROP, groove in 2 s bars, END-4: final hit, END-4..END: outro pad.
# Longer versions (DUR > 30) get a breakdown in the middle (drums drop out, riser, second drop).
END = DUR - 4.0
bars = int((END - 2.0) // 2)
brk = bars // 2 if DUR > 40 else -1          # breakdown: 2 bars without drums, starting here
pad(0.0, chords[0], 2.0, g=0.8)
riser(0.4, 1.6)
impact(2.0)
for bar in range(bars):
    b0 = 2.0 + bar * 2.0
    ch = bar % 4
    pad(b0, chords[ch], 2.0, g=1.3 if brk <= bar < brk + 2 else 1.0)
    breakdown = brk >= 0 and brk <= bar < brk + 2
    if breakdown:
        if bar == brk + 1: riser(b0 + 0.4, 1.6)
        for k in range(8): arp(b0 + k * BEAT / 2, chords[ch][0] + [0, 7, 12, 15][k % 4] - 12, g=0.8)
        continue
    for beat in range(4):
        tb = b0 + beat * BEAT
        kick(tb)
        if beat in (1, 3): snare(tb)
        for h in range(2): hat(tb + h * BEAT / 2, open_=(h == 1 and beat == 3))
        for h in range(2): bass(tb + h * BEAT / 2, roots[ch] + (12 if (beat == 3 and h == 1) else 0))
    if bar >= 2:  # arp joins after the first 4 s
        pattern = [0, 7, 12, 7, 3, 7, 12, 15]
        for k in range(16):
            arp(b0 + k * BEAT / 4, chords[ch][0] + pattern[k % 8] - 12)
    lead_on = bar >= 4 and not (brk >= 0 and bar < brk and bar >= brk - 4 and False)
    if lead_on and (brk < 0 or bar < brk - 2 or bar >= brk + 2):
        hi = 12 if (brk >= 0 and bar >= brk + 6) else 0   # last section: melody an octave up
        mel = {0: [(76, 0, 1.0), (74, 1.0, 0.5), (72, 1.5, 0.5)], 1: [(72, 0, 1.5), (69, 1.5, 0.5)],
               2: [(67, 0, 1.0), (72, 1.0, 1.0)], 3: [(71, 0, 1.0), (74, 1.0, 1.0)]}[ch]
        for m, off, ln in mel: lead(b0 + off, m + hi, ln, g=0.8 if hi else 1.0)
    if bar % 4 == 0 and bar > 0: crash(b0, 0.7)
crash(2.0)
if brk >= 0: impact(2.0 + (brk + 2) * 2.0)    # second drop
if DUR <= 40: impact(12.5, 0.8)               # GOAL! (30 s ad cut)
riser(END - 1.4, 1.4, 0.8)
impact(END)
pad(END, [57, 60, 64, 69], 4.0, g=1.2)
lead(END, 81, 3.5, 0.8)
for k in range(4):           # outro heartbeat kicks
    kick(END + k * BEAT, 0.6 - k * 0.12)

# master: gentle saturation, fade out
mix = np.stack([L, R], 1)
mix = np.tanh(mix * 1.3) / np.tanh(1.3)
fade = np.clip((DUR - t_all) / 1.5, 0, 1)[:, None]
mix *= fade
mix /= np.max(np.abs(mix)) * 1.05
pcm = (mix * 32767).astype(np.int16)
with wave.open(sys.argv[1] if len(sys.argv) > 1 else "music.wav", "wb") as w:
    w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR); w.writeframes(pcm.tobytes())
print("music ok")

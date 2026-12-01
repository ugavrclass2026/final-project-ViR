"""Renders the 30 s ViR Arcade commercial as 1920x1080 @ 30 fps JPEG frames (frames/0000.jpg ...)."""
import os, math, sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageChops
import numpy as np

W, H, FPS, DUR = 1920, 1080, 30, 30.0
OUT = "frames"
os.makedirs(OUT, exist_ok=True)
FUT = "/System/Library/Fonts/Supplemental/Futura.ttc"

def font(size, face):
    return ImageFont.truetype(FUT, size, index=face)

def face_index(name):
    for i in range(8):
        try:
            if name.lower() in " ".join(ImageFont.truetype(FUT, 20, index=i).getname()).lower(): return i
        except OSError: break
    return 0

HEAVY = face_index("Condensed ExtraBold")
MED = face_index("Medium")
BOLD = face_index("Bold")

PINK, CYAN, LEMON, PURPLE, MINT, WHITE = (255, 70, 200), (60, 230, 255), (255, 228, 92), (170, 90, 255), (110, 255, 190), (255, 255, 255)

# ---------------------------------------------------------------- neon text layers (precomputed)

def neon(lines, glow=PINK, y=0.78, align="center", x=0.5, tracking=4):
    """lines: [(text, size, face, color)]. Returns an RGBA layer with a coloured glow behind white-hot text."""
    layer = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    core = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(core)
    heights = []
    for text, size, face, col in lines:
        f = font(size, face)
        heights.append((f, f.getbbox("Ag")[3] - f.getbbox("Ag")[1]))
    total = sum(h for _, h in heights) + 18 * (len(lines) - 1)
    cy = int(H * y - total / 2)
    for (text, size, face, col), (f, h) in zip(lines, heights):
        # manual letter spacing
        widths = [f.getlength(ch) for ch in text]
        tw = sum(widths) + tracking * (len(text) - 1)
        cx = W * x - tw / 2 if align == "center" else W * x
        px = cx
        for ch, wch in zip(text, widths):
            d.text((px, cy - f.getbbox("Ag")[1]), ch, font=f, fill=col + (255,))
            px += wch + tracking
        cy += h + 18
    a = core.split()[3]
    glow_l = Image.new("RGBA", (W, H), glow + (0,))
    for radius, strength in ((28, 1.3), (10, 1.6), (3, 1.2)):
        g = a.filter(ImageFilter.GaussianBlur(radius)).point(lambda v, s=strength: min(255, int(v * s)))
        gl = Image.new("RGBA", (W, H), glow + (0,)); gl.putalpha(g)
        layer = Image.alpha_composite(layer, gl)
    return Image.alpha_composite(layer, core)

def tag(text, col=LEMON, size=40, y=0.9):
    return neon([(text, size, MED, WHITE)], glow=col, y=y, tracking=6)

# ---------------------------------------------------------------- shots

SHOTS = "shots"
_cache = {}
def src(name):
    if name not in _cache:
        _cache[name] = Image.open(f"{SHOTS}/{name}.png").convert("RGB")
    return _cache[name]

def frame_of(name, zoom, cx, cy, shake=(0, 0)):
    im = src(name)
    sw, sh = im.size
    cw = sw / zoom
    ch = cw * 9 / 16
    if ch > sh: ch = sh; cw = ch * 16 / 9
    x0 = min(max(cx * sw - cw / 2 + shake[0], 0), sw - cw)
    y0 = min(max(cy * sh - ch / 2 + shake[1], 0), sh - ch)
    return im.resize((W, H), Image.BILINEAR, box=(x0, y0, x0 + cw, y0 + ch))

def ease(x): return x * x * (3 - 2 * x)
def lerp(a, b, t): return a + (b - a) * t

# Scenes: (start, end, shot, (zoom0, zoom1), (cx0, cy0), (cx1, cy1), text_layer, flags)
S = []
def scene(t0, t1, shot, z, c0, c1, text=None, **kw): S.append(dict(t0=t0, t1=t1, shot=shot, z=z, c0=c0, c1=c1, text=text, **kw))

print("building text layers…", flush=True)
T = {
    "logo": neon([("ViR ARCADE", 230, HEAVY, WHITE), ("THE ARCADE THAT COMES TO YOU", 46, MED, CYAN)], glow=PINK, y=0.5, tracking=10),
    "around": neon([("GAMES HOVER", 130, HEAVY, WHITE), ("ALL AROUND YOU", 130, HEAVY, WHITE)], glow=CYAN, y=0.76),
    "move": neon([("POINT. HOP. GLIDE.", 140, HEAVY, WHITE)], glow=MINT, y=0.8),
    "hockey": neon([("AIR HOCKEY", 170, HEAVY, WHITE)], glow=CYAN, y=0.8, tracking=8),
    "physics": neon([("REAL PHYSICS.", 130, HEAVY, WHITE), ("REAL RUMBLE.", 130, HEAVY, WHITE)], glow=PINK, y=0.78),
    "goal": neon([("GOAL!", 260, HEAVY, WHITE)], glow=LEMON, y=0.62, tracking=12),
    "zorb": neon([("ZAP-A-ZORB", 170, HEAVY, WHITE)], glow=MINT, y=0.8, tracking=8),
    "bonk": neon([("BONK THE ALIENS.", 130, HEAVY, WHITE), ("NOT THE BOMB.", 80, HEAVY, LEMON)], glow=PINK, y=0.8),
    "together": neon([("PLAY TOGETHER", 150, HEAVY, WHITE), ("SAME ROOM. SAME GAME.", 60, MED, CYAN)], glow=PURPLE, y=0.8),
    "you": neon([("BE YOU.", 190, HEAVY, WHITE)], glow=PINK, y=0.8, tracking=10),
    "style": neon([("STYLE YOUR AVATAR", 120, HEAVY, WHITE)], glow=LEMON, y=0.84),
    "dance": neon([("DANCE.", 160, HEAVY, WHITE)], glow=PINK, y=0.82, tracking=10),
    "claw": neon([("WIN PRIZES.", 160, HEAVY, WHITE)], glow=CYAN, y=0.82, tracking=8),
    "intro1": neon([("YOUR ROOM.", 170, HEAVY, WHITE)], glow=CYAN, y=0.42, tracking=10),
    "intro2": neon([("LEVEL UP.", 170, HEAVY, WHITE)], glow=PINK, y=0.6, tracking=10),
    "end_logo": neon([("ViR ARCADE", 250, HEAVY, WHITE)], glow=PINK, y=0.42, tracking=12),
    "end_line": neon([("YOUR ROOM. YOUR ARCADE.", 64, BOLD, WHITE)], glow=CYAN, y=0.6, tracking=8),
    "end_platform": neon([("MIXED REALITY  ·  META QUEST 3  ·  1–2 PLAYERS", 40, MED, WHITE)], glow=PURPLE, y=0.71, tracking=6),
    "end_soon": neon([("COMING SOON", 52, BOLD, LEMON)], glow=LEMON, y=0.82, tracking=14),
}

#      t0    t1    shot                    zoom          start centre   end centre    text
scene(2.0,  5.0,  "09_arcade_aerial",      (1.0, 1.22), (0.5, 0.5),  (0.5, 0.42), "logo", dim=0.45)
scene(5.0,  7.0,  "08_arcade_behind",      (1.15, 1.05), (0.42, 0.5), (0.58, 0.48), "around")
scene(7.0,  9.0,  "62_booth_from_start",   (1.05, 1.2), (0.5, 0.55), (0.62, 0.5),  "move")
scene(9.0,  11.0, "03_track_airhockey",    (1.0, 1.25), (0.5, 0.55), (0.5, 0.5),   "hockey")
scene(11.0, 12.5, "28_airhockey_player_view", (1.05, 1.3), (0.5, 0.55), (0.5, 0.45), "physics")
scene(12.5, 14.0, "31_airhockey_goal",     (1.35, 1.15), (0.5, 0.56), (0.5, 0.58), "goal", shake=1)
scene(14.0, 16.0, "32_zorb_player_view",   (1.0, 1.2), (0.5, 0.5),  (0.5, 0.42),  "zorb")
scene(16.0, 17.5, "33_zorb_closeup",       (1.1, 1.3), (0.45, 0.5), (0.5, 0.45),  "bonk")
scene(17.5, 19.5, "36_zorb_versus",        (1.25, 1.05), (0.5, 0.45), (0.5, 0.5), "together")
scene(19.5, 21.5, "38_booth_with_friend",  (1.0, 1.15), (0.5, 0.4),  (0.5, 0.35), "you")
scene(21.5, 23.0, "57_acc_several",        (1.05, 1.2), (0.45, 0.45), (0.4, 0.4), "style")
scene(23.0, 24.5, "21_dance_environment",  (1.05, 1.25), (0.5, 0.4),  (0.5, 0.5),  "dance")
scene(24.5, 26.0, "25_claw_environment",   (1.0, 1.2), (0.5, 0.6),  (0.5, 0.55),  "claw")

# ---------------------------------------------------------------- finishing layers

yy, xx = np.mgrid[0:H, 0:W]
r = np.sqrt(((xx - W / 2) / (W / 2)) ** 2 + ((yy - H / 2) / (H / 2)) ** 2)
VIGNETTE = np.clip(1.08 - 0.42 * r ** 2.2, 0.35, 1.0)[..., None].astype(np.float32)
SCAN = (1 - 0.06 * ((yy % 3) == 0))[..., None].astype(np.float32)
GRADE = VIGNETTE * SCAN

end_bg = src("09_arcade_aerial").resize((W, H), Image.BILINEAR).filter(ImageFilter.GaussianBlur(18))
end_bg = Image.blend(end_bg, Image.new("RGB", (W, H), (8, 4, 20)), 0.72)

def text_alpha(t, t0, t1, fade_in=0.18, fade_out=0.12):
    a = min(1, (t - t0) / fade_in) if t >= t0 else 0
    if t1 is not None: a = min(a, max(0, (t1 - t) / fade_out))
    return max(0.0, a)

def put(base, layer, alpha, dy=0, scale=1.0):
    if alpha <= 0: return base
    lay = layer
    if scale != 1.0:
        sw, sh = int(W * scale), int(H * scale)
        lay = layer.resize((sw, sh), Image.BILINEAR)
        canvas = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        canvas.paste(lay, ((W - sw) // 2, (H - sh) // 2))
        lay = canvas
    if dy:
        canvas = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        canvas.paste(lay, (0, int(dy)))
        lay = canvas
    if alpha < 1:
        a = lay.split()[3].point(lambda v: int(v * alpha))
        lay = lay.copy(); lay.putalpha(a)
    return Image.alpha_composite(base, lay)

def finish(img_rgb, flash=0.0):
    a = np.asarray(img_rgb, dtype=np.float32) / 255.0
    a = a * GRADE
    if flash > 0: a = a + (1 - a) * flash
    return Image.fromarray(np.clip(a * 255, 0, 255).astype(np.uint8))

total = int(DUR * FPS)
start = int(sys.argv[1]) if len(sys.argv) > 1 else 0
stop = int(sys.argv[2]) if len(sys.argv) > 2 else total
for fi in range(start, stop):
    t = fi / FPS
    flash = 0.0
    if t < 2.0:
        # Cold open on black: two lines snap in on the beat, with a flicker
        base = Image.new("RGBA", (W, H), (6, 3, 14, 255))
        flick = 0.55 if int(t * 30) % 7 == 0 else 1.0
        base = put(base, T["intro1"], text_alpha(t, 0.25, None, 0.06) * flick, scale=1 + 0.04 * max(0, 1 - (t - 0.25) * 6))
        base = put(base, T["intro2"], text_alpha(t, 1.0, None, 0.06) * flick, scale=1 + 0.06 * max(0, 1 - (t - 1.0) * 6))
        if t > 1.85: flash = (t - 1.85) / 0.15 * 0.9
        img = base.convert("RGB")
    elif t >= 26.0:
        # End card
        k = t - 26.0
        bg = end_bg.copy()
        base = bg.convert("RGBA")
        base = put(base, T["end_logo"], text_alpha(t, 26.0, None, 0.25), scale=1.0 + 0.08 * max(0, 1 - k * 2.5))
        base = put(base, T["end_line"], text_alpha(t, 26.6, None, 0.3), dy=max(0, 30 * (1 - (k - 0.6) * 3)))
        base = put(base, T["end_platform"], text_alpha(t, 27.2, None, 0.3))
        base = put(base, T["end_soon"], text_alpha(t, 27.8, None, 0.3) * (0.85 + 0.15 * math.sin(k * 8)))
        img = base.convert("RGB")
        flash = max(0, 0.8 - k / 0.25 * 0.8)
        fade = max(0, (t - 29.0) / 1.0)
        if fade > 0: img = Image.blend(img, Image.new("RGB", (W, H)), fade)
    else:
        sc = next(s for s in S if s["t0"] <= t < s["t1"])
        u = (t - sc["t0"]) / (sc["t1"] - sc["t0"])
        e = ease(u)
        z = lerp(sc["z"][0], sc["z"][1], e)
        cx = lerp(sc["c0"][0], sc["c1"][0], e); cy = lerp(sc["c0"][1], sc["c1"][1], e)
        shake = (0, 0)
        if sc.get("shake"):
            amp = 26 * max(0, 1 - (t - sc["t0"]) / 0.5)
            shake = (amp * math.sin(t * 91), amp * math.cos(t * 77))
        img = frame_of(sc["shot"], z, cx, cy, shake)
        if sc.get("dim"): img = Image.blend(img, Image.new("RGB", (W, H), (8, 4, 20)), sc["dim"] * min(1, (t - sc["t0"]) / 0.6))
        base = img.convert("RGBA")
        dt = t - sc["t0"]
        base = put(base, T[sc["text"]], text_alpha(t, sc["t0"] + 0.08, sc["t1"]), dy=max(0, 40 * (1 - dt / 0.25)),
                   scale=(1 + 0.25 * max(0, 1 - dt / 0.2)) if sc["text"] == "goal" else 1.0)
        img = base.convert("RGB")
        flash = max(0, 0.55 - dt / 0.14 * 0.55)
    finish(img, flash).save(f"{OUT}/{fi:04d}.jpg", quality=90)
    if fi % 60 == 0: print(f"frame {fi}/{total}", flush=True)
print("frames ok")

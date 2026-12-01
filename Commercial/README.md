# ViR Arcade commercial

`ViR_Arcade_Commercial.mp4`: 30 s, 1920x1080, 30 fps, H.264 + AAC.

Rebuild it (no installs needed on a Mac; uses Python + Pillow + NumPy and Swift/AVFoundation):

```bash
cd Commercial/source
mkdir -p shots && cp ../../Demo6_FinalDemo/Builds/Previews/*.png shots/   # from Tools/arcade.sh preview
python3 music.py music.wav            # 120 BPM synthwave soundtrack (add a length: music.py out.wav 60)
python3 render.py                     # frames/0000.jpg … 0899.jpg (shots, neon titles, cuts on the beat)
swift encode.swift frames music.wav ../ViR_Arcade_Commercial.mp4
```

Edit the `scene(...)` list and the text layers `T` in `render.py` to change shots or wording.

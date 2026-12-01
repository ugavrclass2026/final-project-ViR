using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ViR
{
    /// <summary>
    /// A neon photo booth just outside the hover-track, behind where you start. Step inside: a mirror
    /// shows your avatar (and your friend's, if they squeeze in), and a panel on the side wall changes
    /// your look: skin, hair colour, hairstyle, shirt and height; accessories are on the shelf opposite. Changes are saved and sent to
    /// your friend straight away. SNAP! counts down and fires a camera flash.
    ///
    /// The mirror is geometry, not a second camera (cheap on Quest): behind the glass sits a closed dark
    /// box holding a reflected copy of the booth and reflected copies of the avatars, which copy the real
    /// avatars' bones every frame under a parent scaled -1 along the mirror's normal.
    ///
    /// Booth space: the mirror is the plane z = 0, the booth (and you) are on -Z, content faces -Z.
    /// </summary>
    [DefaultExecutionOrder(200)] // after AvatarVRTracking (100) has posed the avatars
    public class Photobooth : MonoBehaviour
    {
        public const float Width = 1.7f, Depth = 1.3f, Height = 2.3f;
        public static readonly Vector3 StandSpot = new Vector3(0, 0, -0.8f);
        const float MirrorW = 1.1f, MirrorH = 1.85f, MirrorBottom = 0.22f;
        const EnvironmentId E = EnvironmentId.Arcade;

        PlayerAvatars avatars;
        Transform reflection;
        readonly List<(Func<AvatarRig> source, AvatarRig image, int version)> images = new List<(Func<AvatarRig>, AvatarRig, int)>();
        readonly List<PokeButton> buttons = new List<PokeButton>();
        readonly Dictionary<string, TextMeshPro> values = new Dictionary<string, TextMeshPro>();
        TextMeshPro countdown;
        GameObject flash;
        AudioSource sfx;
        AudioClip tick, shutter;
        bool snapping;

        /// <summary>Builds the booth at <paramref name="pose"/> (local to <paramref name="parent"/>), its -Z facing the player.</summary>
        public static Photobooth Build(VisualKit kit, Transform parent, Pose pose, PlayerAvatars avatars)
        {
            var root = VisualKit.Group(parent, "Photobooth", pose.position, pose.rotation);
            var booth = root.gameObject.AddComponent<Photobooth>();
            booth.Init(kit, avatars);
            return booth;
        }

        void Init(VisualKit kit, PlayerAvatars a)
        {
            avatars = a;
            BuildShell(kit, transform, mirrored: false);
            BuildMirror(kit);
            BuildSign(kit);
            BuildPanel(kit);
            BuildShelf(kit);
            BuildPrint(kit);

            reflection = VisualKit.Group(transform, "Reflection");
            reflection.localScale = new Vector3(1, 1, -1);
            BuildShell(kit, reflection, mirrored: true);
            if (avatars != null)
            {
                AddImage(kit, () => avatars.Local, "MirrorYou");
                AddImage(kit, () => avatars.Remote, "MirrorFriend");
                avatars.LookChanged += RefreshValues;
                avatars.LookChanged += RefreshShelf;
            }
            RefreshValues();

            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;
            sfx.spatialBlend = 0.7f;
            tick = ProceduralAudio.Chime();
            shutter = ProceduralAudio.Confirm();
        }

        void AddImage(VisualKit kit, Func<AvatarRig> source, string name)
        {
            var img = AvatarRig.Create(kit, reflection, name, tracked: false, E);
            if (img == null) return;
            img.SetVisible(false);
            images.Add((source, img, -1));
        }

        // ---------------------------------------------------------------- build

        /// <summary>Floor, curtains and canopy: built for real and again inside the mirror.</summary>
        static void BuildShell(VisualKit kit, Transform p, bool mirrored)
        {
            float w = Width * 0.5f;
            var floor = VisualKit.Box(p, "BoothFloor", new Vector3(0, 0.006f, -Depth * 0.5f), new Vector3(Width, 0.012f, Depth),
                kit.Surface(Palette.Deep, Color.black, E, 0.4f, Palette.Pink));
            var spot = kit.Ring(p, "StandRing", StandSpot + Vector3.up * 0.016f, 0.26f, Palette.Lemon, E, 0.012f);
            spot.AddComponent<Pulse>().amount = 0.04f;
            if (!mirrored)
            {
                var hint = VisualKit.Text(p, "STAND HERE", StandSpot + new Vector3(0, 0.02f, -0.36f), 0.045f, Palette.Lemon, 0.6f, true, Palette.Warm);
                hint.transform.localRotation = Quaternion.Euler(90, 0, 0);
            }

            var curtain = kit.Glass(Palette.WithAlpha(Palette.Pink, 0.18f), Palette.Pink, E, 0.9f);
            var dark = kit.Surface(Palette.Plum, Color.black, E, 0.6f, Palette.Purple);
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * w;
                VisualKit.Box(p, "Curtain", new Vector3(x, Height * 0.5f, -Depth * 0.5f), new Vector3(0.03f, Height, Depth), curtain);
                VisualKit.Box(p, "Post", new Vector3(x, Height * 0.5f, -Depth), new Vector3(0.08f, Height, 0.08f), dark);
                Color c = s < 0 ? Palette.Pink : Palette.Cyan;
                kit.NeonTube(p, new Vector3(x, 0.03f, -Depth + 0.05f), new Vector3(x, Height - 0.03f, -Depth + 0.05f), c, E, 0.016f, halo: !mirrored);
                for (int k = 1; k <= 3; k++) // curtain pleats
                    kit.NeonTube(p, new Vector3(x - s * 0.02f, 0.25f, -Depth * k / 4f), new Vector3(x - s * 0.02f, Height - 0.15f, -Depth * k / 4f),
                        Palette.WithAlpha(c, 0.6f), E, 0.006f, halo: false);
            }
            VisualKit.Box(p, "Canopy", new Vector3(0, Height + 0.04f, -Depth * 0.5f), new Vector3(Width + 0.1f, 0.08f, Depth + 0.1f), dark);
            kit.NeonTube(p, new Vector3(-w, Height, -Depth), new Vector3(w, Height, -Depth), Palette.Lemon, E, 0.02f, halo: !mirrored);
            var lamp = VisualKit.Primitive(PrimitiveType.Sphere, p, "Lamp", new Vector3(0, Height - 0.06f, -Depth * 0.55f), new Vector3(0.22f, 0.05f, 0.22f), kit.Neon(Palette.White, E, 1.4f));
            if (!mirrored) kit.Halo(lamp.transform.parent, lamp.transform.localPosition, 0.9f, Palette.White, E, 0.35f);
        }

        void BuildMirror(VisualKit kit)
        {
            float w = Width * 0.5f, mw = MirrorW * 0.5f, top = MirrorBottom + MirrorH;
            var wall = kit.Surface(Palette.Plum, Color.black, E, 0.5f, Palette.Purple);
            var back = VisualKit.Group(transform, "MirrorWall");
            // Wall around the mirror opening (hides the reflection box from every angle but through the glass)
            VisualKit.Box(back, "WallLeft", new Vector3(-(w + mw) * 0.5f, Height * 0.5f, 0.02f), new Vector3(w - mw, Height, 0.04f), wall);
            VisualKit.Box(back, "WallRight", new Vector3((w + mw) * 0.5f, Height * 0.5f, 0.02f), new Vector3(w - mw, Height, 0.04f), wall);
            VisualKit.Box(back, "WallTop", new Vector3(0, (top + Height) * 0.5f, 0.02f), new Vector3(MirrorW, Height - top, 0.04f), wall);
            VisualKit.Box(back, "WallBottom", new Vector3(0, MirrorBottom * 0.5f, 0.02f), new Vector3(MirrorW, MirrorBottom, 0.04f), wall);

            // The closed box the reflection lives in
            float d = Depth + 0.15f;
            var inside = kit.Surface(new Color(0.03f, 0.02f, 0.06f), Color.black, E, 0.2f, Palette.Purple);
            VisualKit.Box(back, "BoxBack", new Vector3(0, Height * 0.5f, d + 0.02f), new Vector3(Width + 0.08f, Height + 0.1f, 0.04f), inside);
            VisualKit.Box(back, "BoxLeft", new Vector3(-w - 0.04f, Height * 0.5f, d * 0.5f), new Vector3(0.04f, Height + 0.1f, d), inside);
            VisualKit.Box(back, "BoxRight", new Vector3(w + 0.04f, Height * 0.5f, d * 0.5f), new Vector3(0.04f, Height + 0.1f, d), inside);
            VisualKit.Box(back, "BoxTop", new Vector3(0, Height + 0.1f, d * 0.5f), new Vector3(Width + 0.08f, 0.04f, d), inside);

            // Glass with a faint sheen, and a neon frame with vanity bulbs
            VisualKit.Primitive(PrimitiveType.Quad, back, "MirrorGlass", new Vector3(0, MirrorBottom + MirrorH * 0.5f, -0.002f), new Vector3(MirrorW, MirrorH, 1),
                kit.Glass(Palette.WithAlpha(new Color(0.75f, 0.9f, 1f), 0.06f), Palette.Cyan, E, 0.35f));
            var frameCenter = new Vector3(0, MirrorBottom + MirrorH * 0.5f, -0.01f);
            kit.NeonFrame(back, frameCenter, MirrorW + 0.04f, MirrorH + 0.04f, Palette.Cyan, E, 0.014f);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(back, "VanityBulbs", frameCenter + new Vector3(0, 0, -0.01f)), Vector3.zero,
                MirrorW + 0.16f, MirrorH + 0.16f, Palette.Warm, E, 0.14f);
        }

        void BuildSign(VisualKit kit)
        {
            var sign = VisualKit.Group(transform, "BoothSign", new Vector3(0, Height + 0.55f, -Depth - 0.02f)); // high: seen over the track's cabinets
            VisualKit.Box(sign, "SignPost", new Vector3(0, -0.4f, 0.04f), new Vector3(0.05f, 0.4f, 0.05f), kit.Surface(Palette.Plum, Color.black, E, 0.5f, Palette.Purple));
            sign.gameObject.AddComponent<Bobber>().amplitude = 0.015f;
            VisualKit.Box(sign, "SignBack", new Vector3(0, 0, 0.03f), new Vector3(1.5f, 0.42f, 0.04f), kit.Surface(Palette.Deep, Color.black, E, 0.5f, Palette.Pink));
            VisualKit.Text(sign, "PHOTO BOOTH", new Vector3(0, 0.05f, 0), 0.15f, Palette.White, 1.45f, true, Palette.Pink);
            VisualKit.Text(sign, "make your avatar · strike a pose", new Vector3(0, -0.12f, 0), 0.045f, Palette.Cyan, 1.4f, false);
            ArcadeDecor.MarqueeBulbs(kit, VisualKit.Group(sign, "Bulbs", new Vector3(0, 0, -0.01f)), Vector3.zero, 1.56f, 0.48f, Palette.Lemon, E, 0.09f);

            countdown = VisualKit.Text(transform, "", new Vector3(0, MirrorBottom + MirrorH + 0.06f, -0.06f), 0.1f, Palette.Lemon, 1f, true, Palette.Warm);
            flash = kit.Halo(transform, StandSpot + new Vector3(0, 1.4f, 0.35f), 3.2f, Palette.White, E, 2.5f);
            flash.SetActive(false);
        }

        // ---------------------------------------------------------------- customization panel

        static readonly string[] HairstyleNames = { "CROP", "SWEEP", "CURLS", "BOB", "BUN", "NONE", "LONG", "PONYTAIL", "PIGTAILS" };

        void BuildPanel(VisualKit kit)
        {
            const float pw = 0.62f, ph = 0.86f;
            var pos = new Vector3(-Width * 0.5f + 0.2f, 1.22f, -0.62f);
            var face = pos - (StandSpot + Vector3.up * 1.5f);
            face.y = 0;
            var panel = VisualKit.Group(transform, "LookPanel", pos, Quaternion.LookRotation(face.normalized));
            VisualKit.Box(panel, "Card", new Vector3(0, 0, 0.01f), new Vector3(pw, ph, 0.012f), kit.Glass(Palette.WithAlpha(Palette.Deep, 0.85f), Palette.Pink, E, 0.4f));
            kit.NeonFrame(panel, Vector3.zero, pw, ph, Palette.Pink, E, 0.007f);
            VisualKit.Text(panel, "YOUR LOOK", new Vector3(0, ph * 0.5f - 0.06f, -0.006f), 0.05f, Palette.White, pw * 0.9f, true, Palette.Pink);
            VisualKit.Text(panel, "Your friend sees it too", new Vector3(0, ph * 0.5f - 0.115f, -0.006f), 0.022f, Palette.Cyan, pw * 0.9f, false);

            float y = ph * 0.5f - 0.19f;
            Row(kit, panel, "SKIN", ref y, d => a => a.skin = Cycle(a.skin, d));
            Row(kit, panel, "HAIR", ref y, d => a => a.hair = Cycle(a.hair, d));
            Row(kit, panel, "STYLE", ref y, d => a => a.hairstyle = Cycle(a.hairstyle, d));
            Row(kit, panel, "SHIRT", ref y, d => a => a.shirt = Cycle(a.shirt, d));
            Row(kit, panel, "HEIGHT", ref y, d => a => a.height = Mathf.Clamp(a.height + d * 5, 85, 115));

            y -= 0.02f;
            Button(kit, panel, "SURPRISE\nME", new Vector3(-0.19f, y, 0), Palette.Purple, 0.065f).Pressed += () =>
                avatars?.ChangeLook(a =>
                {
                    a.skin = (AvatarAppearance.Skin)UnityEngine.Random.Range(0, 5);
                    a.hair = (AvatarAppearance.Hair)UnityEngine.Random.Range(0, 5);
                    a.hairstyle = (AvatarAppearance.Hairstyle)UnityEngine.Random.Range(0, Enum.GetValues(typeof(AvatarAppearance.Hairstyle)).Length);
                    a.shirt = (AvatarAppearance.Shirt)UnityEngine.Random.Range(0, 5);
                    a.accessories = 0;
                    foreach (AvatarAppearance.Accessory acc in Enum.GetValues(typeof(AvatarAppearance.Accessory)))
                        if (acc != AvatarAppearance.Accessory.none && UnityEngine.Random.value < 0.3f) a.Wear(acc, true);
                });
            Button(kit, panel, "FIT MY\nHEIGHT", new Vector3(0f, y, 0), Palette.Mint, 0.065f).Pressed += () => avatars?.Recalibrate();
            Button(kit, panel, "SNAP!", new Vector3(0.19f, y, 0), Palette.Lemon, 0.065f).Pressed += () => { if (!snapping) StartCoroutine(Snap()); };
        }

        void Row(VisualKit kit, Transform panel, string name, ref float y, Func<int, Action<AvatarAppearance>> edit)
        {
            var label = VisualKit.Text(panel, name, new Vector3(-0.2f, y, -0.006f), 0.026f, Palette.White, 0.18f, true);
            label.alignment = TextAlignmentOptions.Left;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true; label.fontSizeMax = label.fontSize; label.fontSizeMin = label.fontSize * 0.6f;
            var value = values[name] = VisualKit.Text(panel, "", new Vector3(0.115f, y, -0.006f), 0.026f, Palette.Lemon, 0.16f, true);
            value.textWrappingMode = TextWrappingModes.NoWrap;
            value.enableAutoSizing = true; value.fontSizeMax = value.fontSize; value.fontSizeMin = value.fontSize * 0.6f;
            Button(kit, panel, "<", new Vector3(-0.02f, y, 0), Palette.Cyan, 0.05f).Pressed += () => avatars?.ChangeLook(edit(-1));
            Button(kit, panel, ">", new Vector3(0.25f, y, 0), Palette.Cyan, 0.05f).Pressed += () => avatars?.ChangeLook(edit(+1));
            y -= 0.085f;
        }

        PokeButton Button(VisualKit kit, Transform panel, string text, Vector3 at, Color col, float size)
        {
            var go = VisualKit.Primitive(PrimitiveType.Cylinder, panel, "Btn_" + text.Replace("\n", " "), at + new Vector3(0, 0, -0.012f), new Vector3(size, 0.006f, size),
                kit.Neon(col, E, 0.8f), Quaternion.Euler(90, 0, 0));
            var b = go.AddComponent<PokeButton>();
            b.radius = size * 0.75f;
            bool small = text.Length <= 1;
            b.label = VisualKit.Text(panel, text, at + new Vector3(0, small ? 0.002f : -size * 0.5f - 0.025f, small ? -0.02f : -0.006f),
                small ? 0.03f : 0.018f, small ? Palette.Deep : Palette.White, 0.16f, true);
            buttons.Add(b);
            return b;
        }

        static T Cycle<T>(T value, int dir) where T : Enum
        {
            int n = Enum.GetValues(typeof(T)).Length;
            return (T)Enum.ToObject(typeof(T), ((Convert.ToInt32(value) + dir) % n + n) % n);
        }

        public void RefreshValues()
        {
            var a = avatars?.Local?.appearance;
            if (a == null) return;
            values["SKIN"].text = a.skin.ToString().ToUpperInvariant();
            values["HAIR"].text = a.hair.ToString().ToUpperInvariant();
            values["STYLE"].text = HairstyleNames[Mathf.Clamp((int)a.hairstyle, 0, HairstyleNames.Length - 1)];
            values["SHIRT"].text = a.shirt.ToString().ToUpperInvariant();
            values["HEIGHT"].text = a.height + "%";
        }

        IEnumerator Snap()
        {
            snapping = true;
            for (int i = 3; i >= 1; i--)
            {
                countdown.text = i.ToString();
                sfx.PlayOneShot(tick, 0.5f);
                yield return new WaitForSeconds(0.8f);
            }
            countdown.text = "SAY CHEESE!";
            yield return Capture();
            sfx.PlayOneShot(shutter, 0.8f);
            flash.SetActive(true);
            for (float t = 0; t < 0.35f; t += Time.deltaTime)
            {
                flash.transform.localScale = Vector3.one * Mathf.Lerp(3.2f, 0.5f, t / 0.35f);
                yield return null;
            }
            flash.SetActive(false);
            yield return new WaitForSeconds(1.2f);
            countdown.text = "";
            snapping = false;
        }

        // ---------------------------------------------------------------- photos

        Camera photoCam;
        RenderTexture photoRT;
        Material printMat;
        TextMeshPro printCaption;
        const int PhotoW = 1024, PhotoH = 768;

        /// <summary>Where the last photo is shown: a print on the mirror wall, right of the mirror.</summary>
        void BuildPrint(VisualKit kit)
        {
            float x = (Width * 0.5f + MirrorW * 0.5f) * 0.5f;
            var holder = VisualKit.Group(transform, "PhotoPrint", new Vector3(x, 1.32f, -0.012f));
            VisualKit.Box(holder, "Card", new Vector3(0, -0.01f, 0.004f), new Vector3(0.26f, 0.25f, 0.006f), kit.Surface(Palette.Cream, Color.black, E, 0.2f, Palette.Pink));
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            printMat = new Material(shader) { color = new Color(0.12f, 0.1f, 0.18f) };
            var quad = VisualKit.Primitive(PrimitiveType.Quad, holder, "Photo", Vector3.zero, new Vector3(0.235f, 0.176f, 1f), printMat);
            printCaption = VisualKit.Text(holder, "Press A or X\nto snap a photo", new Vector3(0, -0.11f, -0.002f), 0.014f, Palette.Plum, 0.24f, true);
            VisualKit.Text(holder, "PHOTO", new Vector3(0, 0.14f, -0.002f), 0.022f, Palette.Lemon, 0.24f, true, Palette.Warm);
        }

        /// <summary>
        /// Takes the photo: a camera behind the mirror renders the booth for one frame (your own head is shown
        /// to it just for that frame), the picture goes on the print and is saved as a PNG on the headset.
        /// </summary>
        IEnumerator Capture()
        {
            if (!Application.isPlaying) yield break;
            if (photoCam == null)
            {
                photoRT = new RenderTexture(PhotoW, PhotoH, 24) { name = "BoothPhoto" };
                var go = new GameObject("PhotoCamera");
                go.transform.SetParent(transform, false);
                var pos = new Vector3(0, 1.42f, -0.06f);
                go.transform.localPosition = pos;
                go.transform.localRotation = Quaternion.LookRotation(new Vector3(0, 1.28f, -0.85f) - pos);
                photoCam = go.AddComponent<Camera>();
                photoCam.enabled = false;
                photoCam.targetTexture = photoRT;
                photoCam.fieldOfView = 58f;
                photoCam.nearClipPlane = 0.05f;
                photoCam.farClipPlane = 30f;
                photoCam.clearFlags = CameraClearFlags.SolidColor;
                photoCam.backgroundColor = new Color(0.06f, 0.03f, 0.12f);
                photoCam.stereoTargetEye = StereoTargetEyeMask.None;
            }
            var me = avatars?.Local?.tracking;
            bool hid = me != null && me.hideLocalHead;
            if (me != null) me.hideLocalHead = false;
            photoCam.enabled = true;
            yield return new WaitForEndOfFrame();
            var tex = new Texture2D(PhotoW, PhotoH, TextureFormat.RGB24, false) { name = "Photo" };
            var prev = RenderTexture.active;
            RenderTexture.active = photoRT;
            tex.ReadPixels(new Rect(0, 0, PhotoW, PhotoH), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            photoCam.enabled = false;
            if (me != null) me.hideLocalHead = hid;

            if (printMat.mainTexture is Texture2D old && old.name == "Photo") Destroy(old);
            printMat.mainTexture = tex;
            printMat.color = Color.white;
            try
            {
                string dir = Path.Combine(Application.persistentDataPath, "Photos");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"ViR-Photo-{System.DateTime.Now:yyyyMMdd-HHmmss}.png"), tex.EncodeToPNG());
                printCaption.text = "Saved! Press A or X\nfor another";
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[Photobooth] Couldn't save photo: " + e.Message);
                printCaption.text = "Press A or X\nfor another";
            }
        }

        /// <summary>A / X on a controller (P on a keyboard) while you stand in the booth.</summary>
        void CheckSnapButton()
        {
            if (snapping || !Application.isPlaying) return;
            bool pressed = OVRInput.GetDown(OVRInput.Button.One) || OVRInput.GetDown(OVRInput.Button.Three) ||
                           (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame);
            var cam = Camera.main;
            if (pressed && cam != null && InBooth(cam.transform.position)) StartCoroutine(Snap());
        }

        // ---------------------------------------------------------------- accessory shelf

        class ShelfItem
        {
            public AvatarAppearance.Accessory acc;
            public Transform t;
            public Vector3 homePos;
            public Quaternion homeRot;
            public int heldBy = -1;
            public bool armed;        // has been away from your head since it was picked up (so it doesn't snap straight back on)
            public Renderer glow;
            public TextMeshPro label;
        }

        readonly List<ShelfItem> shelfItems = new List<ShelfItem>();
        readonly bool[] gripWas = new bool[2];
        Material glowOn, glowOff;
        Transform shelf;

        /// <summary>
        /// Every accessory on display on the booth's right wall. Grab one (grip / fist), bring it to your head and
        /// let go to wear it; let go anywhere else and it floats back. Or point the laser at it and pull the trigger.
        /// </summary>
        void BuildShelf(VisualKit kit)
        {
            var pos = new Vector3(Width * 0.5f - 0.17f, 1.02f, -0.6f);
            var face = pos - (StandSpot + Vector3.up * 1.5f);
            face.y = 0;
            shelf = VisualKit.Group(transform, "AccessoryShelf", pos, Quaternion.LookRotation(face.normalized));
            var wood = kit.Surface(Palette.Plum, Color.black, E, 0.6f, Palette.Cyan);
            VisualKit.Box(shelf, "Back", new Vector3(0, 0, 0.06f), new Vector3(0.6f, 0.72f, 0.02f), kit.Glass(Palette.WithAlpha(Palette.Deep, 0.85f), Palette.Cyan, E, 0.4f));
            kit.NeonFrame(shelf, new Vector3(0, 0, 0.05f), 0.6f, 0.72f, Palette.Cyan, E, 0.006f);
            VisualKit.Text(shelf, "ACCESSORIES", new Vector3(0, 0.3f, 0.04f), 0.04f, Palette.White, 0.55f, true, Palette.Cyan);
            VisualKit.Text(shelf, "Grab one, put it on your head. Wear as many as you like!", new Vector3(0, 0.255f, 0.04f), 0.017f, Palette.Cyan, 0.56f, false);
            float[] boardY = { 0.07f, -0.2f };
            foreach (float by in boardY)
            {
                VisualKit.Box(shelf, "Board", new Vector3(0, by, -0.02f), new Vector3(0.58f, 0.018f, 0.16f), wood);
                kit.NeonTube(shelf, new Vector3(-0.29f, by + 0.01f, -0.1f), new Vector3(0.29f, by + 0.01f, -0.1f), Palette.Pink, E, 0.005f, halo: false);
            }
            glowOff = kit.Neon(Palette.Purple, E, 0.35f);
            glowOn = kit.Neon(Palette.Lemon, E, 1.4f);

            var slots = new (AvatarAppearance.Accessory acc, string name, Vector3 at)[]
            {
                (AvatarAppearance.Accessory.headband, "HEADBAND", new Vector3(-0.18f, boardY[0], -0.03f)),
                (AvatarAppearance.Accessory.glasses, "GLASSES", new Vector3(0f, boardY[0], -0.03f)),
                (AvatarAppearance.Accessory.sunglasses, "SHADES", new Vector3(0.18f, boardY[0], -0.03f)),
                (AvatarAppearance.Accessory.bow, "BOW", new Vector3(-0.18f, boardY[1], -0.03f)),
                (AvatarAppearance.Accessory.partyhat, "PARTY HAT", new Vector3(0f, boardY[1], -0.03f)),
            };
            foreach (var slot in slots)
            {
                var glow = VisualKit.Primitive(PrimitiveType.Cylinder, shelf, "Spot", slot.at + new Vector3(0, 0.011f, 0), new Vector3(0.11f, 0.002f, 0.11f), glowOff);
                var label = VisualKit.Text(shelf, slot.name, slot.at + new Vector3(0, -0.02f, -0.085f), 0.016f, Palette.Cream, 0.16f, true);
                var item = DisplayModel(kit, slot.acc);
                item.SetParent(shelf, false);
                item.localPosition = slot.at + new Vector3(0, 0.06f, 0);
                var btn = item.gameObject.AddComponent<PokeButton>(); // laser + trigger wears it
                btn.radius = 0.06f;
                var acc = slot.acc;
                btn.Pressed += () => Toggle(acc);
                shelfItems.Add(new ShelfItem { acc = acc, t = item, homePos = item.localPosition, homeRot = item.localRotation, glow = glow.GetComponent<Renderer>(), label = label });
            }
            var off = Button(kit, shelf, "TAKE OFF", new Vector3(0.18f, boardY[1] + 0.11f, -0.07f), Palette.Pink, 0.06f);
            off.Pressed += () => { avatars?.ChangeLook(a => a.accessories = 0); sfx?.PlayOneShot(tick, 0.5f); RefreshShelf(); };
            RefreshShelf();
        }

        /// <summary>A display copy of an accessory (about 1.3× life size), built from simple shapes.</summary>
        Transform DisplayModel(VisualKit kit, AvatarAppearance.Accessory acc)
        {
            var root = new GameObject("Shelf_" + acc).transform;
            var pink = kit.Surface(new Color(1f, 0.32f, 0.62f), Color.black, E, 0.4f, Palette.White);
            var dark = kit.Surface(new Color(0.08f, 0.06f, 0.1f), Color.black, E, 0.5f, Palette.Cyan);
            var lens = kit.Surface(new Color(0.02f, 0.02f, 0.05f), Color.black, E, 0.8f, Palette.Purple);
            var cyan = kit.Surface(new Color(0.2f, 0.85f, 1f), Color.black, E, 0.4f, Palette.White);
            var lemon = kit.Surface(new Color(1f, 0.92f, 0.4f), Color.black, E, 0.4f, Palette.White);
            switch (acc)
            {
                case AvatarAppearance.Accessory.headband:
                    VisualKit.MeshObject(root, "Band", MeshFactory.Torus(1f, 0.16f, 36, 10), pink, Vector3.zero, Quaternion.Euler(-65, 0, 0), new Vector3(0.06f, 0.06f, 0.07f));
                    break;
                case AvatarAppearance.Accessory.glasses:
                case AvatarAppearance.Accessory.sunglasses:
                    bool shades = acc == AvatarAppearance.Accessory.sunglasses;
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        Vector3 c = new Vector3(sgn * 0.034f, 0, 0);
                        VisualKit.MeshObject(root, "Rim", MeshFactory.Torus(1f, 0.15f, 28, 8), dark, c, Quaternion.Euler(90, 0, 0), new Vector3(shades ? 0.03f : 0.026f, 0.026f, 0.026f));
                        if (shades) VisualKit.Primitive(PrimitiveType.Sphere, root, "Lens", c, new Vector3(0.058f, 0.05f, 0.008f), lens);
                        VisualKit.Box(root, "Arm", new Vector3(sgn * 0.062f, 0.004f, 0.045f), new Vector3(0.005f, 0.005f, 0.09f), dark);
                    }
                    VisualKit.Box(root, "Bridge", new Vector3(0, 0.008f, 0), new Vector3(0.018f, 0.005f, 0.005f), dark);
                    root.localScale = Vector3.one * 1.3f;
                    break;
                case AvatarAppearance.Accessory.bow:
                    VisualKit.Primitive(PrimitiveType.Sphere, root, "LoopL", new Vector3(-0.04f, 0, 0), new Vector3(0.07f, 0.05f, 0.03f), pink, Quaternion.Euler(0, 0, 18));
                    VisualKit.Primitive(PrimitiveType.Sphere, root, "LoopR", new Vector3(0.04f, 0, 0), new Vector3(0.07f, 0.05f, 0.03f), pink, Quaternion.Euler(0, 0, -18));
                    VisualKit.Primitive(PrimitiveType.Sphere, root, "Knot", Vector3.zero, new Vector3(0.026f, 0.03f, 0.034f), pink);
                    root.localScale = Vector3.one * 1.3f;
                    break;
                case AvatarAppearance.Accessory.partyhat:
                    // Stacked rings taper to a point (a solid cone that's lit from every side)
                    for (int i = 0; i < 9; i++)
                    {
                        float t = i / 9f, h = 0.13f;
                        float r = Mathf.Lerp(0.055f, 0.006f, t);
                        VisualKit.Primitive(PrimitiveType.Cylinder, root, "Hat", new Vector3(0, -0.045f + t * h, 0), new Vector3(r * 2f, h / 18f, r * 2f), cyan);
                    }
                    VisualKit.Primitive(PrimitiveType.Sphere, root, "Pom", new Vector3(0, -0.045f + 0.14f, 0), Vector3.one * 0.028f, lemon);
                    break;
            }
            return root;
        }

        bool Worn(AvatarAppearance.Accessory acc) => avatars?.Local?.appearance != null && avatars.Local.appearance.Has(acc);

        void SetWorn(AvatarAppearance.Accessory acc, bool on)
        {
            avatars?.ChangeLook(a => a.Wear(acc, on));
            RefreshShelf();
        }

        void Toggle(AvatarAppearance.Accessory acc)
        {
            bool on = !Worn(acc);
            SetWorn(acc, on);
            sfx?.PlayOneShot(on ? shutter : tick, 0.5f);
        }

        void RefreshShelf()
        {
            foreach (var it in shelfItems)
            {
                bool on = Worn(it.acc);
                it.glow.sharedMaterial = on ? glowOn : glowOff;
                it.label.color = on ? Palette.Lemon : Palette.Cream;
            }
        }

        /// <summary>Roughly where each accessory sits on your head (camera space), to take off the one you reach for.</summary>
        static Vector3 WornSpot(AvatarAppearance.Accessory acc)
        {
            switch (acc)
            {
                case AvatarAppearance.Accessory.glasses:
                case AvatarAppearance.Accessory.sunglasses: return new Vector3(0f, -0.01f, 0.1f);
                case AvatarAppearance.Accessory.headband: return new Vector3(0f, 0.1f, 0.06f);
                case AvatarAppearance.Accessory.bow: return new Vector3(0.08f, 0.12f, 0f);
                case AvatarAppearance.Accessory.partyhat: return new Vector3(0f, 0.2f, 0f);
            }
            return Vector3.zero;
        }

        const float GrabReach = 0.2f, HeadSnap = 0.28f, HeadReach = 0.3f;

        void UpdateShelf()
        {
            var ht = HandTracking.Instance;
            var cam = Camera.main;
            if (ht == null || cam == null || shelfItems.Count == 0) return;
            Vector3 head = cam.transform.position;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                bool grip = s.tracked && (gripWas[h] ? s.GrabStrength > 0.35f : s.GrabStrength > 0.7f);
                Vector3 hand = s.isController ? s.palm : s.pinchPoint;
                ShelfItem held = null;
                foreach (var it in shelfItems) if (it.heldBy == h) held = it;

                if (grip && !gripWas[h] && held == null)
                {
                    // 1. Grab the nearest shelf item in reach: it snaps into your hand
                    float best = GrabReach;
                    foreach (var it in shelfItems)
                    {
                        if (it.heldBy >= 0) continue;
                        float d = Vector3.Distance(hand, it.t.position);
                        if (d < best) { best = d; held = it; }
                    }
                    if (held != null) { held.heldBy = h; held.armed = true; SnapToHand(held, hand); sfx?.PlayOneShot(tick, 0.35f); StartCoroutine(Buzz(h, 0.35f)); }
                    // 2. Or reach to your head: the worn accessory nearest your hand comes off into it
                    else if (Vector3.Distance(hand, head) < HeadReach)
                    {
                        Vector3 local = cam.transform.InverseTransformPoint(hand);
                        float near = float.MaxValue;
                        foreach (var it in shelfItems)
                        {
                            if (!Worn(it.acc) || it.heldBy >= 0) continue;
                            float d = Vector3.Distance(local, WornSpot(it.acc));
                            if (d < near) { near = d; held = it; }
                        }
                        if (held != null)
                        {
                            SetWorn(held.acc, false);
                            held.heldBy = h;
                            held.armed = false;
                            SnapToHand(held, hand);
                            sfx?.PlayOneShot(tick, 0.4f);
                            StartCoroutine(Buzz(h, 0.35f));
                        }
                    }
                }
                else if (held != null)
                {
                    if (!grip) held.heldBy = -1; // let go: it floats back to the shelf
                    else
                    {
                        float d = Vector3.Distance(hand, head);
                        if (d > HeadSnap + 0.08f) held.armed = true;
                        // Close to your head: it snaps on
                        if (held.armed && d < HeadSnap)
                        {
                            SetWorn(held.acc, true);
                            held.heldBy = -1;
                            held.t.localPosition = held.homePos; // back on the shelf (you're wearing it now)
                            held.t.localRotation = held.homeRot;
                            sfx?.PlayOneShot(shutter, 0.6f);
                            StartCoroutine(Buzz(h, 0.7f));
                        }
                    }
                }
                gripWas[h] = grip;
            }

            float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
            foreach (var it in shelfItems)
            {
                if (it.heldBy >= 0)
                {
                    var s = ht.Get((HandSide)it.heldBy);
                    SnapToHand(it, s.isController ? s.palm : s.pinchPoint);
                }
                else
                {
                    it.t.localPosition = Vector3.Lerp(it.t.localPosition, it.homePos, k);
                    it.t.localRotation = Quaternion.Slerp(it.t.localRotation, it.homeRot, k);
                }
            }
        }

        /// <summary>Held items sit right in your hand, facing the way they would on your face.</summary>
        void SnapToHand(ShelfItem it, Vector3 hand)
        {
            var cam = Camera.main;
            it.t.position = hand;
            if (cam != null)
            {
                Vector3 toHead = cam.transform.position - hand; toHead.y = 0;
                if (toHead.sqrMagnitude > 1e-4f) it.t.rotation = Quaternion.LookRotation(-toHead.normalized, Vector3.up);
            }
        }

        IEnumerator Buzz(int hand, float strength)
        {
            var c = hand == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            OVRInput.SetControllerVibration(0.5f, strength, c);
            yield return new WaitForSeconds(0.07f);
            OVRInput.SetControllerVibration(0, 0, c);
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            UpdateShelf();
            CheckSnapButton();
            var ht = HandTracking.Instance;
            if (ht == null) return;
            for (int h = 0; h < 2; h++)
            {
                var s = ht.Get((HandSide)h);
                if (!s.tracked) continue;
                Vector3 tip = s.isController ? s.pinchPoint : s.indexTip;
                foreach (var b in buttons) b.Check(tip);
            }
        }

        void LateUpdate() => SyncReflection();

        /// <summary>Pose the mirror images like the real avatars (also used by editor previews).</summary>
        public void SyncReflection()
        {
            for (int i = 0; i < images.Count; i++)
            {
                var (source, image, version) = images[i];
                var src = source();
                bool show = src != null && src.Visible && InBooth(src.root.transform.position);
                image.SetVisible(show);
                if (!show) continue;
                if (src.AppearanceVersion != version)
                {
                    image.Import(src.Export());
                    images[i] = (source, image, src.AppearanceVersion);
                }
                image.CopyPose(src, transform);
            }
        }

        /// <summary>Only people standing in (or right in front of) the booth are reflected, so nothing pokes out of the mirror box.</summary>
        bool InBooth(Vector3 world)
        {
            var p = transform.InverseTransformPoint(world);
            return p.z < 0f && p.z > -Depth - 0.2f && Mathf.Abs(p.x) < Width * 0.5f - 0.1f;
        }
    }
}

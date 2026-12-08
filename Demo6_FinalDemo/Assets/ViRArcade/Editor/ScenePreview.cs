using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ViR.Editor
{
    /// <summary>
    /// Renders still previews of the arcade from the player's eye, so it can be reviewed without a headset:
    /// the welcome screen, the arcade, each cabinet idle/focused/ready, the confirmation, a transition
    /// mid-dissolve, and both game environments. The world is built by the same code the game runs.
    /// There's no passthrough in the editor, so the real room shows as a dark background.
    /// Needs a graphics device: run batch mode WITHOUT -nographics.
    /// CLI: -executeMethod ViR.Editor.ScenePreview.Capture   → Builds/Previews/*.png
    /// </summary>
    public static class ScenePreview
    {
        public const string OutputDir = "Builds/Previews";
        const int Width = 1600;
        const int Height = 1000;
        static readonly Vector3 Eye = new Vector3(0f, 1.6f, 0f);

        [MenuItem("ViR Arcade/Capture Previews")]
        public static void CaptureFromMenu() => DoCapture();

        public static void Capture() => CliUtil.Run("ScenePreview", DoCapture);

        static Camera cam;
        static ArcadeManager arcade;
        static int index;

        static bool DoCapture()
        {
            ShaderUtil.allowAsyncCompilation = false;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (Directory.Exists(OutputDir)) foreach (var f in Directory.GetFiles(OutputDir, "??_*.png")) File.Delete(f); // only our numbered shots (keep prizes.png)
            index = 0;

            cam = MakeCamera(Eye, Quaternion.identity);
            arcade = new GameObject("Arcade").AddComponent<ArcadeManager>();
            ProjectSetup.AssignShaders(arcade);
            arcade.BuildWorld(cam);
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);
            var env = arcade.Environments;
            var ui = arcade.UI;

            // 1. The start menu (its own place), then the arcade without UI
            arcade.PreviewTitle(true);
            Place(Eye, Eye + new Vector3(0, 0.12f, 1f), 90f);
            Shot("title_menu");
            Place(Eye + new Vector3(0, -0.2f, -1.2f), Eye + new Vector3(0, 0.9f, 6f), 80f);
            Shot("title_wide");
            Place(Eye, Eye + new Vector3(0, -0.3f, 1f), 70f);
            Shot("title_panel");
            arcade.PreviewTitle(false);
            Place(Eye, Eye + Vector3.forward, 70f);
            // The balance-board step of the start menu: the question, then connected, and someone else has the board
            ShowPanels(() => ui.ShowBoardQuestion());
            Shot("board_question");
            HidePanels();
            ShowPanels(() => ui.ShowBoardConnecting("Connected: board 1 (Wi-Fi).", true, false));
            Shot("board_connected");
            HidePanels();
            ShowPanels(() => ui.ShowBoardConnecting("Someone else is using the board. You need another Wii board to connect.", false, true));
            Shot("board_busy");
            HidePanels();
            var settings = Object.FindAnyObjectByType<SettingsMenu>();
            if (settings != null)
            {
                ShowPanels(() => settings.Open());
                // It floats at arm's length; step back so the whole panel is in frame.
                Place(Eye + new Vector3(0, 0.05f, -0.45f), Eye + new Vector3(0, -0.3f, 0.5f), 70f);
                Shot("settings");
                Place(Eye, Eye + Vector3.forward, 70f);
                HidePanels();
            }
            var track = arcade.Track;

            // Standing on each game's play spot in turn
            for (int i = 0; i < arcade.Machines.Count; i++)
            {
                arcade.PreviewBay(i);
                Place(Eye, Eye + new Vector3(-0.05f, -0.35f, 1f), 76f);
                Shot($"track_{arcade.Machines[i].config.id}");
            }
            arcade.PreviewBay(0);
            Place(Eye + new Vector3(0, 0.1f, -0.2f), Eye + new Vector3(-0.35f, -0.45f, 0.6f), 60f);
            Shot("track_console");
            // Turn around at the first game: the rest of the arcade spread around the track
            Place(Eye, Eye + new Vector3(0.3f, -0.25f, -1f), 90f);
            Shot("arcade_behind");
            // Wide views of the whole hall
            Vector3 c = track.Center; // at the first game's spot the world lines up with the scene
            Place(c + new Vector3(0, 7.5f, -9.5f), c + Vector3.up * 0.2f, 70f);
            Shot("arcade_aerial");
            Place(c + new Vector3(4.2f, 1.7f, -2.6f), c + new Vector3(-1f, 0.6f, 2.5f), 80f);
            Shot("arcade_side");
            // VIEW FROM ABOVE: standing on the glass platform, looking down at the arcade's middle
            arcade.PreviewBay(0);
            Place(Eye, Eye + Vector3.forward, 70f);
            arcade.PreviewSpectate(true);
            Place(Eye, Eye + Quaternion.Euler(SpectatorView.Pitch, 0, 0) * Vector3.forward, 90f);
            Shot("spectate_view");
            Place(Eye, Eye + Quaternion.Euler(60f, 0, 0) * Vector3.forward, 90f);
            Shot("spectate_platform");
            arcade.PreviewSpectate(false);
            arcade.PreviewBay(0);
            // Mid-hop with the comfort fade
            var vignette = Object.FindAnyObjectByType<Vignette>(FindObjectsInactive.Include);
            if (vignette != null)
            {
                arcade.PreviewBay(0);
                Place(Eye, Eye + new Vector3(0, -0.2f, 1f), 90f);
                vignette.Follow(cam.transform);
                vignette.PreviewAmount(1f);
                Shot("comfort_fade");
                vignette.PreviewAmount(0f);
            }

            foreach (var m in arcade.Machines)
            {
                string id = m.config.id;
                arcade.PreviewBay(IndexOf(arcade, m));
                var root = m.transform;

                // Mid-transition dissolve, then the game environment, from your play spot
                Place(Eye, Eye + new Vector3(0, -0.3f, 1f), 74f);
                env.SetBlend(EnvironmentId.Arcade, m.config.environment, 0.5f);
                Shot($"{id}_transition");
                env.SetImmediate(m.config.environment);
                foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);
                Shot($"{id}_environment");
                Place(Eye + new Vector3(1.6f, 0.6f, -1.6f), Eye + new Vector3(0, -0.6f, 1.6f), 76f);
                Shot($"{id}_environment_wide");

                Place(Eye, Eye + new Vector3(0, -0.2f, 1f), 70f);
                ShowPanels(() => ui.ShowReturnConfirm());
                Shot($"{id}_return_prompt");
                HidePanels();
                env.SetImmediate(EnvironmentId.Arcade);
            }

            AirHockeyShots(env);
            ZorbShots(env);
            DanceShots(env);
            ClawShots(env);
            BlasterShots(env);
            TowerShots(env);
            NewGameShots(env);
            SkeeBallShots(env);
            HoopShots(env);
            PhotoboothShots(env);

            Object.DestroyImmediate(arcade.gameObject);
            Object.DestroyImmediate(cam.gameObject);
            return true;
        }

        static int IndexOf(ArcadeManager a, ArcadeMachineInteraction m)
        {
            for (int i = 0; i < a.Machines.Count; i++) if (a.Machines[i] == m) return i;
            return 0;
        }

        /// <summary>The photo booth: you and a friend in front of the mirror, the look panel, and the booth from outside.</summary>
        static void PhotoboothShots(EnvironmentManager env)
        {
            var booth = arcade.Booth;
            var avatars = arcade.Avatars;
            if (booth == null || avatars == null || avatars.Local == null) return;
            env.SetImmediate(EnvironmentId.Arcade);
            var b = booth.transform;
            Vector3 W(float x, float y, float z) => b.TransformPoint(new Vector3(x, y, z));

            var you = avatars.Local;
            you.SetVisible(true);
            you.appearance.shirt = AvatarAppearance.Shirt.Coral;
            you.appearance.hairstyle = AvatarAppearance.Hairstyle.curls;
            you.appearance.hair = AvatarAppearance.Hair.Auburn;
            you.ApplyAppearance();
            you.root.transform.SetPositionAndRotation(W(-0.18f, 0, -0.8f), b.rotation * Quaternion.Euler(0, 12, 0));
            booth.SyncReflection();
            booth.RefreshValues();

            Place(W(0.45f, 1.7f, -1.75f), W(-0.05f, 1.15f, 0f), 62f);
            Shot("booth_mirror");

            if (avatars.Remote != null)
            {
                var friend = avatars.Remote;
                friend.appearance.skin = AvatarAppearance.Skin.Brown;
                friend.appearance.shirt = AvatarAppearance.Shirt.Blue;
                friend.appearance.hairstyle = AvatarAppearance.Hairstyle.bun;
                friend.appearance.hair = AvatarAppearance.Hair.Espresso;
                friend.ApplyAppearance();
                friend.SetVisible(true);
                friend.root.transform.SetPositionAndRotation(W(0.32f, 0, -0.75f), b.rotation * Quaternion.Euler(0, -15, 0));
                booth.SyncReflection();
                Place(W(0.05f, 1.75f, -2.1f), W(0.05f, 1.1f, 0f), 62f);
                Shot("booth_with_friend");
                friend.SetVisible(false);
                booth.SyncReflection();
            }

            // Face close-up, from between you and the mirror
            Transform headBone = null;
            foreach (var t in you.bones) if (t.name == "VR_Head") headBone = t;
            if (headBone != null)
            {
                Vector3 face = headBone.position;
                Vector3 front = you.root.transform.forward;
                Place(face + front * 0.75f + Vector3.up * 0.05f, face, 45f);
                Shot("avatar_face");
                // Every hairstyle, three-quarter view
                var keepStyle = you.appearance.hairstyle;
                Vector3 side = you.root.transform.right;
                foreach (AvatarAppearance.Hairstyle style in System.Enum.GetValues(typeof(AvatarAppearance.Hairstyle)))
                {
                    you.appearance.hairstyle = style;
                    you.ApplyAppearance();
                    Place(face + front * 0.7f + side * 0.45f + Vector3.up * 0.12f, face + Vector3.up * 0.03f, 48f);
                    Shot("hair_" + style);
                    if (style >= AvatarAppearance.Hairstyle.@long)
                    {
                        Place(face - front * 0.85f + side * 0.35f + Vector3.up * 0.05f, face + Vector3.down * 0.12f, 52f);
                        Shot("hair_" + style + "_back");
                    }
                }
                you.appearance.hairstyle = keepStyle;
                you.ApplyAppearance();
                // Every accessory
                foreach (AvatarAppearance.Accessory acc in System.Enum.GetValues(typeof(AvatarAppearance.Accessory)))
                {
                    if (acc == AvatarAppearance.Accessory.none) continue;
                    you.appearance.accessories = 0;
                    you.appearance.Wear(acc, true);
                    you.ApplyAppearance();
                    Place(face + front * 0.75f + side * 0.4f + Vector3.up * 0.14f, face + Vector3.up * 0.05f, 50f);
                    Shot("acc_" + acc);
                }
                // Several at once
                you.appearance.accessories = 0;
                you.appearance.Wear(AvatarAppearance.Accessory.glasses, true);
                you.appearance.Wear(AvatarAppearance.Accessory.partyhat, true);
                you.appearance.Wear(AvatarAppearance.Accessory.bow, true);
                you.ApplyAppearance();
                Place(face + front * 0.75f + side * 0.4f + Vector3.up * 0.14f, face + Vector3.up * 0.05f, 50f);
                Shot("acc_several");
                you.appearance.accessories = 0;
                you.ApplyAppearance();
                // Full body: standing in the booth, turned to face out
                var keep = (you.root.transform.position, you.root.transform.rotation);
                you.root.transform.SetPositionAndRotation(W(0, 0, -0.75f), b.rotation * Quaternion.Euler(0, 180, 0));
                booth.SyncReflection();
                Place(W(0, 1.15f, -3.3f), W(0, 0.95f, -0.75f), 50f);
                Shot("avatar_full");
                you.root.transform.SetPositionAndRotation(keep.Item1, keep.Item2);
                booth.SyncReflection();
            }

            var panel = b.Find("LookPanel");
            you.SetVisible(false);
            Place(W(0, 1.55f, -0.85f), panel.position, 60f);
            Shot("booth_look_panel");
            var shelfT = b.Find("AccessoryShelf");
            if (shelfT != null) { Place(W(0, 1.55f, -0.85f), shelfT.position, 58f); Shot("booth_shelf"); }
            you.SetVisible(true);

            Place(W(1.9f, 1.9f, -3.4f), W(0, 1.1f, -0.5f), 68f);
            Shot("booth_outside");
            Place(Eye + Vector3.up * 0.1f, W(0, 1.2f, -0.6f), 76f);
            Shot("booth_from_start");
        }

        /// <summary>A frozen moment of a ZAP-A-ZORB round: every creature type up, the mallet mid-bonk.</summary>
        static void ZorbShots(EnvironmentManager env)
        {
            Zorb.ZorbTableView view = null;
            foreach (var v in Object.FindObjectsByType<Zorb.ZorbTableView>(FindObjectsInactive.Include))
                if (v.scoreText != null && v.name == "Saucer") view = v;
            if (view == null) return;
            env.SetImmediate(EnvironmentId.ZapAZorb);
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);

            view.ShowCreature(0, Zorb.CreatureKind.Golden, 1f, 0f, 0.3f, true);
            view.ShowCreature(1, Zorb.CreatureKind.Zorb, 1f, 1f, 0f, true);   // being bonked
            view.ShowCreature(2, Zorb.CreatureKind.Bomb, 1f, 0f, 0.1f, true);
            view.ShowCreature(3, Zorb.CreatureKind.Zip, 0.8f, 0f, 0.2f, true);
            view.ShowCreature(5, Zorb.CreatureKind.Bubble, 1f, 0f, 0.4f, true);
            view.ShowCreature(6, Zorb.CreatureKind.Zorb, 1f, 0f, 0.7f, true);
            view.portalRings[1].sharedMaterial = view.portalFlash;
            view.scoreText.text = "4,250";
            view.timeText.text = "23";
            view.comboText.text = "x3 COMBO";
            view.boardText.text = "";
            view.startButton.Show(false);

            // Mallet mid-swing, head just landing on portal 1's Zorb
            var p1 = view.slots[1].position;
            Vector3 away = -view.transform.forward;
            Vector3 head = p1 + view.transform.up * 0.06f;
            view.mallet.rotation = Quaternion.LookRotation(-view.transform.up + away * 0.2f, away - view.transform.up * 0.3f + view.transform.right * 0.4f);
            view.mallet.position = head - view.mallet.up * view.headOffset;
            view.popups[0].gameObject.SetActive(true);
            view.popups[0].text = "+300\n<size=70%>x3 COMBO</size>";
            view.popups[0].transform.position = p1 + view.transform.up * 0.2f;
            view.goo.transform.position = p1 + view.transform.up * 0.07f;
            view.goo.Emit(24);
            view.goo.Simulate(0.12f, true, false);

            Vector3 eye = view.ToWorld(new Vector3(0, 0.78f, -0.7f));
            Place(eye, view.ToWorld(new Vector3(0, 0.05f, 0.05f)), 70f);
            Shot("zorb_player_view");

            Place(view.ToWorld(new Vector3(0.35f, 0.25f, -0.5f)), view.ToWorld(new Vector3(-0.02f, 0.05f, 0.08f)), 52f);
            Shot("zorb_closeup");

            Place(view.ToWorld(new Vector3(1.8f, 1.0f, -1.6f)), view.ToWorld(new Vector3(-0.3f, 0.2f, 0.6f)), 72f);
            Shot("zorb_arena_wide");

            Place(view.ToWorld(new Vector3(0, 0.9f, -1.3f)), view.ToWorld(new Vector3(0, 0.45f, 0.4f)), 72f);
            view.boardText.text = "NEW HIGH SCORE!  Accuracy 87% · best combo 9\n<size=80%>1. 6,900   2. 4,250   3. 3,100</size>";
            view.scoreText.text = "6,900";
            view.timeText.text = "0";
            view.comboText.text = "";
            Shot("zorb_round_over");

            // Versus: the friend's saucer next to yours, mirrored live
            Zorb.ZorbTableView rival = null;
            foreach (var v in Object.FindObjectsByType<Zorb.ZorbTableView>(FindObjectsInactive.Include))
                if (v.scoreText != null && v.name == "RivalSaucer") rival = v;
            if (rival != null)
            {
                rival.gameObject.SetActive(true);
                foreach (var ps in rival.GetComponentsInChildren<ParticleSystem>(true)) ps.Simulate(1f, true, true);
                rival.ShowCreature(2, Zorb.CreatureKind.Zorb, 1f, 0f, 0.2f, true);
                rival.ShowCreature(4, Zorb.CreatureKind.Bubble, 1f, 0f, 0.5f, true);
                rival.ShowCreature(6, Zorb.CreatureKind.Bomb, 0.9f, 0f, 0.1f, true);
                rival.scoreText.text = "3,900";
                rival.timeText.text = "23";
                rival.boardText.text = "YOUR FRIEND";
                rival.startButton.Show(false);
                view.boardText.text = "VERSUS";
                view.scoreText.text = "4,250";
                view.timeText.text = "23";
                Vector3 mid = (view.transform.position + rival.transform.position) * 0.5f;
                Place(mid + view.transform.forward * 2.1f + Vector3.up * 1.7f, mid + Vector3.up * 0.9f, 70f);
                Shot("zorb_versus");
                rival.gameObject.SetActive(false);
            }
        }

        /// <summary>A frozen moment of an air hockey match, from the player's eye, the side, and close up.</summary>
        static void SkeeBallShots(EnvironmentManager env)
        {
            var skee = Object.FindAnyObjectByType<Mini.SkeeBall>(FindObjectsInactive.Include);
            if (skee == null) return;
            env.SetImmediate(EnvironmentId.Arcade);
            var m = skee.transform;
            skee.PreviewBallsInTrough();
            skee.PreviewExit(true);
            Place(m.TransformPoint(new Vector3(0, 1.62f, 0.75f)), m.TransformPoint(new Vector3(0, 0.75f, -2.0f)), 70f);
            Shot("skeeball_player_view");
            Place(m.TransformPoint(new Vector3(2.2f, 1.9f, 0.6f)), m.TransformPoint(new Vector3(0, 1.0f, -1.2f)), 62f);
            Shot("skeeball_side");
            Place(m.TransformPoint(new Vector3(0, 1.1f, -1.3f)), m.TransformPoint(new Vector3(0, 0.95f, -2.55f)), 60f);
            Shot("skeeball_board");
            Place(m.TransformPoint(new Vector3(-0.2f, 1.45f, 0.95f)), m.TransformPoint(new Vector3(0.4f, 0.8f, -0.2f)), 60f);
            Shot("skeeball_ball_return");
            Place(m.TransformPoint(new Vector3(0.1f, 1.55f, 1.0f)), m.TransformPoint(new Vector3(-0.5f, 0.8f, 0.2f)), 60f);
            Shot("skeeball_exit");
            skee.PreviewExit(false);
        }

        static void DanceShots(EnvironmentManager env)
        {
            var dance = Object.FindAnyObjectByType<Dance.DanceGame>(FindObjectsInactive.Include);
            if (dance == null) return;
            env.SetImmediate(EnvironmentId.Dance);
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);
            var pad = dance.Pad;
            Vector3 eye = pad.TransformPoint(new Vector3(0, 1.6f, 0));
            dance.PreviewSelect(1.6f);
            Place(pad.TransformPoint(new Vector3(0, 1.6f, 0.1f)), pad.TransformPoint(new Vector3(0, 1.1f, -0.85f)), 70f);
            Shot("dance_song_select");
            dance.PreviewPlay(1.6f);
            Place(pad.TransformPoint(new Vector3(Dance.DanceGame.PadX, 1.6f, 0f)), pad.TransformPoint(new Vector3(0, 1.6f, -2.2f)), 85f);
            Shot("dance_playing");
            Place(pad.TransformPoint(new Vector3(0, 1.75f, 1.6f)), pad.TransformPoint(new Vector3(0, 1.2f, -1.2f)), 80f);
            Shot("dance_playing_wide");
            env.SetImmediate(EnvironmentId.Arcade);
        }

        static void BlasterShots(EnvironmentManager env)
        {
            var gallery = Object.FindAnyObjectByType<Mini.TargetBlaster>(FindObjectsInactive.Include);
            if (gallery == null) return;
            env.SetImmediate(EnvironmentId.Arcade);
            gallery.PreviewPlaying();
            var m = gallery.transform;
            Place(m.TransformPoint(new Vector3(0, 1.6f, 0.75f)), m.TransformPoint(new Vector3(0, 1.4f, -1.5f)), 80f);
            Shot("blaster_player_view");
            Place(m.TransformPoint(new Vector3(2.0f, 2.0f, 1.8f)), m.TransformPoint(new Vector3(0, 1.3f, -1.0f)), 70f);
            Shot("blaster_gallery");
        }

        /// <summary>The eight new booths: mid-game, from where you stand and from the side.</summary>
        static void NewGameShots(EnvironmentManager env)
        {
            env.SetImmediate(EnvironmentId.Arcade);
            void Two<T>(string name, System.Action<T> setup, Vector3 eye, Vector3 look, Vector3 wideEye, Vector3 wideLook, float fov = 80f) where T : Component
            {
                var g = Object.FindAnyObjectByType<T>(FindObjectsInactive.Include);
                if (g == null) return;
                setup(g);
                foreach (var ps in g.GetComponentsInChildren<ParticleSystem>(true)) ps.Simulate(3f, true, true);
                var m = g.transform;
                Place(m.TransformPoint(eye), m.TransformPoint(look), fov);
                Shot(name + "_player_view");
                Place(m.TransformPoint(wideEye), m.TransformPoint(wideLook), 70f);
                Shot(name + "_wide");
            }
            Two<Mini.NeonPinball>("pinball", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 0.95f, -0.2f), new Vector3(1.6f, 2.0f, 1.6f), new Vector3(0, 1.0f, -0.1f), 75f);
            Two<Mini.JumpRope>("jumprope", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 1.0f, -1.2f), new Vector3(2.4f, 2.2f, 3.2f), new Vector3(0, 0.8f, 0.4f));
            Two<Mini.SplashRace>("splash", g => g.PreviewPlaying(), new Vector3(-0.5f, 1.6f, 0.75f), new Vector3(-0.4f, 1.3f, -1.4f), new Vector3(2.2f, 2.1f, 2.0f), new Vector3(0, 1.1f, -0.6f));
            Two<Mini.HammerTower>("hammer", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 1.5f, -0.45f), new Vector3(1.9f, 1.9f, 2.4f), new Vector3(0, 1.5f, -0.4f));
            Two<Mini.NeonJam>("jam_select", g => g.PreviewSelect(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 1.2f, -0.4f), new Vector3(1.9f, 2.0f, 2.4f), new Vector3(0, 1.3f, -0.4f));
            Two<Mini.NeonJam>("jam", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 1.4f, -1.0f), new Vector3(1.9f, 2.0f, 2.4f), new Vector3(0, 1.1f, -0.3f));
            {
                // Close-ups of the drums and the keys while notes come down to them
                var jam = Object.FindAnyObjectByType<Mini.NeonJam>(FindObjectsInactive.Include);
                if (jam != null)
                {
                    jam.PreviewPlaying();
                    var m = jam.transform;
                    Vector3 d = jam.DrumsCentre, k = jam.KeysCentre, fwd = -m.forward;   // toward the screen
                    Place(d - fwd * 0.55f + Vector3.up * 0.6f, d + fwd * 0.35f, 70f);
                    Shot("jam_drums_closeup");
                    Vector3 outD = Vector3.Project(d - m.position, m.right).normalized, outK = Vector3.Project(k - m.position, m.right).normalized;
                    Place(d - fwd * 0.2f + outD * 0.9f + Vector3.up * 0.45f, d + fwd * 0.2f, 70f);
                    Shot("jam_drums_side");
                    Place(k - fwd * 0.55f + Vector3.up * 0.6f, k + fwd * 0.35f, 70f);
                    Shot("jam_keys_closeup");
                    Place(k - fwd * 0.2f + outK * 0.9f + Vector3.up * 0.45f, k + fwd * 0.2f, 70f);
                    Shot("jam_keys_side");
                }
            }
            Two<Mini.RingFling>("ringfling", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 0.9f, -1.2f), new Vector3(1.9f, 1.9f, 1.4f), new Vector3(0, 0.9f, -1.1f));
            Two<Mini.AxeThrow>("axethrow", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 1.15f, -1.9f), new Vector3(2.0f, 2.3f, 1.8f), new Vector3(0, 1.2f, -0.8f));
            Two<Mini.BoardSurfer>("surfer", g => g.PreviewPlaying(), new Vector3(0, 1.6f, 0.75f), new Vector3(0, 0.9f, -1.0f), new Vector3(1.6f, 1.8f, 0.9f), new Vector3(0, 0.9f, -1.2f));
            Two<Mini.BossForge>("bossforge", g => g.PreviewPlaying(), new Vector3(-0.72f, 1.6f, 0.8f), new Vector3(-0.3f, 1.0f, -1.2f), new Vector3(2.4f, 2.2f, 2.2f), new Vector3(0, 1.2f, -1.0f));
            Two<Mini.BossForge>("bossforge_console", g => g.PreviewBuilding(), new Vector3(-0.72f, 1.6f, 0.75f), new Vector3(-0.72f, 1.05f, 0.1f), new Vector3(0, 1.7f, 1.3f), new Vector3(0, 1.1f, 0.1f), 60f);
            Two<Mini.DJBattle>("djbattle", g => g.PreviewPlaying(), new Vector3(-0.62f, 1.6f, 0.85f), new Vector3(-0.62f, 1.2f, -0.2f), new Vector3(2.3f, 2.2f, 2.0f), new Vector3(0, 1.1f, -0.8f));
        }

        static void TowerShots(EnvironmentManager env)
        {
            var tower = Object.FindAnyObjectByType<Tower.TowerGame>(FindObjectsInactive.Include);
            if (tower == null) return;
            env.SetImmediate(EnvironmentId.Arcade);
            tower.PreviewPlaying();
            var m = tower.transform;
            Place(m.TransformPoint(new Vector3(0, 1.62f, 0.78f)), m.TransformPoint(new Vector3(0, 1.2f, -0.12f)), 78f);
            Shot("tower_player_view");
            Place(m.TransformPoint(new Vector3(0.05f, 1.25f, 0.32f)), m.TransformPoint(new Vector3(-0.05f, 1.05f, -0.12f)), 55f);
            Shot("tower_closeup");
            Place(m.TransformPoint(new Vector3(0.84f, 1.6f, 0.62f)), m.TransformPoint(new Vector3(0.2f, 1.15f, -0.12f)), 78f);
            Shot("tower_boss_view");
            Place(m.TransformPoint(new Vector3(-1.9f, 2.0f, 2.2f)), m.TransformPoint(new Vector3(0, 1.0f, -0.1f)), 65f);
            Shot("tower_wide");
            // On the life-size tower as the boss: the SPECIALS panel on the right rail, the map past the left rail
            var rigGo = new GameObject("PreviewRig");
            rigGo.transform.position = new Vector3(0f, 0f, 300f);
            var r = rigGo.transform;
            cam.transform.SetParent(r, false);
            Place(r.TransformPoint(new Vector3(0, 1.65f, 0)), r.TransformPoint(new Vector3(0, 1.5f, 1f)), 80f);
            tower.PreviewBossWorld();
            Place(r.TransformPoint(new Vector3(0, 1.65f, 0)), r.TransformPoint(new Vector3(0, 1.3f, 2f)), 85f);
            Shot("tower_boss_world_ahead");
            Place(r.TransformPoint(new Vector3(0, 1.65f, 0)), r.TransformPoint(new Vector3(0.63f, 1.0f, 0.1f)), 70f);
            Shot("tower_boss_specials_panel");
            Place(r.TransformPoint(new Vector3(-0.15f, 1.7f, 0.45f)), r.TransformPoint(new Vector3(0.55f, 0.95f, -0.35f)), 85f);
            Shot("tower_boss_dispenser");
            Place(r.TransformPoint(new Vector3(0, 1.65f, 0)), r.TransformPoint(new Vector3(-1.15f, 1.5f, 0.35f)), 70f);
            Shot("tower_boss_map");
            Place(r.TransformPoint(new Vector3(-0.5f, 2.3f, -1.4f)), r.TransformPoint(new Vector3(0.2f, 1.0f, 0.5f)), 75f);
            Shot("tower_boss_wide");
            cam.transform.SetParent(null, true);
        }

        static void HoopShots(EnvironmentManager env)
        {
            var hoop = Object.FindAnyObjectByType<Mini.HoopShot>(FindObjectsInactive.Include);
            if (hoop == null) return;
            env.SetImmediate(EnvironmentId.Arcade);
            var m = hoop.transform;
            Place(m.TransformPoint(new Vector3(0, 1.6f, 0.75f)), m.TransformPoint(new Vector3(0, 1.6f, -1.3f)), 80f);
            Shot("hoops_player_view");
            Place(m.TransformPoint(new Vector3(2.4f, 2.1f, 1.6f)), m.TransformPoint(new Vector3(-0.65f, 1.4f, -0.8f)), 70f);
            Shot("hoops_cage");
        }

        static void ClawShots(EnvironmentManager env)
        {
            var claw = Object.FindAnyObjectByType<Claw.ClawGame>(FindObjectsInactive.Include);
            if (claw == null || claw.Machine == null) return;
            var m = claw.Machine;
            env.SetImmediate(EnvironmentId.Claw);
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);
            Claw.ClawGame.PreviewAllWon = true;
            claw.Preview();
            // You stand ~1.2 m in front of the machine's centre (machine space), facing it
            Place(m.TransformPoint(new Vector3(0, 1.6f, 1.2f)), m.TransformPoint(new Vector3(0, 1.1f, 0.2f)), 80f);
            Shot("claw_player_view");
            Place(m.TransformPoint(new Vector3(1.4f, 1.8f, 1.6f)), m.TransformPoint(new Vector3(0, 1.2f, 0.2f)), 70f);
            Shot("claw_wide");
            Place(m.TransformPoint(new Vector3(0.98f, 1.2f, 1.15f)), m.TransformPoint(new Vector3(0.98f, 0.65f, 0.32f)), 58f);
            Shot("claw_my_prizes_shelf");
            env.SetImmediate(EnvironmentId.Arcade);
        }

        static void AirHockeyShots(EnvironmentManager env)
        {
            AirHockey.AirHockeyTableView view = null;
            foreach (var v in Object.FindObjectsByType<AirHockey.AirHockeyTableView>(FindObjectsInactive.Include))
                if (v.scoreBoards[0] != null) view = v;
            if (view == null) return;
            env.SetImmediate(EnvironmentId.AirHockey);
            foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);

            var spec = view.spec;
            Vector2 puck = new Vector2(0.16f, -0.28f), malletA = new Vector2(0.05f, -0.62f), malletB = new Vector2(-0.12f, 0.55f);
            view.ShowPuck(puck);
            view.ShowMallet(0, malletA);
            view.ShowMallet(1, malletB);
            view.surface.SetVector("_Puck", new Vector4(puck.x, puck.y, 1f, 4f));
            view.surface.SetVector("_MalletA", malletA);
            view.surface.SetVector("_MalletB", malletB);
            view.scoreBoards[0].text = "<color=#19EBFF>4</color> : <color=#FF40B8>3</color>";
            view.scoreBoards[1].text = "<color=#FF40B8>3</color> : <color=#19EBFF>4</color>";
            view.status[0].text = "";
            foreach (var b in view.practiceButtons) b.Show(false);
            view.exitButtons[0].Show(true);

            Vector3 eyeA = view.ToWorld(new Vector2(0, -(spec.HalfLength + 0.45f)), 0.82f);
            Place(eyeA, view.ToWorld(new Vector2(0, 0.1f)), 72f);
            Shot("airhockey_player_view");

            Place(view.ToWorld(new Vector2(1.9f, -0.4f), 1.0f), view.ToWorld(new Vector2(0, 0.05f)), 62f);
            Shot("airhockey_side");

            Place(view.ToWorld(new Vector2(0.45f, -0.95f), 0.45f), view.ToWorld(new Vector2(0.1f, -0.42f)), 50f);
            Shot("airhockey_closeup");

            // Goal moment: B's goal light on, the deck on B's half flashing
            view.SetGoalLight(AirHockey.Side.B, true);
            view.surface.SetVector("_GoalFlash", new Vector4(0, 1, 0, 0));
            view.ShowPuck(new Vector2(0.02f, spec.HalfLength + 0.02f));
            view.status[0].text = "<size=160%>GOAL!</size>";
            view.scoreBoards[0].text = "<color=#19EBFF>5</color> : <color=#FF40B8>3</color>";
            Place(eyeA, view.ToWorld(new Vector2(0, 0.5f)), 72f);
            Shot("airhockey_goal");
            view.SetGoalLight(AirHockey.Side.B, false);
            view.surface.SetVector("_GoalFlash", Vector4.zero);
        }

        // ---------------------------------------------------------------- helpers

        static void ShowPanels(System.Action show)
        {
            show();
            foreach (var p in Object.FindObjectsByType<WorldPanel>(FindObjectsInactive.Include))
            {
                if (p.IsShown) p.ShowImmediate(); else p.HideImmediate();
                var follow = p.GetComponent<HeadFollower>();
                if (follow != null) follow.Snap(cam);
            }
        }

        static void HidePanels()
        {
            foreach (var p in Object.FindObjectsByType<WorldPanel>(FindObjectsInactive.Include)) p.HideImmediate();
        }

        static void Place(Vector3 pos, Vector3 lookAt, float fov)
        {
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(lookAt - pos, Vector3.up));
            cam.fieldOfView = fov;
        }

        static Camera MakeCamera(Vector3 position, Quaternion rotation)
        {
            var go = new GameObject("PreviewCamera") { tag = "MainCamera" };
            go.transform.SetPositionAndRotation(position, rotation);
            var c = go.AddComponent<Camera>();
            c.fieldOfView = 70f;
            c.nearClipPlane = 0.03f;
            c.farClipPlane = 200f;
            c.clearFlags = CameraClearFlags.SolidColor;
            c.backgroundColor = new Color(0.03f, 0.02f, 0.07f);
            c.allowMSAA = true;
            return c;
        }

        static void Shot(string name)
        {
            foreach (var b in Object.FindObjectsByType<Billboard>()) b.Face(cam);
            foreach (var t in Object.FindObjectsByType<TMP_Text>()) t.ForceMeshUpdate();

            var rt = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;
            cam.targetTexture = rt;
            cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);

            Directory.CreateDirectory(OutputDir);
            string path = Path.Combine(OutputDir, $"{++index:00}_{name}.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            CliUtil.Log("Saved preview " + Path.GetFullPath(path));
        }
    }
}

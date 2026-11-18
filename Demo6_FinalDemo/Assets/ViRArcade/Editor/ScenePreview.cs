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

            // 1. Welcome, then the arcade without UI
            ShowPanels(() => ui.ShowWelcome());
            Shot("welcome");
            HidePanels();
            Shot("arcade_start_view");
            Place(Eye + new Vector3(0, 0.15f, -1.4f), Eye + new Vector3(0, -0.35f, 2.6f), 72f);
            Shot("arcade_overview");
            Place(Eye + new Vector3(0, 2.5f, -3.3f), new Vector3(0, 0.2f, 1.6f), 62f);
            Shot("arcade_aerial");

            foreach (var m in arcade.Machines)
            {
                string id = m.config.id;
                var root = m.transform;
                Vector3 stand = m.parts.interactionPoint.position;

                // Looking at it from the start spot: highlighted, "walk closer"
                Place(Eye, m.FocusPosition, 70f);
                m.PreviewHighlight(true, false);
                Shot($"{id}_focused_far");

                // Standing on its ring: ready to play
                Place(new Vector3(stand.x, Eye.y, stand.z) + root.forward * 0.3f, m.FocusPosition - Vector3.up * 0.1f, 70f);
                m.PreviewHighlight(true, true);
                Shot($"{id}_ready");

                // Three-quarter view of the cabinet, idle
                m.PreviewHighlight(false, false);
                Place(root.position + root.forward * 1.7f + root.right * 1.1f + Vector3.up * 1.55f, m.FocusPosition - Vector3.up * 0.35f, 58f);
                Shot($"{id}_cabinet");

                // Confirmation
                Place(new Vector3(stand.x, Eye.y, stand.z) + root.forward * 0.3f, m.FocusPosition - Vector3.up * 0.1f, 70f);
                m.PreviewHighlight(true, true);
                ShowPanels(() => ui.ShowConfirm(m.config));
                Shot($"{id}_confirm");
                HidePanels();
                m.PreviewHighlight(false, false);

                // Mid-transition dissolve, then the game environment
                env.SetBlend(EnvironmentId.Arcade, m.config.environment, 0.42f);
                Shot($"{id}_transition_a");
                env.SetBlend(EnvironmentId.Arcade, m.config.environment, 0.62f);
                Shot($"{id}_transition_b");
                env.SetImmediate(m.config.environment);
                foreach (var ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include)) ps.Simulate(5f, true, true);
                Shot($"{id}_environment");
                Place(stand + root.forward * 2.5f + Vector3.up * 1.9f, stand - root.forward * 0.9f + Vector3.up * 1.0f, 76f);
                Shot($"{id}_environment_wide");
                Place(stand + root.right * 2.3f + root.forward * 1.3f + Vector3.up * 1.7f, stand - root.forward * 0.6f + Vector3.up * 1.2f, 76f);
                Shot($"{id}_environment_side");

                // Return-to-arcade prompt inside the game environment
                Place(new Vector3(stand.x, Eye.y, stand.z) + root.forward * 0.3f, m.FocusPosition, 70f);
                ShowPanels(() => ui.ShowReturnConfirm());
                Shot($"{id}_return_prompt");
                HidePanels();
                env.SetImmediate(EnvironmentId.Arcade);
            }

            AirHockeyShots(env);

            Object.DestroyImmediate(arcade.gameObject);
            Object.DestroyImmediate(cam.gameObject);
            return true;
        }

        /// <summary>A frozen moment of an air hockey match, from the player's eye, the side, and close up.</summary>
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
            c.farClipPlane = 60f;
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

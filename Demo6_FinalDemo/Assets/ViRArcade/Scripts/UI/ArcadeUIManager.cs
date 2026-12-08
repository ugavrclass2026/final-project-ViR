using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Owns the arcade's world-space screens: welcome, game confirmation, the in-game
    /// placeholder/start screen, and return-to-arcade. Only one is visible at a time.
    /// </summary>
    public class ArcadeUIManager : MonoBehaviour
    {
        WorldPanel welcome, board, confirm, game, returnConfirm;
        WorldPanel[] all;

        const string SelectHint = "<color=#FFFFFF>A</color> · <color=#FFFFFF>E</color>";
        const string BackHint = "<color=#FFFFFF>Palm up: EXIT</color> · <color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>";

        /// <summary>Welcome's LET'S GO.</summary>
        public PokeButton WelcomeGo { get; private set; }
        /// <summary>Return prompt: leave the game / keep playing.</summary>
        public PokeButton ReturnYes { get; private set; }
        public PokeButton ReturnNo { get; private set; }
        /// <summary>Balance-board step: the left button (no board / skip) and the right one (yes, connect / let's go).</summary>
        public PokeButton BoardNo { get; private set; }
        public PokeButton BoardYes { get; private set; }
        /// <summary>The board screen is open.</summary>
        public bool BoardShown => board != null && board.IsShown;

        public void Build(VisualKit kit)
        {
            welcome = Make(kit, "WelcomePanel", Palette.Purple, 1.1f, 0.72f);
            confirm = Make(kit, "ConfirmPanel", Palette.Pink, 1.0f, 0.56f);
            game = Make(kit, "GamePanel", Palette.Cyan, 1.0f, 0.56f);
            returnConfirm = Make(kit, "ReturnPanel", Palette.Warm, 0.9f, 0.5f);
            board = Make(kit, "BoardPanel", Palette.Lemon, 1.0f, 0.64f);
            all = new[] { welcome, board, confirm, game, returnConfirm };

            welcome.Set("WELCOME TO ARCADIUM",
                "Games hover around a big neon track. Get to one, stand on its PLAY SPOT, press PLAY.\n" +
                "<color=#FFE45C>Hop:</color> thumbstick forward, aim, let go.  Hands: left palm up > HOP, point, pinch.\n" +
                "<color=#FFE45C>Ride:</color> the console's < > fly you to the next game.\n" +
                "<size=85%><color=#9BE7FF>Press buttons: touch them, or aim + pinch / trigger.  With a friend: Settings > LINE UP.</color></size>",
                $"{SelectHint}");
            WelcomeGo = welcome.AddButton("LET'S GO!", 0f, Palette.Lemon, 0.3f);
            BoardNo = board.AddButton("NO BOARD", -0.22f, Palette.Pink, 0.32f);
            BoardYes = board.AddButton("YES, CONNECT", 0.22f, Palette.Mint, 0.32f);
            returnConfirm.Set("BACK TO THE ARCADE?", "Your current game will end.", $"{SelectHint}  Yes      <color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>  Keep playing");
            ReturnYes = returnConfirm.AddButton("YES, LEAVE", -0.2f, Palette.Warm, 0.3f);
            ReturnNo = returnConfirm.AddButton("KEEP PLAYING", 0.2f, Palette.Mint, 0.3f);
        }

        WorldPanel Make(VisualKit kit, string name, Color accent, float w, float h)
        {
            var p = WorldPanel.Create(kit, transform, name, accent, w, h);
            p.gameObject.AddComponent<HeadFollower>();
            return p;
        }

        public void HideAll()
        {
            foreach (var p in all) p.Hide();
        }

        void Only(WorldPanel p)
        {
            foreach (var other in all) if (other != p) other.Hide();
            p.Show();
        }

        public void ShowWelcome() => Only(welcome);

        /// <summary>The bottom line of the welcome card: who you're playing with (so you see it right away).</summary>
        public void SetWelcomeStatus(string s)
        {
            if (welcome != null && welcome.hints.text != s) welcome.hints.text = s;
        }

        /// <summary>After the welcome: are you standing on a Wii Balance Board?</summary>
        public void ShowBoardQuestion()
        {
            board.Set("WII BALANCE BOARD?",
                "Are you playing on a Wii Balance Board?\n\n" +
                "<size=85%><color=#9BE7FF>Use it for your feet in Jump Rope, Board Surfer, Tower Tumble, Dance and to march around the arcade. You calibrate it once, right after it connects.\n" +
                "The board pairs with the M5 stick; join its <color=#FFE45C>ViR-Arcade</color> Wi-Fi.</color></size>",
                $"{SelectHint}  Yes      <color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>  No board");
            BoardNo.label.text = "NO BOARD";
            BoardYes.label.text = "YES, CONNECT";
            Only(board);
        }

        /// <summary>Connecting: shows where it's up to. ready = connected (the right button continues).</summary>
        public void ShowBoardConnecting(string status, bool ready, bool problem)
        {
            string col = ready ? "#7CFFB2" : problem ? "#FF8FB1" : "#FFE45C";
            string body = $"<color={col}>{status}</color>\n\n" + (ready
                ? "<size=85%><color=#9BE7FF>Next: calibrate it to you (stand still, jump, right foot, left foot, lean forward, lean back). Press NEXT and step on.</color></size>"
                : problem
                ? "<size=85%><color=#9BE7FF>Turn on another board and press its red SYNC button (in the battery compartment).\nThe M5 stick's screen counts the boards; you'll connect automatically.</color></size>"
                : "<size=85%><color=#9BE7FF>1. Power on the M5 stick (it makes the ViR-Arcade Wi-Fi)\n2. Join ViR-Arcade on this headset (password arcade1234)\n3. Turn the board on: red SYNC button in the battery compartment</color></size>");
            string title = ready ? "BOARD CONNECTED!" : problem ? "NO BOARD FOR YOU YET" : "CONNECTING YOUR BOARD";
            if (board.title.text != title) board.title.text = title;
            if (board.body.text != body) board.body.text = body;
            board.hints.text = ready ? $"{SelectHint}  Back to the menu" : "<color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>  Play without a board";
            BoardNo.label.text = "NO BOARD";
            BoardYes.label.text = ready ? "NEXT: CALIBRATE" : "WAITING...";
            if (!board.IsShown) Only(board);
        }

        /// <summary>
        /// Calibrating the board to you (setup, or SETTINGS > WII BOARD): the step, what to do and a progress bar.
        /// done = finished (the right button carries on, the left one redoes it).
        /// </summary>
        public void ShowBoardCalibrating(int step, int steps, string prompt, float progress, bool done, bool live)
        {
            int bars = Mathf.RoundToInt(Mathf.Clamp01(progress) * 12f);
            string title = done ? "BOARD CALIBRATED!" : $"CALIBRATE YOUR BOARD  {Mathf.Clamp(step, 1, steps)}/{steps}";
            string body = done
                ? "<color=#7CFFB2>All set! Every board game (and marching around the arcade) uses this.</color>\n\n<size=85%><color=#9BE7FF>Redo it any time: SETTINGS > WII BOARD.</color></size>"
                : !live
                ? "<color=#FF8FB1>Waiting for the board's readings…</color>\n\n<size=85%><color=#9BE7FF>Check the board is on and the M5 stick is connected.</color></size>"
                : $"<size=125%><color=#FFE45C>{prompt}</color></size>\n<color=#7CFFB2>{new string('|', bars)}</color><color=#555577>{new string('|', 12 - bars)}</color>\n\n" +
                  "<size=80%><color=#9BE7FF>Stand on it the way you'll play, feet side by side.\nStand still · jump · right foot · left foot · lean forward · lean back</color></size>";
            if (board.title.text != title) board.title.text = title;
            if (board.body.text != body) board.body.text = body;
            board.hints.text = done ? $"{SelectHint}  Let's go" : "<color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>  Skip for now";
            BoardNo.label.text = done ? "REDO" : "SKIP";
            BoardYes.label.text = done ? "LET'S GO!" : "START OVER";
            if (!board.IsShown) Only(board);
        }

        public void ShowConfirm(MachineConfig m)
        {
            string zone = m.environment == EnvironmentId.Dance ? "a dance stage" : m.environment == EnvironmentId.AirHockey ? "a neon air hockey arena" : m.environment == EnvironmentId.ZapAZorb ? "an alien crash site" : "a prize arcade";
            confirm.Set($"PLAY {m.displayName}?",
                $"{m.tagline}\n\n<size=85%><color=#9BE7FF>Your room will transform into {zone}.\nMake sure the space around you is clear.</color></size>",
                $"{SelectHint}  Start      {BackHint}  Not now");
            Only(confirm);
        }

        public void ShowGameScreen(string title, string body, string hints)
        {
            game.Set(title, body, hints);
            Only(game);
        }

        public void ShowReturnConfirm() => Only(returnConfirm);

        public static string Select => SelectHint;
        public static string Back => BackHint;
    }
}

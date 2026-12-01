using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Owns the arcade's world-space screens: welcome, game confirmation, the in-game
    /// placeholder/start screen, and return-to-arcade. Only one is visible at a time.
    /// </summary>
    public class ArcadeUIManager : MonoBehaviour
    {
        WorldPanel welcome, confirm, game, returnConfirm;
        WorldPanel[] all;

        const string SelectHint = "<color=#FFFFFF>A</color> · <color=#FFFFFF>E</color>";
        const string BackHint = "<color=#FFFFFF>Palm up: EXIT</color> · <color=#FFFFFF>B</color> · <color=#FFFFFF>Esc</color>";

        /// <summary>Welcome's LET'S GO.</summary>
        public PokeButton WelcomeGo { get; private set; }
        /// <summary>Return prompt: leave the game / keep playing.</summary>
        public PokeButton ReturnYes { get; private set; }
        public PokeButton ReturnNo { get; private set; }

        public void Build(VisualKit kit)
        {
            welcome = Make(kit, "WelcomePanel", Palette.Purple, 1.1f, 0.72f);
            confirm = Make(kit, "ConfirmPanel", Palette.Pink, 1.0f, 0.56f);
            game = Make(kit, "GamePanel", Palette.Cyan, 1.0f, 0.56f);
            returnConfirm = Make(kit, "ReturnPanel", Palette.Warm, 0.9f, 0.5f);
            all = new[] { welcome, confirm, game, returnConfirm };

            welcome.Set("WELCOME TO ARCADIUM",
                "Games hover around a big neon track. Get to one, stand on its PLAY SPOT, press PLAY.\n" +
                "<color=#FFE45C>Hop:</color> thumbstick forward, aim, let go.  Hands: left palm up > HOP, point, pinch.\n" +
                "<color=#FFE45C>Ride:</color> the console's < > fly you to the next game.\n" +
                "<size=85%><color=#9BE7FF>Press buttons: touch them, or aim + pinch / trigger.  With a friend: Settings > LINE UP.</color></size>",
                $"{SelectHint}");
            WelcomeGo = welcome.AddButton("LET'S GO!", 0f, Palette.Lemon, 0.3f);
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

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ViR
{
    /// <summary>Everything a game gets from the arcade when it starts.</summary>
    public class GameContext
    {
        public MachineConfig machine;
        public Transform station;          // the machine's spot in the room (local +Z = toward player)
        public EnvironmentRoot environment;
        public ArcadeUIManager ui;
        public ArcadeNavigationInput nav;
        /// <summary>Call when the game wants to go back to the arcade (ArcadeManager asks to confirm).</summary>
        public Action requestExit;
        /// <summary>You joined a game your friend was already playing: you're player two (their side B / rival seat).</summary>
        public bool secondPlayer;
        /// <summary>Games with 1 PLAYER / 2 PLAYER buttons: 2 PLAYER was pressed (race your friend, not the computer).</summary>
        public bool twoPlayerMode;
        /// <summary>Is your friend playing this same game right now?</summary>
        public Func<bool> friendHere = () => false;
    }

    /// <summary>A game two players can share: told when the friend starts or stops playing the same game.</summary>
    public interface ISharedGame
    {
        void FriendJoined();
        void FriendLeft();
    }

    /// <summary>A game that waits for START (its own START button) before a round begins.</summary>
    public interface IStartable
    {
        void StartPressed();
        /// <summary>Does the press that walks you into the game also start it? (No for games with a menu first.)</summary>
        bool StartsOnEnter => true;
    }

    /// <summary>
    /// A game with physical START buttons built into it. Pressing one from the arcade starts the game right
    /// where you stand; button i is seat i (seat 1 = player two's side, where a game has one).
    /// </summary>
    public interface IHasStartButtons
    {
        PokeButton[] StartButtons { get; }
        /// <summary>The buttons are 1 PLAYER / 2 PLAYER (button 1 = two-player mode) rather than one per side:
        /// your side then comes from the link (the host is player one).</summary>
        bool PlayerCountButtons => false;
        /// <summary>A round is running right now.</summary>
        bool RoundRunning => false;
        /// <summary>Which player's circle a world point is standing in (0 = P1, 1 = P2), or -1 if the game has none.</summary>
        int SeatFor(UnityEngine.Vector3 world) => -1;
    }

    /// <summary>
    /// A playable game. Dance (Milestone 2) and Claw (Milestone 3) will implement this.
    /// Games must not reference specific hardware: they read IDanceInputProvider / IClawInputProvider.
    /// </summary>
    public interface IArcadeGame
    {
        void Begin(GameContext ctx);
        void Tick();
        void SetPaused(bool paused);
        void End();
    }

    /// <summary>Starts, runs and stops games by machine id. Falls back to a placeholder.</summary>
    public class GameManager : MonoBehaviour
    {
        readonly Dictionary<string, IArcadeGame> games = new Dictionary<string, IArcadeGame>();
        public IArcadeGame Active { get; private set; }
        GameContext ctx;

        public void Register(string machineId, IArcadeGame game) => games[machineId] = game;
        public IArcadeGame Get(string machineId) => games.TryGetValue(machineId, out var g) ? g : null;

        public void Begin(GameContext context)
        {
            ctx = context;
            if (!games.TryGetValue(context.machine.id, out var game))
                game = new PlaceholderGame();
            Active = game;
            Active.Begin(ctx);
        }

        public void Tick() => Active?.Tick();
        public void SetPaused(bool paused) => Active?.SetPaused(paused);
        public void StartPressed() => (Active as IStartable)?.StartPressed();
        public bool StartsOnEnter => !(Active is IStartable s) || s.StartsOnEnter;
        public void FriendJoined() => (Active as ISharedGame)?.FriendJoined();
        public void FriendLeft() => (Active as ISharedGame)?.FriendLeft();

        public void End()
        {
            Active?.End();
            Active = null;
            ctx = null;
        }
    }

    /// <summary>Milestone 1 stand-in: shows the game's start screen and lets you go back.</summary>
    public class PlaceholderGame : IArcadeGame
    {
        GameContext ctx;
        bool paused;

        public void Begin(GameContext c)
        {
            ctx = c;
            paused = false;
            Show();
        }

        void Show()
        {
            string when = ctx.machine.style == CabinetStyle.Dance ? "Milestone 2" : "Milestone 3";
            ctx.ui.ShowGameScreen(ctx.machine.displayName,
                $"Welcome to the {(ctx.machine.style == CabinetStyle.Dance ? "dance stage" : "prize room")}!\n" +
                $"Gameplay arrives in {when}. Look around and enjoy the view.",
                $"{ArcadeUIManager.Back}  Back to arcade");
        }

        public void Tick()
        {
            if (!paused && ctx.nav.BackPressed) ctx.requestExit?.Invoke();
        }

        public void SetPaused(bool p)
        {
            paused = p;
            if (!p) Show();
        }

        public void End() => ctx.ui.HideAll();
    }
}

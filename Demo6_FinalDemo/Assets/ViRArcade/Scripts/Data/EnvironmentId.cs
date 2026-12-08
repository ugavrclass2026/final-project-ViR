namespace ViR
{
    /// <summary>
    /// Each environment is a "channel" the shaders can dissolve independently.
    /// The number must match _EnvChannel in the ViR shaders (x, y, z, w of _ArcadeDissolve; UI is never dissolved).
    /// </summary>
    public enum EnvironmentId
    {
        Arcade = 0,
        Dance = 1,
        Claw = 2,
        AirHockey = 3,
        ZapAZorb = 4,
        /// <summary>Tower Tumble's life-size tower (first person), shown only to the people playing it.</summary>
        TowerWorld = 5,
        /// <summary>The start menu (its own place: horizon, sun, the ARCADIUM sign). The arcade is switched off underneath.</summary>
        Menu = 6,
        /// <summary>Always visible (UI, prompts). Never dissolved.</summary>
        UI = 15,
    }

    public enum CabinetStyle
    {
        Dance = 0,
        Claw = 1,
        AirHockey = 2,
        ZapAZorb = 3,
        // Booth games (play on the machine itself, see ViR.Mini.MiniGame)
        HoopShot = 4,
        TargetBlaster = 5,
        SkeeBall = 6,
        TowerTumble = 7,
        NeonPinball = 8,
        JumpRope = 9,
        SplashRace = 10,
        HammerTower = 11,
        NeonJam = 12,
        RingFling = 13,
        AxeThrow = 14,
        BoardSurfer = 15,
        BossForge = 16,
        DJBattle = 17,
    }
}

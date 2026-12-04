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
    }
}

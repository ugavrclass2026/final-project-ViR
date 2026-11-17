namespace ViR
{
    /// <summary>
    /// Each environment is a "channel" the shaders can dissolve independently.
    /// The number must match _EnvChannel in the ViR shaders (x, y, z, w of _ArcadeDissolve).
    /// </summary>
    public enum EnvironmentId
    {
        Arcade = 0,
        Dance = 1,
        Claw = 2,
        /// <summary>Always visible (UI, prompts). Never dissolved.</summary>
        UI = 3,
    }

    public enum CabinetStyle
    {
        Dance = 0,
        Claw = 1,
    }
}

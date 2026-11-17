using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Everything the arcade needs to know about one machine. To add a new machine later:
    /// Assets → Create → ViR → Machine Config, fill it in, and add it to ArcadeManager's list.
    /// </summary>
    [CreateAssetMenu(menuName = "ViR/Machine Config", fileName = "MachineConfig")]
    public class MachineConfig : ScriptableObject
    {
        [Header("Identity")]
        public string id = "machine";
        public string displayName = "MACHINE";
        [TextArea] public string tagline = "";
        public CabinetStyle style = CabinetStyle.Dance;
        public EnvironmentId environment = EnvironmentId.Dance;

        [Header("Look")]
        public Color primaryColor = new Color(1f, 0.25f, 0.75f);
        public Color secondaryColor = new Color(0.1f, 0.9f, 1f);

        [Header("Default station (relative to where the player starts, metres)")]
        [Tooltip("x = right, z = forward from the player's starting spot")]
        public Vector3 defaultPosition = new Vector3(0, 0, 2);
        [Tooltip("Degrees. 180 = facing back toward the player's start.")]
        public float defaultYaw = 180f;
        [Tooltip("How close (m) the player must be before the play prompt appears")]
        public float activationRadius = 1.4f;
        [Tooltip("Where the player's physical controller sits, relative to the machine (used in Milestone 4)")]
        public Vector3 controllerOffset = new Vector3(0, 0, 0.8f);

        public static MachineConfig CreateDefault(string id, string name, string tagline, CabinetStyle style,
            EnvironmentId env, Color a, Color b, Vector3 pos, float yaw)
        {
            var c = CreateInstance<MachineConfig>();
            c.name = name;
            c.id = id;
            c.displayName = name;
            c.tagline = tagline;
            c.style = style;
            c.environment = env;
            c.primaryColor = a;
            c.secondaryColor = b;
            c.defaultPosition = pos;
            c.defaultYaw = yaw;
            return c;
        }
    }
}

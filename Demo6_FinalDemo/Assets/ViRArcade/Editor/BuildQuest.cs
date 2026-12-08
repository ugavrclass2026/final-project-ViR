using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace ViR.Editor
{
    /// <summary>
    /// Builds the Quest APK. Start Unity with -buildTarget Android to avoid a slow platform switch.
    /// CLI: -executeMethod ViR.Editor.BuildQuest.Build [-development]
    /// Output: Builds/Quest/ViRArcade.apk (relative to the project folder).
    /// </summary>
    public static class BuildQuest
    {
        public const string OutputPath = "Builds/Quest/ViRArcade.apk";

        [MenuItem("ViR Arcade/Build Quest APK")]
        public static void BuildFromMenu() => DoBuild(CliUtil.HasArg("-development"));

        public static void Build() => CliUtil.Run("BuildQuest", () => DoBuild(CliUtil.HasArg("-development")));

        static bool DoBuild(bool development)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
                !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
            {
                CliUtil.Error("Could not switch to Android. Is Android Build Support installed?");
                return false;
            }

            var problems = ProjectValidator.Collect();
            if (problems.Count > 0)
            {
                foreach (var p in problems) CliUtil.Error(p);
                CliUtil.Error("Validation failed; not building. Run setup first.");
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
            if (File.Exists(OutputPath)) File.Delete(OutputPath);

            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = OutputPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = development ? BuildOptions.Development : BuildOptions.None,
            };
            CliUtil.Log($"Building {options.scenes.Length} scene(s) ({(development ? "development" : "release")}) -> {OutputPath}");

            // The VelChat address goes into this build only (git-ignored, deleted again right after).
            bool wroteHost = WriteVelChatHost();
            BuildSummary summary;
            try { summary = BuildPipeline.BuildPlayer(options).summary; }
            finally { if (wroteHost) { AssetDatabase.DeleteAsset(HostAsset); } }
            CliUtil.Log($"Build result: {summary.result}, errors: {summary.totalErrors}, warnings: {summary.totalWarnings}, time: {summary.totalTime}");
            if (summary.result != BuildResult.Succeeded) return false;
            if (!File.Exists(OutputPath)) { CliUtil.Error("Build reported success but the APK is missing."); return false; }
            CliUtil.Log($"APK: {Path.GetFullPath(OutputPath)} ({new FileInfo(OutputPath).Length / (1024f * 1024f):0.0} MB)");
            return true;
        }

        const string HostAsset = "Assets/ViRArcade/Resources/" + VelChat.HostResource + ".txt";

        /// <summary>Copies the host from Secrets/velchat.local.json into Resources for the build (false: none).</summary>
        static bool WriteVelChatHost()
        {
            const string config = "Secrets/velchat.local.json";
            string host = File.Exists(config) ? UnityEngine.JsonUtility.FromJson<HostConfig>(File.ReadAllText(config))?.host?.Trim() : null;
            if (string.IsNullOrEmpty(host)) { CliUtil.Log("No VelChat host in Secrets: Boss Forge will use its offline bosses."); return false; }
            File.WriteAllText(HostAsset, host);
            AssetDatabase.ImportAsset(HostAsset, ImportAssetOptions.ForceSynchronousImport);
            CliUtil.Log("VelChat host included in this build.");
            return true;
        }

        [System.Serializable] class HostConfig { public string host; }
    }
}

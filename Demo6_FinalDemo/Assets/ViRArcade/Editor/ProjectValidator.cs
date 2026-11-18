using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ViR.Editor
{
    /// <summary>
    /// Checks the scene and Quest settings without changing anything.
    /// CLI: -executeMethod ViR.Editor.ProjectValidator.Run
    /// </summary>
    public static class ProjectValidator
    {
        [MenuItem("ViR Arcade/Validate Project")]
        public static void RunFromMenu() => Report(Collect());

        public static void Run() => CliUtil.Run("ProjectValidator", () => Report(Collect()));

        static bool Report(List<string> problems)
        {
            foreach (var p in problems) CliUtil.Error(p);
            if (problems.Count == 0) CliUtil.Log("All checks passed.");
            return problems.Count == 0;
        }

        public static List<string> Collect()
        {
            var problems = QuestPlatformSetup.Check();
            if (!File.Exists(ProjectSetup.ScenePath)) problems.Add($"{ProjectSetup.ScenePath} is missing (run setup)");
            else
            {
                bool inBuild = false;
                foreach (var s in EditorBuildSettings.scenes) if (s.enabled && s.path == ProjectSetup.ScenePath) inBuild = true;
                if (!inBuild) problems.Add("Arcade scene is not in the build settings");
            }
            if (AssetDatabase.FindAssets("t:TMP_Settings").Length == 0) problems.Add("TMP Essential Resources not imported (run setup)");
            foreach (var name in new[] { "ViR/NeonSurface", "ViR/NeonGlass", "ViR/NeonGrid", "ViR/NeonAdditive", "ViR/ArcadeScreen", "ViR/AirTableSurface", "ViR/ArcadeCarpet", "ViR/PrizeToy" })
            {
                var s = Shader.Find(name);
                if (s == null) problems.Add($"Shader {name} not found");
                else if (ShaderUtil.ShaderHasError(s)) problems.Add($"Shader {name} has compile errors");
            }
            return problems;
        }
    }
}

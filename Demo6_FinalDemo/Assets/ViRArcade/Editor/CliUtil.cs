using System;
using UnityEditor;
using UnityEngine;

namespace ViR.Editor
{
    /// <summary>Helpers for -executeMethod entry points: consistent logging and a real process exit code.</summary>
    static class CliUtil
    {
        public static void Log(string message) => Debug.Log("[VIR-CLI] " + message);

        public static void Error(string message) => Debug.LogError("[VIR-CLI] ERROR: " + message);

        /// <summary>Runs <paramref name="body"/>; in batch mode exits with 0 on success, 1 on failure or exception.</summary>
        public static void Run(string name, Func<bool> body)
        {
            bool ok;
            try
            {
                Log(name + " started");
                ok = body();
            }
            catch (Exception e)
            {
                Error(name + " threw: " + e);
                ok = false;
            }
            Log(name + (ok ? " succeeded" : " FAILED"));
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
        }

        public static bool HasArg(string arg)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (a == arg) return true;
            return false;
        }
    }
}

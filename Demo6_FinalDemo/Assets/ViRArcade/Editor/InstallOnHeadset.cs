using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.Android;
using Debug = UnityEngine.Debug;

namespace ViR.Editor
{
    /// <summary>
    /// ViR Arcade > Install APK on Headset: pushes Builds/Quest/ViRArcade.apk to the USB-connected Quest with the adb
    /// that ships with Unity's Android module, then launches it. Output goes to the Console as [VIR-CLI] lines.
    /// "Reinstall" uninstalls first, for a headset holding a copy signed on another computer (clears its saved data).
    /// </summary>
    public static class InstallOnHeadset
    {
        const string Apk = BuildQuest.OutputPath;
        static string Package => QuestPlatformSetup.ApplicationId;

        /// <summary>The headset never showed "Allow USB debugging?": restart adb so it asks again.</summary>
        [MenuItem("ViR Arcade/Restart USB Connection (adb)")]
        static void RestartAdb()
        {
            string adb = Path.Combine(AndroidExternalToolsSettings.sdkRootPath ?? "", "platform-tools", "adb");
            if (!File.Exists(adb)) { Debug.LogError($"[VIR-CLI] adb not found at {adb}"); return; }
            Debug.Log("[VIR-CLI] adb restart: " + Run(adb, "kill-server") + " / " + Run(adb, "start-server") + " / devices: " + Run(adb, "devices -l"));
        }

        [MenuItem("ViR Arcade/Install APK on Headset")]
        public static void Install() => Install(false);

        [MenuItem("ViR Arcade/Reinstall APK on Headset (clears app data)")]
        public static void Reinstall() => Install(true);

        static void Install(bool uninstallFirst)
        {
            string adb = Path.Combine(AndroidExternalToolsSettings.sdkRootPath ?? "", "platform-tools", "adb");
            if (!File.Exists(adb)) { Debug.LogError($"[VIR-CLI] adb not found at {adb}"); return; }
            if (!File.Exists(Apk)) { Debug.LogError($"[VIR-CLI] No APK at {Path.GetFullPath(Apk)} - build it first"); return; }

            Debug.Log("[VIR-CLI] devices: " + Run(adb, "devices -l"));
            EditorUtility.DisplayProgressBar("ViR Arcade", "Installing on headset...", 0.5f);
            try
            {
                if (uninstallFirst) Debug.Log("[VIR-CLI] uninstall: " + Run(adb, $"uninstall {Package}"));
                string res = Run(adb, $"install -r \"{Path.GetFullPath(Apk)}\"");
                Debug.Log("[VIR-CLI] install: " + res);
                if (res.Contains("Success"))
                    Debug.Log("[VIR-CLI] launch: " + Run(adb, $"shell monkey -p {Package} -c android.intent.category.LAUNCHER 1"));
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        static string Run(string exe, string args)
        {
            var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            });
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(180000);
            return o.Replace("\n", " | ").Trim();
        }
    }
}

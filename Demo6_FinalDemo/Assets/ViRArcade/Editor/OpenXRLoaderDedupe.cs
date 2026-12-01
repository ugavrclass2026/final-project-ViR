#if UNITY_ANDROID
using System.IO;
using UnityEditor.Android;
using UnityEngine;

namespace ViR.Editor
{
    /// <summary>
    /// Unity OpenXR and the Meta XR SDK (OVRPlugin) both ship lib/arm64-v8a/libopenxr_loader.so,
    /// which makes Gradle's mergeReleaseNativeLibs fail with "2 files found with path".
    /// This tells Gradle to package only the first copy.
    /// </summary>
    class OpenXRLoaderDedupe : IPostGenerateGradleAndroidProject
    {
        const string Marker = "pickFirsts += ['**/libopenxr_loader.so']";
        public int callbackOrder => 999;

        public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
        {
            var root = Path.GetDirectoryName(unityLibraryPath.TrimEnd('/', '\\'));
            foreach (var module in new[] { "launcher", "unityLibrary" })
            {
                var gradle = Path.Combine(root, module, "build.gradle");
                if (!File.Exists(gradle)) continue;
                var text = File.ReadAllText(gradle);
                if (text.Contains(Marker)) continue;
                if (text.Contains("useLegacyPackaging true"))
                    text = text.Replace("useLegacyPackaging true", "useLegacyPackaging true\n            " + Marker);
                else
                    text += "\nandroid { packaging { jniLibs { " + Marker + " } } }\n";
                File.WriteAllText(gradle, text);
                Debug.Log($"[VIR-CLI] Added libopenxr_loader pickFirst to {module}/build.gradle");
            }
        }
    }
}
#endif

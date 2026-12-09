using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace ViR.EditorTools
{
    /// <summary>
    /// ViR Arcade > Install Multiplayer Play Mode: adds Unity's com.unity.multiplayer.playmode package (the version that
    /// matches this editor). Then Window > Multiplayer > Multiplayer Play Mode opens extra player windows on this Mac:
    /// each is its own arcade, linked over the network like two headsets.
    /// </summary>
    static class InstallMultiplayerPlayMode
    {
        static AddRequest req;

        [MenuItem("ViR Arcade/Install Multiplayer Play Mode")]
        static void Install()
        {
            req = Client.Add("com.unity.multiplayer.playmode");
            EditorApplication.update += Poll;
            Debug.Log("[VIR-CLI] mppm: installing…");
        }

        /// <summary>Back to the game's scene (Capture Previews leaves an empty one open).</summary>
        [MenuItem("ViR Arcade/Open Arcade Scene")]
        static void OpenArcade()
        {
            if (UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/ViRArcade/Scenes/Arcade.unity");
        }

        static void Poll()
        {
            if (req == null || !req.IsCompleted) return;
            EditorApplication.update -= Poll;
            if (req.Status == StatusCode.Success) Debug.Log("[VIR-CLI] mppm: installed " + req.Result.packageId);
            else Debug.LogError("[VIR-CLI] mppm: failed " + req.Error?.message);
            req = null;
        }
    }
}

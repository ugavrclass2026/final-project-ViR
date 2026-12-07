using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Puts a picture in the headset's photo gallery. On Quest (Android 12+) that's Android's MediaStore: the
    /// image is added under Pictures/&lt;album&gt;, where the headset's Files / gallery app shows it. No storage
    /// permission is needed for pictures an app adds itself. In the editor it does nothing (returns false).
    /// </summary>
    public static class GallerySaver
    {
        public static bool Save(byte[] png, string fileName, string album)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var resolver = activity.Call<AndroidJavaObject>("getContentResolver");
            using var media = new AndroidJavaClass("android.provider.MediaStore$Images$Media");
            using var collection = media.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI");
            using var values = new AndroidJavaObject("android.content.ContentValues");
            values.Call("put", "_display_name", fileName);
            values.Call("put", "mime_type", "image/png");
            values.Call("put", "relative_path", "Pictures/" + album);
            using var uri = resolver.Call<AndroidJavaObject>("insert", collection, values);
            if (uri == null) return false;
            using (var stream = resolver.Call<AndroidJavaObject>("openOutputStream", uri))
            {
                if (stream == null) return false;
                var bytes = new sbyte[png.Length];
                System.Buffer.BlockCopy(png, 0, bytes, 0, png.Length);
                stream.Call("write", bytes);
                stream.Call("flush");
                stream.Call("close");
            }
            return true;
#else
            return false;
#endif
        }
    }
}

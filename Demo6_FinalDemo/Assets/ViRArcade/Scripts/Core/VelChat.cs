using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace ViR
{
    /// <summary>
    /// Talks to the class's VelChat server (an AI chat + 3D model service, Socket.IO) from inside the game:
    /// <see cref="Ask"/> gets a text answer (≈0.5 s), <see cref="MakeModel"/> asks TRELLIS for a 3D model (≈15 s)
    /// and <see cref="Download"/> fetches it. Each request opens its own connection so replies can't get mixed up.
    /// The host isn't in the repository: in the editor it's read from Secrets/velchat.local.json, and a build
    /// gets it from Resources/VelChatHost.txt, which BuildQuest writes just before building and deletes after.
    /// Awaited from the main thread, everything resumes on the main thread.
    /// </summary>
    public static class VelChat
    {
        public const string HostResource = "VelChatHost";
        const float ConnectSeconds = 8f;

        [Serializable] class Config { public string host; }
        [Serializable] class Done { public string final_text; }
        [Serializable] class Model { public string model_url; }
        [Serializable] class Error { public string message; public string error; }

        static string host;
        static bool loaded;

        /// <summary>The VelChat address ("" when this copy of the game doesn't have one).</summary>
        public static string Host
        {
            get
            {
                if (loaded) return host;
                loaded = true;
                host = "";
#if UNITY_EDITOR
                string path = Path.Combine(Application.dataPath, "..", "Secrets", "velchat.local.json");
                if (File.Exists(path)) host = JsonUtility.FromJson<Config>(File.ReadAllText(path))?.host?.Trim() ?? "";
#endif
                if (host.Length == 0)
                {
                    var asset = Resources.Load<TextAsset>(HostResource);
                    if (asset != null) host = asset.text.Trim();
                }
                return host;
            }
        }

        static DateTime downUntil = DateTime.MinValue;

        /// <summary>VelChat is set up and hasn't just failed (after a failure it rests a minute: games go offline at once).</summary>
        public static bool Available => !string.IsNullOrEmpty(Host) && DateTime.UtcNow >= downUntil;

        /// <summary>Unreachable or too slow: skip it for a while.</summary>
        public static void MarkDown(float seconds = 60f) => downUntil = DateTime.UtcNow.AddSeconds(seconds);

        /// <summary>One chat prompt → the AI's whole answer. Throws on errors and timeouts.</summary>
        public static async Task<string> Ask(string prompt, float timeoutSeconds = 25f)
        {
            if (!Available) throw new InvalidOperationException("VelChat isn't configured");
            using var connection = new SocketIoConnection();
            var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.EventReceived += (name, data) =>
            {
                if (name == "ai_full_response_done") answer.TrySetResult(Parse<Done>(data)?.final_text ?? "");
                else if (name == "error_response") answer.TrySetException(new Exception("VelChat: " + ErrorText(data)));
            };
            connection.Closed += reason => answer.TrySetException(new Exception("VelChat closed: " + reason));
            try { await connection.ConnectAsync(Host, ConnectSeconds); }
            catch (Exception) { MarkDown(); throw; }
            await connection.EmitAsync("chat_message", "{\"prompt\":" + Json.Quote(prompt) + "}");
            if (await Task.WhenAny(answer.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds))) != answer.Task)
                throw new TimeoutException("VelChat took too long");
            return await answer.Task;
        }

        /// <summary>Asks for a TRELLIS 3D model of <paramref name="description"/> → the model's full download address.</summary>
        public static async Task<string> MakeModel(string description, float timeoutSeconds = 90f)
        {
            if (!Available) throw new InvalidOperationException("VelChat isn't configured");
            using var connection = new SocketIoConnection();
            var model = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            connection.EventReceived += (name, data) =>
            {
                if (name == "model_response") model.TrySetResult(Parse<Model>(data)?.model_url ?? "");
                else if (name == "error_response") model.TrySetException(new Exception("VelChat: " + ErrorText(data)));
            };
            connection.Closed += reason => model.TrySetException(new Exception("VelChat closed: " + reason));
            try { await connection.ConnectAsync(Host, ConnectSeconds); }
            catch (Exception) { MarkDown(); throw; }
            await connection.EmitAsync("chat_message",
                "{\"prompt\":" + Json.Quote("Create a 3D model of " + description) + ",\"model3d_backend\":\"trellis\"}");
            if (await Task.WhenAny(model.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds))) != model.Task)
                throw new TimeoutException("no 3D model in time");
            string url = await model.Task;
            if (string.IsNullOrEmpty(url)) throw new Exception("VelChat sent an empty model address");
            return Absolute(url);
        }

        /// <summary>A server path ("/static/x.glb") as a full address.</summary>
        public static string Absolute(string url)
        {
            if (string.IsNullOrEmpty(url) || url.StartsWith("http")) return url;
            string h = Host.Trim().TrimEnd('/');
            if (!h.StartsWith("http")) h = "https://" + h;
            return h + "/" + url.TrimStart('/');
        }

        /// <summary>Downloads a file (call from the main thread).</summary>
        public static async Task<byte[]> Download(string url, float timeoutSeconds = 60f)
        {
            using var request = UnityWebRequest.Get(Absolute(url));
            request.timeout = Mathf.CeilToInt(timeoutSeconds);
            var done = new TaskCompletionSource<bool>();
            request.SendWebRequest().completed += _ => done.TrySetResult(true);
            await done.Task;
            if (request.result != UnityWebRequest.Result.Success) throw new Exception("download failed: " + request.error);
            return request.downloadHandler.data;
        }

        /// <summary>
        /// The JSON object inside an AI answer (models like to wrap it in ```json fences or chat around it), or null.
        /// </summary>
        public static string ExtractJson(string answer)
        {
            if (string.IsNullOrEmpty(answer)) return null;
            int a = answer.IndexOf('{'), b = answer.LastIndexOf('}');
            return a >= 0 && b > a ? answer.Substring(a, b - a + 1) : null;
        }

        /// <summary>Parses the JSON object inside an AI answer into <typeparamref name="T"/> (null if it can't).</summary>
        public static T ParseAnswer<T>(string answer) where T : class => Parse<T>(ExtractJson(answer));

        static T Parse<T>(string json) where T : class
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { return JsonUtility.FromJson<T>(json); }
            catch (Exception) { return null; }
        }

        static string ErrorText(string data)
        {
            var e = Parse<Error>(data);
            return e?.message ?? e?.error ?? data;
        }
    }
}

using System;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ViR.Editor
{
    /// <summary>
    /// The small part of Socket.IO v4 that VelChat needs, over a plain WebSocket: the Engine.IO handshake, ping/pong,
    /// and text events ("42[name, data]"). No binary events and no acknowledgements. Events arrive on a background
    /// thread through <see cref="EventReceived"/>.
    /// Modeled on VelChatClient in the class example (github.com/ugavrclass2026/MultiInteractionExample2026), which
    /// uses the SocketIOUnity package instead.
    /// </summary>
    public class SocketIoConnection : IDisposable
    {
        public event Action<string, string> EventReceived;     // event name, data JSON
        public event Action<string> Closed;

        public bool Connected { get; private set; }

        ClientWebSocket socket;
        CancellationTokenSource cancel;
        readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);

        /// <summary>wss://host/socket.io/?EIO=4&amp;transport=websocket for an http(s) host.</summary>
        public static Uri EndpointFor(string host)
        {
            host = host.Trim().TrimEnd('/');
            if (host.StartsWith("https://")) host = "wss://" + host.Substring(8);
            else if (host.StartsWith("http://")) host = "ws://" + host.Substring(7);
            else if (!host.StartsWith("ws")) host = "wss://" + host;
            return new Uri(host + "/socket.io/?EIO=4&transport=websocket");
        }

        /// <summary>Connects and joins the default namespace. Throws on failure or after <paramref name="timeoutSeconds"/>.</summary>
        public async Task ConnectAsync(string host, float timeoutSeconds = 8f)
        {
            Dispose();
            cancel = new CancellationTokenSource();
            socket = new ClientWebSocket();
            var joined = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                await socket.ConnectAsync(EndpointFor(host), timeout.Token);
                _ = ReceiveLoop(joined, cancel.Token);
                var done = await Task.WhenAny(joined.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds)));
                if (done != joined.Task) throw new TimeoutException("Socket.IO handshake timed out");
                await joined.Task;
            }
        }

        /// <summary>Sends one event whose data is already JSON.</summary>
        public async Task EmitAsync(string eventName, string dataJson)
        {
            if (!Connected) throw new InvalidOperationException("not connected");
            await SendRaw("42[" + Json.Quote(eventName) + "," + dataJson + "]");
        }

        async Task SendRaw(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            await sendLock.WaitAsync();
            try { await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancel.Token); }
            finally { sendLock.Release(); }
        }

        async Task ReceiveLoop(TaskCompletionSource<bool> joined, CancellationToken token)
        {
            var buffer = new byte[16 * 1024];
            var message = new StringBuilder();
            string reason = "closed";
            try
            {
                while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    if (!result.EndOfMessage) continue;
                    string packet = message.ToString();
                    message.Clear();
                    await Handle(packet, joined);
                }
            }
            catch (Exception e) { reason = e.Message; }
            Connected = false;
            joined.TrySetException(new Exception("Socket.IO connection " + reason));
            Closed?.Invoke(reason);
        }

        async Task Handle(string packet, TaskCompletionSource<bool> joined)
        {
            if (packet.Length == 0) return;
            switch (packet[0])
            {
                case '0': await SendRaw("40"); break;                         // Engine.IO open → join "/"
                case '2': await SendRaw("3"); break;                          // ping → pong
                case '4':
                    if (packet.StartsWith("40")) { Connected = true; joined.TrySetResult(true); }
                    else if (packet.StartsWith("44")) joined.TrySetException(new Exception("Socket.IO refused: " + packet.Substring(2)));
                    else if (packet.StartsWith("42") && TryParseEvent(packet.Substring(2), out var name, out var data))
                        EventReceived?.Invoke(name, data);
                    break;
            }
        }

        /// <summary>Splits a Socket.IO event payload <c>["name",{...}]</c> into its name and data JSON ("" if none).</summary>
        public static bool TryParseEvent(string payload, out string name, out string data)
        {
            name = data = null;
            int open = payload.IndexOf('"');
            if (!payload.StartsWith("[") || open < 0) return false;
            int close = payload.IndexOf('"', open + 1);
            if (close < 0) return false;
            name = payload.Substring(open + 1, close - open - 1);
            int end = payload.LastIndexOf(']');
            int comma = payload.IndexOf(',', close);
            data = comma > 0 && comma < end ? payload.Substring(comma + 1, end - comma - 1).Trim() : "";
            return true;
        }

        public void Dispose()
        {
            Connected = false;
            cancel?.Cancel();
            try { socket?.Abort(); } catch (Exception) { }
            socket?.Dispose();
            socket = null;
        }
    }

    /// <summary>Minimal JSON writing for hand-built request bodies.</summary>
    public static class Json
    {
        public static string Quote(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}

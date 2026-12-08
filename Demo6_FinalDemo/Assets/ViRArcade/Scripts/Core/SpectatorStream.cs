using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace ViR
{
    /// <summary>
    /// SPECTATOR VIEW for a laptop, no headset needed: the headset serves a little web page on the local
    /// Wi-Fi (http://&lt;headset address&gt;:8090). Open it in any browser on the same network and you watch the
    /// room live from a spectator camera that follows the player (behind them, from above, or through their
    /// eyes; pick on the page). Your own avatar shows in the spectator shots, and so does your friend's.
    ///
    /// The camera only renders while someone is watching (about 15 frames a second, small and JPEG-encoded off
    /// the main thread), so it costs nothing when nobody is. Video only (no sound).
    /// </summary>
    public class SpectatorStream : MonoBehaviour
    {
        public const int Port = 8090;
        // Picture presets (picked on the page): width, height, frames a second, JPEG quality
        static readonly (int w, int h, int fps, int q, string name)[] Presets =
        {
            (640, 360, 15, 55, "Low"), (960, 540, 15, 72, "Medium"), (1280, 720, 20, 82, "High"), (1920, 1080, 20, 88, "Max"),
        };
        volatile int preset = 2;   // High by default
        int builtPreset = -1;
        int W => Presets[builtPreset < 0 ? preset : builtPreset].w;
        int H => Presets[builtPreset < 0 ? preset : builtPreset].h;
        int Fps => Presets[preset].fps;
        int Quality => Presets[preset].q;

        public static SpectatorStream Instance { get; private set; }
        /// <summary>The address to type into a laptop's browser, or "" if the server couldn't start.</summary>
        bool serving;
        /// <summary>The page's address (looked up fresh: the Wi-Fi address can arrive after the app starts).</summary>
        public string Url => serving ? $"http://{AirHockey.AirHockeyNet.LocalAddress()}:{Port}" : "";
        public int Watchers => Volatile.Read(ref watchers);

        public enum View { Follow, Above, Eyes, Wide }
        static readonly string[] ViewNames = { "Follow", "Above", "Player's eyes", "Wide" };
        volatile int view;

        Camera main, spec;
        RenderTexture rt;
        TcpListener listener;
        Thread acceptThread, encodeThread;
        volatile bool running;
        int watchers;
        float nextFrame;
        bool readbackBusy;
        Vector3 camPos;
        Quaternion camRot = Quaternion.identity;
        bool placed;

        // the newest frame (raw pixels to encode, then the JPEG to send)
        readonly object rawLock = new object(), jpgLock = new object();
        byte[] raw;
        bool rawFresh;
        int rawW, rawH, rawQ;
        byte[] jpg;
        int jpgSerial;
        readonly AutoResetEvent rawReady = new AutoResetEvent(false);

        void Start()
        {
            Instance = this;
            try
            {
                listener = new TcpListener(IPAddress.Any, Port);
                listener.Start();
                running = true;
                acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "SpectatorAccept" };
                acceptThread.Start();
                encodeThread = new Thread(EncodeLoop) { IsBackground = true, Name = "SpectatorEncode" };
                encodeThread.Start();
                serving = true;
                Debug.Log("[Spectator] Watch on a laptop (same Wi-Fi): " + Url);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Spectator] Couldn't start the spectator page: " + e.Message);
                running = false;
            }
        }

        void OnDestroy()
        {
            running = false;
            try { listener?.Stop(); } catch (Exception) { }
            rawReady.Set();
            if (rt != null) rt.Release();
            if (Instance == this) Instance = null;
        }

        // ---------------------------------------------------------------- the camera (main thread)

        void EnsureCamera()
        {
            if (main == null) main = Camera.main;
            if (main == null) return;
            if (spec != null && builtPreset == preset) return;
            // (re)make the picture at the chosen size
            if (rt != null) { if (spec != null) spec.targetTexture = null; rt.Release(); Destroy(rt); }
            builtPreset = preset;
            rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { name = "SpectatorView", antiAliasing = 4 };
            rt.Create();
            if (spec != null) { spec.targetTexture = rt; return; }
            var go = new GameObject("SpectatorCamera");
            spec = go.AddComponent<Camera>();
            spec.CopyFrom(main);
            spec.stereoTargetEye = StereoTargetEyeMask.None;   // its own picture, not the headset's
            spec.targetTexture = rt;
            spec.fieldOfView = 70f;
            spec.nearClipPlane = 0.05f;
            spec.enabled = false;
        }

        void LateUpdate()
        {
            if (!running) return;
            if (main == null) main = Camera.main;
            if (spec != null) spec.enabled = false;   // renders only on the frames we capture
            if (Watchers <= 0 || main == null) { placed = false; return; }
            EnsureCamera();
            if (spec == null) return;

            PlaceCamera();
            if (Time.unscaledTime < nextFrame || readbackBusy) return;
            nextFrame = Time.unscaledTime + 1f / Fps;
            // Your own body is hidden from your eyes, but a spectator should see you
            int ownBody = 1 << PlayerAvatars.OwnBodyLayer;
            spec.cullingMask = (View)view == View.Eyes ? main.cullingMask : main.cullingMask | ownBody;
            spec.clearFlags = main.clearFlags;
            spec.backgroundColor = main.backgroundColor;
            spec.enabled = true;   // draws this frame, then the readback picks it up
            readbackBusy = true;
            StartCoroutine(ReadBackAfterRender());
        }

        System.Collections.IEnumerator ReadBackAfterRender()
        {
            yield return new WaitForEndOfFrame();
            if (spec != null) spec.enabled = false;
            int fw = W, fh = H, fq = Quality;
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, req =>
            {
                readbackBusy = false;
                if (req.hasError) return;
                var data = req.GetData<byte>();
                lock (rawLock)
                {
                    if (raw == null || raw.Length != data.Length) raw = new byte[data.Length];
                    data.CopyTo(raw);
                    rawW = fw; rawH = fh; rawQ = fq;
                    rawFresh = true;
                }
                rawReady.Set();
            });
        }

        /// <summary>Puts the spectator camera where the chosen view wants it, smoothly.</summary>
        void PlaceCamera()
        {
            var head = main.transform;
            Vector3 hp = head.position;
            Vector3 fwd = head.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 pos; Quaternion rot;
            switch ((View)view)
            {
                case View.Eyes:
                    pos = hp; rot = head.rotation;
                    break;
                case View.Above:
                    pos = hp - fwd * 1.6f + Vector3.up * 3.2f;
                    rot = Quaternion.LookRotation(hp + fwd * 1.2f - Vector3.up * 1.2f - pos);
                    break;
                case View.Wide:
                    pos = hp - fwd * 4.5f + Vector3.up * 2.6f;
                    rot = Quaternion.LookRotation(hp + fwd * 1.5f - Vector3.up * 0.8f - pos);
                    break;
                default: // Follow: over your shoulder, so you see the player and what they're playing
                    pos = hp - fwd * 1.9f + Vector3.up * 0.75f + Vector3.Cross(Vector3.up, fwd) * 0.35f;
                    rot = Quaternion.LookRotation(hp + fwd * 1.4f - Vector3.up * 0.35f - pos);
                    break;
            }
            float k = (View)view == View.Eyes ? 0.5f : 0.12f;   // steadier than a real head: easier to watch
            if (!placed) { camPos = pos; camRot = rot; placed = true; }
            camPos = Vector3.Lerp(camPos, pos, k);
            camRot = Quaternion.Slerp(camRot, rot, k);
            spec.transform.SetPositionAndRotation(camPos, camRot);
        }

        // ---------------------------------------------------------------- JPEG encoding (its own thread)

        void EncodeLoop()
        {
            byte[] mine = null;
            int mw = 0, mh = 0, mq = 70;
            while (running)
            {
                rawReady.WaitOne(500);
                if (!running) break;
                lock (rawLock)
                {
                    if (!rawFresh) continue;
                    if (mine == null || mine.Length != raw.Length) mine = new byte[raw.Length];
                    Buffer.BlockCopy(raw, 0, mine, 0, raw.Length);
                    mw = rawW; mh = rawH; mq = rawQ;
                    rawFresh = false;
                }
                try
                {
                    var j = ImageConversion.EncodeArrayToJPG(mine, GraphicsFormat.R8G8B8A8_UNorm, (uint)mw, (uint)mh, 0, mq);
                    lock (jpgLock) { jpg = j; jpgSerial++; Monitor.PulseAll(jpgLock); }
                }
                catch (Exception e) { Debug.LogWarning("[Spectator] Encode failed: " + e.Message); }
            }
        }

        // ---------------------------------------------------------------- the web server (its own threads)

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); }
                catch (Exception) { if (!running) return; continue; }
                var t = new Thread(() => Serve(c)) { IsBackground = true, Name = "SpectatorClient" };
                t.Start();
            }
        }

        void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.NoDelay = true;
                    var s = client.GetStream();
                    string line = ReadLine(s);
                    // drain the headers
                    while (true) { var h = ReadLine(s); if (string.IsNullOrEmpty(h)) break; }
                    var parts = line.Split(' ');
                    string path = parts.Length > 1 ? parts[1] : "/";

                    if (path.StartsWith("/stream")) { Stream(s); return; }
                    if (path.StartsWith("/frame.jpg"))
                    {
                        Interlocked.Increment(ref watchers);
                        try
                        {
                            byte[] f = WaitFrame(-1, out _, 3000);
                            if (f == null) { Send(s, "503 Service Unavailable", "text/plain", Encoding.UTF8.GetBytes("No picture yet")); return; }
                            Send(s, "200 OK", "image/jpeg", f);
                        }
                        finally { Interlocked.Decrement(ref watchers); }
                        return;
                    }
                    if (path.StartsWith("/view/") && int.TryParse(path.Substring(6), out int v) && v >= 0 && v < ViewNames.Length)
                    {
                        view = v;
                        Send(s, "200 OK", "text/plain", Encoding.UTF8.GetBytes(ViewNames[v]));
                        return;
                    }
                    if (path.StartsWith("/quality/") && int.TryParse(path.Substring(9), out int qv) && qv >= 0 && qv < Presets.Length)
                    {
                        preset = qv;
                        Send(s, "200 OK", "text/plain", Encoding.UTF8.GetBytes(Presets[qv].name));
                        return;
                    }
                    if (path == "/" || path.StartsWith("/?") || path.StartsWith("/index"))
                    {
                        Send(s, "200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page()));
                        return;
                    }
                    Send(s, "404 Not Found", "text/plain", Encoding.UTF8.GetBytes("Not found"));
                }
                catch (Exception) { /* the browser went away */ }
            }
        }

        /// <summary>A live MJPEG stream: browsers show it in a plain &lt;img&gt; and keep it updating.</summary>
        void Stream(NetworkStream s)
        {
            Interlocked.Increment(ref watchers);
            try
            {
                var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: multipart/x-mixed-replace; boundary=frame\r\nCache-Control: no-cache, no-store\r\nPragma: no-cache\r\nConnection: close\r\nAccess-Control-Allow-Origin: *\r\n\r\n");
                s.Write(head, 0, head.Length);
                int last = -1;
                while (running)
                {
                    byte[] f = WaitFrame(last, out last, 2000);
                    if (f == null) continue;
                    var ph = Encoding.ASCII.GetBytes($"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {f.Length}\r\n\r\n");
                    s.Write(ph, 0, ph.Length);
                    s.Write(f, 0, f.Length);
                    s.Write(new byte[] { 13, 10 }, 0, 2);
                    s.Flush();
                }
            }
            finally { Interlocked.Decrement(ref watchers); }
        }

        byte[] WaitFrame(int after, out int serial, int timeoutMs)
        {
            lock (jpgLock)
            {
                if (jpgSerial == after || jpg == null) Monitor.Wait(jpgLock, timeoutMs);
                serial = jpgSerial;
                return jpgSerial == after ? null : jpg;
            }
        }

        static void Send(NetworkStream s, string status, string type, byte[] body)
        {
            var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-cache\r\nConnection: close\r\nAccess-Control-Allow-Origin: *\r\n\r\n");
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
            s.Flush();
        }

        static string ReadLine(NetworkStream s)
        {
            var sb = new StringBuilder();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0 || b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 4096) break;
            }
            return sb.ToString();
        }

        static string Page()
        {
            var qbuttons = new StringBuilder();
            for (int i = 0; i < Presets.Length; i++)
                qbuttons.Append($"<button data-q=\"{i}\"{(i == 2 ? " class=\"on\"" : "")}>{Presets[i].name}</button>");
            var buttons = new StringBuilder();
            for (int i = 0; i < ViewNames.Length; i++)
                buttons.Append($"<button data-v=\"{i}\"{(i == 0 ? " class=\"on\"" : "")}>{ViewNames[i]}</button>");
            return @"<!DOCTYPE html><html><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width,initial-scale=1"">
<title>Arcadium · Spectator</title>
<style>
html,body{margin:0;height:100%;background:#0b0614;color:#f3eaff;font-family:system-ui,-apple-system,Segoe UI,sans-serif}
body{display:flex;flex-direction:column}
header{display:flex;align-items:center;gap:14px;padding:10px 16px;flex-wrap:wrap}
h1{font-size:18px;margin:0;letter-spacing:.08em;color:#ff7ad9}
.live{font-size:12px;font-weight:700;color:#0b0614;background:#ff4d6d;border-radius:4px;padding:2px 7px}
.live.off{background:#6b5b85}
nav{margin-left:auto;display:flex;gap:6px;flex-wrap:wrap}
button{background:#1d1233;color:#f3eaff;border:1px solid #4b3375;border-radius:6px;padding:7px 12px;font-size:14px;cursor:pointer}
button.on{background:#7b3fe4;border-color:#b48cff}
main{flex:1;display:flex;align-items:center;justify-content:center;min-height:0;padding:0 12px 12px}
img{max-width:100%;max-height:100%;aspect-ratio:16/9;background:#000;border-radius:8px}
img.flip{transform:scaleY(-1)}
#msg{font-size:13px;color:#b9a6ff}
.sep{font-size:12px;color:#b9a6ff;margin:0 2px 0 10px;align-self:center}
</style></head><body>
<header><h1>ARCADIUM</h1><span id=""live"" class=""live off"">CONNECTING</span><span id=""msg""></span>
<nav>" + buttons + @"<span class=""sep"">Quality</span>" + qbuttons + @"<button id=""flip"" title=""If the picture is upside down"">Flip</button><button id=""fs"">Full screen</button></nav></header>
<main><img id=""v"" alt=""Live view""></main>
<script>
const img=document.getElementById('v'),live=document.getElementById('live'),msg=document.getElementById('msg');
function start(){img.src='/stream?'+Date.now();}
img.onload=()=>{live.textContent='LIVE';live.className='live';msg.textContent='';};
img.onerror=()=>{live.textContent='RECONNECTING';live.className='live off';msg.textContent='Is the headset awake and in the arcade?';setTimeout(start,2000);};
document.querySelectorAll('button[data-v]').forEach(b=>b.onclick=()=>{fetch('/view/'+b.dataset.v);document.querySelectorAll('button[data-v]').forEach(x=>x.classList.toggle('on',x===b));});
document.querySelectorAll('button[data-q]').forEach(b=>b.onclick=()=>{fetch('/quality/'+b.dataset.q);document.querySelectorAll('button[data-q]').forEach(x=>x.classList.toggle('on',x===b));});
document.getElementById('flip').onclick=()=>img.classList.toggle('flip');
document.getElementById('fs').onclick=()=>(img.requestFullscreen||img.webkitRequestFullscreen).call(img);
start();
</script></body></html>";
        }
    }
}

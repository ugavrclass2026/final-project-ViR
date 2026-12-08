using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace ViR
{
    /// <summary>
    /// Your Wii Balance Board, live in the headset. Boards talk Bluetooth to the M5StickC
    /// (hardware/balance_board/BalanceBridge), the StickC talks USB to the Mac, and the Mac relay
    /// (hardware/balance_board/board_relay.py) hands boards out to headsets, first come first served.
    ///
    /// When you choose to use a board (the start menu), the headset asks the relay for one every second
    /// ("CLAIM id"): over Wi-Fi (UDP to port 47813: broadcast, plus straight to the relay once its hello is
    /// heard) and over the USB cable when plugged in (TCP 127.0.0.1:47812 through `adb reverse`). The relay
    /// answers GRANT (that board is yours, and its readings come only to you), BUSY (every board is taken:
    /// you need another board) or NONE (no board turned on). Readings are "BB ms tl tr bl br" lines.
    ///
    /// <see cref="Motion"/> turns the readings into what games use: are you on the board, where your weight
    /// is (left/right, toes/heels), marching steps, and hops.
    /// </summary>
    public class BalanceBoard : MonoBehaviour
    {
        public const int UdpPort = 47811, TcpPort = 47812, ClaimPort = 47813;

        public enum State { Off, Searching, NoBoard, Busy, Connected }

        public static BalanceBoard Instance { get; private set; }

        /// <summary>You chose to use a board (the start menu).</summary>
        public bool Wanted { get; private set; }
        public State Status { get; private set; } = State.Off;
        /// <summary>Your board's number at the relay (1, 2, ...), once connected.</summary>
        public int BoardNumber { get; private set; }
        /// <summary>How many boards are turned on at the relay.</summary>
        public int BoardsOn { get; private set; }
        /// <summary>Readings arriving right now (within the last half second).</summary>
        public bool Live => Time.realtimeSinceStartup - lastSample < 0.5f;
        /// <summary>"Wi-Fi", "USB" or "" (nothing yet).</summary>
        public string Source { get; private set; } = "";
        public BoardMotion Motion { get; } = new BoardMotion();

        readonly ConcurrentQueue<(long ms, float tl, float tr, float bl, float br, string src)> inbox = new ConcurrentQueue<(long, float, float, float, float, string)>();
        readonly ConcurrentQueue<string> replies = new ConcurrentQueue<string>();
        float lastSample = -100f, lastReply = -100f, lastGrant = -100f, claimAt;
        long lastMs = -1;
        string id;
        Thread udpThread, tcpThread;
        volatile bool running;
        volatile UdpClient udp;
        volatile NetworkStream usb;
        volatile string relayIp;

        /// <summary>The one board receiver (made on first use, while playing).</summary>
        public static BalanceBoard Ensure()
        {
            if (Instance != null || !Application.isPlaying) return Instance;
            var go = new GameObject("BalanceBoard");
            DontDestroyOnLoad(go);
            return Instance = go.AddComponent<BalanceBoard>();
        }

        /// <summary>Start asking the relay for a board (and keep asking while you want one).</summary>
        public void Connect()
        {
            Wanted = true;
            Status = State.Searching;
            claimAt = 0f;
        }

        /// <summary>No board: give it back so someone else can use it.</summary>
        public void Disconnect()
        {
            if (Wanted) Send("RELEASE " + id);
            Wanted = false;
            Status = State.Off;
            BoardNumber = 0;
            Motion.Lost();
        }

        /// <summary>One line for menus: where the connection is up to.</summary>
        public string StatusLine => Status switch
        {
            State.Searching => "Looking for the M5 stick... Join the ViR-Arcade Wi-Fi (password arcade1234).",
            State.NoBoard => "Found the M5 stick, but no board is paired with it. Press the red SYNC button in the board's battery compartment.",
            State.Busy => BoardsOn == 1 ? "Someone else is using the board. You need another Wii board to connect."
                                        : $"All {BoardsOn} boards are in use. You need another Wii board to connect.",
            State.Connected => Live ? $"Connected: board {BoardNumber} ({Source})." : $"Connected to board {BoardNumber}. Waiting for its readings...",
            _ => "No board.",
        };

        void Awake()
        {
            id = SystemInfo.deviceUniqueIdentifier;
            if (string.IsNullOrEmpty(id) || id == SystemInfo.unsupportedIdentifier) id = Guid.NewGuid().ToString("N");
            id = id.Replace(" ", "");
            if (id.Length > 16) id = id.Substring(0, 16);
            // Your calibration from setup / Settings (so games never stop to calibrate)
            Motion.Import(PlayerPrefs.GetString(CalKey, ""));
            savedCal = Motion.CalibrationCount;
        }

        const string CalKey = "ViR.BoardCalibration";
        int savedCal;

        void OnEnable()
        {
            running = true;
            udpThread = new Thread(UdpLoop) { IsBackground = true, Name = "BalanceBoardUdp" };
            udpThread.Start();
            tcpThread = new Thread(TcpLoop) { IsBackground = true, Name = "BalanceBoardTcp" };
            tcpThread.Start();
        }

        void OnDisable()
        {
            if (Wanted) Send("RELEASE " + id);
            running = false;
            try { udp?.Close(); } catch { }
            try { usb?.Close(); } catch { }
        }

        void OnApplicationPause(bool paused) { if (paused && Wanted) Send("RELEASE " + id); else if (!paused && Wanted) claimAt = 0f; }

        void Update()
        {
            float now = Time.realtimeSinceStartup;
            while (replies.TryDequeue(out var line))
            {
                if (!TryParseReply(line, id, out var kind, out int board, out int on)) continue;
                lastReply = now;
                BoardsOn = on;
                if (!Wanted) continue;
                switch (kind)
                {
                    case "GRANT": Status = State.Connected; BoardNumber = board; lastGrant = now; break;
                    case "BUSY": if (now - lastGrant > 2.5f) { Status = State.Busy; BoardNumber = 0; } break;
                    case "NONE": if (now - lastGrant > 2.5f) { Status = State.NoBoard; BoardNumber = 0; } break;
                    case "HELLO": if (Status == State.Searching) claimAt = 0f; break; // found the relay: ask right away
                }
            }
            while (inbox.TryDequeue(out var s))
            {
                if (!Wanted) continue;
                // The same reading can come over Wi-Fi and USB: keep each once (a restarted StickC counts from 0 again)
                if (s.ms <= lastMs && lastMs - s.ms < 5000) continue;
                lastMs = s.ms;
                Motion.Add(now, s.tl, s.tr, s.bl, s.br);
                lastSample = now;
                Source = s.src;
            }
            if (!Live) Motion.Lost();
            if (Motion.CalibrationCount != savedCal)
            {
                savedCal = Motion.CalibrationCount;
                PlayerPrefs.SetString(CalKey, Motion.Export());
                PlayerPrefs.Save();
            }
            if (!Wanted) return;
            if (now - lastReply > 4f) Status = State.Searching;
            else if (Status == State.Connected && now - lastGrant > 4f) Status = State.Searching;
            if (now >= claimAt)
            {
                claimAt = now + 1f;
                Send("CLAIM " + id);
            }
        }

        /// <summary>To the relay, every way we can reach it.</summary>
        void Send(string line)
        {
            var bytes = System.Text.Encoding.ASCII.GetBytes(line + "\n");
            try
            {
                var u = udp;
                if (u != null)
                {
                    u.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, ClaimPort));
                    string ip = relayIp;
                    if (ip != null) u.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Parse(ip), ClaimPort));
                }
            }
            catch (Exception) { }
            try { usb?.Write(bytes, 0, bytes.Length); } catch (Exception) { }
        }

        // ---------------------------------------------------------------- parsing (pure, for tests)

        /// <summary>Parses "BB ms tl tr bl br".</summary>
        public static bool TryParse(string line, out float tl, out float tr, out float bl, out float br) =>
            TryParse(line, out _, out tl, out tr, out bl, out br);

        public static bool TryParse(string line, out long ms, out float tl, out float tr, out float bl, out float br)
        {
            ms = 0;
            tl = tr = bl = br = 0f;
            if (string.IsNullOrEmpty(line)) return false;
            var p = line.Trim().Split(' ');
            if (p.Length < 6 || p[0] != "BB") return false;
            var ci = CultureInfo.InvariantCulture;
            long.TryParse(p[1], NumberStyles.Integer, ci, out ms);
            return float.TryParse(p[2], NumberStyles.Float, ci, out tl) && float.TryParse(p[3], NumberStyles.Float, ci, out tr)
                && float.TryParse(p[4], NumberStyles.Float, ci, out bl) && float.TryParse(p[5], NumberStyles.Float, ci, out br);
        }

        /// <summary>
        /// Parses the relay's "BOARD ..." lines: HELLO (for everyone), or GRANT / BUSY / NONE meant for this
        /// headset (lines for other headsets return false).
        /// </summary>
        public static bool TryParseReply(string line, string myId, out string kind, out int board, out int boardsOn)
        {
            kind = ""; board = 0; boardsOn = 0;
            if (string.IsNullOrEmpty(line)) return false;
            var p = line.Trim().Split(' ');
            if (p.Length < 2 || p[0] != "BOARD") return false;
            kind = p[1];
            if (kind == "HELLO") return p.Length >= 3 && int.TryParse(p[2], out boardsOn);
            if (p.Length < 3 || p[2] != myId) return false;
            switch (kind)
            {
                case "GRANT": return p.Length >= 5 && int.TryParse(p[3], out board) && int.TryParse(p[4], out boardsOn);
                case "BUSY": return p.Length >= 4 && int.TryParse(p[3], out boardsOn);
                case "NONE": return true;
                default: return false;
            }
        }

        // ---------------------------------------------------------------- receiving (background threads)

        void Take(string text, string src, IPAddress from)
        {
            foreach (var line in text.Split('\n'))
            {
                if (line.StartsWith("BOARD"))
                {
                    if (from != null && !IPAddress.IsLoopback(from)) relayIp = from.ToString();
                    replies.Enqueue(line);
                }
                else if (TryParse(line, out long ms, out var a, out var b, out var c, out var d)) inbox.Enqueue((ms, a, b, c, d, src));
            }
        }

        void UdpLoop()
        {
            while (running)
            {
                try
                {
                    var u = new UdpClient(AddressFamily.InterNetwork);
                    u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    u.EnableBroadcast = true;
                    u.Client.Bind(new IPEndPoint(IPAddress.Any, UdpPort));
                    udp = u;
                    var any = new IPEndPoint(IPAddress.Any, 0);
                    while (running)
                    {
                        var data = u.Receive(ref any);
                        Take(System.Text.Encoding.ASCII.GetString(data), "Wi-Fi", any.Address);
                    }
                }
                catch (Exception)
                {
                    try { udp?.Close(); } catch { }
                    udp = null;
                    if (running) Thread.Sleep(2000);
                }
            }
        }

        /// <summary>USB: the relay serves TCP on the Mac; `adb reverse` makes it 127.0.0.1 on the Quest.</summary>
        void TcpLoop()
        {
            while (running)
            {
                try
                {
                    using var client = new TcpClient();
                    var connect = client.ConnectAsync(IPAddress.Loopback, TcpPort);
                    if (!connect.Wait(1500) || !client.Connected) { Thread.Sleep(2500); continue; }
                    client.NoDelay = true;
                    var stream = client.GetStream();
                    usb = stream;
                    using var reader = new StreamReader(stream, System.Text.Encoding.ASCII);
                    while (running)
                    {
                        string line = reader.ReadLine();
                        if (line == null) break;
                        Take(line, "USB", null);
                    }
                }
                catch (Exception) { }
                usb = null;
                if (running) Thread.Sleep(2500);
            }
        }
    }


    /// <summary>
    /// What you're doing on the balance board, from its four corner sensors. Pure, for tests.
    /// The sensors' units don't matter: everything is relative (to the empty board and to your own weight).
    ///
    /// Every board's four sensors read a little differently, and every player stands a little differently,
    /// so the board is <b>calibrated</b> once, in setup or Settings (<see cref="BeginCalibration"/>): stand still
    /// (your weight and your own middle), jump, weight on your right foot, your left foot, lean forward, lean back.
    /// Those four directions are LEARNED, so it doesn't matter which way round the board is on the floor: your
    /// right foot is right and leaning forward is forward (never "left = back"). After that every number is
    /// relative to you: a lean all the way over reads ±1 whether you're a kid or an adult. The calibration is
    /// saved (<see cref="Export"/> / <see cref="Import"/>) so games never stop to ask again.
    ///
    ///   • <see cref="OnBoard"/>: someone's standing on it (and stays true through a hop).
    ///   • <see cref="Airborne"/>: your feet are off the board right now (a jump in progress).
    ///   • <see cref="Cop"/>: raw centre of pressure. x = -1 left … +1 right; y = -1 heels … +1 toes.
    ///   • <see cref="Tilt"/>: your lean right now, -1..1 of your own range (quick: for steering).
    ///   • <see cref="LeanX"/> / <see cref="LeanY"/>: your lean averaged over a moment (marching evens out).
    ///   • Marching in place rocks your weight from foot to foot: each rock is a <see cref="Steps"/>, and
    ///     <see cref="Cadence"/> is steps per second.
    ///   • A jump counts in <see cref="Hops"/> the moment both feet leave the board.
    /// </summary>
    public class BoardMotion
    {
        public bool OnBoard { get; private set; }
        public bool Airborne { get; private set; }
        public Vector2 Cop { get; private set; }
        public float LeanX { get; private set; }
        public float LeanY { get; private set; }
        /// <summary>Your lean right now, -1..1 of your own calibrated range, with a small dead zone in the middle.</summary>
        public Vector2 Tilt { get; private set; }
        /// <summary>Your weight as a fraction of your standing weight (1 = standing still).</summary>
        public float Load { get; private set; }
        public int Steps { get; private set; }
        public int Hops { get; private set; }
        public float Cadence { get; private set; }
        /// <summary>The foot your weight's on: -1 left, +1 right, 0 both.</summary>
        public int Foot { get; private set; }
        public float LastStepTime => lastStepT;
        /// <summary>When the last jump took off.</summary>
        public float LastHopTime { get; private set; } = -10f;
        public bool Marching(float now) => OnBoard && Cadence >= 1.4f && now - lastStepT < StopAfter;
        public float StopAfter => Mathf.Clamp((lastStepT - prevStepT) * 1.4f, 0.4f, 0.7f);

        // ---- calibration
        enum Cal { None, Stand, Jump, Right, Left, Front, Back }
        public const int CalibSteps = 6;
        Cal cal = Cal.None;
        public bool Calibrated { get; private set; }
        public bool Calibrating => cal != Cal.None;
        /// <summary>Your standing weight (sensor units), once calibrated.</summary>
        public float Weight { get; private set; }
        /// <summary>Where your weight sits when you stand "straight" (the board's and your own bias).</summary>
        public Vector2 Center { get; private set; }
        public float RangeL { get; private set; } = 1f;
        public float RangeR { get; private set; } = 1f;
        public float RangeF { get; private set; } = 0.35f;
        public float RangeB { get; private set; } = 0.35f;
        /// <summary>Your right (x) and your forward (y) as directions on the board's own sensor grid.</summary>
        public Vector2 AxisX { get; private set; } = Vector2.right;
        public Vector2 AxisY { get; private set; } = Vector2.up;
        /// <summary>Goes up each time a calibration finishes (so the board can save it).</summary>
        public int CalibrationCount { get; private set; }
        /// <summary>What to tell the player during calibration.</summary>
        public string CalibPrompt { get; private set; } = "";
        /// <summary>0..1 through the current calibration step.</summary>
        public float CalibProgress { get; private set; }
        /// <summary>1..6: which calibration step (for a step counter).</summary>
        public int CalibStep => (int)cal;
        /// <summary>Calibrated, but whoever's on the board now weighs quite differently: someone new.</summary>
        public bool NewRider => Calibrated && OnBoard && !Airborne && stand > 0f && Weight > 0f && Mathf.Abs(stand / Weight - 1f) > 0.25f && onSince > 0f && lastT - onSince > 2f;

        float calT0, calStart, calAcc, calMin, calMax;
        Vector2 calCop; float calW; int calN; int calHops; bool calJumped;
        Vector2 calVec, vRight, vLeft, vFront, vBack;
        string calBackup;
        bool needCentre;

        const float CadenceWindow = 1.4f;
        readonly float[] baseline = { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };
        float peak, stand, noise = 1f, lastTotal = float.NaN, lastT = float.NaN;
        float lastStepT = -10f, offAt = -10f, onSince = -1f;
        bool touching;
        Vector2 lastCentred;
        readonly System.Collections.Generic.Queue<float> stepTimes = new System.Collections.Generic.Queue<float>();
        readonly System.Collections.Generic.List<Vector2> sideHistory = new System.Collections.Generic.List<Vector2>();
        float prevStepT = -10f;

        /// <summary>Start calibrating for whoever's (about to be) on the board.</summary>
        public void BeginCalibration()
        {
            if (cal == Cal.None) calBackup = Calibrated ? Export() : "";
            cal = Cal.Stand;
            Calibrated = false;
            Center = Vector2.zero; RangeL = RangeR = 1f; RangeF = RangeB = 0.35f; Weight = 0f;
            AxisX = Vector2.right; AxisY = Vector2.up;
            calStart = calT0 = float.IsNaN(lastT) ? 0f : lastT;
            calN = 0; calW = 0; calCop = Vector2.zero;
            CalibProgress = 0f;
            CalibPrompt = "Step onto the board and stand still";
        }

        /// <summary>Give up on calibrating (keeps the raw readings).</summary>
        public void CancelCalibration()
        {
            if (cal == Cal.None) return;
            cal = Cal.None;
            CalibPrompt = "";
            if (!string.IsNullOrEmpty(calBackup)) Import(calBackup);   // keep the one you had
        }

        /// <summary>The calibration as one line of text (to save).</summary>
        public string Export()
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            float[] v = { Weight, Center.x, Center.y, AxisX.x, AxisX.y, AxisY.x, AxisY.y, RangeL, RangeR, RangeF, RangeB };
            return "b1;" + string.Join(";", System.Array.ConvertAll(v, f => f.ToString("R", c)));
        }

        /// <summary>A saved calibration back (false if it doesn't read).</summary>
        public bool Import(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.StartsWith("b1;")) return false;
            var parts = s.Substring(3).Split(';');
            if (parts.Length != 11) return false;
            var v = new float[11];
            for (int i = 0; i < 11; i++)
                if (!float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v[i])) return false;
            Weight = v[0]; Center = new Vector2(v[1], v[2]);
            AxisX = new Vector2(v[3], v[4]); AxisY = new Vector2(v[5], v[6]);
            RangeL = v[7]; RangeR = v[8]; RangeF = v[9]; RangeB = v[10];
            stand = Weight;
            Calibrated = true;
            return true;
        }

        public void Add(float t, float tl, float tr, float bl, float br)
        {
            float dt = float.IsNaN(lastT) ? 0.02f : Mathf.Clamp(t - lastT, 0.001f, 0.2f);
            lastT = t;
            float[] raw = { tl, tr, bl, br };
            for (int i = 0; i < 4; i++) baseline[i] = Mathf.Min(baseline[i], raw[i]);
            float a = Mathf.Max(0, tl - baseline[0]), b = Mathf.Max(0, tr - baseline[1]);
            float c = Mathf.Max(0, bl - baseline[2]), d = Mathf.Max(0, br - baseline[3]);
            float total = a + b + c + d;

            if (!float.IsNaN(lastTotal) && !touching) noise = Mathf.Lerp(noise, Mathf.Max(0.5f, Mathf.Abs(total - lastTotal)), 0.05f);
            lastTotal = total;
            peak = Mathf.Max(peak * (1f - 0.002f * dt), total);
            float refW = Calibrated ? Mathf.Min(Weight, peak) : peak;
            bool wasTouching = touching;
            // A little hysteresis: on at 30% of your weight, off below 20%
            touching = peak > 30f * noise && total > (wasTouching ? 0.2f : 0.3f) * refW;
            if (touching && stand <= 0f) stand = total;
            if (touching && !Airborne) stand = Mathf.Lerp(stand, total, Mathf.Clamp01(dt / 2.5f));
            float w = Calibrated ? Weight : stand;
            Load = w > 0f ? total / w : 0f;

            if (!touching)
            {
                if (wasTouching)
                {
                    offAt = t;
                    // Both feet left at once from the middle of the board: a jump (stepping off goes one foot at a time)
                    bool centred = Mathf.Abs(lastCentred.x) < 0.55f;
                    if (centred && t - LastHopTime > 0.3f) { Airborne = true; Hops++; LastHopTime = t; }
                }
                // Up for a whole second: that wasn't a hop, you stepped off
                if (Airborne && t - offAt > 1.0f) Airborne = false;
                OnBoard = Airborne;
                if (!OnBoard) onSince = -1f;
                Cop = Vector2.zero;
                Foot = 0;
                Tilt = Vector2.Lerp(Tilt, Vector2.zero, Mathf.Clamp01(dt / 0.15f));
                DecayCadence(t);
                CalibrationTick(t, dt, false, total, Vector2.zero);
                return;
            }
            Airborne = false;
            OnBoard = true;
            if (onSince < 0f) onSince = t;

            var cop = new Vector2(((b + d) - (a + c)) / total, ((a + b) - (c + d)) / total);
            // Turned to your own right / forward (however the board sits on the floor)
            Cop = new Vector2(Vector2.Dot(cop, AxisX), Vector2.Dot(cop, AxisY));
            Vector2 off = cop - Center;
            Vector2 cen = new Vector2(Vector2.Dot(off, AxisX), Vector2.Dot(off, AxisY));
            lastCentred = cen;
            // Your own range: all the way over is ±1
            float nx = cen.x < 0f ? cen.x / RangeL : cen.x / RangeR;
            float ny = !Calibrated ? cen.y : cen.y < 0f ? cen.y / RangeB : cen.y / RangeF;
            nx = Mathf.Clamp(nx, -1.3f, 1.3f);
            ny = Mathf.Clamp(ny, -1.3f, 1.3f);

            sideHistory.Add(new Vector2(t, nx));
            if (sideHistory.Count > 600 || (sideHistory.Count > 0 && t - sideHistory[0].x > 3f)) sideHistory.RemoveAt(0);
            float window = Cadence > 0f && t - lastStepT < 1.5f ? Mathf.Clamp(lastStepT - prevStepT, 0.3f, 1.2f) * 2f : 0.7f;
            float sum = 0f; int count = 0;
            for (int i = sideHistory.Count - 1; i >= 0 && t - sideHistory[i].x <= window; i--) { sum += sideHistory[i].y; count++; }
            LeanX = count > 0 ? sum / count : nx;
            LeanY = Mathf.Lerp(LeanY, ny, Mathf.Clamp01(dt / 0.35f));
            // Steering: quick, with a dead zone so standing "straight" really is straight
            var raw2 = new Vector2(Mathf.Clamp(nx, -1f, 1f), Mathf.Clamp(ny, -1f, 1f));
            float dz = Calibrated ? 0.15f : 0.08f;
            var shaped = new Vector2(DeadZone(raw2.x, dz), DeadZone(raw2.y, dz));
            Tilt = Vector2.Lerp(Tilt, shaped, Mathf.Clamp01(dt / 0.08f));

            // Marching: your weight rocks from one foot to the other (a quarter of your lean range either side)
            float stepAt = Calibrated ? 0.25f : 0.1f;
            float rel = nx - LeanX;
            int foot = rel > stepAt ? 1 : rel < -stepAt ? -1 : Foot;
            if (foot != 0 && foot != Foot)
            {
                if (Foot != 0 && t - lastStepT > 0.15f) { Steps++; stepTimes.Enqueue(t); prevStepT = lastStepT; lastStepT = t; }
                Foot = foot;
            }
            DecayCadence(t);
            CalibrationTick(t, dt, true, total, cop);
        }

        static float DeadZone(float v, float dz) => Mathf.Abs(v) < dz ? 0f : Mathf.Sign(v) * (Mathf.Abs(v) - dz) / (1f - dz);

        void CalibrationTick(float t, float dt, bool on, float total, Vector2 cop)
        {
            if (cal == Cal.None) return;
            // Stepped off part way: start over
            if (!OnBoard && cal != Cal.Jump && cal != Cal.Stand && t - offAt > 1.2f) { BeginCalibration(); return; }
            switch (cal)
            {
                case Cal.Stand:
                    CalibPrompt = "Stand still in the middle of the board";
                    if (!on) { calN = 0; calW = 0; calCop = Vector2.zero; calT0 = t; CalibProgress = 0f; CalibPrompt = "Step onto the board and stand still"; break; }
                    // Still: your weight and where it sits stay put. Any wobble starts the count again.
                    if (calN > 10)
                    {
                        float mw = calW / calN; Vector2 mc = calCop / calN;
                        if (Mathf.Abs(total / mw - 1f) > 0.15f || (cop - mc).magnitude > 0.1f) { calN = 0; calW = 0; calCop = Vector2.zero; calT0 = t; }
                    }
                    calN++; calW += total; calCop += cop;
                    CalibProgress = Mathf.Clamp01((t - calT0) / 1.5f);
                    if (t - calT0 >= 1.5f && calN > 20)
                    {
                        Weight = calW / calN; Center = calCop / calN; stand = Weight;
                        NextStep(Cal.Jump, t);
                    }
                    break;
                case Cal.Jump:
                    CalibPrompt = "JUMP! (both feet off, land back on the board)";
                    if (Hops != calHops) calJumped = true;
                    CalibProgress = calJumped ? 1f : Mathf.Clamp01((t - calT0) / 8f);
                    // Landed after the jump (or didn't want to jump: carry on after 8 s)
                    if ((calJumped && on && !Airborne && t - LastHopTime > 0.4f) || t - calT0 > 8f) NextStep(Cal.Right, t);
                    break;
                case Cal.Right:
                case Cal.Left:
                case Cal.Front:
                case Cal.Back:
                    {
                        CalibPrompt = cal switch
                        {
                            Cal.Right => "Put your weight on your RIGHT foot",
                            Cal.Left => "Now your weight on your LEFT foot",
                            Cal.Front => "Lean FORWARD (onto your toes)",
                            _ => "Lean BACK (onto your heels)",
                        };
                        if (!on) break;
                        // How far your weight has moved from your middle, and which way: held for a second
                        Vector2 d = cop - Center;
                        // Each one starts from standing straight (so it can't pick up the last one)
                        if (needCentre)
                        {
                            if (d.magnitude < 0.05f) { needCentre = false; calAcc = t; }
                            else { CalibPrompt = "Stand straight in the middle again…"; CalibProgress = 0f; break; }
                        }
                        if (d.magnitude < 0.06f) { calAcc = t; calVec = Vector2.zero; CalibProgress = 0f; break; }
                        if (d.magnitude > calVec.magnitude) calVec = d;
                        CalibProgress = Mathf.Clamp01((t - calAcc) / 1.0f);
                        if (t - calAcc < 1.0f) break;
                        switch (cal)
                        {
                            case Cal.Right: vRight = calVec; NextStep(Cal.Left, t); break;
                            case Cal.Left: vLeft = calVec; NextStep(Cal.Front, t); break;
                            case Cal.Front: vFront = calVec; NextStep(Cal.Back, t); break;
                            default: vBack = calVec; FinishCalibration(); break;
                        }
                        break;
                    }
            }
        }

        /// <summary>
        /// Your right and forward from where your weight went: right = left foot → right foot, forward = heels →
        /// toes (kept square to right). Ranges are 70–80% of how far you went (nobody wants to strain to turn).
        /// </summary>
        void FinishCalibration()
        {
            Vector2 x = vRight - vLeft;
            AxisX = x.magnitude > 0.05f ? x.normalized : Vector2.right;
            Vector2 y = vFront - vBack;
            y -= Vector2.Dot(y, AxisX) * AxisX;
            Vector2 perp = new Vector2(-AxisX.y, AxisX.x);
            if (y.magnitude < 0.03f) y = Vector2.Dot(perp, vFront - vBack) >= 0f ? perp : -perp;
            AxisY = y.normalized;
            RangeR = Mathf.Clamp(Vector2.Dot(vRight, AxisX) * 0.7f, 0.06f, 0.8f);
            RangeL = Mathf.Clamp(-Vector2.Dot(vLeft, AxisX) * 0.7f, 0.06f, 0.8f);
            RangeF = Mathf.Clamp(Vector2.Dot(vFront, AxisY) * 0.8f, 0.06f, 0.8f);
            RangeB = Mathf.Clamp(-Vector2.Dot(vBack, AxisY) * 0.8f, 0.06f, 0.8f);
            cal = Cal.None;
            Calibrated = true;
            CalibProgress = 1f;
            CalibPrompt = "Calibrated!";
            CalibrationCount++;
        }

        void NextStep(Cal next, float t)
        {
            cal = next;
            calT0 = calAcc = t;
            calMin = 0f; calMax = 0f;
            calVec = Vector2.zero;
            needCentre = true;
            calHops = Hops; calJumped = false;
            CalibProgress = 0f;
        }

        void DecayCadence(float t)
        {
            while (stepTimes.Count > 0 && t - stepTimes.Peek() > CadenceWindow) stepTimes.Dequeue();
            Cadence = stepTimes.Count / CadenceWindow;
        }

        /// <summary>The board went quiet (relay stopped, out of range).</summary>
        public void Lost()
        {
            OnBoard = false;
            Airborne = false;
            touching = false;
            Cadence = 0f;
            stepTimes.Clear();
            sideHistory.Clear();
            Cop = Vector2.zero;
            Tilt = Vector2.zero;
        }
    }
}

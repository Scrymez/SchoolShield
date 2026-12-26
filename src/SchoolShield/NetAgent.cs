using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SchoolShield
{
    /// <summary>Сетевые настройки SchoolShield: ключ сети, порт и разрешён ли удалённый ввод. Лежат в net.json рядом с config.json.</summary>
    internal sealed class NetSettings
    {
        public string Key = "";
        public int Port = 47841;
        public bool AllowControl = true;

        public static string FilePath { get { return Path.Combine(Config.DataDir, "net.json"); } }

        public static NetSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = int.MaxValue;
                    NetSettings s = js.Deserialize<NetSettings>(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (s != null)
                    {
                        if (s.Key == null) s.Key = "";
                        s.Key = s.Key.Trim();
                        if (s.Port < 1024 || s.Port > 65535) s.Port = 47841;
                        return s;
                    }
                }
            }
            catch (Exception ex) { Log.Write("net", "net.json: " + ex.Message); }
            return new NetSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Config.DataDir);
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(FilePath, JsonPretty.Format(js.Serialize(this)), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("net", "Не удалось сохранить net.json: " + ex.Message); }
        }
    }

    /// <summary>Один найденный в сети компьютер.</summary>
    internal sealed class NetComputer
    {
        public string Host = "";
        public string Name = "";
        public string Version = "";
        public string Edition = "";
        public int Port = 47841;
        public string Fp = "";
        public bool KeyOk = true;
        public override string ToString() { return Name + " (" + Host + ")"; }
    }

    /// <summary>Ввод мыши и клавиатуры для управляемого компьютера: SendInput и мышиные события.</summary>
    internal static class NetInput
    {
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

        [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public INPUTUNION u; }

        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const uint ME_LEFTDOWN = 0x0002, ME_LEFTUP = 0x0004, ME_RIGHTDOWN = 0x0008, ME_RIGHTUP = 0x0010, ME_MIDDLEDOWN = 0x0020, ME_MIDDLEUP = 0x0040, ME_WHEEL = 0x0800;

        private static void Key(ushort vk, bool up)
        {
            List<INPUT> list = new List<INPUT>();
            INPUT i = new INPUT();
            i.type = INPUT_KEYBOARD;
            i.u.ki.wVk = vk;
            i.u.ki.wScan = 0;
            i.u.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0;
            list.Add(i);
            SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        private static void KeyDownUp(ushort vk) { Key(vk, false); Thread.Sleep(20); Key(vk, true); }

        /// <summary>Набирает текст как есть (Unicode, любой язык).</summary>
        public static void TypeText(string text)
        {
            foreach (char ch in text)
            {
                INPUT i = new INPUT();
                i.type = INPUT_KEYBOARD;
                i.u.ki.wVk = 0;
                i.u.ki.wScan = ch;
                i.u.ki.dwFlags = KEYEVENTF_UNICODE;
                INPUT[] down = new INPUT[] { i };
                SendInput(1, down, Marshal.SizeOf(typeof(INPUT)));
                i.u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
                INPUT[] up = new INPUT[] { i };
                SendInput(1, up, Marshal.SizeOf(typeof(INPUT)));
                Thread.Sleep(8);
            }
        }

        private static ushort? VkOf(string name)
        {
            switch (name)
            {
                case "return": case "enter": return 0x0D;
                case "tab": return 0x09;
                case "escape": case "esc": return 0x1B;
                case "backspace": return 0x08;
                case "delete": return 0x2E;
                case "left": return 0x25;
                case "up": return 0x26;
                case "right": return 0x27;
                case "down": return 0x28;
                case "home": return 0x24;
                case "end": return 0x23;
                case "prior": case "pageup": return 0x21;
                case "next": case "pagedown": return 0x22;
                case "insert": return 0x2D;
                case "space": return 0x20;
                case "ctrl": return 0x11;
                case "alt": return 0x12;
                case "shift": return 0x10;
            }
            if (name.Length == 1)
            {
                char c = char.ToUpperInvariant(name[0]);
                if (c >= 'A' && c <= 'Z') return (ushort)c;
                if (c >= '0' && c <= '9') return (ushort)c;
            }
            return null;
        }

        /// <summary>Сочетание вида «ctrl+shift+a»: нажать модификаторы, затем клавишу, затем отпустить в обратном порядке.</summary>
        public static bool Combo(string combo)
        {
            if (string.IsNullOrEmpty(combo)) return false;
            string[] parts = combo.ToLowerInvariant().Split('+');
            List<ushort> hold = new List<ushort>();
            ushort? main = null;
            foreach (string p in parts)
            {
                if (p.Length == 0) continue;
                ushort? vk = VkOf(p);
                if (vk == null) return false;
                if (p == "ctrl" || p == "alt" || p == "shift") hold.Add(vk.Value);
                else main = vk;
            }
            foreach (ushort h in hold) Key(h, false);
            if (main != null) KeyDownUp(main.Value);
            for (int i = hold.Count - 1; i >= 0; i--) Key(hold[i], true);
            return true;
        }

        public static bool Move(int x, int y) { return SetCursorPos(x, y); }

        public static void Button(int button, bool down)
        {
            uint flag = button == 2 ? (down ? ME_MIDDLEDOWN : ME_MIDDLEUP)
                       : button == 3 ? (down ? ME_RIGHTDOWN : ME_RIGHTUP)
                       : (down ? ME_LEFTDOWN : ME_LEFTUP);
            mouse_event(flag, 0, 0, 0, UIntPtr.Zero);
        }

        public static void Wheel(int steps)
        {
            mouse_event(ME_WHEEL, 0, 0, (uint)(steps * 120), UIntPtr.Zero);
        }
    }

    /// <summary>
    /// Сетевой агент Windows-версии: отвечает на широковещательный поиск по UDP и слушает HTTP на порту из net.json.
    /// Каждый запрос обязан нести общий ключ сети в заголовке X-SS-Key; без него — 403. Ввод мыши и клавиатуры —
    /// только когда в net.json AllowControl=true. Ничего не устанавливает и не меняет: фильтр 18+ — через панель администратора.
    /// </summary>
    internal static class NetAgent
    {
        public const int DiscoveryPort = 47840;
        private const string Magic = "SS-DISCOVER-1";
        public const string KeyHeader = "X-SS-Key";

        public static string Version
        {
            get
            {
                try
                {
                    string v = System.Diagnostics.FileVersionInfo.GetVersionInfo(System.Windows.Forms.Application.ExecutablePath).FileVersion;
                    if (!string.IsNullOrEmpty(v)) return v;
                }
                catch { }
                return "2.9.0";
            }
        }

        public static string Fingerprint(string key)
        {
            try
            {
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes("schoolshield-net:" + (key ?? "")));
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < 5; i++) sb.Append(hash[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        private static string Json(object o) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o); }

        private static Dictionary<string, object> JsonObj(byte[] data)
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> d = js.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(data));
                return d ?? new Dictionary<string, object>();
            }
            catch { return new Dictionary<string, object>(); }
        }

        // ------------------------------------------------------------------ состояние

        private static Dictionary<string, object> Status()
        {
            Config cfg = Config.Load();
            bool applied = false;
            try { applied = Protection.Configured(); } catch { }
            bool games = false;
            try { games = UserData.Load().BlockGames; } catch { }
            NetSettings s = NetSettings.Load();
            Dictionary<string, object> st = new Dictionary<string, object>();
            st["name"] = Environment.MachineName;
            st["version"] = Version;
            st["platform"] = "windows";
            st["edition"] = cfg != null && cfg.IsTeacher() ? "teacher" : "student";
            st["applied"] = applied;
            st["dns"] = cfg != null && cfg.Install != null ? (cfg.Install.Dns ?? "") : "";
            st["dns_live"] = applied;
            bool guard = false;
            try { guard = TeacherHost.GuardRunning(); } catch { }
            st["guard_running"] = guard;
            st["block_games"] = games;
            Rectangle scr = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            st["screen"] = scr.Width > 0 && scr.Height > 0;
            st["screen_width"] = scr.Width;
            st["screen_height"] = scr.Height;
            st["control_available"] = true;
            st["allow_control"] = s.AllowControl;
            st["time"] = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return st;
        }

        private static string[] Tail(int n)
        {
            try
            {
                string dir = Path.Combine(Config.DataDir, "logs");
                string best = null;
                DateTime bestTime = DateTime.MinValue;
                if (Directory.Exists(dir))
                {
                    foreach (string f in Directory.GetFiles(dir, "*.log"))
                    {
                        DateTime t = File.GetLastWriteTimeUtc(f);
                        if (t > bestTime) { bestTime = t; best = f; }
                    }
                }
                if (best == null)
                {
                    string plain = Path.Combine(Config.DataDir, "guard.log");
                    if (File.Exists(plain)) best = plain;
                }
                if (best == null) return new string[0];
                string[] all = File.ReadAllLines(best, Encoding.UTF8);
                int take = Math.Max(1, Math.Min(all.Length, n));
                string[] res = new string[take];
                Array.Copy(all, all.Length - take, res, 0, take);
                return res;
            }
            catch { return new string[0]; }
        }

        // ------------------------------------------------------------------ экран

        public static byte[] Capture(int quality)
        {
            Rectangle scr = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            int w = scr.Width, h = scr.Height;
            if (w <= 0 || h <= 0) return null;
            using (Bitmap full = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(full))
                    g.CopyFromScreen(scr.Left, scr.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
                Bitmap send = full;
                try
                {
                    if (w > 1280)
                    {
                        int nw = 1280, nh = (int)Math.Round(h * (1280.0 / w));
                        send = new Bitmap(nw, nh);
                        using (Graphics g2 = Graphics.FromImage(send))
                            g2.DrawImage(full, 0, 0, nw, nh);
                    }
                    using (MemoryStream ms = new MemoryStream())
                    {
                        ImageCodecInfo jpeg = null;
                        foreach (ImageCodecInfo ci in ImageCodecInfo.GetImageEncoders())
                            if (ci.FormatID == ImageFormat.Jpeg.Guid) jpeg = ci;
                        EncoderParameters ep = new EncoderParameters(1);
                        int q = Math.Max(20, Math.Min(90, quality <= 0 ? 60 : quality));
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)q);
                        if (jpeg != null) send.Save(ms, jpeg, ep);
                        else send.Save(ms, ImageFormat.Jpeg);
                        return ms.ToArray();
                    }
                }
                finally
                {
                    if (!object.ReferenceEquals(send, full)) send.Dispose();
                }
            }
        }

        // ------------------------------------------------------------------ ввод

        private static bool ApplyInput(Dictionary<string, object> body, out string error)
        {
            error = "";
            NetSettings s = NetSettings.Load();
            if (!s.AllowControl)
            {
                error = "Управление с консоли выключено в настройках этого компьютера (net.json: AllowControl=false).";
                return false;
            }
            string kind = body.ContainsKey("type") ? Convert.ToString(body["type"]) : "";
            Rectangle scr = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            double nx = 0.5, ny = 0.5;
            if (body.ContainsKey("nx")) double.TryParse(Convert.ToString(body["nx"]), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out nx);
            if (body.ContainsKey("ny")) double.TryParse(Convert.ToString(body["ny"]), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ny);
            int x = (int)Math.Round(Math.Min(1.0, Math.Max(0.0, nx)) * Math.Max(1, scr.Width - 1));
            int y = (int)Math.Round(Math.Min(1.0, Math.Max(0.0, ny)) * Math.Max(1, scr.Height - 1));
            int button = 1;
            if (body.ContainsKey("button")) int.TryParse(Convert.ToString(body["button"]), out button);

            switch (kind)
            {
                case "move":
                    NetInput.Move(x, y);
                    return true;
                case "down":
                    NetInput.Move(x, y);
                    NetInput.Button(button, true);
                    return true;
                case "up":
                    NetInput.Move(x, y);
                    NetInput.Button(button, false);
                    return true;
                case "click":
                    NetInput.Move(x, y);
                    NetInput.Button(button, true);
                    Thread.Sleep(20);
                    NetInput.Button(button, false);
                    return true;
                case "wheel":
                    int dy = 0;
                    if (body.ContainsKey("dy")) int.TryParse(Convert.ToString(body["dy"]), out dy);
                    if (dy == 0) return true;
                    NetInput.Wheel(dy > 0 ? -1 : 1);
                    return true;
                case "key":
                    string combo = body.ContainsKey("combo") ? Convert.ToString(body["combo"]) : "";
                    if (!NetInput.Combo(combo)) { error = "Недопустимое сочетание клавиш."; return false; }
                    return true;
                case "type":
                    string text = body.ContainsKey("text") ? Convert.ToString(body["text"]) : "";
                    if (text.Length > 2000) text = text.Substring(0, 2000);
                    NetInput.TypeText(text);
                    return true;
            }
            error = "Неизвестное действие.";
            return false;
        }

        // ------------------------------------------------------------------ агент

        private static bool KeyEquals(string got, string key)
        {
            if (got == null || key == null) return false;
            byte[] a = Encoding.UTF8.GetBytes(got), b = Encoding.UTF8.GetBytes(key);
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private sealed class Discovery
        {
            private readonly UdpClient udp;
            private readonly string name, fp;
            private readonly int port;
            private volatile bool stop;

            public Discovery(string name, int port, string fp)
            {
                this.name = name; this.port = port; this.fp = fp;
                udp = new UdpClient();
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            }

            public void Start()
            {
                Thread t = new Thread(delegate ()
                {
                    while (!stop)
                    {
                        try
                        {
                            IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                            byte[] data = udp.Receive(ref from);
                            if (data.Length == 0) continue;
                            string text = Encoding.UTF8.GetString(data).Trim();
                            if (text != Magic) continue;
                            JavaScriptSerializer js = new JavaScriptSerializer();
                            Dictionary<string, object> ans = new Dictionary<string, object>();
                            ans["ss"] = 1; ans["name"] = name; ans["version"] = Version;
                            ans["edition"] = Config.Load().IsTeacher() ? "teacher" : "student";
                            ans["port"] = port; ans["fp"] = fp;
                            byte[] outData = Encoding.UTF8.GetBytes(js.Serialize(ans));
                            udp.Send(outData, outData.Length, from);
                        }
                        catch (SocketException) { if (stop) break; Thread.Sleep(200); }
                        catch (ObjectDisposedException) { break; }
                        catch (Exception) { Thread.Sleep(100); }
                    }
                });
                t.IsBackground = true;
                t.Start();
            }

            public void Stop() { stop = true; try { udp.Close(); } catch { } }
        }

        public static int RunAgent()
        {
            NetSettings s = NetSettings.Load();
            if (string.IsNullOrEmpty(s.Key))
            {
                Console.Error.WriteLine("Ключ сети не задан. Впишите его в " + NetSettings.FilePath + ":\n  {\n    \"Key\": \"длинная-фраза-для-всей-школы\",\n    \"Port\": 47841,\n    \"AllowControl\": true\n  }\nи запустите снова: SchoolShield.exe --netagent");
                return 2;
            }
            bool createdNew;
            using (Mutex once = new Mutex(true, @"Local\SchoolShield.NetAgent", out createdNew))
            {
                if (!createdNew) return 0;
                string fp = Fingerprint(s.Key);
                Discovery disc = null;
                try { disc = new Discovery(Environment.MachineName, s.Port, fp); disc.Start(); }
                catch (Exception ex) { LoginError("UDP " + DiscoveryPort + ": " + ex.Message); }

                TcpListener listener = new TcpListener(IPAddress.Any, s.Port);
                try { listener.Start(); }
                catch (Exception ex) { LoginError("Порт " + s.Port + ": " + ex.Message); if (disc != null) disc.Stop(); return 2; }

                Log.Write("net", "Агент сети запущен, порт " + s.Port + ", поиск по UDP " + DiscoveryPort + ", удалённый ввод " + (s.AllowControl ? "разрешён" : "выключен"));
                try
                {
                    while (true)
                    {
                        TcpClient client = listener.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(delegate (object o) { Handle((TcpClient)o, s); }, client);
                    }
                }
                catch (Exception ex) { Log.Write("net", "Агент остановлен: " + ex.Message); }
                finally { if (disc != null) disc.Stop(); try { listener.Stop(); } catch { } }
                return 0;
            }
        }

        private static void LoginError(string text) { Console.Error.WriteLine(text); Log.Write("net", text); }

        private static void Handle(TcpClient client, NetSettings settings)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 8000;
                    client.SendTimeout = 8000;
                    NetworkStream ns = client.GetStream();
                    string method, path;
                    Dictionary<string, string> headers;
                    byte[] body;
                    if (!ReadRequest(ns, out method, out path, out headers, out body)) return;

                    string key = headers.ContainsKey(KeyHeader) ? headers[KeyHeader] : "";
                    if (!KeyEquals(key, settings.Key))
                    {
                        SendJson(ns, 403, Error("Неверный ключ сети."));
                        return;
                    }
                    string route = path;
                    string query = "";
                    int q = path.IndexOf('?');
                    if (q >= 0) { route = path.Substring(0, q); query = path.Substring(q + 1); }

                    if (method == "GET" && route == "/api/ping")
                    {
                        Dictionary<string, object> a = new Dictionary<string, object>();
                        a["ok"] = true; a["name"] = Environment.MachineName; a["fp"] = Fingerprint(settings.Key);
                        SendJson(ns, 200, Json(a));
                        return;
                    }
                    if (method == "GET" && route == "/api/status")
                    {
                        Dictionary<string, object> a = new Dictionary<string, object>();
                        a["ok"] = true; a["status"] = Status();
                        SendJson(ns, 200, Json(a));
                        return;
                    }
                    if (method == "GET" && route == "/api/log")
                    {
                        int n = 40;
                        int at = query.IndexOf("n=");
                        if (at >= 0) int.TryParse(query.Substring(at + 2).Split('&')[0], out n);
                        n = Math.Max(1, Math.Min(400, n));
                        Dictionary<string, object> a = new Dictionary<string, object>();
                        a["ok"] = true; a["lines"] = Tail(n);
                        SendJson(ns, 200, Json(a));
                        return;
                    }
                    if (method == "GET" && route == "/api/screen")
                    {
                        int quality = 60;
                        int at = query.IndexOf("q=");
                        if (at >= 0) int.TryParse(query.Substring(at + 2).Split('&')[0], out quality);
                        byte[] jpeg = Capture(quality);
                        if (jpeg == null) { SendJson(ns, 503, Error("Нет рабочего стола для снимка.")); return; }
                        Rectangle scr = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                        Dictionary<string, string> extra = new Dictionary<string, string>();
                        extra["X-SS-Screen"] = scr.Width + "x" + scr.Height;
                        SendBytes(ns, 200, "image/jpeg", jpeg, extra);
                        return;
                    }
                    if (method == "POST" && route == "/api/games")
                    {
                        Dictionary<string, object> b = JsonObj(body);
                        bool block = b.ContainsKey("block") && Convert.ToBoolean(b["block"]);
                        try
                        {
                            UserData u = UserData.Load();
                            u.BlockGames = block;
                            u.Save();
                        }
                        catch (Exception ex)
                        {
                            SendJson(ns, 200, Error("Не удалось сохранить: " + ex.Message));
                            return;
                        }
                        Log.Write("net", "Игры " + (block ? "запрещены" : "разрешены") + " с консоли администратора");
                        Dictionary<string, object> a = new Dictionary<string, object>();
                        a["ok"] = true; a["status"] = Status();
                        SendJson(ns, 200, Json(a));
                        return;
                    }
                    if (method == "POST" && route == "/api/input")
                    {
                        Dictionary<string, object> b = JsonObj(body);
                        string err;
                        bool ok = ApplyInput(b, out err);
                        if (ok) Log.Write("net", "Ввод с консоли администратора: " + (b.ContainsKey("type") ? Convert.ToString(b["type"]) : "?"));
                        Dictionary<string, object> a = new Dictionary<string, object>();
                        a["ok"] = ok; a["error"] = err;
                        SendJson(ns, ok ? 200 : (err.IndexOf("выключено", StringComparison.OrdinalIgnoreCase) >= 0 ? 403 : 200), Json(a));
                        return;
                    }
                    if (method == "POST" && (route == "/api/filter" || route == "/api/update"))
                    {
                        SendJson(ns, 200, Json(new Dictionary<string, object> {
                            { "ok", false },
                            { "error", route == "/api/filter" ? "Фильтр 18+ меняется на самом компьютере в панели администратора." : "Обновление ставится на самом компьютере в панели администратора." },
                            { "needs_local", true }
                        }));
                        return;
                    }
                    SendJson(ns, 404, Error("Неизвестный запрос."));
                }
            }
            catch (Exception ex)
            {
                try { Log.Write("net", "Запрос к агенту не обработан: " + ex.Message); } catch { }
            }
        }

        private static string Error(string text)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["ok"] = false; d["error"] = text;
            return new JavaScriptSerializer().Serialize(d);
        }

        private static void SendJson(NetworkStream ns, int code, string json)
        {
            SendBytes(ns, code, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), null);
        }

        private static void SendBytes(NetworkStream ns, int code, string ctype, byte[] data, Dictionary<string, string> extra)
        {
            StringBuilder head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(code).Append(" ").Append(code == 200 ? "OK" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : "Error").Append("\r\n");
            head.Append("Content-Type: ").Append(ctype).Append("\r\n");
            head.Append("Content-Length: ").Append(data.Length).Append("\r\n");
            head.Append("Cache-Control: no-store\r\n");
            head.Append("Connection: close\r\n");
            if (extra != null) foreach (KeyValuePair<string, string> kv in extra) head.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            head.Append("\r\n");
            byte[] hb = Encoding.ASCII.GetBytes(head.ToString());
            ns.Write(hb, 0, hb.Length);
            ns.Write(data, 0, data.Length);
            ns.Flush();
        }

        private static int FindHeaderEnd(byte[] data, int len)
        {
            for (int i = 0; i + 3 < len; i++)
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            return -1;
        }

        private static bool ReadRequest(NetworkStream ns, out string method, out string path, out Dictionary<string, string> headers, out byte[] body)
        {
            method = ""; path = ""; body = new byte[0];
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[8192];
            int headerEnd = -1;
            while (headerEnd < 0 && ms.Length < 65536)
            {
                int n;
                try { n = ns.Read(buf, 0, buf.Length); } catch { return false; }
                if (n <= 0) break;
                ms.Write(buf, 0, n);
                byte[] cur = ms.ToArray();
                headerEnd = FindHeaderEnd(cur, cur.Length);
            }
            if (headerEnd < 0) return false;
            byte[] all = ms.ToArray();
            string head = Encoding.ASCII.GetString(all, 0, headerEnd);
            string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return false;
            string[] first = lines[0].Split(' ');
            if (first.Length < 2) return false;
            method = first[0].ToUpperInvariant();
            path = first[1];
            for (int i = 1; i < lines.Length; i++)
            {
                int c = lines[i].IndexOf(':');
                if (c > 0) headers[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim();
            }
            int contentLength = 0;
            if (headers.ContainsKey("Content-Length")) int.TryParse(headers["Content-Length"], out contentLength);
            contentLength = Math.Max(0, Math.Min(65536, contentLength));
            int have = all.Length - (headerEnd + 4);
            MemoryStream bodyMs = new MemoryStream();
            if (have > 0) bodyMs.Write(all, headerEnd + 4, have);
            while (bodyMs.Length < contentLength)
            {
                int n;
                try { n = ns.Read(buf, 0, buf.Length); } catch { break; }
                if (n <= 0) break;
                bodyMs.Write(buf, 0, n);
            }
            byte[] bd = bodyMs.ToArray();
            body = contentLength > 0 && bd.Length > contentLength ? Copy(bd, 0, contentLength) : bd;
            return true;
        }

        private static byte[] Copy(byte[] src, int at, int len)
        {
            byte[] r = new byte[len];
            Array.Copy(src, at, r, 0, len);
            return r;
        }

        // ------------------------------------------------------------------ клиент: поиск и запросы

        private static List<string> BroadcastTargets()
        {
            List<string> targets = new List<string>();
            targets.Add("255.255.255.255");
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] ip = ua.Address.GetAddressBytes();
                        byte[] mask = ua.IPv4Mask != null ? ua.IPv4Mask.GetAddressBytes() : new byte[] { 255, 255, 255, 0 };
                        if (mask.Length != 4) continue;
                        byte[] b = new byte[4];
                        for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                        string t = b[0] + "." + b[1] + "." + b[2] + "." + b[3];
                        if (!targets.Contains(t)) targets.Add(t);
                    }
                }
            }
            catch { }
            return targets;
        }

        public static List<NetComputer> Discover(int timeoutMs, string key)
        {
            List<NetComputer> found = new List<NetComputer>();
            Dictionary<string, bool> seen = new Dictionary<string, bool>();
            string wantFp = string.IsNullOrEmpty(key) ? "" : Fingerprint(key);
            UdpClient udp = new UdpClient();
            try
            {
                udp.EnableBroadcast = true;
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
                udp.Client.ReceiveTimeout = 300;
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(500, timeoutMs));
                DateTime next = DateTime.MinValue;
                byte[] reqBytes = Encoding.UTF8.GetBytes(Magic);
                while (DateTime.UtcNow < deadline)
                {
                    if (DateTime.UtcNow >= next)
                    {
                        foreach (string t in BroadcastTargets())
                        {
                            try { udp.Send(reqBytes, reqBytes.Length, t, DiscoveryPort); } catch { }
                        }
                        next = DateTime.UtcNow.AddMilliseconds(600);
                    }
                    try
                    {
                        IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                        byte[] data = udp.Receive(ref from);
                        if (data == null || data.Length == 0) continue;
                        string text = Encoding.UTF8.GetString(data);
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> o = js.Deserialize<Dictionary<string, object>>(text);
                        if (o == null || !o.ContainsKey("ss")) continue;
                        if (Convert.ToInt32(o["ss"]) != 1) continue;
                        string host = from.Address.ToString();
                        if (seen.ContainsKey(host)) continue;
                        seen[host] = true;
                        NetComputer c = new NetComputer();
                        c.Host = host;
                        c.Name = o.ContainsKey("name") ? Convert.ToString(o["name"]) : host;
                        c.Version = o.ContainsKey("version") ? Convert.ToString(o["version"]) : "";
                        c.Edition = o.ContainsKey("edition") ? Convert.ToString(o["edition"]) : "";
                        c.Port = o.ContainsKey("port") ? Convert.ToInt32(o["port"]) : 47841;
                        c.Fp = o.ContainsKey("fp") ? Convert.ToString(o["fp"]) : "";
                        c.KeyOk = wantFp.Length == 0 || c.Fp == wantFp;
                        found.Add(c);
                    }
                    catch (SocketException) { }
                    catch (Exception) { }
                }
            }
            catch (Exception ex) { Log.Write("net", "Поиск не удался: " + ex.Message); }
            finally { try { udp.Close(); } catch { } }
            found.Sort(delegate (NetComputer a, NetComputer b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return found;
        }

        /// <summary>Запрос к агенту. Возвращает словарь; при ошибке {"ok": false, "error": ...}.</summary>
        public static Dictionary<string, object> Call(NetComputer c, string key, string path, string method, Dictionary<string, object> body)
        {
            byte[] data = null;
            try
            {
                string url = "http://" + c.Host + ":" + c.Port + path;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = 7000;
                req.ReadWriteTimeout = 7000;
                req.KeepAlive = false;
                req.Headers[KeyHeader] = key ?? "";
                if (body != null)
                {
                    data = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(body));
                    req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                }
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (MemoryStream ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    return JsonObj(ms.ToArray());
                }
            }
            catch (WebException ex)
            {
                Dictionary<string, object> err = new Dictionary<string, object>();
                err["ok"] = false;
                HttpWebResponse r = ex.Response as HttpWebResponse;
                if (r != null)
                {
                    try
                    {
                        using (Stream st = r.GetResponseStream())
                        using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                        {
                            Dictionary<string, object> parsed = JsonObj(Encoding.UTF8.GetBytes(sr.ReadToEnd()));
                            if (parsed.Count > 0) { parsed["ok"] = false; return parsed; }
                        }
                    }
                    catch { }
                    err["error"] = r.StatusCode == HttpStatusCode.Forbidden ? "Компьютер отклонил ключ сети." : ("Ответ " + (int)r.StatusCode);
                    return err;
                }
                err["error"] = ex.Status == WebExceptionStatus.Timeout ? "Компьютер не ответил." : ex.Message;
                return err;
            }
            catch (Exception ex)
            {
                Dictionary<string, object> err = new Dictionary<string, object>();
                err["ok"] = false; err["error"] = ex.Message;
                return err;
            }
        }

        public static byte[] FetchScreen(NetComputer c, string key, int quality, out string error)
        {
            error = "";
            try
            {
                string url = "http://" + c.Host + ":" + c.Port + "/api/screen?q=" + quality;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.KeepAlive = false;
                req.Headers[KeyHeader] = key ?? "";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (MemoryStream ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    byte[] d = ms.ToArray();
                    if (d.Length > 2 && d[0] == 0xFF && d[1] == 0xD8) return d;
                    error = "Пустой ответ.";
                    return null;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse r = ex.Response as HttpWebResponse;
                if (r != null)
                {
                    if (r.StatusCode == HttpStatusCode.Forbidden) { error = "Компьютер отклонил ключ сети."; return null; }
                    try
                    {
                        using (Stream st = r.GetResponseStream())
                        using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                        {
                            Dictionary<string, object> parsed = JsonObj(Encoding.UTF8.GetBytes(sr.ReadToEnd()));
                            if (parsed.ContainsKey("error")) { error = Convert.ToString(parsed["error"]); return null; }
                        }
                    }
                    catch { }
                    error = "Ответ " + (int)r.StatusCode;
                    return null;
                }
                error = ex.Status == WebExceptionStatus.Timeout ? "Компьютер не ответил." : ex.Message;
                return null;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }
    }
}

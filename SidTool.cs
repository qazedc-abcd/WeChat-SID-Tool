using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace WeChatSidTool {
    public static class Files {
        public static readonly string Home = Environment.GetEnvironmentVariable("WECHAT_SID_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WeChatSidTool");
        public static readonly string App = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string LeasePath = Path.Combine(Home, "proxy-lease.json");
        public static readonly string LastDevice = Path.Combine(Home, "last-device.json");
        public static readonly string CertDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mitmproxy");
        public static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        public static void Save(string path, object data) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Process.GetCurrentProcess().Id + ".tmp";
            File.WriteAllText(temp, Json.Serialize(data), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
        }
        public static T Read<T>(string path) { return Json.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)); }
        public static string Q(string value) { return "\"" + value.Replace("\"", "") + "\""; }
    }

    public class ProxySnapshot {
        public int Flags { get; set; }
        public string Server { get; set; }
        public string Bypass { get; set; }
        public string AutoUrl { get; set; }
    }
    public class Lease {
        public bool Active { get; set; }
        public int OwnerPid { get; set; }
        public long OwnerTicks { get; set; }
        public int BackendPid { get; set; }
        public long BackendTicks { get; set; }
        public string Endpoint { get; set; }
        public ProxySnapshot Original { get; set; }
    }

    public static class Proxy {
        [StructLayout(LayoutKind.Explicit, Size = 16)]
        struct Option {
            [FieldOffset(0)] public int Id;
            [FieldOffset(8)] public int Number;
            [FieldOffset(8)] public IntPtr Text;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct OptionList {
            public int Size;
            public IntPtr Connection;
            public int Count;
            public int Error;
            public IntPtr Options;
        }
        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool InternetQueryOptionW(IntPtr handle, int option, ref OptionList list, ref int length);
        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool InternetSetOptionW(IntPtr handle, int option, ref OptionList list, int length);
        [DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetSetOptionW(IntPtr handle, int option, IntPtr value, int length);
        [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
        static OptionList Allocate() {
            OptionList list = new OptionList();
            list.Size = Marshal.SizeOf(typeof(OptionList)); list.Count = 4;
            list.Options = Marshal.AllocHGlobal(64);
            for (int i = 0; i < 4; i++) Marshal.StructureToPtr(new Option { Id = i + 1 }, IntPtr.Add(list.Options, i * 16), false);
            return list;
        }
        public static ProxySnapshot Read() {
            OptionList list = Allocate();
            try {
                int length = list.Size;
                if (!InternetQueryOptionW(IntPtr.Zero, 75, ref list, ref length)) throw new System.ComponentModel.Win32Exception();
                ProxySnapshot result = new ProxySnapshot();
                for (int i = 0; i < 4; i++) {
                    Option item = (Option)Marshal.PtrToStructure(IntPtr.Add(list.Options, i * 16), typeof(Option));
                    if (i == 0) result.Flags = item.Number;
                    else {
                        string text = item.Text == IntPtr.Zero ? null : Marshal.PtrToStringUni(item.Text);
                        if (i == 1) result.Server = text;
                        if (i == 2) result.Bypass = text;
                        if (i == 3) result.AutoUrl = text;
                        if (item.Text != IntPtr.Zero) GlobalFree(item.Text);
                    }
                }
                return result;
            } finally { Marshal.FreeHGlobal(list.Options); }
        }
        public static void Apply(ProxySnapshot settings) {
            OptionList list = Allocate();
            List<IntPtr> strings = new List<IntPtr>();
            try {
                string[] values = { settings.Server, settings.Bypass, settings.AutoUrl };
                Marshal.StructureToPtr(new Option { Id = 1, Number = settings.Flags }, list.Options, false);
                for (int i = 0; i < 3; i++) {
                    IntPtr text = values[i] == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(values[i]);
                    if (text != IntPtr.Zero) strings.Add(text);
                    Marshal.StructureToPtr(new Option { Id = i + 2, Text = text }, IntPtr.Add(list.Options, (i + 1) * 16), false);
                }
                if (!InternetSetOptionW(IntPtr.Zero, 75, ref list, list.Size)) throw new System.ComponentModel.Win32Exception();
                InternetSetOptionW(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOptionW(IntPtr.Zero, 37, IntPtr.Zero, 0);
            } finally {
                foreach (IntPtr text in strings) Marshal.FreeHGlobal(text);
                Marshal.FreeHGlobal(list.Options);
            }
        }
        public static bool Owns(ProxySnapshot current, string endpoint) {
            return current.Flags == 3 && String.Equals(current.Server, endpoint, StringComparison.OrdinalIgnoreCase);
        }
        public static bool Recover() { return RecoverFor(null); }
        public static bool RecoverFor(Lease expected) {
            using (Mutex mutex = new Mutex(false, "Local\\WeChatSidTool.ProxyLease")) {
                try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
                try {
                    if (!File.Exists(Files.LeasePath)) return false;
                    Lease lease = Files.Read<Lease>(Files.LeasePath);
                    if (!lease.Active) return false;
                    if (expected != null && (lease.OwnerPid != expected.OwnerPid || lease.OwnerTicks != expected.OwnerTicks || lease.BackendPid != expected.BackendPid)) return false;
                    bool owned = RestoreOwned(lease, Read, Apply);
                    lease.Active = false; Files.Save(Files.LeasePath, lease);
                    return owned;
                } finally { mutex.ReleaseMutex(); }
            }
        }
        public static bool RestoreOwned(Lease lease, Func<ProxySnapshot> read, Action<ProxySnapshot> apply) {
            bool owned = Owns(read(), lease.Endpoint);
            if (owned) apply(lease.Original);
            return owned;
        }
    }

    public class Device {
        public string device_sn { get; set; }
        public string sid { get; set; }
        public int account_type { get; set; }
        public static Device Parse(string text, string requestUrl) {
            Dictionary<string, object> value;
            try { value = Files.Json.DeserializeObject(text) as Dictionary<string, object>; }
            catch { throw new Exception("请输入完整的请求 JSON，不能只粘贴 SID。"); }
            if (value == null) throw new Exception("请求 JSON 顶层必须是对象。");
            object sn, sid, account;
            value.TryGetValue("device_sn", out sn); value.TryGetValue("sid", out sid); value.TryGetValue("account_type", out account);
            if ((sid == null || String.IsNullOrWhiteSpace(Convert.ToString(sid))) && !String.IsNullOrWhiteSpace(requestUrl)) {
                Uri uri;
                if (Uri.TryCreate(requestUrl.Trim(), UriKind.Absolute, out uri)) sid = HttpUtility.ParseQueryString(uri.Query)["sid"];
            }
            int number;
            if (String.IsNullOrWhiteSpace(Convert.ToString(sn)) || String.IsNullOrWhiteSpace(Convert.ToString(sid)) || account is bool || !Int32.TryParse(Convert.ToString(account, CultureInfo.InvariantCulture), out number) || number < 0)
                throw new Exception("缺少有效的 device_sn、sid 或 account_type。SID 在请求 URL 中时，请一并粘贴 URL。");
            return new Device { device_sn = Convert.ToString(sn).Trim(), sid = Convert.ToString(sid).Trim(), account_type = number };
        }
        public string Pretty() {
            return "{\r\n  \"device_sn\": " + Files.Json.Serialize(device_sn) + ",\r\n  \"sid\": " + Files.Json.Serialize(sid) + ",\r\n  \"account_type\": " + account_type + "\r\n}";
        }
    }

    static class Program {
        public static bool Alive(int pid, long ticks) {
            try { Process p = Process.GetProcessById(pid); return !p.HasExited && p.StartTime.ToUniversalTime().Ticks == ticks; } catch { return false; }
        }
        static void Watchdog(string path) {
            Lease original = Files.Read<Lease>(path);
            while (true) {
                Thread.Sleep(400);
                Lease current;
                try { current = Files.Read<Lease>(path); } catch { continue; }
                if (!current.Active || current.OwnerPid != original.OwnerPid || current.OwnerTicks != original.OwnerTicks || current.BackendPid != original.BackendPid) return;
                if (Alive(original.OwnerPid, original.OwnerTicks) && Alive(original.BackendPid, original.BackendTicks)) continue;
                try { Proxy.RecoverFor(original); } catch { return; }
                if (Alive(original.BackendPid, original.BackendTicks)) {
                    try { Process.GetProcessById(original.BackendPid).Kill(); } catch { }
                }
                return;
            }
        }
        [STAThread] static void Main(string[] args) {
            Directory.CreateDirectory(Files.Home);
            if (args.Length > 1 && args[0] == "--watchdog") { try { Watchdog(args[1]); } catch { } return; }
            if (args.Length > 0 && args[0] == "--self-test") { SelfTest.Run(args.Length > 1 ? args[1] : Path.Combine(Files.Home, "self-test.json")); return; }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\WeChatSidTool.Gui", out created)) {
                if (!created) { MessageBox.Show("工具已经打开，请使用现有窗口。"); return; }
                try {
                    bool recovered = Proxy.Recover();
                    Application.Run(new MainForm(recovered));
                } catch (Exception error) {
                    try { Proxy.Recover(); } catch { }
                    MessageBox.Show(error.Message, "微信小票机 SID 助手");
                }
            }
        }
    }

    public class MainForm : Form {
        Label state, hint;
        TextBox sn, sid, account, log;
        NumericUpDown port;
        Button start, stop, certificate, restore, copy, export, import;
        CheckBox reveal;
        System.Windows.Forms.Timer timer;
        Process backend;
        string session;
        string backendError = "";
        bool busy, stopping, closing;
        DateTime started;
        Device device;
        int seenTlsErrors;
        readonly Color Ink = Color.FromArgb(26, 45, 64);
        readonly Color Blue = Color.FromArgb(29, 94, 196);

        public MainForm(bool recovered) {
            Text = "微信小票机 SID 助手";
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(242, 245, 249); ForeColor = Ink;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(930, 748); MinimumSize = new Size(890, 740);
            StartPosition = FormStartPosition.CenterScreen;
            Panel header = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Blue, Padding = new Padding(24, 12, 20, 8) };
            Label title = new Label { Text = "微信小票机 SID 助手", Dock = DockStyle.Top, Height = 36, Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold), ForeColor = Color.White };
            Label subtitle = new Label { Text = "抓取自己的推广位打印请求 · 提取设备参数 · 导入 WeChat Printer", Dock = DockStyle.Bottom, Height = 22, ForeColor = Color.FromArgb(220, 234, 255) };
            header.Controls.Add(title); header.Controls.Add(subtitle);
            TableLayoutPanel main = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 16, 22, 16), ColumnCount = 1, RowCount = 4 };
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 137));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 218));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Panel guide = Card();
            Label instructions = new Label { Text = "使用步骤", Dock = DockStyle.Top, Height = 28, Font = new Font(Font, FontStyle.Bold) };
            Label steps = new Label { Text = "1  点击开始，工具临时接入普通代理\r\n2  重新打开电脑微信小程序 → 小票机 → 自定义推广位，点击一次打印\r\n3  抓到后自动停止并恢复代理，复制或导出设备 JSON", Dock = DockStyle.Fill, Padding = new Padding(0, 2, 0, 0) };
            guide.Controls.Add(steps); guide.Controls.Add(instructions); main.Controls.Add(guide, 0, 0);

            Panel controls = Card();
            state = new Label { Text = "就绪 · 尚未启动抓包", Dock = DockStyle.Top, Height = 27, ForeColor = Blue, Font = new Font(Font, FontStyle.Bold) };
            hint = new Label { Text = "已有 mitmweb 抓包？可直接点击下方“粘贴已抓请求”，无需再次打印。", Dock = DockStyle.Bottom, Height = 27, ForeColor = Color.FromArgb(90, 108, 126) };
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0), WrapContents = false };
            start = MakeButton("开始抓包", 108, true); stop = MakeButton("停止并恢复", 120, false); stop.Enabled = false;
            certificate = MakeButton("安装抓包证书", 126, false); restore = MakeButton("恢复上次代理", 126, false);
            Label portLabel = new Label { Text = "端口", AutoSize = true, Margin = new Padding(16, 10, 5, 0) };
            port = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = 18888, Width = 78, Margin = new Padding(0, 7, 0, 0) };
            actions.Controls.AddRange(new Control[] { start, stop, certificate, restore, portLabel, port });
            controls.Controls.Add(actions); controls.Controls.Add(hint); controls.Controls.Add(state); main.Controls.Add(controls, 0, 1);

            Panel results = Card();
            Label resultTitle = new Label { Text = "设备信息", Dock = DockStyle.Top, Height = 27, Font = new Font(Font, FontStyle.Bold) };
            TableLayoutPanel fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(0, 2, 0, 0) };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sn = Field(); sid = Field(); sid.UseSystemPasswordChar = true; account = Field();
            AddField(fields, "设备 SN", sn, 0); AddField(fields, "SID", sid, 1); AddField(fields, "account_type", account, 2);
            FlowLayoutPanel resultActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, WrapContents = false };
            copy = MakeButton("复制设备 JSON", 128, true); export = MakeButton("导出 JSON", 108, false); import = MakeButton("粘贴已抓请求", 128, false);
            reveal = new CheckBox { Text = "显示 SID", AutoSize = true, Margin = new Padding(16, 10, 0, 0) };
            copy.Enabled = export.Enabled = false;
            resultActions.Controls.AddRange(new Control[] { copy, export, import, reveal });
            results.Controls.Add(fields); results.Controls.Add(resultActions); results.Controls.Add(resultTitle); main.Controls.Add(results, 0, 2);

            Panel logs = Card();
            Label logTitle = new Label { Text = "运行记录", Dock = DockStyle.Top, Height = 26, Font = new Font(Font, FontStyle.Bold) };
            log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Color.FromArgb(80, 96, 112) };
            logs.Controls.Add(log); logs.Controls.Add(logTitle); main.Controls.Add(logs, 0, 3);
            Controls.Add(main); Controls.Add(header);
            start.Click += async (s, e) => await StartCapture();
            stop.Click += (s, e) => StopCapture("已停止，代理已恢复");
            restore.Click += (s, e) => { if (busy) StopCapture("已停止，代理已恢复"); else try { Log(Proxy.Recover() ? "已恢复上次代理。" : "没有需要恢复的本工具代理设置。"); } catch (Exception error) { Fail(error.Message); } };
            certificate.Click += (s, e) => InstallCertificate();
            reveal.CheckedChanged += (s, e) => sid.UseSystemPasswordChar = !reveal.Checked;
            copy.Click += (s, e) => { if (device != null) { try { Clipboard.SetText(device.Pretty()); Log("设备 JSON 已复制，可在 WeChat Printer 中从 JSON 导入。"); } catch (Exception error) { Fail(error.Message); } } };
            export.Click += (s, e) => Export(); import.Click += (s, e) => Import();
            FormClosing += (s, e) => { closing = true; StopCapture("正在退出"); };
            timer = new System.Windows.Forms.Timer { Interval = 500 }; timer.Tick += (s, e) => Poll(); timer.Start();
            Log(recovered ? "已恢复上次异常退出时的代理设置。" : "普通代理模式；不会启用曾导致断网的本地捕获模式。");
            Log("首次启动会生成本机证书；尚未信任时，按提示点击“安装抓包证书”。");
            if (File.Exists(Files.LastDevice)) try { ShowDevice(Device.Parse(File.ReadAllText(Files.LastDevice), null)); Log("已载入上次保存在本机的设备信息；SID 过期后请重新抓取。"); } catch { }
        }
        Panel Card() { return new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 0, 0, 12) }; }
        Button MakeButton(string text, int width, bool primary) {
            Button button = new Button { Text = text, Width = width, Height = 34, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 8, 0), BackColor = primary ? Blue : Color.White, ForeColor = primary ? Color.White : Ink, UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderColor = primary ? Blue : Color.FromArgb(208, 218, 230); return button;
        }
        TextBox Field() { return new TextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(248, 250, 253), Margin = new Padding(0, 2, 0, 4) }; }
        void AddField(TableLayoutPanel table, string title, TextBox field, int row) {
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
            table.Controls.Add(new Label { Text = title, Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) }, 0, row); table.Controls.Add(field, 1, row);
        }
        void Log(string text) { log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine); }
        void Fail(string text) { Log(text); MessageBox.Show(this, text, "微信小票机 SID 助手", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        bool Trusted(string path) {
            if (!File.Exists(path)) return false;
            using (X509Certificate2 cert = new X509Certificate2(path)) {
                foreach (StoreLocation location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine }) {
                    using (X509Store store = new X509Store(StoreName.Root, location)) { store.Open(OpenFlags.ReadOnly); if (store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false).Count > 0) return true; }
                }
            }
            return false;
        }
        void InstallCertificate() {
            string path = Path.Combine(Files.CertDir, "mitmproxy-ca-cert.cer");
            if (!File.Exists(path)) { Fail("请先点击一次“开始抓包”生成本机证书，再安装证书。未信任证书前，工具不会接入系统代理。"); return; }
            if (Trusted(path)) { Log("本机 mitmproxy 证书已受信任，无需重复安装。"); return; }
            if (MessageBox.Show(this, "将本机生成的 mitmproxy 根证书加入当前 Windows 用户的受信任根证书库，用于读取你自己的 HTTPS 打印请求。\r\n\r\n是否安装？", "安装本机抓包证书", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try {
                using (X509Certificate2 cert = new X509Certificate2(path)) using (X509Store store = new X509Store(StoreName.Root, StoreLocation.CurrentUser)) { store.Open(OpenFlags.ReadWrite); store.Add(cert); }
                Log("本机证书已安装。可以开始抓包。");
            } catch (Exception error) { Fail("证书安装失败：" + error.Message); }
        }
        async Task StartCapture() {
            if (busy) return;
            busy = true; start.Enabled = certificate.Enabled = import.Enabled = port.Enabled = false;
            state.Text = "正在检查并启动…"; started = DateTime.UtcNow; seenTlsErrors = 0;
            try {
                Proxy.Recover();
                int listenPort = (int)port.Value;
                TcpListener reservation = new TcpListener(IPAddress.Loopback, listenPort);
                try { reservation.Start(); } catch { throw new Exception("端口已被占用，请修改端口后重试。"); } finally { reservation.Stop(); }
                string runtime = Path.Combine(Files.App, "runtime", "mitmdump.exe");
                if (!File.Exists(runtime)) throw new Exception("缺少 runtime\\mitmdump.exe，请完整解压安装包后启动。");
                session = Path.Combine(Files.Home, "sessions", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(session);
                ProcessStartInfo info = new ProcessStartInfo(runtime);
                info.Arguments = "--mode regular --listen-host 127.0.0.1 --listen-port " + listenPort + " --allow-hosts \"^payapp\\.wechatpay\\.cn(:443)?$\" --set flow_detail=0 --set termlog_verbosity=error --set " + Files.Q("confdir=" + Files.CertDir) + " -s " + Files.Q(Path.Combine(Files.App, "capture_addon.py"));
                info.UseShellExecute = false; info.CreateNoWindow = true; info.WorkingDirectory = Files.App;
                info.RedirectStandardOutput = info.RedirectStandardError = true;
                info.EnvironmentVariables["WECHAT_SID_SESSION"] = session;
                backendError = "";
                backend = new Process { StartInfo = info };
                DataReceivedEventHandler errors = (s, e) => { if (!String.IsNullOrEmpty(e.Data)) backendError = Regex.Replace(e.Data, @"https?://\S+", "[请求地址]"); };
                backend.OutputDataReceived += errors; backend.ErrorDataReceived += errors;
                backend.Start(); backend.BeginOutputReadLine(); backend.BeginErrorReadLine();
                bool ready = false;
                for (int i = 0; i < 150; i++) {
                    if (closing || !busy) return;
                    if (backend.HasExited) throw new Exception("抓包服务启动失败。" + backendError);
                    if (File.Exists(Path.Combine(session, "status.json"))) {
                        try { using (TcpClient probe = new TcpClient()) { probe.Connect(IPAddress.Loopback, listenPort); ready = true; } } catch { }
                    }
                    if (ready) break;
                    await Task.Delay(200);
                }
                if (!ready) throw new Exception("抓包服务启动超时。请停止旧的抓包进程后重试。");
                if (!Trusted(Path.Combine(Files.CertDir, "mitmproxy-ca-cert.cer"))) {
                    StopCapture("证书已生成，尚未接入代理");
                    Fail("已生成本机抓包证书。请点击“安装抓包证书”，然后再次开始。"); return;
                }
                Process owner = Process.GetCurrentProcess();
                Lease lease = new Lease { Active = true, OwnerPid = owner.Id, OwnerTicks = owner.StartTime.ToUniversalTime().Ticks, BackendPid = backend.Id, BackendTicks = backend.StartTime.ToUniversalTime().Ticks, Endpoint = "127.0.0.1:" + listenPort, Original = Proxy.Read() };
                Files.Save(Files.LeasePath, lease);
                Process watchdog = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--watchdog " + Files.Q(Files.LeasePath)) { UseShellExecute = false, CreateNoWindow = true });
                await Task.Delay(200);
                if (watchdog.HasExited) throw new Exception("代理恢复守护进程未能启动，已取消抓包。");
                if (closing || !busy) return;
                Proxy.Apply(new ProxySnapshot { Flags = 3, Server = lease.Endpoint, Bypass = "<local>;localhost;127.*;[::1]", AutoUrl = null });
                stop.Enabled = true; state.Text = "抓包中 · 请重新打开小程序并点击一次推广位打印";
                hint.Text = "仅解密 payapp.wechatpay.cn；抓到后自动停止。等待超过 10 分钟也会自动恢复代理。";
                Log("服务就绪，已临时接入代理；原设置已保存，恢复守护进程已启动。");
            } catch (Exception error) { StopCapture("启动失败，已恢复代理"); if (!closing) Fail(error.Message); }
        }
        void StopCapture(string message) {
            if (stopping) return; stopping = true;
            try {
                // Restore first, stop the proxy second, so applications retain a usable route.
                bool restored = Proxy.Recover();
                if (backend != null) {
                    try {
                        if (!backend.HasExited) {
                            if (session != null) File.WriteAllText(Path.Combine(session, "stop"), "stop");
                            if (!backend.WaitForExit(1800)) backend.Kill();
                        }
                    } catch { }
                    backend.Dispose(); backend = null;
                }
                if (busy || restored) Log(message + "。");
                state.Text = message;
            } catch (Exception error) { state.Text = "代理恢复失败，请点击“恢复上次代理”"; Log("恢复失败：" + error.Message); }
            finally {
                busy = false; stopping = false;
                start.Enabled = certificate.Enabled = import.Enabled = port.Enabled = true; stop.Enabled = false;
                hint.Text = "已有请求可直接粘贴导入。停止或退出时先恢复原代理，再关闭抓包服务。";
            }
        }
        void Poll() {
            if (!busy || stopping || backend == null || !stop.Enabled) return;
            try {
                string result = Path.Combine(session, "device.json");
                if (File.Exists(result)) {
                    Device found = Device.Parse(File.ReadAllText(result), null);
                    Dictionary<string, object> status = Files.Read<Dictionary<string, object>>(Path.Combine(session, "status.json"));
                    ShowDevice(found); Files.Save(Files.LastDevice, found);
                    StopCapture("已提取设备信息，代理已恢复");
                    Log("可复制或导出 JSON，在 WeChat Printer 中选择“从 JSON 导入”。");
                    if (status.ContainsKey("http_status") && Convert.ToInt32(status["http_status"]) >= 400) Log("原打印请求返回 HTTP " + status["http_status"] + "，参数已提取；是否可打印仍需在打印工具中确认。");
                    if (status.ContainsKey("state") && Convert.ToString(status["state"]) == "captured_network_error") Log("原请求发生网络错误，参数已提取；本工具未重发打印请求。");
                    return;
                }
                if (backend.HasExited) { StopCapture("抓包服务已退出，代理已恢复"); return; }
                if (DateTime.UtcNow - started > TimeSpan.FromMinutes(10)) { StopCapture("等待超时，代理已恢复"); return; }
                if (File.Exists(Path.Combine(session, "status.json"))) {
                    Dictionary<string, object> status = Files.Read<Dictionary<string, object>>(Path.Combine(session, "status.json"));
                    int failures = status.ContainsKey("tls_errors") ? Convert.ToInt32(status["tls_errors"]) : 0;
                    if (failures > seenTlsErrors) { seenTlsErrors = failures; StopCapture("微信未接受抓包证书，代理已恢复"); Log("请确认本机证书已安装，关闭并重新打开微信小程序后重试。"); return; }
                    string phase = Convert.ToString(status["state"]);
                    if (phase == "waiting_response") state.Text = "已收到打印请求，正在等待服务器返回…";
                    if (phase == "invalid_fields") state.Text = "收到请求，但缺少完整设备参数；可粘贴请求 JSON 检查";
                }
            } catch (IOException) { } catch (ArgumentException) { } catch (Exception error) { StopCapture("检查失败，代理已恢复"); Log(error.Message); }
        }
        void ShowDevice(Device value) { device = value; sn.Text = value.device_sn; sid.Text = value.sid; account.Text = value.account_type.ToString(); copy.Enabled = export.Enabled = true; }
        void Export() {
            if (device == null) return;
            using (SaveFileDialog dialog = new SaveFileDialog { Title = "导出 WeChat Printer 设备参数", Filter = "JSON 文件 (*.json)|*.json", FileName = "device-import.json", AddExtension = true }) {
                if (dialog.ShowDialog(this) == DialogResult.OK) try { File.WriteAllText(dialog.FileName, device.Pretty(), new UTF8Encoding(false)); Log("设备 JSON 已导出。文件包含 SID，请留在自己的电脑上。"); } catch (Exception error) { Fail(error.Message); }
            }
        }
        void Import() {
            using (Form dialog = new Form { Text = "粘贴 mitmweb 中的打印请求", Font = Font, ClientSize = new Size(700, 510), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false }) {
                TableLayoutPanel layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
                layout.Controls.Add(new Label { Text = "在 mitmweb 选中 /smartqr/printerad/printad 请求，复制请求正文 JSON。\r\n只保留 device_sn、sid、account_type；其他请求内容不会保存。", Dock = DockStyle.Fill }, 0, 0);
                TextBox body = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, AcceptsReturn = true, Font = new Font("Consolas", 10F) }; layout.Controls.Add(body, 0, 1);
                layout.Controls.Add(new Label { Text = "请求 URL（仅 SID 在 URL 查询参数中时填写）", Dock = DockStyle.Fill }, 0, 2);
                TextBox url = new TextBox { Dock = DockStyle.Fill }; layout.Controls.Add(url, 0, 3);
                Button accept = MakeButton("提取设备信息", 142, true); accept.Margin = new Padding(0, 9, 0, 0); layout.Controls.Add(accept, 0, 4);
                accept.Click += (s, e) => { try { Device found = Device.Parse(body.Text, url.Text); ShowDevice(found); Files.Save(Files.LastDevice, found); Log("已从粘贴的请求中提取设备信息，未发起打印。"); dialog.DialogResult = DialogResult.OK; dialog.Close(); } catch (Exception error) { MessageBox.Show(dialog, error.Message, "无法提取"); } };
                dialog.Controls.Add(layout); dialog.ShowDialog(this);
            }
        }
    }

    public static class SelfTest {
        public static void Run(string path) {
            List<string> passed = new List<string>();
            try {
                Device d = Device.Parse("{\"device_sn\":\"TEST_SN\",\"sid\":\"TEST_SID\",\"account_type\":2,\"ad_content\":{}}", null);
                if (d.device_sn != "TEST_SN" || d.sid != "TEST_SID" || d.account_type != 2) throw new Exception("parse body"); passed.Add("request JSON extraction");
                d = Device.Parse("{\"device_sn\":\"测试设备\",\"account_type\":0}", "https://payapp.wechatpay.cn/smartqr/printerad/printad?sid=test%2Bsid");
                if (d.sid != "test+sid" || d.account_type != 0) throw new Exception("query SID"); passed.Add("URL query SID and account_type zero");
                foreach (string invalid in new[] { "[]", "{}", "{\"device_sn\":\"s\",\"sid\":\"v\",\"account_type\":true}", "{\"device_sn\":\"s\",\"sid\":\"v\",\"account_type\":-1}" }) {
                    bool rejected = false; try { Device.Parse(invalid, null); } catch { rejected = true; } if (!rejected) throw new Exception("accepted invalid fields");
                }
                passed.Add("invalid and incomplete request rejection");
                Device roundtrip = Device.Parse(d.Pretty(), null); if (roundtrip.sid != d.sid || roundtrip.device_sn != d.device_sn) throw new Exception("roundtrip"); passed.Add("export and reimport roundtrip");
                if (!Proxy.Owns(new ProxySnapshot { Flags = 3, Server = "127.0.0.1:18888" }, "127.0.0.1:18888")) throw new Exception("ownership");
                if (Proxy.Owns(new ProxySnapshot { Flags = 3, Server = "127.0.0.1:8080" }, "127.0.0.1:18888")) throw new Exception("external proxy clobber");
                if (Proxy.Owns(new ProxySnapshot { Flags = 1, Server = "127.0.0.1:18888" }, "127.0.0.1:18888")) throw new Exception("user disabled proxy");
                passed.Add("restore ownership and user changes preserved");
                ProxySnapshot old = new ProxySnapshot { Flags = 13, Server = "old-proxy:1234", Bypass = "original-bypass", AutoUrl = "http://example.test/original.pac" };
                ProxySnapshot applied = null;
                Lease testLease = new Lease { Endpoint = "127.0.0.1:18888", Original = old };
                if (!Proxy.RestoreOwned(testLease, () => new ProxySnapshot { Flags = 3, Server = testLease.Endpoint }, value => applied = value) || applied != old || applied.AutoUrl != old.AutoUrl || applied.Flags != 13) throw new Exception("restore complete original settings");
                applied = null;
                if (Proxy.RestoreOwned(testLease, () => new ProxySnapshot { Flags = 3, Server = "new-user-proxy:5678" }, value => applied = value) || applied != null) throw new Exception("restore overwrites later user changes");
                passed.Add("original PAC, bypass, server and flags restored through injectable proxy store");
                ProxySnapshot snapshot = Proxy.Read(); if (snapshot.Flags < 0) throw new Exception("query proxy"); passed.Add("Windows proxy snapshot query without changing settings");
                Files.Save(path, new { passed = true, checks = passed });
            } catch (Exception error) { Files.Save(path, new { passed = false, checks = passed, error = error.ToString() }); Environment.ExitCode = 1; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Keyworld
{
    static class Program
    {
        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x0100;
        const int WM_KEYUP = 0x0101;
        const int WM_SYSKEYDOWN = 0x0104;
        const int WM_SYSKEYUP = 0x0105;
        const int LLKHF_EXTENDED = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT
        {
            public int vkCode;
            public int scanCode;
            public int flags;
            public int time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        class Client
        {
            public Stream Stream;
            public object Gate = new object();
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        static bool OwnWindowForeground()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            StringBuilder sb = new StringBuilder(256);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString().IndexOf("Keyworld", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        const int SW_RESTORE = 9;

        // 当前版本号；发布新版本时在外壳递增。
        const string AppVersion = "0.6.0";
        // 内置更新清单地址（按顺序尝试，第一个通了就用它）
        static readonly string[] DefaultManifestUrls = new string[] {
            "https://gh-proxy.com/https://raw.githubusercontent.com/chuYL666/keyworld-windows/main/update.json",
            "https://ghfast.top/https://raw.githubusercontent.com/chuYL666/keyworld-windows/main/update.json",
            "https://cdn.jsdelivr.net/gh/chuYL666/keyworld-windows@main/update.json"
        };

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcess(string lpApplicationName, string lpCommandLine, IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment,
            string lpCurrentDirectory, ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

        delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        static HookProc hookDelegate = HookProcImpl;
        static IntPtr hookId = IntPtr.Zero;
        static volatile bool backgroundActive = false;
        static Process edgeProcess;
        static string baseDir;
        static string appRoot;
        static int port;
        static bool shuttingDown = false;
        static NotifyIcon tray;
        static ToolStripMenuItem autostartItem;
        static volatile bool edgeGone = false;
        // 开机自启（带 --tray 参数）时不弹窗口，直接在托盘后台运行
        static bool startHidden = false;
        static int keyEventCount = 0;
        static readonly Dictionary<string, DateTime> heldCodes = new Dictionary<string, DateTime>();
        static readonly object heldLock = new object();
        static int hookError = 0;

        // ---- 按键统计 ----
        static readonly object statsLock = new object();
        static bool statsEnabled = true;
        static long statTotal = 0;
        static int statToday = 0;
        static string statDate = "";
        static int statSession = 0;
        static readonly int[] statHourly = new int[24];
        static readonly Dictionary<string, int> statKeys = new Dictionary<string, int>();
        static readonly List<DateTime> statRecent = new List<DateTime>();

        static readonly List<Client> clients = new List<Client>();
        static readonly object clientLock = new object();
        static readonly Queue<string> outbox = new Queue<string>();
        static readonly object outboxLock = new object();

        [STAThread]
        static int Main(string[] args)
        {
            // .NET Framework 默认只开 TLS 1.0，访问 GitHub 加速线路会握手失败
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | (SecurityProtocolType)192;
            }
            catch { }
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            Program.baseDir = baseDir;
            foreach (string a in args)
            {
                if (a != null && (a.Trim().Equals("--tray", StringComparison.OrdinalIgnoreCase) ||
                    a.Trim().Equals("-tray", StringComparison.OrdinalIgnoreCase) ||
                    a.Trim().Equals("/tray", StringComparison.OrdinalIgnoreCase)))
                {
                    startHidden = true;
                }
            }
            appRoot = Path.Combine(baseDir, "app");
            if (!File.Exists(Path.Combine(appRoot, "index.html")))
            {
                MessageBox.Show("找不到 app\\index.html，请把 Keyworld.exe 和 app 文件夹放在一起。", "Keyworld",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            port = FindFreePort(8761);
            backgroundActive = LoadSetting("BackgroundAudio", true);

            statsEnabled = LoadSetting("StatsEnabled", true);
            string st = LoadStringSetting("StatsTotal", "0");
            long tl;
            if (long.TryParse(st, out tl) && tl >= 0) statTotal = tl;
            statDate = LoadStringSetting("StatsDate", "");
            string st2 = LoadStringSetting("StatsToday", "0");
            int td;
            if (int.TryParse(st2, out td) && td >= 0) statToday = td;
            if (statDate != DateTime.Now.ToString("yyyy-MM-dd")) { statToday = 0; statDate = DateTime.Now.ToString("yyyy-MM-dd"); }
            LoadStatsDetail();

            audio.Profile = LoadStringSetting("SelectedProfile", "red");
            audio.Muted = LoadSetting("Muted", false);
            string vol = LoadStringSetting("Volume", "70");
            double parsed;
            if (double.TryParse(vol, out parsed) && parsed >= 0 && parsed <= 100) audio.Gain = parsed / 100.0;
            int devIdx;
            if (!int.TryParse(LoadStringSetting("AudioDevice", "-1"), out devIdx)) devIdx = WAVE_MAPPER;
            audio.DeviceIndex = devIdx;
            audio.EnsureOpen(44100);

            Thread serverThread = new Thread(new ThreadStart(ServerLoop));
            serverThread.IsBackground = true;
            serverThread.Start();

            Thread sender = new Thread(new ThreadStart(SenderLoop));
            sender.IsBackground = true;
            sender.Start();

            Thread.Sleep(250);

            hookId = SetWindowsHookEx(WH_KEYBOARD_LL, hookDelegate, GetModuleHandle(null), 0);
            if (hookId == IntPtr.Zero) hookError = Marshal.GetLastWin32Error();

            InitTray();

            EnsureAutostartArg();

            if (startHidden)
            {
                // 开机自启：只在托盘跑，不弹窗口；点托盘图标才打开界面
                try { tray.ShowBalloonTip(2500, "Keyworld", "已在托盘后台运行，双击图标打开界面。", ToolTipIcon.Info); } catch { }
            }
            else
            {
                LaunchWindow();
            }

            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 400;
            timer.Tick += delegate
            {
                if (bubbleRequested)
                {
                    bubbleRequested = false;
                    try { ShowTrayBubble(); } catch { }
                }
                if (edgeProcess != null && edgeProcess.HasExited)
                {
                    edgeProcess = null;
                    if (!edgeGone)
                    {
                        edgeGone = true;
                        // 窗口刚关掉：页面这条声音通道彻底没了，必须由外壳接管。
                        // 外壳的播放流可能还是开机时打开的（设备早就换过），这里重新开一次，
                        // 保证"点×收进托盘"和"一直挂在托盘"两条路走的是同一个设备。
                        try { audio.Reopen("窗口关闭，外壳接管发声"); } catch { }
                        NotifyTray();
                    }
                }
            };
            timer.Start();

            System.Windows.Forms.Timer sweep = new System.Windows.Forms.Timer();
            sweep.Interval = 120;
            sweep.Tick += delegate { try { audio.Sweep(); } catch { } };
            sweep.Start();

            // 输出设备看门狗：插拔耳机 / 蓝牙音箱上下线后自动把播放流搬到新设备
            System.Windows.Forms.Timer deviceWatch = new System.Windows.Forms.Timer();
            deviceWatch.Interval = 1500;
            deviceWatch.Tick += delegate { try { audio.WatchDevice(); } catch { } };
            deviceWatch.Start();

            Application.Run(new ApplicationContext());
            Shutdown();
            return 0;
        }

        static void Shutdown()
        {
            if (shuttingDown) return;
            shuttingDown = true;
            backgroundActive = false;
            if (hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hookId);
                hookId = IntPtr.Zero;
            }
            try { if (edgeProcess != null && !edgeProcess.HasExited) edgeProcess.Kill(); } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            try { SaveStats(); } catch { }   // 退出前把还没落盘的统计写下去
            try { audio.Close(); } catch { }
            try { Application.Exit(); } catch { }
            Environment.Exit(0);
        }

        // ---------------- tray ----------------

        static void InitTray()
        {
            tray = new NotifyIcon();
            tray.Text = "Keyworld";
            try { tray.Icon = new Icon(Path.Combine(baseDir, "app.ico")); }
            catch { tray.Icon = SystemIcons.Application; }
            tray.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem open = new ToolStripMenuItem("打开主窗口");
            open.Click += delegate { RestoreWindow(); };

            autostartItem = new ToolStripMenuItem("开机自启");
            autostartItem.Checked = GetAutostart();
            autostartItem.Click += delegate
            {
                SetAutostart(!autostartItem.Checked);
                autostartItem.Checked = GetAutostart();
            };

            ToolStripMenuItem testItem = new ToolStripMenuItem("测试声音");
            testItem.Click += delegate
            {
                if (!audio.Available) audio.EnsureOpen(44100);
                audio.TestSound();
                string dev = audio.DeviceName.Length > 0 ? audio.DeviceName : "(没有打开输出设备)";
                try
                {
                    tray.ShowBalloonTip(2500, "Keyworld 测试声音",
                        "正在通过「" + dev + "」发声。没听到就在界面里换一个输出设备。", ToolTipIcon.Info);
                }
                catch { }
            };

            ToolStripMenuItem update = new ToolStripMenuItem("检查更新");
            update.Click += delegate { CheckUpdateFromTray(); };

            ToolStripMenuItem quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { Shutdown(); };

            menu.Items.Add(open);
            menu.Items.Add(autostartItem);
            menu.Items.Add(testItem);
            menu.Items.Add(update);
            menu.Items.Add(quit);
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { RestoreWindow(); };
            // 左键单击托盘：弹出自绘的气泡小窗（不是系统菜单，也不是浏览器页面）
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowTrayBubble();
            };
        }

        // ---------------- 托盘气泡窗口 ----------------

        static Form bubbleForm = null;
        static volatile bool bubbleRequested = false;
        static string bubbleShotPath = null;
        static Dictionary<string, string> catalogNames = null;

        // 把轴体 id 翻成「青轴 CHERRY MX Blue」
        static string ProfileLabel(string id)
        {
            if (catalogNames == null)
            {
                Dictionary<string, string> map = new Dictionary<string, string>();
                try
                {
                    string json = File.ReadAllText(Path.Combine(appRoot, "sounds", "catalog.json"), Encoding.UTF8);
                    int i = 0;
                    while (true)
                    {
                        int at = json.IndexOf("\"id\"", i, StringComparison.Ordinal);
                        if (at < 0) break;
                        string sid = JsonField(json, at, "id");
                        string sname = JsonField(json, at, "name");
                        string smodel = JsonField(json, at, "model");
                        if (!string.IsNullOrEmpty(sid) && !map.ContainsKey(sid))
                        {
                            string label = sname;
                            if (!string.IsNullOrEmpty(smodel)) label = (label.Length > 0 ? label + " " : "") + smodel;
                            map[sid] = label.Length > 0 ? label : sid;
                        }
                        i = at + 4;
                    }
                }
                catch { }
                catalogNames = map;
            }
            string found;
            if (catalogNames.TryGetValue(id, out found)) return found;
            return id;
        }

        static string JsonField(string json, int from, string key)
        {
            int k = json.IndexOf("\"" + key + "\"", from, StringComparison.Ordinal);
            if (k < 0) return "";
            int colon = json.IndexOf(':', k);
            if (colon < 0) return "";
            int q1 = json.IndexOf('"', colon);
            if (q1 < 0) return "";
            int q2 = json.IndexOf('"', q1 + 1);
            if (q2 < 0) return "";
            return json.Substring(q1 + 1, q2 - q1 - 1);
        }

        static void ShowTrayBubble()
        {
            if (bubbleForm != null && bubbleForm.Visible)
            {
                bubbleForm.Close();
                bubbleForm = null;
                return;
            }

            int w = 316;
            int h = 268;
            Form f = new Form();
            bubbleForm = f;
            f.FormBorderStyle = FormBorderStyle.None;
            f.ShowInTaskbar = false;
            f.TopMost = true;
            f.StartPosition = FormStartPosition.Manual;
            f.BackColor = Color.White;
            f.Size = new Size(w, h);
            f.Font = new Font("Microsoft YaHei UI", 9f);
            f.Padding = new Padding(1);
            f.Deactivate += delegate { try { f.Close(); } catch { } };

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            f.Location = new Point(area.Right - w - 12, area.Bottom - h - 12);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Color.FromArgb(250, 248, 255);
            f.Controls.Add(card);

            Label title = new Label();
            title.Text = "Keyworld";
            title.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(75, 63, 168);
            title.SetBounds(18, 14, 150, 26);
            card.Controls.Add(title);

            Label ver = new Label();
            ver.Text = "v" + AppVersion;
            ver.ForeColor = Color.FromArgb(150, 143, 175);
            ver.TextAlign = ContentAlignment.MiddleRight;
            ver.SetBounds(w - 90, 18, 66, 20);
            card.Controls.Add(ver);

            Label sw = new Label();
            sw.Text = "轴体  " + ProfileLabel(audio.Profile);
            sw.ForeColor = Color.FromArgb(70, 64, 96);
            sw.SetBounds(18, 44, w - 36, 20);
            card.Controls.Add(sw);

            Label devLabel = new Label();
            devLabel.Text = "输出  " + (audio.DeviceName.Length > 0 ? audio.DeviceName : "未打开");
            devLabel.ForeColor = Color.FromArgb(138, 131, 161);
            devLabel.AutoEllipsis = true;
            devLabel.SetBounds(18, 66, w - 36, 20);
            card.Controls.Add(devLabel);

            Label stat = new Label();
            stat.Text = "今日 " + statToday + " 次 · 累计 " + statTotal + " 次";
            stat.ForeColor = Color.FromArgb(138, 131, 161);
            stat.SetBounds(18, 88, w - 36, 20);
            card.Controls.Add(stat);

            Panel line = new Panel();
            line.BackColor = Color.FromArgb(233, 227, 250);
            line.SetBounds(16, 114, w - 32, 1);
            card.Controls.Add(line);

            Button bgBtn = new Button();
            bgBtn.FlatStyle = FlatStyle.Flat;
            bgBtn.FlatAppearance.BorderColor = Color.FromArgb(217, 207, 255);
            bgBtn.BackColor = Color.White;
            bgBtn.ForeColor = Color.FromArgb(90, 75, 196);
            bgBtn.Text = backgroundActive ? "后台音效：开" : "后台音效：关";
            bgBtn.SetBounds(18, 126, 132, 32);
            bgBtn.Click += delegate
            {
                backgroundActive = !backgroundActive;
                SaveSetting("BackgroundAudio", backgroundActive);
                BroadcastState();
                bgBtn.Text = backgroundActive ? "后台音效：开" : "后台音效：关";
            };
            card.Controls.Add(bgBtn);

            Button testBtn = new Button();
            testBtn.FlatStyle = FlatStyle.Flat;
            testBtn.FlatAppearance.BorderColor = Color.FromArgb(217, 207, 255);
            testBtn.BackColor = Color.White;
            testBtn.ForeColor = Color.FromArgb(90, 75, 196);
            testBtn.Text = "测试声音";
            testBtn.SetBounds(w - 150, 126, 132, 32);
            testBtn.Click += delegate
            {
                if (!audio.Available) audio.EnsureOpen(44100);
                audio.TestSound();
                devLabel.Text = "输出  " + (audio.DeviceName.Length > 0 ? audio.DeviceName : "未打开");
            };
            card.Controls.Add(testBtn);

            Button openBtn = new Button();
            openBtn.FlatStyle = FlatStyle.Flat;
            openBtn.FlatAppearance.BorderColor = Color.FromArgb(217, 207, 255);
            openBtn.BackColor = Color.White;
            openBtn.ForeColor = Color.FromArgb(90, 75, 196);
            openBtn.Text = "打开界面";
            openBtn.SetBounds(18, 170, 132, 32);
            openBtn.Click += delegate { f.Close(); RestoreWindow(); };
            card.Controls.Add(openBtn);

            Button quitBtn = new Button();
            quitBtn.FlatStyle = FlatStyle.Flat;
            quitBtn.FlatAppearance.BorderColor = Color.FromArgb(240, 214, 222);
            quitBtn.BackColor = Color.White;
            quitBtn.ForeColor = Color.FromArgb(160, 70, 92);
            quitBtn.Text = "退出";
            quitBtn.SetBounds(w - 150, 170, 132, 32);
            quitBtn.Click += delegate { Shutdown(); };
            card.Controls.Add(quitBtn);

            Label foot = new Label();
            foot.Text = "右键托盘图标可打开完整菜单";
            foot.ForeColor = Color.FromArgb(170, 164, 190);
            foot.TextAlign = ContentAlignment.MiddleCenter;
            foot.SetBounds(0, h - 40, w, 20);
            card.Controls.Add(foot);

            // 圆角
            GraphicsPath path = new GraphicsPath();
            int r = 12;
            path.AddArc(0, 0, r * 2, r * 2, 180, 90);
            path.AddArc(w - r * 2 - 2, 0, r * 2, r * 2, 270, 90);
            path.AddArc(w - r * 2 - 2, h - r * 2 - 2, r * 2, r * 2, 0, 90);
            path.AddArc(0, h - r * 2 - 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            f.Region = new Region(path);

            f.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(214, 205, 245)))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, f.Width - 1, f.Height - 1);
                }
            };

            f.Show();
            f.Activate();

            if (bubbleShotPath != null)
            {
                string target = bubbleShotPath;
                bubbleShotPath = null;
                try
                {
                    f.Refresh();
                    using (Bitmap shot = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(shot, new Rectangle(0, 0, f.Width, f.Height));
                        shot.Save(target, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                catch { }
            }
        }

        static void RestoreWindow()
        {
            if (edgeProcess != null && !edgeProcess.HasExited)
            {
                try
                {
                    IntPtr h = edgeProcess.MainWindowHandle;
                    if (h != IntPtr.Zero)
                    {
                        ShowWindow(h, SW_RESTORE);
                        SetForegroundWindow(h);
                    }
                    return;
                }
                catch { }
            }
            edgeGone = false;
            LaunchWindow();
        }

        static void CheckUpdateFromTray()
        {
            string result = CheckUpdate();
            if (result.IndexOf("\"status\":\"latest\"") >= 0)
            {
                MessageBox.Show("已是最新版本（" + AppVersion + "）。", "Keyworld", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (result.IndexOf("\"status\":\"unconfigured\"") >= 0)
            {
                MessageBox.Show("还没有配置更新源。\n把 update.json 放到程序目录，或在注册表 HKCU\\Software\\Keyworld 新建字符串值 UpdateManifestUrl 指向清单地址。",
                    "Keyworld", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (result.IndexOf("\"status\":\"offline\"") >= 0)
            {
                MessageBox.Show("检查更新失败：连不上更新源。", "Keyworld", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string remote = ExtractJsonString(result, "version");
            string url = ExtractJsonString(result, "url");
            string notes = ExtractJsonString(result, "notes");
            string text = "发现新版本 " + remote + "（当前 " + AppVersion + "）。" +
                (string.IsNullOrEmpty(notes) ? "" : "\n\n" + notes) + "\n\n现在下载并安装？安装完成后程序会自动重启。";
            if (MessageBox.Show(text, "Keyworld", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string outcome = PrepareUpdate(url);
            if (outcome.IndexOf("\"ok\":true") >= 0)
            {
                Shutdown();
            }
            else
            {
                MessageBox.Show("更新失败：" + ExtractJsonString(outcome, "error"), "Keyworld",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static void NotifyTray()
        {
            try { tray.ShowBalloonTip(2000, "Keyworld", "已最小化到托盘，右键图标可退出。", ToolTipIcon.Info); } catch { }
        }

        // ---------------- settings ----------------

        static RegistryKey SettingsKey
        {
            get { return Registry.CurrentUser.CreateSubKey(@"Software\Keyworld"); }
        }

        static bool LoadSetting(string name, bool fallback)
        {
            try
            {
                using (RegistryKey key = SettingsKey)
                {
                    if (key == null) return fallback;
                    object value = key.GetValue(name);
                    if (value == null) return fallback;
                    return Convert.ToInt32(value) != 0;
                }
            }
            catch { return fallback; }
        }

        static void SaveSetting(string name, bool value)
        {
            try
            {
                using (RegistryKey key = SettingsKey)
                {
                    if (key == null) return;
                    key.SetValue(name, value ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        static string LoadStringSetting(string name, string fallback)
        {
            try
            {
                using (RegistryKey key = SettingsKey)
                {
                    if (key == null) return fallback;
                    object value = key.GetValue(name);
                    return value == null ? fallback : Convert.ToString(value);
                }
            }
            catch { return fallback; }
        }

        static void SaveStringSetting(string name, string value)
        {
            try
            {
                using (RegistryKey key = SettingsKey)
                {
                    if (key == null) return;
                    key.SetValue(name, value, RegistryValueKind.String);
                }
            }
            catch { }
        }

        // ---------------- autostart ----------------

        static RegistryKey RunKey
        {
            get { return Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true); }
        }

        static bool GetAutostart()
        {
            using (RegistryKey key = RunKey)
            {
                if (key == null) return false;
                return key.GetValue("Keyworld") != null;
            }
        }

        static void SetAutostart(bool on)
        {
            using (RegistryKey key = RunKey)
            {
                if (key == null) return;
                if (on)
                {
                    string exe = Assembly.GetEntryAssembly().Location;
                    // 带 --tray：开机时静默进托盘，不弹窗口
                    key.SetValue("Keyworld", "\"" + exe + "\" --tray");
                }
                else if (key.GetValue("Keyworld") != null)
                {
                    key.DeleteValue("Keyworld");
                }
            }
        }

        // 老的注册表值是裸路径，没有 --tray，会导致开机弹窗；启动时补上
        static void EnsureAutostartArg()
        {
            try
            {
                using (RegistryKey key = RunKey)
                {
                    if (key == null) return;
                    object v = key.GetValue("Keyworld");
                    if (v == null) return;
                    string cmd = Convert.ToString(v);
                    if (cmd.IndexOf("--tray", StringComparison.OrdinalIgnoreCase) >= 0) return;
                    // 已带引号的路径后面直接补参数即可
                    key.SetValue("Keyworld", cmd.TrimEnd() + " --tray");
                }
            }
            catch { }
        }

        // ---------------- update ----------------

        static string JsonEscape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c < 0x20) sb.Append("\\u" + ((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static string CheckUpdate()
        {
            string overrideUrl = ResolveManifestUrl();
            if (!string.IsNullOrEmpty(overrideUrl)) return CheckUpdateFrom(overrideUrl);
            string last = "{\"status\":\"offline\",\"current\":\"" + AppVersion + "\"}";
            for (int i = 0; i < DefaultManifestUrls.Length; i++)
            {
                last = CheckUpdateFrom(DefaultManifestUrls[i]);
                if (last.IndexOf("\"status\":\"offline\"") < 0) return last;
            }
            return last;
        }

        static string CheckUpdateFrom(string manifestUrl)
        {
            if (string.IsNullOrEmpty(manifestUrl))
                return "{\"status\":\"unconfigured\",\"current\":\"" + AppVersion + "\"}";
            try
            {
                string manifest = DownloadText(manifestUrl, 10000);
                string remote = ExtractJsonString(manifest, "version");
                string url = ExtractJsonString(manifest, "url");
                string notes = ExtractJsonString(manifest, "notes");
                if (string.IsNullOrEmpty(remote)) return "{\"status\":\"offline\",\"current\":\"" + AppVersion + "\"}";
                if (CompareVersion(remote, AppVersion) > 0)
                    return "{\"status\":\"update\",\"current\":\"" + AppVersion + "\",\"version\":\"" + JsonEscape(remote) +
                        "\",\"url\":\"" + JsonEscape(url) + "\",\"notes\":\"" + JsonEscape(notes) + "\"}";
                return "{\"status\":\"latest\",\"current\":\"" + AppVersion + "\"}";
            }
            catch
            {
                return "{\"status\":\"offline\",\"current\":\"" + AppVersion + "\"}";
            }
        }

        static string ExtractJsonString(string json, string key)
        {
            int k = json.IndexOf("\"" + key + "\"");
            if (k < 0) return "";
            int colon = json.IndexOf(':', k);
            if (colon < 0) return "";
            int q1 = json.IndexOf('"', colon);
            if (q1 < 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = q1 + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '\\') { if (i + 1 < json.Length) { sb.Append(json[++i]); } continue; }
                if (c == '"') break;
                sb.Append(c);
            }
            return sb.ToString();
        }

        static int CompareVersion(string a, string b)
        {
            string[] pa = a.Split('.', '-', '+');
            string[] pb = b.Split('.', '-', '+');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                int x = i < pa.Length ? ParseVer(pa[i]) : 0;
                int y = i < pb.Length ? ParseVer(pb[i]) : 0;
                if (x != y) return x > y ? 1 : -1;
            }
            return 0;
        }

        static int ParseVer(string s)
        {
            int n = 0;
            foreach (char c in s) { if (char.IsDigit(c)) n = n * 10 + (c - '0'); else break; }
            return n;
        }

        static DateTime statLastSave = DateTime.MinValue;

        static void CountKey(string code)
        {
            if (string.IsNullOrEmpty(code)) return;
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            DateTime now = DateTime.Now;
            bool save = false;
            lock (statsLock)
            {
                if (!statsEnabled) return;
                if (statDate != today)
                {
                    statDate = today;
                    statToday = 0;
                    Array.Clear(statHourly, 0, statHourly.Length);
                }
                statTotal++;
                statToday++;
                statSession++;
                statHourly[now.Hour]++;
                int c;
                statKeys.TryGetValue(code, out c);
                statKeys[code] = c + 1;
                statRecent.Add(now);
                if (statRecent.Count > 4000) statRecent.RemoveRange(0, 1000);
                if ((now - statLastSave).TotalSeconds >= 2) { statLastSave = now; save = true; }
            }
            if (save) SaveStats();
        }

        static void SaveStats()
        {
            long total;
            int today;
            string date;
            string hourlyText;
            string keysText;
            lock (statsLock)
            {
                total = statTotal;
                today = statToday;
                date = statDate;
                StringBuilder hb = new StringBuilder();
                for (int i = 0; i < 24; i++)
                {
                    if (i > 0) hb.Append(',');
                    hb.Append(statHourly[i]);
                }
                hourlyText = hb.ToString();
                StringBuilder kb = new StringBuilder();
                foreach (KeyValuePair<string, int> kv in statKeys)
                {
                    if (kb.Length > 0) kb.Append('|');
                    kb.Append(kv.Key).Append('=').Append(kv.Value);
                }
                keysText = kb.ToString();
            }
            SaveStringSetting("StatsTotal", total.ToString());
            SaveStringSetting("StatsToday", today.ToString());
            SaveStringSetting("StatsDate", date);
            SaveStringSetting("StatsHourly", hourlyText);
            SaveStringSetting("StatsKeys", keysText);
        }

        // 小时分布和最常用键也落盘，重启后柱状图和 chips 不会变空
        static void LoadStatsDetail()
        {
            if (statDate != DateTime.Now.ToString("yyyy-MM-dd")) return;
            string hourlyText = LoadStringSetting("StatsHourly", "");
            if (hourlyText.Length > 0)
            {
                string[] parts = hourlyText.Split(',');
                lock (statsLock)
                {
                    for (int i = 0; i < 24 && i < parts.Length; i++)
                    {
                        int v;
                        if (int.TryParse(parts[i], out v) && v >= 0) statHourly[i] = v;
                    }
                }
            }
            string keysText = LoadStringSetting("StatsKeys", "");
            if (keysText.Length > 0)
            {
                string[] items = keysText.Split('|');
                lock (statsLock)
                {
                    for (int i = 0; i < items.Length; i++)
                    {
                        int eq = items[i].IndexOf('=');
                        if (eq <= 0) continue;
                        int v;
                        if (int.TryParse(items[i].Substring(eq + 1), out v) && v > 0)
                            statKeys[items[i].Substring(0, eq)] = v;
                    }
                }
            }
        }

        static void ResetStats()
        {
            lock (statsLock)
            {
                statTotal = 0;
                statToday = 0;
                statSession = 0;
                Array.Clear(statHourly, 0, statHourly.Length);
                statKeys.Clear();
                statRecent.Clear();
            }
            SaveStats();
        }

        static string StatsJson()
        {
            bool enabled;
            long total;
            int today, session, rate;
            int[] hourly = new int[24];
            List<KeyValuePair<string, int>> top = new List<KeyValuePair<string, int>>();
            lock (statsLock)
            {
                enabled = statsEnabled;
                total = statTotal;
                today = statToday;
                session = statSession;
                Array.Copy(statHourly, hourly, 24);
                DateTime cut = DateTime.Now.AddSeconds(-60);
                for (int i = statRecent.Count - 1; i >= 0; i--)
                {
                    if (statRecent[i] >= cut) continue;
                    statRecent.RemoveRange(0, i + 1);
                    break;
                }
                rate = statRecent.Count;
                foreach (KeyValuePair<string, int> kv in statKeys) top.Add(kv);
            }
            top.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b) { return b.Value.CompareTo(a.Value); });

            StringBuilder sb = new StringBuilder();
            sb.Append("{\"enabled\":").Append(enabled ? "true" : "false");
            sb.Append(",\"total\":").Append(total);
            sb.Append(",\"today\":").Append(today);
            sb.Append(",\"session\":").Append(session);
            sb.Append(",\"rate\":").Append(rate);
            sb.Append(",\"date\":\"").Append(DateTime.Now.ToString("yyyy-MM-dd")).Append("\"");
            sb.Append(",\"hourly\":[");
            for (int i = 0; i < 24; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(hourly[i]);
            }
            sb.Append("],\"top\":[");
            int limit = Math.Min(8, top.Count);
            for (int i = 0; i < limit; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("[\"").Append(JsonEscape(top[i].Key)).Append("\",").Append(top[i].Value).Append(']');
            }
            // 每个键单独的计数，前端画成键位热力图
            sb.Append("],\"keys\":[");
            for (int i = 0; i < top.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("[\"").Append(JsonEscape(top[i].Key)).Append("\",").Append(top[i].Value).Append(']');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static string ResolveManifestUrl()
        {
            string fromRegistry = LoadStringSetting("UpdateManifestUrl", "");
            if (!string.IsNullOrEmpty(fromRegistry)) return fromRegistry;
            string local = Path.Combine(baseDir, "update.json");
            if (File.Exists(local)) return local;
            // 没有本地配置时走内置的多条地址（见 CheckUpdate）
            return "";
        }

        static string DownloadText(string url, int timeoutMs)
        {
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return File.ReadAllText(url, Encoding.UTF8);
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.UserAgent = "Keyworld/" + AppVersion;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream r = resp.GetResponseStream())
            using (StreamReader reader = new StreamReader(r, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        static string PrepareUpdate(string url)
        {
            if (string.IsNullOrEmpty(url)) return "{\"ok\":false,\"error\":\"缺少更新地址\"}";
            try
            {
                string temp = Path.Combine(Path.GetTempPath(), "KeyworldUpdate");
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                Directory.CreateDirectory(temp);
                string zipPath = Path.Combine(temp, "update.zip");

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = true;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream r = resp.GetResponseStream())
                using (FileStream fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
                {
                    byte[] buf = new byte[81920];
                    int n;
                    while ((n = r.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
                if (new FileInfo(zipPath).Length < 1000) return "{\"ok\":false,\"error\":\"更新包过小，下载可能不完整\"}";

                string install = baseDir;
                string installQ = install.Replace("'", "''");
                string ps1 = Path.Combine(temp, "update.ps1");
                string script =
                    "$ErrorActionPreference='Stop'\r\n" +
                    "$staging = Join-Path $env:TEMP 'KeyworldUpdate'\r\n" +
                    "$log = Join-Path $staging 'update.log'\r\n" +
                    "try {\r\n" +
                    "  Start-Sleep -Seconds 2\r\n" +
                    "  Get-Process Keyworld -ErrorAction SilentlyContinue | Stop-Process -Force\r\n" +
                    "  Get-CimInstance Win32_Process -Filter \"Name='msedge.exe'\" | Where-Object { $_.CommandLine -like '*KeyworldWeb*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }\r\n" +
                    "  Start-Sleep -Seconds 2\r\n" +
                    "  Expand-Archive -LiteralPath (Join-Path $staging 'update.zip') -DestinationPath (Join-Path $staging 'stage') -Force\r\n" +
                    "  robocopy (Join-Path $staging 'stage') '" + installQ + "' /E /R:2 /W:1 /NFL /NDL /NJH /NJS | Out-Null\r\n" +
                    "  'robocopy=' + $LASTEXITCODE | Out-File -FilePath $log -Encoding UTF8\r\n" +
                    "  Start-Process -FilePath (Join-Path '" + installQ + "' 'Keyworld.exe') -WorkingDirectory '" + installQ + "'\r\n" +
                    "} catch { $_.Exception.Message | Out-File -FilePath $log -Encoding UTF8 -Append }\r\n";
                File.WriteAllText(ps1, script, new UTF8Encoding(true));

                // 直接用 CreateProcess 拉起 PowerShell：路径含中文时不能用 cmd 中转（ANSI 会丢字符）
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                Process.Start(psi);
                return "{\"ok\":true}";
            }
            catch (Exception ex)
            {
                return "{\"ok\":false,\"error\":\"" + JsonEscape(ex.Message) + "\"}";
            }
        }

        // ---------------- 原生音频引擎 ----------------
        // 直接由外壳进程输出声音，窗口关掉（收进托盘）后依然有声。

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEFORMATEX
        {
            public short wFormatTag;
            public short nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public short nBlockAlign;
            public short wBitsPerSample;
            public short cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR
        {
            public IntPtr lpData;
            public int dwBufferLength;
            public int dwBytesRecorded;
            public IntPtr dwUser;
            public int dwFlags;
            public int dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MMRESULT_INFO
        {
            public int unused;
        }

        [DllImport("winmm.dll")]
        static extern int waveOutOpen(out IntPtr hwo, int uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, int dwFlags);

        [DllImport("winmm.dll")]
        static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);

        [DllImport("winmm.dll")]
        static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, int cbwh);

        [DllImport("winmm.dll")]
        static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, int cbwh);

        [DllImport("winmm.dll")]
        static extern int waveOutReset(IntPtr hwo);

        [DllImport("winmm.dll")]
        static extern int waveOutClose(IntPtr hwo);

        [DllImport("winmm.dll")]
        static extern int waveOutGetNumDevs();

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct WAVEOUTCAPS
        {
            public short wMid;
            public short wPid;
            public int vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szPname;
            public int dwFormats;
            public short wChannels;
            public short wReserved1;
            public int dwSupport;
        }

        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        static extern int waveOutGetDevCaps(IntPtr uDeviceID, ref WAVEOUTCAPS caps, int cbCaps);

        // ---- 系统默认输出设备（Core Audio）：用来判断"默认设备是否换人了" ----
        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY
        {
            public Guid fmtid;
            public int pid;
        }

        [StructLayout(LayoutKind.Explicit)]
        struct PROPVARIANT
        {
            [FieldOffset(0)]
            public short vt;
            [FieldOffset(8)]
            public IntPtr pointerValue;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            int RegisterEndpointNotificationCallback(IntPtr client);
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out int pdwState);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            int GetCount(out int cProps);
            int GetAt(int iProp, out PROPERTYKEY pkey);
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
            int Commit();
        }

        // 当前默认播放设备的 endpoint id，例如 {0.0.0.00000000}.{guid}
        static string DefaultRenderId()
        {
            try
            {
                IMMDeviceEnumerator en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 0, out dev) != 0 || dev == null) return "";
                string id;
                dev.GetId(out id);
                return id == null ? "" : id;
            }
            catch { return ""; }
        }

        // 把 endpoint id 翻成"扬声器 / 耳机 (Redmi TV Soundbar)"这种人话
        static string EndpointFriendlyName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            try
            {
                int brace = id.LastIndexOf('{');
                if (brace < 0) return "";
                string guid = id.Substring(brace).Trim('{', '}');
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{" + guid + @"}\Properties"))
                {
                    if (key == null) return "";
                    object name = key.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2");
                    object desc = key.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6");
                    string n = name == null ? "" : Convert.ToString(name);
                    string d = desc == null ? "" : Convert.ToString(desc);
                    if (n.Length > 0 && d.Length > 0 && !n.Contains("(")) return n + " (" + d + ")";
                    if (n.Length > 0) return n;
                    return d;
                }
            }
            catch { return ""; }
        }

        // 取设备名；id 传 -1 表示当前系统默认播放设备
        static string WaveOutName(int id)
        {
            try
            {
                WAVEOUTCAPS caps = new WAVEOUTCAPS();
                int rc = waveOutGetDevCaps((IntPtr)id, ref caps, Marshal.SizeOf(typeof(WAVEOUTCAPS)));
                if (rc != 0 || string.IsNullOrEmpty(caps.szPname)) return "";
                return caps.szPname.Trim();
            }
            catch { return ""; }
        }

        const int WAVE_MAPPER = -1;
        const int WHDR_DONE = 0x00000001;

        class Voice
        {
            public IntPtr HdrPtr;
            public IntPtr DataPtr;
            public GCHandle DataHandle;
            public GCHandle HdrHandle;
            public bool Free;
            public DateTime StartedUtc;
        }

        class SoundPack
        {
            public byte[] Pcm;
            public int DataOffset;
            public Dictionary<string, int[][]> Marks;
        }

        class AudioEngine
        {
            IntPtr device = IntPtr.Zero;
            bool open = false;
            string openError = "";
            int sampleRate = 44100;
            readonly Dictionary<string, SoundPack> packs = new Dictionary<string, SoundPack>();
            readonly List<Voice> voices = new List<Voice>();
            readonly object voicesLock = new object();
            // 已按音量缩放好的 PCM 缓冲，避免每次按键都重新做一遍逐采样运算
            readonly Dictionary<string, byte[]> scaledCache = new Dictionary<string, byte[]>();
            public volatile string Profile = "red";
            public volatile bool Muted = false;
            public double Gain = 0.7;
            public int PlayCount = 0;
            public string LastError = "";
            // 输出设备：-1 跟随系统默认；>=0 固定到该设备
            public volatile int DeviceIndex = -1;
            public volatile string DeviceName = "";
            public volatile string LastEvent = "";
            volatile bool needReopen = false;
            // 打开时绑定的默认设备 id，用来判断系统默认设备有没有被换掉
            string boundDefaultId = "";
            string pendingDeviceId = "";
            int pendingDeviceHits = 0;

            public bool Available { get { return open; } }
            public string DeviceError { get { return openError; } }

            public void EnsureOpen(int rate)
            {
                if (open) return;
                sampleRate = rate;
                WAVEFORMATEX fmt = new WAVEFORMATEX();
                fmt.wFormatTag = 1;
                fmt.nChannels = 1;
                fmt.nSamplesPerSec = rate;
                fmt.wBitsPerSample = 16;
                fmt.nBlockAlign = (short)(fmt.nChannels * fmt.wBitsPerSample / 8);
                fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;
                fmt.cbSize = 0;
                int want = DeviceIndex;
                int rc = waveOutOpen(out device, want, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                if (rc != 0 && want != WAVE_MAPPER)
                {
                    // 指定的设备没了（耳机拔掉等），退回跟随系统默认
                    LastEvent = "指定设备不可用（代码 " + rc + "），改为跟随系统默认";
                    want = WAVE_MAPPER;
                    DeviceIndex = WAVE_MAPPER;
                    rc = waveOutOpen(out device, want, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                }
                if (rc != 0)
                {
                    openError = "waveOutOpen 失败，代码 " + rc;
                    open = false;
                    return;
                }
                openError = "";
                open = true;
                boundDefaultId = (want == WAVE_MAPPER) ? DefaultRenderId() : "";
                DeviceName = (want == WAVE_MAPPER)
                    ? (EndpointFriendlyName(boundDefaultId).Length > 0 ? EndpointFriendlyName(boundDefaultId) : "系统默认设备")
                    : WaveOutName(want);
            }


            SoundPack GetPack(string profile)
            {
                SoundPack pack;
                if (packs.TryGetValue(profile, out pack)) return pack;
                string wav = Path.Combine(appRoot, "sounds", profile + ".wav");
                string json = Path.Combine(appRoot, "sounds", profile + ".json");
                if (!File.Exists(wav) || !File.Exists(json)) return null;
                try
                {
                    byte[] raw = File.ReadAllBytes(wav);
                    if (raw.Length < 44) return null;
                    int dataOffset = -1;
                    int dataLength = 0;
                    int pos = 12;
                    while (pos + 8 <= raw.Length)
                    {
                        string id = Encoding.ASCII.GetString(raw, pos, 4);
                        int len = BitConverter.ToInt32(raw, pos + 4);
                        if (id == "data") { dataOffset = pos + 8; dataLength = len; break; }
                        pos += 8 + len + (len % 2);
                    }
                    if (dataOffset < 0) return null;
                    if (dataOffset + dataLength > raw.Length) dataLength = raw.Length - dataOffset;
                    pack = new SoundPack();
                    pack.Pcm = raw;
                    pack.DataOffset = dataOffset;
                    pack.Marks = ParseMarks(File.ReadAllText(json, Encoding.UTF8));
                    packs[profile] = pack;
                    return pack;
                }
                catch (Exception ex) { LastError = ex.Message; return null; }
            }

            static Dictionary<string, int[][]> ParseMarks(string json)
            {
                Dictionary<string, int[][]> result = new Dictionary<string, int[][]>();
                int i = 0;
                while (i < json.Length)
                {
                    int keyStart = json.IndexOf('"', i);
                    if (keyStart < 0) break;
                    int keyEnd = json.IndexOf('"', keyStart + 1);
                    if (keyEnd < 0) break;
                    string key = json.Substring(keyStart + 1, keyEnd - keyStart - 1);
                    int arrStart = json.IndexOf('[', keyEnd);
                    if (arrStart < 0) break;
                    int depth = 0;
                    int t = arrStart;
                    while (t < json.Length)
                    {
                        if (json[t] == '[') depth++;
                        else if (json[t] == ']') { depth--; if (depth == 0) break; }
                        t++;
                    }
                    if (t >= json.Length) break;
                    string body = json.Substring(arrStart, t - arrStart + 1);
                    result[key] = ParsePairs(body);
                    i = t + 1;
                    int comma = json.IndexOf(',', i);
                    i = comma < 0 ? json.Length : comma + 1;
                }
                return result;
            }

            // body 形如 [[0,3773],[3773,1684]] 或 [[0,3773],null]
            static int[][] ParsePairs(string body)
            {
                List<int[]> list = new List<int[]>();
                int i = 1;
                while (i < body.Length - 1)
                {
                    if (body[i] == ',') { i++; continue; }
                    if (body[i] == '[')
                    {
                        int close = body.IndexOf(']', i);
                        string inner = body.Substring(i + 1, close - i - 1);
                        string[] two = inner.Split(',');
                        int a = 0, b = 0;
                        int.TryParse(two[0].Trim(), out a);
                        if (two.Length > 1) int.TryParse(two[1].Trim(), out b);
                        list.Add(new int[] { a, b });
                        i = close + 1;
                    }
                    else if (body.Substring(i).TrimStart().StartsWith("null"))
                    {
                        list.Add(null);
                        i = body.IndexOf("null", i) + 4;
                    }
                    else i++;
                }
                return list.ToArray();
            }

            public void Play(string code, bool released)
            {
                if (Muted) return;
                if (!open)
                {
                    EnsureOpen(sampleRate);
                    if (!open) return;
                }
                // 播放流长时间闲置（窗口在前台时是页面在发声，外壳这条流一直没动）
                // 可能被系统挂起：缓冲区永远不回到 DONE，队列堆满 4 条后就再也不出声了。
                // 这里先探一下有没有卡住的缓冲区，卡住就重开设备。
                bool stalled;
                lock (voicesLock) { stalled = StalledLocked(1500); }
                if (stalled) Reopen("播放流卡住，重新打开设备");
                SoundPack pack = GetPack(Profile);
                if (pack == null) return;
                int[][] ranges;
                if (!pack.Marks.TryGetValue(code, out ranges))
                {
                    if (!pack.Marks.TryGetValue("KeyF", out ranges)) return;
                }
                int idx = released ? 1 : 0;
                if (ranges == null || idx >= ranges.Length || ranges[idx] == null) return;
                int start = ranges[idx][0];
                int length = ranges[idx][1];
                if (length <= 0) return;

                int byteStart = pack.DataOffset + start * 2;
                int byteLen = length * 2;
                if (byteStart + byteLen > pack.Pcm.Length) return;

                string cacheKey = Profile + "|" + code + "|" + (released ? 1 : 0) + "|" + ((int)Math.Round(Gain * 100)).ToString();
                byte[] buffer = null;
                lock (scaledCache)
                {
                    if (!scaledCache.TryGetValue(cacheKey, out buffer))
                    {
                        if (scaledCache.Count > 600) scaledCache.Clear();
                        buffer = new byte[byteLen];
                        double gain = Gain;
                        for (int k = 0; k < byteLen; k += 2)
                        {
                            short sample = (short)(pack.Pcm[byteStart + k] | (pack.Pcm[byteStart + k + 1] << 8));
                            int scaled = (int)(sample * gain);
                            if (scaled > 32767) scaled = 32767;
                            if (scaled < -32768) scaled = -32768;
                            buffer[k] = (byte)(scaled & 0xFF);
                            buffer[k + 1] = (byte)((scaled >> 8) & 0xFF);
                        }
                        scaledCache[cacheKey] = buffer;
                    }
                }

                Voice voice;
                lock (voicesLock)
                {
                    // 排队太多说明声音已经跟不上手速，宁可丢掉这一声，
                    // 也别让它排到后面、松手了还在响。
                    if (PendingCount() >= 4) return;   // 仍在持有 voicesLock，安全

                    voice = voices.Find(v => v.Free);
                    if (voice == null)
                    {
                        if (voices.Count >= 48) return;
                        voice = new Voice();
                        voice.DataHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                        voice.HdrHandle = GCHandle.Alloc(new WAVEHDR(), GCHandleType.Pinned);
                        voice.HdrPtr = voice.HdrHandle.AddrOfPinnedObject();
                        voices.Add(voice);
                    }
                    else
                    {
                        if (voice.DataHandle.IsAllocated) voice.DataHandle.Free();
                        voice.DataHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    }
                    WAVEHDR hdr = new WAVEHDR();
                    hdr.lpData = voice.DataHandle.AddrOfPinnedObject();
                    hdr.dwBufferLength = byteLen;
                    Marshal.StructureToPtr(hdr, voice.HdrPtr, false);
                    voice.Free = false;
                    voice.StartedUtc = DateTime.UtcNow;
                    waveOutPrepareHeader(device, voice.HdrPtr, Marshal.SizeOf(typeof(WAVEHDR)));
                    int rc = waveOutWrite(device, voice.HdrPtr, Marshal.SizeOf(typeof(WAVEHDR)));
                    if (rc != 0)
                    {
                        voice.Free = true;
                        LastError = "waveOutWrite 失败，代码 " + rc;
                        needReopen = true;
                        return;
                    }
                }
                PlayCount++;
            }

            // 有没有"写了但一直播不完"的缓冲区（调用方必须持有 voicesLock）
            bool StalledLocked(int ms)
            {
                DateTime now = DateTime.UtcNow;
                for (int i = 0; i < voices.Count; i++)
                {
                    Voice v = voices[i];
                    if (v.Free) continue;
                    WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(v.HdrPtr, typeof(WAVEHDR));
                    if ((hdr.dwFlags & WHDR_DONE) != 0) continue;
                    if ((now - v.StartedUtc).TotalMilliseconds > ms) return true;
                }
                return false;
            }

            // 还没播完的缓冲区数量（调用方必须持有 voicesLock）
            int PendingCount()            {
                int n = 0;
                for (int i = 0; i < voices.Count; i++)
                {
                    Voice v = voices[i];
                    if (v.Free) continue;
                    WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(v.HdrPtr, typeof(WAVEHDR));
                    if ((hdr.dwFlags & WHDR_DONE) == 0) n++;
                }
                return n;
            }

            // 回收已播完的缓冲区
            public void Sweep()            {
                if (!open) return;
                lock (voicesLock)
                {
                    for (int i = 0; i < voices.Count; i++)
                    {
                        Voice v = voices[i];
                        if (v.Free) continue;
                        WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(v.HdrPtr, typeof(WAVEHDR));
                        if ((hdr.dwFlags & WHDR_DONE) != 0)
                        {
                            waveOutUnprepareHeader(device, v.HdrPtr, Marshal.SizeOf(typeof(WAVEHDR)));
                            if (v.DataHandle.IsAllocated) v.DataHandle.Free();
                            v.Free = true;
                        }
                    }
                }
            }

            public void Close()
            {
                if (!open) return;
                open = false;
                try { waveOutReset(device); } catch { }
                try { waveOutClose(device); } catch { }
                device = IntPtr.Zero;
            }

            // 彻底重开：清掉所有在排队的缓冲，重新打开设备。
            // 插拔耳机、蓝牙音箱连上/断开、睡眠唤醒后都要走这一步，
            // 否则 waveOut 会一直往旧设备写，声音就"消失"了。
            public void Reopen(string why)
            {
                try
                {
                    lock (voicesLock)
                    {
                        open = false;
                        if (device != IntPtr.Zero)
                        {
                            try { waveOutReset(device); } catch { }
                            for (int i = 0; i < voices.Count; i++)
                            {
                                Voice v = voices[i];
                                try { waveOutUnprepareHeader(device, v.HdrPtr, Marshal.SizeOf(typeof(WAVEHDR))); } catch { }
                                if (v.DataHandle.IsAllocated) v.DataHandle.Free();
                                if (v.HdrHandle.IsAllocated) v.HdrHandle.Free();
                                v.Free = true;
                            }
                            voices.Clear();
                            try { waveOutClose(device); } catch { }
                            device = IntPtr.Zero;
                        }
                        scaledCache.Clear();
                    }
                }
                catch { }
                EnsureOpen(sampleRate);
                pendingDeviceId = "";
                pendingDeviceHits = 0;
                LastEvent = why + " → " + (DeviceName.Length > 0 ? DeviceName : "(未打开)") +
                    (open ? "" : " " + openError);
            }

            // 每 1.5 秒看一眼：系统默认设备换人了就跟着换，写失败也重开
            public void WatchDevice()
            {
                if (needReopen)
                {
                    needReopen = false;
                    Reopen("写入失败，重新打开设备");
                    return;
                }
                bool stalled;
                lock (voicesLock) { stalled = StalledLocked(2000); }
                if (stalled)
                {
                    Reopen("播放流卡住，重新打开设备");
                    return;
                }
                if (!open)
                {
                    EnsureOpen(sampleRate);
                    return;
                }
                if (DeviceIndex == WAVE_MAPPER)
                {
                    string now = DefaultRenderId();
                    if (now.Length == 0) return;
                    if (boundDefaultId.Length == 0)
                    {
                        // 开机时设备还没枚举出来，补记一下
                        boundDefaultId = now;
                        DeviceName = EndpointFriendlyName(now);
                        return;
                    }
                    if (now == boundDefaultId)
                    {
                        pendingDeviceId = "";
                        pendingDeviceHits = 0;
                        return;
                    }
                    // 蓝牙音箱待机时系统默认设备会来回跳，连续两次都指同一个才跟着换，
                    // 免得好好的播放流被反复重开
                    if (now == pendingDeviceId) pendingDeviceHits++;
                    else { pendingDeviceId = now; pendingDeviceHits = 1; }
                    if (pendingDeviceHits >= 2) Reopen("默认输出设备已切换");
                }
            }

            public static string DevicesJson(int current)
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"current\":").Append(current).Append(",\"devices\":[");
                sb.Append("{\"id\":-1,\"name\":\"跟随系统默认\"}");
                int n = 0;
                try { n = waveOutGetNumDevs(); } catch { n = 0; }
                for (int i = 0; i < n; i++)
                {
                    string name = WaveOutName(i);
                    if (name.Length == 0) continue;
                    sb.Append(",{\"id\":").Append(i).Append(",\"name\":\"").Append(JsonEscape(name)).Append("\"}");
                }
                sb.Append("],\"default\":\"").Append(JsonEscape(EndpointFriendlyName(DefaultRenderId()))).Append("\"}");
                return sb.ToString();
            }

            // 测试音：不受静音开关影响，用来确认当前设备真的能出声
            public void TestSound()
            {
                bool oldMuted = Muted;
                Muted = false;
                try { Play("KeyA", false); }
                finally { Muted = oldMuted; }
            }
        }

        static readonly AudioEngine audio = new AudioEngine();

        // ---------------- HTTP ----------------

        static int FindFreePort(int start)
        {
            for (int p = start; p < start + 120; p++)
            {
                try
                {
                    TcpListener probe = new TcpListener(IPAddress.Loopback, p);
                    probe.Start();
                    probe.Stop();
                    return p;
                }
                catch { }
            }
            return start;
        }

        static void ServerLoop()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            Thread heartbeat = new Thread(new ThreadStart(HeartbeatLoop));
            heartbeat.IsBackground = true;
            heartbeat.Start();
            while (!shuttingDown)
            {
                TcpClient connection;
                try { connection = listener.AcceptTcpClient(); }
                catch { return; }
                TcpClient captured = connection;
                Thread worker = new Thread(delegate() { HandleClient(captured); });
                worker.IsBackground = true;
                worker.Start();
            }
        }

        static void HandleClient(object state)
        {
            TcpClient connection = (TcpClient)state;
            try
            {
                NetworkStream stream = connection.GetStream();
                connection.NoDelay = true;
                string requestLine = ReadLine(stream);
                if (string.IsNullOrEmpty(requestLine)) { connection.Close(); return; }
                string[] parts = requestLine.Split(' ');
                if (parts.Length < 2) { connection.Close(); return; }
                string path = parts[1];
                int q = path.IndexOf('?');
                if (q >= 0) path = path.Substring(0, q);

                while (true)
                {
                    string line = ReadLine(stream);
                    if (line == null || line.Length == 0) break;
                }

                if (path == "/events")
                {
                    HandleEvents(stream);
                    return;
                }
                if (path == "/toggle")
                {
                    backgroundActive = !backgroundActive;
                    SaveSetting("BackgroundAudio", backgroundActive);
                    BroadcastState();
                    WriteResponse(stream, "200 OK", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("ok"));
                    connection.Close();
                    return;
                }

                if (path == "/diag")
                {
                    int n;
                    lock (clientLock) n = clients.Count;
                    string json = "{\"hook\":" + (hookId != IntPtr.Zero ? "true" : "false") +
                        ",\"hookError\":" + hookError +
                        ",\"active\":" + (backgroundActive ? "true" : "false") +
                        ",\"keys\":" + keyEventCount +
                        ",\"clients\":" + n +
                        ",\"audio\":" + (audio.Available ? "true" : "false") +
                        ",\"audioError\":\"" + JsonEscape(audio.DeviceError + audio.LastError) + "\"" +
                        ",\"plays\":" + audio.PlayCount +
                        ",\"device\":\"" + JsonEscape(audio.DeviceName) + "\"" +
                        ",\"deviceIndex\":" + audio.DeviceIndex +
                        ",\"audioEvent\":\"" + JsonEscape(audio.LastEvent) + "\"" +
                        ",\"profile\":\"" + JsonEscape(audio.Profile) + "\"" +
                        ",\"version\":\"" + AppVersion + "\"}";
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                    connection.Close();
                    return;
                }

                if (path == "/autostart")
                {
                    string target = parts[1];
                    if (target.IndexOf("set=1", StringComparison.OrdinalIgnoreCase) >= 0) SetAutostart(true);
                    else if (target.IndexOf("set=0", StringComparison.OrdinalIgnoreCase) >= 0) SetAutostart(false);
                    bool enabled = GetAutostart();
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"enabled\":" + (enabled ? "true" : "false") + "}"));
                    connection.Close();
                    return;
                }

                if (path == "/version")
                {
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"version\":\"" + AppVersion + "\"}"));
                    connection.Close();
                    return;
                }

                if (path == "/settings")
                {
                    string selected = LoadStringSetting("SelectedProfile", "red");
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"selected\":\"" + JsonEscape(selected) + "\"}"));
                    connection.Close();
                    return;
                }

                if (path == "/settings/selected")
                {
                    string target = parts[1];
                    int s = target.IndexOf("set=");
                    if (s >= 0)
                    {
                        string val = target.Substring(s + 4);
                        int amp = val.IndexOf('&');
                        if (amp >= 0) val = val.Substring(0, amp);
                        try { val = Uri.UnescapeDataString(val); } catch { }
                        if (val.Length > 0 && val.Length < 64)
                        {
                            SaveStringSetting("SelectedProfile", val);
                            audio.Profile = val;
                        }
                    }
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    connection.Close();
                    return;
                }

                if (path == "/bubble")
                {
                    // 托盘气泡窗口（左键点托盘图标就是它），也给自动化测试直接唤起；
                    // ?shot=1 时顺带把它渲染成 bubble_shot.png，方便截图检查
                    if (QueryValue(parts[1], "shot") == "1")
                        bubbleShotPath = Path.Combine(baseDir, "bubble_shot.png");
                    bubbleRequested = true;
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    connection.Close();
                    return;
                }

                if (path == "/audio-devices")
                {
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes(AudioEngine.DevicesJson(audio.DeviceIndex)));
                    connection.Close();
                    return;
                }

                if (path == "/audio-device")
                {
                    string target = parts[1];
                    string set = QueryValue(target, "set");
                    if (!string.IsNullOrEmpty(set))
                    {
                        int idx;
                        if (int.TryParse(set, out idx) && idx >= -1 && idx < 64)
                        {
                            audio.DeviceIndex = idx;
                            SaveStringSetting("AudioDevice", idx.ToString());
                            audio.Reopen("手动切换输出设备");
                        }
                    }
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":true,\"device\":\"" + JsonEscape(audio.DeviceName) +
                        "\",\"index\":" + audio.DeviceIndex + "}"));
                    connection.Close();
                    return;
                }

                if (path == "/audio-test")
                {
                    if (!audio.Available) audio.EnsureOpen(44100);
                    audio.TestSound();
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":" + (audio.Available ? "true" : "false") +
                        ",\"device\":\"" + JsonEscape(audio.DeviceName) + "\"" +
                        ",\"error\":\"" + JsonEscape(audio.DeviceError + audio.LastError) + "\"}"));
                    connection.Close();
                    return;
                }

                if (path == "/audio-settings")
                {
                    string target = parts[1];
                    string profile = QueryValue(target, "profile");
                    string volume = QueryValue(target, "volume");
                    string muted = QueryValue(target, "muted");
                    if (!string.IsNullOrEmpty(profile) && profile.Length < 64)
                    {
                        audio.Profile = profile;
                        SaveStringSetting("SelectedProfile", profile);
                    }
                    double v;
                    if (!string.IsNullOrEmpty(volume) && double.TryParse(volume, out v) && v >= 0 && v <= 100)
                    {
                        audio.Gain = v / 100.0;
                        SaveStringSetting("Volume", volume);
                    }
                    if (!string.IsNullOrEmpty(muted))
                    {
                        audio.Muted = muted == "1" || muted.Equals("true", StringComparison.OrdinalIgnoreCase);
                        SaveSetting("Muted", audio.Muted);
                    }
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":true}"));
                    connection.Close();
                    return;
                }

                if (path == "/stats")
                {
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes(StatsJson()));
                    connection.Close();
                    return;
                }

                if (path == "/stats/settings")
                {
                    string target = parts[1];
                    string set = QueryValue(target, "set");
                    string reset = QueryValue(target, "reset");
                    if (reset == "1") ResetStats();
                    if (!string.IsNullOrEmpty(set))
                    {
                        bool on = set == "1" || set.Equals("true", StringComparison.OrdinalIgnoreCase);
                        lock (statsLock) { statsEnabled = on; }
                        SaveSetting("StatsEnabled", on);
                    }
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes(StatsJson()));
                    connection.Close();
                    return;
                }

                if (path == "/check-update")
                {
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes(CheckUpdate()));
                    connection.Close();
                    return;
                }

                if (path == "/download-update")
                {
                    string target = parts[1];
                    int s = target.IndexOf("url=");
                    string url = s >= 0 ? target.Substring(s + 4) : "";
                    try { url = Uri.UnescapeDataString(url); } catch { }
                    string result = PrepareUpdate(url);
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes(result));
                    connection.Close();
                    if (result.IndexOf("\"ok\":true") >= 0)
                    {
                        Thread.Sleep(400);
                        Shutdown();
                    }
                    return;
                }

                ServeFile(stream, path);
                connection.Close();
            }
            catch
            {
                try { connection.Close(); } catch { }
            }
        }

        static string QueryValue(string target, string key)
        {
            int i = target.IndexOf(key + "=", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return "";
            string rest = target.Substring(i + key.Length + 1);
            int amp = rest.IndexOf('&');
            if (amp >= 0) rest = rest.Substring(0, amp);
            try { return Uri.UnescapeDataString(rest); } catch { return rest; }
        }

        static string ReadLine(Stream stream)
        {
            StringBuilder sb = new StringBuilder();
            int b;
            while ((b = stream.ReadByte()) != -1)
            {
                if (b == '\n') break;
                if (b != '\r') sb.Append((char)b);
                if (sb.Length > 8192) break;
            }
            if (b == -1 && sb.Length == 0) return null;
            return sb.ToString();
        }

        static readonly Dictionary<string, string> contentTypes = new Dictionary<string, string>
        {
            { ".html", "text/html; charset=utf-8" },
            { ".js", "text/javascript; charset=utf-8" },
            { ".css", "text/css; charset=utf-8" },
            { ".json", "application/json; charset=utf-8" },
            { ".wav", "audio/wav" },
            { ".txt", "text/plain; charset=utf-8" },
            { ".svg", "image/svg+xml" },
            { ".png", "image/png" },
            { ".ico", "image/x-icon" }
        };

        static void ServeFile(Stream stream, string rawPath)
        {
            string path = rawPath;
            try { path = Uri.UnescapeDataString(path); } catch { }
            if (path.Length == 0 || path == "/") path = "/index.html";
            path = path.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(appRoot, path));
            string rootFull = Path.GetFullPath(appRoot);

            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                WriteResponse(stream, "404 Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not found"));
                return;
            }

            byte[] body;
            using (FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                body = new byte[fs.Length];
                int read = 0;
                while (read < body.Length)
                {
                    int n = fs.Read(body, read, body.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            string ext = Path.GetExtension(full).ToLowerInvariant();
            string type = contentTypes.ContainsKey(ext) ? contentTypes[ext] : "application/octet-stream";
            string head = "HTTP/1.1 200 OK\r\nContent-Type: " + type +
                "\r\nContent-Length: " + body.Length +
                "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        static void WriteResponse(Stream stream, string status, string type, byte[] body)
        {
            string head = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                "\r\nConnection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        // ---------------- event stream ----------------

        static void HandleEvents(NetworkStream stream)
        {
            string head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\n" +
                "Cache-Control: no-store\r\nConnection: keep-alive\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(head);
            stream.Write(headBytes, 0, headBytes.Length);
            stream.Flush();

            Client client = new Client();
            client.Stream = stream;
            lock (clientLock) clients.Add(client);

            SendTo(client, "{\"type\":\"state\",\"active\":" + (backgroundActive ? "true" : "false") + "}");

            try
            {
                while (true)
                {
                    Thread.Sleep(1500);
                    if (stream.ReadByte() == -1) break;
                }
            }
            catch { }
            finally
            {
                lock (clientLock) clients.Remove(client);
            }
        }

        static void SendTo(Client client, string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes("data: " + json + "\n\n");
            lock (client.Gate)
            {
                client.Stream.Write(payload, 0, payload.Length);
                client.Stream.Flush();
            }
        }

        static void BroadcastState()
        {
            Broadcast("{\"type\":\"state\",\"active\":" + (backgroundActive ? "true" : "false") + "}");
        }

        static void Broadcast(string json)
        {
            lock (outboxLock)
            {
                outbox.Enqueue(json);
                Monitor.Pulse(outboxLock);
            }
        }

        static void SenderLoop()
        {
            while (true)
            {
                string json;
                lock (outboxLock)
                {
                    while (outbox.Count == 0) Monitor.Wait(outboxLock);
                    json = outbox.Dequeue();
                }
                Client[] snapshot;
                lock (clientLock) snapshot = clients.ToArray();
                for (int i = 0; i < snapshot.Length; i++)
                {
                    try { SendTo(snapshot[i], json); }
                    catch { lock (clientLock) clients.Remove(snapshot[i]); }
                }
            }
        }

        static void HeartbeatLoop()
        {
            while (true)
            {
                Thread.Sleep(15000);
                Client[] snapshot;
                lock (clientLock) snapshot = clients.ToArray();
                for (int i = 0; i < snapshot.Length; i++)
                {
                    try
                    {
                        byte[] ping = Encoding.UTF8.GetBytes(": ping\n\n");
                        lock (snapshot[i].Gate)
                        {
                            snapshot[i].Stream.Write(ping, 0, ping.Length);
                            snapshot[i].Stream.Flush();
                        }
                    }
                    catch { }
                }
            }
        }

        // ---------------- keyboard hook ----------------

        static IntPtr HookProcImpl(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
                if (down || up)
                {
                    KBDLLHOOKSTRUCT data = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    string code = VkToCode(data.vkCode, data.scanCode, (data.flags & LLKHF_EXTENDED) != 0);
                    if (code != null)
                    {
                        keyEventCount++;
                        // 统计与后台音效开关无关，只要程序在跑就计数
                        if (down) CountKey(code);
                        // 按住不放时系统会不断重复 keydown，重复事件不再发声，
                        // 否则缓冲区排队会让声音越拖越晚，松手后还在响。
                        bool repeat = false;
                        lock (heldLock)
                        {
                            DateTime since;
                            bool holding = heldCodes.TryGetValue(code, out since);
                            if (down)
                            {
                                // 超过 3 秒没再接收到这个键的事件，就当作 keyup 丢了，重新算按下
                                if (holding && (DateTime.UtcNow - since).TotalSeconds < 3) repeat = true;
                                heldCodes[code] = DateTime.UtcNow;
                            }
                            else
                            {
                                heldCodes.Remove(code);
                            }
                        }
                        if (!repeat && backgroundActive)
                        {
                            // 窗口在前台时由页面自己发声；其余情况由外壳直接输出到声卡，
                            // 这样把窗口收进托盘后声音仍然在。
                            if (!OwnWindowForeground())
                            {
                                try { audio.Play(code, !down); } catch { }
                            }
                            else
                            {
                                Broadcast("{\"type\":\"key\",\"code\":\"" + code + "\",\"down\":" + (down ? "true" : "false") + "}");
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(hookId, nCode, wParam, lParam);
        }

        static string VkToCode(int vk, int scan, bool extended)
        {
            if (vk >= 0x41 && vk <= 0x5A) return "Key" + ((char)vk);
            if (vk >= 0x30 && vk <= 0x39) return "Digit" + ((char)vk);
            if (vk >= 0x60 && vk <= 0x69) return "Numpad" + ((char)('0' + (vk - 0x60)));
            if (vk >= 0x70 && vk <= 0x7B) return "F" + (vk - 0x6F);
            switch (vk)
            {
                case 0x08: return "Backspace";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x1B: return "Escape";
                case 0x20: return "Space";
                case 0x14: return "CapsLock";
                case 0xA0: return "ShiftLeft";
                case 0xA1: return "ShiftRight";
                case 0xA2: return "ControlLeft";
                case 0xA3: return "ControlRight";
                case 0xA4: return "AltLeft";
                case 0xA5: return "AltRight";
                case 0x10: return extended ? "ShiftRight" : "ShiftLeft";
                case 0x11: return extended ? "ControlRight" : "ControlLeft";
                case 0x12: return extended ? "AltRight" : "AltLeft";
                case 0x5B: return "MetaLeft";
                case 0x5C: return "MetaRight";
                case 0x25: return "ArrowLeft";
                case 0x26: return "ArrowUp";
                case 0x27: return "ArrowRight";
                case 0x28: return "ArrowDown";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "PageUp";
                case 0x22: return "PageDown";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0xBA: return "Semicolon";
                case 0xBB: return "Equal";
                case 0xBC: return "Comma";
                case 0xBD: return "Minus";
                case 0xBE: return "Period";
                case 0xBF: return "Slash";
                case 0xC0: return "Backquote";
                case 0xDB: return "BracketLeft";
                case 0xDC: return "Backslash";
                case 0xDD: return "BracketRight";
                case 0xDE: return "Quote";
                case 0x6A: return "NumpadMultiply";
                case 0x6B: return "NumpadAdd";
                case 0x6D: return "NumpadSubtract";
                case 0x6E: return "NumpadDecimal";
                case 0x6F: return "NumpadDivide";
                case 0x90: return "NumLock";
            }
            return null;
        }

        // ---------------- window ----------------

        static void LaunchWindow()
        {
            string url = "http://127.0.0.1:" + port + "/index.html";
            string profileDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyworldWeb");
            Directory.CreateDirectory(profileDir);

            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft\\Edge\\Application\\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft\\Edge\\Application\\msedge.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft\\Edge\\Application\\msedge.exe")
            };

            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate)) continue;
                STARTUPINFO si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                PROCESS_INFORMATION pi = new PROCESS_INFORMATION();
                string cmd = "\"" + candidate + "\" --app=" + url + " --user-data-dir=\"" + profileDir +
                    "\" --no-first-run --no-default-browser-check --window-size=1260,920" +
                    " --autoplay-policy=no-user-gesture-required" +
                    " --disable-background-timer-throttling --disable-backgrounding-occluded-windows" +
                    " --disable-renderer-backgrounding --disable-features=msEdgeSidebarV2";
                if (CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi))
                {
                    try { edgeProcess = Process.GetProcessById(pi.dwProcessId); }
                    catch { }
                    return;
                }
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                edgeProcess = Process.Start(psi);
            }
            catch
            {
                MessageBox.Show("没有找到可以打开窗口的浏览器。", "Keyworld", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}









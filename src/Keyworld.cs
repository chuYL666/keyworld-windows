using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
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

        // ---- SendInput：只用来给钩子做自检，注入一个没人会响应的虚拟键 ----
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT
        {
            public int dx; public int dy; public int mouseData; public int dwFlags; public int time; public IntPtr dwExtraInfo;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT
        {
            public ushort wVk; public ushort wScan; public int dwFlags; public int time; public IntPtr dwExtraInfo;
        }
        [StructLayout(LayoutKind.Explicit)]
        struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT
        {
            public int type; public INPUTUNION u;
        }
        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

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
        const string AppVersion = "0.7.0";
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

        // ---- 钩子事件队列：回调里只入队，统计/发声/推送给工作线程做 ----
        // 低级键盘钩子的回调一旦超时（默认约 1 秒），Windows 会把钩子静默卸掉，
        // 之后托盘还在、程序还在，但再也收不到按键——这就是"突然没声音"的真正原因。
        class KeyEvt
        {
            public string Code;
            public bool Down;
            public bool Repeat;
        }
        static readonly Queue<KeyEvt> keyQueue = new Queue<KeyEvt>();
        static readonly object keyQueueLock = new object();
        static long hookTick = 0;              // 最近一次收到按键的时间戳（Environment.TickCount）
        static volatile bool hookTestSeen = false;   // 自检注入的按键是否被钩子收到
        static volatile bool hookTestPending = false;
        static volatile bool hookReinstallRequested = false;
        static int hookReinstalls = 0;

        // ---- 按键统计 ----
        static readonly object statsLock = new object();
        static bool statsEnabled = true;
        static long statTotal = 0;
        static int statToday = 0;
        static string statDate = "";
        static int statSession = 0;
        static readonly int[] statHourly = new int[24];
        static readonly Dictionary<string, int> statKeys = new Dictionary<string, int>();
        // 每日按键数：只保留最近 30 天，更早的自动覆盖掉
        static readonly Dictionary<string, int> statDaily = new Dictionary<string, int>();
        const int StatDailyKeepDays = 30;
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

            // 单实例保护：一个用户只允许一个 Keyworld 进程，否则托盘里会冒出两个图标，
            // 两份键盘钩子还会抢着发声、抢着写统计数据。
            bool isFirstInstance;
            singleInstanceMutex = new Mutex(true, "Local\\Keyworld-SingleInstance", out isFirstInstance);
            if (!isFirstInstance)
            {
                ActivateExistingInstance();
                return 0;
            }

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
            long bak;
            if (long.TryParse(LoadStringSetting("StatsTotalBak", "0"), out bak) && bak > statTotal) statTotal = bak;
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
            hookTick = Environment.TickCount;

            Thread keyWorker = new Thread(new ThreadStart(KeyWorkerLoop));
            keyWorker.IsBackground = true;
            keyWorker.Start();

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

            // 钩子自检：静默 45 秒后注入一个无主按键试探，收不到就重装钩子
            System.Windows.Forms.Timer hookWatch = new System.Windows.Forms.Timer();
            hookWatch.Interval = 3000;
            hookWatch.Tick += delegate
            {
                try
                {
                    if (hookReinstallRequested)
                    {
                        hookReinstallRequested = false;
                        ReinstallHook();
                    }
                    HookWatchdog();
                }
                catch { }
            };
            hookWatch.Start();

            // 输出设备看门狗：插拔耳机 / 蓝牙音箱上下线后自动把播放流搬到新设备
            System.Windows.Forms.Timer deviceWatch = new System.Windows.Forms.Timer();
            deviceWatch.Interval = 1500;
            deviceWatch.Tick += delegate { try { audio.WatchDevice(); } catch { } };
            deviceWatch.Start();

            Application.Run(new ApplicationContext());
            Shutdown();
            return 0;
        }

        static Mutex singleInstanceMutex;

        // 已有实例在跑：挨个端口问一遍 /activate，让它把托盘卡片弹出来，本进程直接退出
        static void ActivateExistingInstance()
        {
            for (int p = 8761; p < 8790; p++)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + p + "/activate");
                    req.Timeout = 400;
                    req.Proxy = null;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        if (resp.StatusCode == HttpStatusCode.OK) return;
                    }
                }
                catch { }
            }
        }

        static void Shutdown()
        {            if (shuttingDown) return;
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

        // 托盘图标：优先用程序目录的 app.ico（多尺寸，跟快捷方式一致），
        // 找不到就退回 exe 内嵌图标，避免出现系统默认的白色空白图标
        static Icon LoadAppIcon()
        {
            try
            {
                string p = Path.Combine(baseDir, "app.ico");
                if (File.Exists(p)) return new Icon(p);
            }
            catch { }
            try
            {
                Icon e = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (e != null) return e;
            }
            catch { }
            return SystemIcons.Application;
        }

        static void InitTray()
        {
            tray = new NotifyIcon();
            tray.Text = "Keyworld";
            tray.Icon = LoadAppIcon();
            tray.Visible = true;

            // 不再用系统自带的右键菜单（灰白方框，很单调），
            // 左右键都弹自绘的气泡卡片。
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
                {
                    ShowTrayBubble();
                }
            };
            tray.DoubleClick += delegate(object sender, EventArgs e)
            {
                if (bubbleForm != null) { try { bubbleForm.Close(); } catch { } bubbleForm = null; }
                RestoreWindow();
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

        // 圆角矩形路径
        static GraphicsPath RoundRectPath(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 只圆上面两个角（给顶部渐变条用）
        static GraphicsPath TopRoundedPath(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
            p.CloseFigure();
            return p;
        }

        // 卡片外形：圆角矩形 + 右下角一个小尖角，指向托盘图标
        static GraphicsPath BubbleCardPath(int w, int cardH, int h, int radius)
        {
            int right = w - 1;
            int bottom = cardH - 1;
            int d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(0, 0, d, d, 180, 90);
            p.AddArc(right - d, 0, d, d, 270, 90);
            p.AddLine(right, radius, right, bottom);
            p.AddLine(right, bottom, right - 24, bottom);
            p.AddLine(right - 24, bottom, right - 24, h - 2);
            p.AddLine(right - 24, h - 2, right - 72, bottom);
            p.AddLine(right - 72, bottom, 0, bottom);
            p.AddLine(0, bottom, 0, radius);
            p.CloseFigure();
            return p;
        }

        class PillButton : Button
        {
            public Color Bg = Color.White;
            public Color BgHover = Color.FromArgb(242, 236, 255);
            public Color BorderColor = Color.FromArgb(224, 215, 252);
            public Color Fg = Color.FromArgb(86, 71, 186);
            public bool Primary = false;
            public int Radius = 15;
            // 四周留白：本体按 Inset 内缩绘制，剩下的空位用来浮起、压扁和发光
            public int Inset = 0;
            public int InsetY = 0;
            public int InsetB = 0;
            bool hover = false;

            // 浮岛让位动画：0 = 静止，>0 表示正在播放（秒）
            double animT = -1;
            System.Windows.Forms.Timer anim;

            public PillButton()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.UserPaint, true);
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                // 用卡片底色而不是透明底：透明底在非整数缩放下会在控件四边漏出 1px 灰缝
                BackColor = Color.FromArgb(253, 252, 255);
                Cursor = Cursors.Hand;
                Font = new Font("Microsoft YaHei UI", 9f);
                Size = new Size(96, 32);
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            // 按下去就起跳，不等松开，手感更跟手
            protected override void OnMouseDown(MouseEventArgs e)
            {
                PlayIsland();
                base.OnMouseDown(e);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) PlayIsland();
                base.OnKeyDown(e);
            }

            void PlayIsland()
            {
                animT = 0;
                if (anim == null)
                {
                    anim = new System.Windows.Forms.Timer();
                    anim.Interval = 15;
                    anim.Tick += delegate
                    {
                        animT += 0.015;
                        if (animT > 0.62) { animT = -1; anim.Stop(); }
                        Invalidate();
                    };
                }
                if (!anim.Enabled) anim.Start();
                Invalidate();
            }

            static double Smooth(double a, double b, double t)
            {
                if (t <= a) return 0;
                if (t >= b) return 1;
                double u = (t - a) / (b - a);
                return u * u * (3 - 2 * u);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && anim != null) { try { anim.Stop(); anim.Dispose(); } catch { } anim = null; }
                base.Dispose(disposing);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // 整块铺满卡片底色：Clear 一直盖到最外一列像素，避免边界留 1px 缝
                g.Clear(Color.FromArgb(253, 252, 255));

                Rectangle r = new Rectangle(Inset, InsetY, Width - Inset * 2 - 1, Height - InsetY - InsetB - 1);
                if (r.Width < 4 || r.Height < 4) r = new Rectangle(0, 0, Width - 1, Height - 1);

                // ---- 浮岛让位的三条曲线：抬起、压扁、回弹 ----
                float lift = 0f, squash = 0f, glowA = 0f, ringU = 0f, ringA = 0f;
                if (animT >= 0)
                {
                    double d = animT;
                    double u = Math.Min(1.0, d / 0.52);
                    double arrive = 1 - Math.Exp(-8.0 * d) * (Math.Cos(24.0 * d) + (8.0 / 24.0) * Math.Sin(24.0 * d));
                    double fall = 1 - Smooth(0.52, 1.0, u);
                    lift = (float)(Math.Max(0, arrive) * fall);
                    if (d < 0.14) { double p = 1 - d / 0.14; squash = (float)(p * p); }
                    glowA = (float)(Math.Min(1, d / 0.08) * (1 - Smooth(0.09, 0.46, d)) * 0.44);
                    ringU = (float)Math.Min(1, d / 0.46);
                    ringA = (float)((1 - ringU) * (1 - ringU) * 0.55);
                }

                // 抬起高度：尽量吃掉上下留白，视觉上真的离台
                float liftMax = Math.Min(r.Height * 0.24f, Math.Max(4, InsetY - 8));
                float liftPx = liftMax * lift;

                // 底座让位：本体离开后，槽底积一层浅浅的紫影（只在后半段，读起来是凹槽不是第二个胶囊）
                if (lift > 0.02f)
                {
                    int halfH = Math.Max(4, r.Height / 2);
                    using (GraphicsPath slot = RoundRectPath(r, Radius))
                    using (LinearGradientBrush lb = new LinearGradientBrush(
                        new Rectangle(r.X, r.Y + halfH, r.Width, r.Height - halfH + 1),
                        Color.FromArgb(0, 108, 88, 168),
                        Color.FromArgb((int)(30 * lift), 108, 88, 168), 90f))
                    {
                        g.FillPath(lb, slot);
                    }
                }

                // 柔影：跟着抬起的本体走，离台的感觉靠它
                if (lift > 0.03f && InsetB > 2)
                {
                    int shH = Math.Max(5, (int)(InsetB * 1.2f));
                    Rectangle sh = new Rectangle(r.X + Inset * 2, r.Y + r.Height - shH / 2 - (int)liftPx + 2,
                        r.Width - Inset * 4, shH);
                    if (sh.Width > 6)
                    {
                        using (GraphicsPath sp = RoundRectPath(sh, shH / 2))
                        using (PathGradientBrush sb = new PathGradientBrush(sp))
                        {
                            sb.CenterColor = Color.FromArgb((int)(70 * lift), 104, 84, 156);
                            sb.SurroundColors = new Color[] { Color.FromArgb(0, 104, 84, 156) };
                            g.FillPath(sb, sp);
                        }
                    }
                }

                GraphicsState st = g.Save();
                if (lift > 0.001f || squash > 0.001f)
                {
                    float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                    float sx = 1f + 0.035f * lift + 0.05f * squash;
                    float sy = 1f + 0.035f * lift - 0.07f * squash;
                    g.TranslateTransform(cx, cy - liftPx);
                    g.ScaleTransform(sx, sy);
                    g.TranslateTransform(-cx, -cy);
                }

                // 薄荷光晕：贴着抬起后的本体往外散，外面再补一道细边
                if (glowA > 0.004f)
                {
                    int gx = Math.Max(4, Inset + 2), gy = Math.Max(4, InsetY / 3);
                    Rectangle grow = Rectangle.Inflate(r, gx, gy);
                    if (grow.Width > 4 && grow.Height > 4)
                    {
                        using (GraphicsPath gp = RoundRectPath(grow, Radius + gx))
                        using (PathGradientBrush pb = new PathGradientBrush(gp))
                        {
                            pb.CenterColor = Color.FromArgb((int)(Math.Min(230, 255 * glowA)), 92, 234, 180);
                            pb.SurroundColors = new Color[] { Color.FromArgb(0, 96, 236, 184) };
                            g.FillPath(pb, gp);
                        }
                    }
                    using (GraphicsPath rp = RoundRectPath(r, Radius))
                    using (Pen rp2 = new Pen(Color.FromArgb((int)(190 * glowA), 112, 236, 188), 1.6f))
                    {
                        g.DrawPath(rp2, rp);
                    }
                }

                using (GraphicsPath p = RoundRectPath(r, Radius))
                {
                    if (Primary)
                    {
                        using (LinearGradientBrush brush = new LinearGradientBrush(r,
                            Color.FromArgb(126, 99, 240), Color.FromArgb(163, 135, 255), 35f))
                        {
                            g.FillPath(brush, p);
                        }
                    }
                    else
                    {
                        Color fill = hover ? BgHover : Bg;
                        // 抬起时本体提亮一点，像被光托起来
                        if (lift > 0.02f)
                        {
                            fill = Color.FromArgb(
                                Math.Min(255, fill.R + (int)(10 * lift)),
                                Math.Min(255, fill.G + (int)(12 * lift)),
                                Math.Min(255, fill.B + (int)(8 * lift)));
                        }
                        using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, p);
                        using (Pen pen = new Pen(hover ? Color.FromArgb(196, 182, 250) : BorderColor))
                        {
                            g.DrawPath(pen, p);
                        }
                    }
                }
                g.Restore(st);



                Rectangle tr = new Rectangle(r.X, r.Y - (int)Math.Round(liftPx), r.Width, r.Height);
                TextRenderer.DrawText(g, Text, Font, tr,
                    Primary ? Color.White : (hover ? Color.FromArgb(66, 51, 168) : Fg),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        // 深色菜单行：圆形图标 + 文字 + 右侧状态
        class MenuRow : Control
        {
            public string Glyph = "";
            public string Value = "";
            public bool Danger = false;
            public Color Accent = Color.FromArgb(160, 160, 168);
            bool hover = false;

            public MenuRow()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
                Cursor = Cursors.Hand;
                Height = 44;
                Font = new Font("Microsoft YaHei UI", 10.5f);
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            public void Refresh2() { Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                if (hover)
                {
                    using (GraphicsPath hp = RoundRectPath(r, 12))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(62, 62, 66)))
                    {
                        g.FillPath(b, hp);
                    }
                }

                int c = 26;
                Rectangle circle = new Rectangle(12, (Height - c) / 2, c, c);
                using (SolidBrush cb = new SolidBrush(Danger ? Color.FromArgb(84, 44, 48) : Color.FromArgb(70, 70, 76)))
                using (GraphicsPath cp = RoundRectPath(circle, c / 2))
                {
                    g.FillPath(cb, cp);
                }
                using (Font gf = new Font("Segoe UI Symbol", 10f))
                {
                    TextRenderer.DrawText(g, Glyph, gf, circle,
                        Danger ? Color.FromArgb(255, 150, 150) : Color.FromArgb(232, 232, 238),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }

                Rectangle textRect = new Rectangle(50, 0, Width - 50 - 62, Height);
                TextRenderer.DrawText(g, Text, Font, textRect,
                    Danger ? Color.FromArgb(255, 138, 138) : Color.FromArgb(242, 242, 246),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

                if (Value.Length > 0)
                {
                    Rectangle vr = new Rectangle(Width - 66, 0, 54, Height);
                    using (Font vf = new Font("Microsoft YaHei UI", 8.5f))
                    {
                        TextRenderer.DrawText(g, Value, vf, vr, Accent,
                            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    }
                }
            }
        }

        // 深色圆角菜单卡片
        // 自绘卡片：白底 + 顶部紫色渐变 + 圆角 + 尖角（气泡样式）
        // 近 30 天每日按键的小趋势折线（卡片里用）
        class TrendPanel : Control
        {
            public int[] Values = new int[0];

            public TrendPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
            }

            public static GraphicsPath SmoothCurve(PointF[] p)
            {
                GraphicsPath path = new GraphicsPath();
                if (p.Length == 0) return path;
                if (p.Length == 1) { path.AddEllipse(p[0].X - 1, p[0].Y - 1, 2, 2); return path; }
                path.AddLine(p[0], p[0]);
                for (int i = 0; i < p.Length - 1; i++)
                {
                    PointF p0 = i == 0 ? p[0] : p[i - 1];
                    PointF p1 = p[i];
                    PointF p2 = p[i + 1];
                    PointF p3 = (i + 2 < p.Length) ? p[i + 2] : p2;
                    PointF c1 = new PointF(p1.X + (p2.X - p0.X) / 6f, p1.Y + (p2.Y - p0.Y) / 6f);
                    PointF c2 = new PointF(p2.X - (p3.X - p1.X) / 6f, p2.Y - (p3.Y - p1.Y) / 6f);
                    path.AddBezier(p1, c1, c2, p2);
                }
                return path;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle box = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath bp = RoundRectPath(box, 12))
                {
                    using (LinearGradientBrush bg = new LinearGradientBrush(box,
                        Color.FromArgb(250, 248, 255), Color.FromArgb(245, 241, 255), 90f))
                    {
                        g.FillPath(bg, bp);
                    }
                    using (Pen border = new Pen(Color.FromArgb(236, 230, 252))) g.DrawPath(border, bp);
                }
                if (Values == null || Values.Length < 2) return;

                int n = Values.Length;
                float padX = 12f, padTop = 10f, padBottom = 8f;
                float w = Width - padX * 2 - 2;
                float h = Height - padTop - padBottom;
                int max = 1;
                for (int i = 0; i < n; i++) if (Values[i] > max) max = Values[i];

                PointF[] pts = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    float fx = padX + w * i / (float)(n - 1);
                    // 开方缩放：单日暴增（比如换新键盘那天）不会把其余日子压成一条直线
                    float ratio = (float)Math.Sqrt(Values[i] / (double)max);
                    float fy = padTop + h * (1f - ratio);
                    pts[i] = new PointF(fx, fy);
                }

                // 底部基线
                using (Pen basePen = new Pen(Color.FromArgb(232, 226, 248)))
                {
                    g.DrawLine(basePen, padX, Height - padBottom, Width - padX - 2, Height - padBottom);
                }

                using (GraphicsPath curve = SmoothCurve(pts))
                {
                    using (GraphicsPath area = (GraphicsPath)curve.Clone())
                    {
                        area.AddLine(pts[n - 1].X, pts[n - 1].Y, pts[n - 1].X, Height - padBottom);
                        area.AddLine(pts[n - 1].X, Height - padBottom, pts[0].X, Height - padBottom);
                        area.CloseFigure();
                        RectangleF ab = area.GetBounds();
                        if (ab.Height < 1) ab.Height = 1;
                        using (LinearGradientBrush fill = new LinearGradientBrush(ab,
                            Color.FromArgb(120, 124, 99, 240), Color.FromArgb(6, 124, 99, 240), 90f))
                        {
                            g.FillPath(fill, area);
                        }
                    }
                    using (Pen line = new Pen(Color.FromArgb(124, 99, 240), 2.2f))
                    {
                        line.StartCap = LineCap.Round;
                        line.EndCap = LineCap.Round;
                        g.DrawPath(line, curve);
                    }
                }

                // 最后一天的点
                PointF last = pts[n - 1];
                using (SolidBrush outer = new SolidBrush(Color.White)) g.FillEllipse(outer, last.X - 4.5f, last.Y - 4.5f, 9f, 9f);
                using (SolidBrush dot = new SolidBrush(Color.FromArgb(124, 99, 240))) g.FillEllipse(dot, last.X - 2.6f, last.Y - 2.6f, 5.2f, 5.2f);
            }
        }

        // 自绘卡片：白底 + 顶部紫色渐变 + 圆角 + 尖角（气泡样式），按 DPI 等比缩放
        class BubbleForm : Form
        {
            public GraphicsPath CardPath;
            public Font TitleFont;
            public Font SubFont;
            public Font VersionFont;
            public float Scale = 1f;

            public int S(int v) { return (int)Math.Round(v * Scale); }

            public BubbleForm()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.UserPaint, true);
                AutoScaleMode = AutoScaleMode.None;
                BackColor = Color.FromArgb(253, 252, 255);   // 底色同卡片，子控件边缘不会漏灰
                TitleFont = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
                SubFont = new Font("Microsoft YaHei UI", 8f);
                VersionFont = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (CardPath == null) return;

                using (SolidBrush white = new SolidBrush(Color.FromArgb(253, 252, 255)))
                {
                    g.FillPath(white, CardPath);
                }

                int headH = S(66);
                Rectangle header = new Rectangle(0, 0, Width, headH);
                using (GraphicsPath hp = TopRoundedPath(new Rectangle(0, 0, Width - 1, headH), S(18)))
                {
                    using (LinearGradientBrush brush = new LinearGradientBrush(header,
                        Color.FromArgb(112, 86, 238), Color.FromArgb(160, 130, 255), 20f))
                    {
                        g.FillPath(brush, hp);
                    }
                }

                using (SolidBrush t = new SolidBrush(Color.White))
                {
                    g.DrawString("Keyworld", TitleFont, t, S(20), S(12));
                }
                using (SolidBrush s = new SolidBrush(Color.FromArgb(226, 219, 255)))
                {
                    g.DrawString("机械轴实录 · 键盘声音实验室", SubFont, s, S(21), S(42));
                }

                Rectangle pill = new Rectangle(Width - S(78), S(16), S(58), S(22));
                using (GraphicsPath pp = RoundRectPath(pill, S(11)))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(70, 255, 255, 255))) g.FillPath(b, pp);
                }
                TextRenderer.DrawText(g, "v" + AppVersion, VersionFont, pill, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                using (Pen pen = new Pen(Color.FromArgb(214, 204, 246)))
                {
                    g.DrawPath(pen, CardPath);
                }
            }
        }

        static float uiScale = 1f;
        static int Sc(int v) { return (int)Math.Round(v * uiScale); }

        // 开关型胶囊按钮：开=绿色/关=灰色
        static void SetToggleStyle(PillButton b, bool on, string text)
        {
            b.Text = text;
            if (on)
            {
                b.Fg = Color.FromArgb(38, 145, 102);
                b.BorderColor = Color.FromArgb(188, 229, 210);
                b.Bg = Color.FromArgb(246, 253, 250);
                b.BgHover = Color.FromArgb(232, 250, 241);
            }
            else
            {
                b.Fg = Color.FromArgb(150, 143, 176);
                b.BorderColor = Color.FromArgb(228, 222, 244);
                b.Bg = Color.FromArgb(252, 251, 255);
                b.BgHover = Color.FromArgb(243, 240, 252);
            }
            b.Invalidate();
        }

        static void ShowTrayBubble()
        {
            if (bubbleForm != null && bubbleForm.Visible)
            {
                bubbleForm.Close();
                bubbleForm = null;
                return;
            }

            try
            {
                using (Graphics gd = Graphics.FromHwnd(IntPtr.Zero)) uiScale = gd.DpiX / 96f;
            }
            catch { uiScale = 1f; }
            if (uiScale < 1f) uiScale = 1f;

            int w = Sc(352);
            int cardH = Sc(380);
            int h = cardH;

            BubbleForm f = new BubbleForm();
            f.Scale = uiScale;
            bubbleForm = f;
            f.FormBorderStyle = FormBorderStyle.None;
            f.ShowInTaskbar = false;
            f.TopMost = true;
            f.StartPosition = FormStartPosition.Manual;
            f.AutoScaleMode = AutoScaleMode.None;
            f.Size = new Size(w, h);
            f.Font = new Font("Microsoft YaHei UI", 9f);
            f.Deactivate += delegate { try { f.Close(); } catch { } };

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            // 无缝贴边：卡片右下角正好压在任务栏上沿和屏幕右沿
            f.Location = new Point(area.Right - w, area.Bottom - h);

            f.CardPath = RoundRectPath(new Rectangle(0, 0, w - 1, h - 1), Sc(18));
            f.Region = new Region(f.CardPath);

            // ---- 三行信息 ----
            Label l1 = MakeLabel("轴体", Sc(20), Sc(78), Sc(60), Color.FromArgb(150, 143, 176), 8.5f);
            Label v1 = MakeLabel(ProfileLabel(audio.Profile), Sc(82), Sc(76), w - Sc(104),
                Color.FromArgb(62, 54, 94), 9.5f, true);
            Label l2 = MakeLabel("输出", Sc(20), Sc(104), Sc(60), Color.FromArgb(150, 143, 176), 8.5f);
            Label v2 = MakeLabel(audio.DeviceName.Length > 0 ? audio.DeviceName : "未打开", Sc(82), Sc(102),
                w - Sc(104), Color.FromArgb(62, 54, 94), 9.5f, true);
            Label l3 = MakeLabel("统计", Sc(20), Sc(130), Sc(60), Color.FromArgb(150, 143, 176), 8.5f);
            Label v3 = MakeLabel("今日 " + statToday + " · 本周 " + CountWeek(), Sc(82), Sc(128), w - Sc(104),
                Color.FromArgb(62, 54, 94), 9.5f, true);
            Label l4 = MakeLabel("", Sc(20), Sc(156), Sc(60), Color.FromArgb(150, 143, 176), 8.5f);
            Label v4 = MakeLabel("本月 " + CountMonth() + " · 累计 " + statTotal, Sc(82), Sc(154), w - Sc(104),
                Color.FromArgb(62, 54, 94), 9.5f, true);
            v2.AutoEllipsis = true;
            f.Controls.Add(l1); f.Controls.Add(v1);
            f.Controls.Add(l2); f.Controls.Add(v2);
            f.Controls.Add(l3); f.Controls.Add(v3);
            f.Controls.Add(l4); f.Controls.Add(v4);

            Panel line = new Panel();
            line.BackColor = Color.FromArgb(233, 227, 250);
            line.SetBounds(Sc(20), Sc(184), w - Sc(40), Math.Max(1, Sc(1)));
            f.Controls.Add(line);
            int[] series = DailySeries(StatDailyKeepDays);
            int seriesMax = 1;
            for (int i = 0; i < series.Length; i++) if (series[i] > seriesMax) seriesMax = series[i];
            f.Controls.Add(MakeLabel("近 30 天每日按键 · 峰值 " + seriesMax + " 次", Sc(20), Sc(190), Sc(260),
                Color.FromArgb(150, 143, 176), 8f));

            // 近 30 天趋势小折线
            TrendPanel trend = new TrendPanel();
            trend.Values = series;
            trend.SetBounds(Sc(20), Sc(208), w - Sc(40), Sc(58));
            f.Controls.Add(trend);

            // ---- 六个胶囊按钮 ----
            int bx = Sc(20), by = Sc(274), bw = Sc(96), bh = Sc(32), gap = Sc(10);
            int padX = Sc(4), padY = Sc(9), padB = Sc(4);   // 给浮起/光晕留的边，视觉尺寸不变
            PillButton bgBtn = new PillButton();
            bgBtn.Radius = Sc(15);
            bgBtn.Inset = padX;
            bgBtn.InsetY = padY;
            bgBtn.InsetB = padB;
            bgBtn.SetBounds(bx - padX, by - padY, bw + padX * 2, bh + padY + padB);
            SetToggleStyle(bgBtn, backgroundActive, backgroundActive ? "后台音效 开" : "后台音效 关");
            bgBtn.Click += delegate
            {
                backgroundActive = !backgroundActive;
                SaveSetting("BackgroundAudio", backgroundActive);
                BroadcastState();
                SetToggleStyle(bgBtn, backgroundActive, backgroundActive ? "后台音效 开" : "后台音效 关");
            };
            f.Controls.Add(bgBtn);

            PillButton testBtn = new PillButton();
            testBtn.Radius = Sc(15);
            testBtn.Inset = padX;
            testBtn.InsetY = padY;
            testBtn.InsetB = padB;
            testBtn.SetBounds(bx + bw + gap - padX, by - padY, bw + padX * 2, bh + padY + padB);
            testBtn.Text = "测试声音";
            testBtn.Click += delegate
            {
                if (!audio.Available) audio.EnsureOpen(44100);
                audio.TestSound();
                v2.Text = audio.DeviceName.Length > 0 ? audio.DeviceName : "未打开";
                testBtn.Text = "已发声";
                System.Windows.Forms.Timer back = new System.Windows.Forms.Timer();
                back.Interval = 900;
                back.Tick += delegate { back.Stop(); back.Dispose(); testBtn.Text = "测试声音"; };
                back.Start();
            };
            f.Controls.Add(testBtn);

            PillButton autoBtn = new PillButton();
            autoBtn.Radius = Sc(15);
            autoBtn.Inset = padX;
            autoBtn.InsetY = padY;
            autoBtn.InsetB = padB;
            autoBtn.SetBounds(bx + (bw + gap) * 2 - padX, by - padY, bw + padX * 2, bh + padY + padB);
            SetToggleStyle(autoBtn, GetAutostart(), GetAutostart() ? "自启 已开" : "自启 已关");
            autoBtn.Click += delegate
            {
                bool now = GetAutostart();
                SetAutostart(!now);
                bool next = GetAutostart();
                SetToggleStyle(autoBtn, next, next ? "自启 已开" : "自启 已关");
            };
            f.Controls.Add(autoBtn);

            int by2 = by + bh + gap;
            PillButton updateBtn = new PillButton();
            updateBtn.Radius = Sc(15);
            updateBtn.Inset = padX;
            updateBtn.InsetY = padY;
            updateBtn.InsetB = padB;
            updateBtn.SetBounds(bx - padX, by2 - padY, bw + padX * 2, bh + padY + padB);
            updateBtn.Text = "检查更新";
            updateBtn.Click += delegate
            {
                f.Close();
                bubbleForm = null;
                CheckUpdateFromTray();
            };
            f.Controls.Add(updateBtn);

            PillButton openBtn = new PillButton();
            openBtn.Radius = Sc(15);
            openBtn.Inset = padX;
            openBtn.InsetY = padY;
            openBtn.InsetB = padB;
            openBtn.SetBounds(bx + bw + gap - padX, by2 - padY, bw + padX * 2, bh + padY + padB);
            openBtn.Text = "打开界面";
            openBtn.Primary = true;
            openBtn.Click += delegate { f.Close(); bubbleForm = null; RestoreWindow(); };
            f.Controls.Add(openBtn);

            PillButton quitBtn = new PillButton();
            quitBtn.Radius = Sc(15);
            quitBtn.Inset = padX;
            quitBtn.InsetY = padY;
            quitBtn.InsetB = padB;
            quitBtn.SetBounds(bx + (bw + gap) * 2 - padX, by2 - padY, bw + padX * 2, bh + padY + padB);
            quitBtn.Text = "退出";
            quitBtn.Fg = Color.FromArgb(160, 70, 92);
            quitBtn.BorderColor = Color.FromArgb(240, 214, 222);
            quitBtn.BgHover = Color.FromArgb(255, 244, 247);
            quitBtn.Click += delegate { Shutdown(); };
            f.Controls.Add(quitBtn);

            Label foot = MakeLabel("左键 / 右键点托盘图标都能打开 · 点别处收起", 0, cardH - Sc(26), w,
                Color.FromArgb(172, 166, 192), 8f);
            foot.TextAlign = ContentAlignment.MiddleCenter;
            f.Controls.Add(foot);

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
                // 等真正画到屏幕上以后，再按屏幕像素抓一张（圆角/黑边以它为准）
                System.Windows.Forms.Timer shotTimer = new System.Windows.Forms.Timer();
                shotTimer.Interval = 700;
                shotTimer.Tick += delegate
                {
                    shotTimer.Stop();
                    shotTimer.Dispose();
                    try
                    {
                        using (Bitmap screen = new Bitmap(f.Width, f.Height))
                        {
                            using (Graphics g = Graphics.FromImage(screen))
                            {
                                g.CopyFromScreen(f.Left, f.Top, 0, 0, new Size(f.Width, f.Height));
                            }
                            screen.Save(Path.Combine(baseDir, "bubble_screen.png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        // 再抓一张整屏，方便看相对任务栏的位置
                        Rectangle full = Screen.PrimaryScreen.Bounds;
                        using (Bitmap desktop = new Bitmap(full.Width, full.Height))
                        {
                            using (Graphics g = Graphics.FromImage(desktop))
                            {
                                g.CopyFromScreen(full.Left, full.Top, 0, 0, new Size(full.Width, full.Height));
                            }
                            desktop.Save(Path.Combine(baseDir, "bubble_desktop.png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                    catch { }
                };
                shotTimer.Start();
            }
        }

        static Label MakeLabel(string text, int x, int y, int w, Color color, float size, bool bold = false)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.BackColor = Color.Transparent;
            l.ForeColor = color;
            l.Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            l.SetBounds(x, y, w, Sc(22));
            return l;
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
        // 清零时置位：否则保存时「总数只增不减」的保护会把清零顶回去
        static bool statsResetPending = false;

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
                int d;
                statDaily.TryGetValue(today, out d);
                statDaily[today] = d + 1;
                if (statDaily.Count > StatDailyKeepDays) PruneDailyLocked();
                int c;
                statKeys.TryGetValue(code, out c);
                statKeys[code] = c + 1;
                statRecent.Add(now);
                if (statRecent.Count > 4000) statRecent.RemoveRange(0, 1000);
                if ((now - statLastSave).TotalSeconds >= 2) { statLastSave = now; save = true; }
            }
            if (save) SaveStats();
        }

        // 只保留最近 30 天，超出的按日期从旧到新丢掉（调用方需持有 statsLock）
        static void PruneDailyLocked()
        {
            if (statDaily.Count <= StatDailyKeepDays) return;
            List<string> keys = new List<string>(statDaily.Keys);
            keys.Sort(StringComparer.Ordinal);   // yyyy-MM-dd 字符串排序就是日期排序
            int drop = statDaily.Count - StatDailyKeepDays;
            for (int i = 0; i < drop && i < keys.Count; i++) statDaily.Remove(keys[i]);
        }

        static int CountSince(DateTime from)
        {
            int sum = 0;
            lock (statsLock)
            {
                foreach (KeyValuePair<string, int> kv in statDaily)
                {
                    DateTime dt;
                    if (DateTime.TryParseExact(kv.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out dt) && dt.Date >= from.Date)
                    {
                        sum += kv.Value;
                    }
                }
            }
            return sum;
        }

        // 本周：从周一算起
        static int CountWeek()
        {
            DateTime now = DateTime.Now.Date;
            int back = ((int)now.DayOfWeek + 6) % 7;
            return CountSince(now.AddDays(-back));
        }

        // 本月：从 1 号算起（只统计保留期内的 30 天）
        static int CountMonth()
        {
            DateTime now = DateTime.Now;
            return CountSince(new DateTime(now.Year, now.Month, 1));
        }

        // 最近 N 天的每日次数，从旧到新；没有记录的日子补 0
        static int[] DailySeries(int days)
        {
            int[] arr = new int[days];
            DateTime today = DateTime.Now.Date;
            lock (statsLock)
            {
                for (int i = 0; i < days; i++)
                {
                    string key = today.AddDays(-(days - 1 - i)).ToString("yyyy-MM-dd");
                    int v;
                    if (statDaily.TryGetValue(key, out v)) arr[i] = v;
                }
            }
            return arr;
        }

        static void SaveStats()
        {
            long total;
            int today;
            string date;
            string hourlyText;
            string keysText;
            string dailyText;
            lock (statsLock)
            {
                total = statTotal;
                today = statToday;
                date = statDate;
                if (!string.IsNullOrEmpty(date))
                {
                    int dv;
                    statDaily.TryGetValue(date, out dv);
                    if (dv < today) statDaily[date] = today;
                    PruneDailyLocked();
                }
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
                StringBuilder db = new StringBuilder();
                foreach (KeyValuePair<string, int> kv in statDaily)
                {
                    if (db.Length > 0) db.Append('|');
                    db.Append(kv.Key).Append('=').Append(kv.Value);
                }
                dailyText = db.ToString();
            }
            // 累计总数只增不减：避免多开 / 被强杀时把历史总数覆盖成 0
            if (!statsResetPending)
            {
                long prev = 0, bak = 0;
                long.TryParse(LoadStringSetting("StatsTotal", "0"), out prev);
                long.TryParse(LoadStringSetting("StatsTotalBak", "0"), out bak);
                if (bak > prev) prev = bak;
                if (prev > total)
                {
                    total = prev;
                    lock (statsLock) { if (statTotal < prev) statTotal = prev; }
                }
            }
            SaveStringSetting("StatsTotal", total.ToString());
            SaveStringSetting("StatsTotalBak", total.ToString());
            SaveStringSetting("StatsToday", today.ToString());
            SaveStringSetting("StatsDate", date);
            SaveStringSetting("StatsHourly", hourlyText);
            SaveStringSetting("StatsKeys", keysText);
            SaveStringSetting("StatsDaily", dailyText);
            statsResetPending = false;
        }

        // 小时分布和最常用键也落盘，重启后柱状图和 chips 不会变空
        static void LoadStatsDetail()
        {
            // 每日汇总始终要读：跨天后仍然能算本周 / 本月
            string dailyText = LoadStringSetting("StatsDaily", "");
            string todayKey = DateTime.Now.ToString("yyyy-MM-dd");
            lock (statsLock)
            {
                if (dailyText.Length > 0)
                {
                    string[] items = dailyText.Split('|');
                    for (int i = 0; i < items.Length; i++)
                    {
                        int eq = items[i].IndexOf('=');
                        if (eq <= 0) continue;
                        int v;
                        if (int.TryParse(items[i].Substring(eq + 1), out v) && v > 0)
                            statDaily[items[i].Substring(0, eq)] = v;
                    }
                }
                if (statToday > 0)
                {
                    int dv;
                    statDaily.TryGetValue(todayKey, out dv);
                    if (dv < statToday) statDaily[todayKey] = statToday;
                }
                PruneDailyLocked();
            }

            if (statDate != todayKey) return;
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
                statDaily.Clear();
                statRecent.Clear();
            }
            statsResetPending = true;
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
            sb.Append(",\"week\":").Append(CountWeek());
            sb.Append(",\"month\":").Append(CountMonth());
            sb.Append(",\"days\":").Append(StatDailyKeepDays);
            sb.Append(",\"session\":").Append(session);
            // 每日曲线：最近 30 天，前端画趋势图、托盘卡片画小折线
            sb.Append(",\"daily\":[");
            int[] series = DailySeries(StatDailyKeepDays);
            DateTime d0 = DateTime.Now.Date.AddDays(-(StatDailyKeepDays - 1));
            for (int i = 0; i < series.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("[\"").Append(d0.AddDays(i).ToString("MM-dd")).Append("\",").Append(series[i]).Append(']');
            }
            sb.Append("]");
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
                        ",\"hookReinstalls\":" + hookReinstalls +
                        ",\"hookIdleSec\":" + (unchecked(Environment.TickCount - (int)hookTick) / 1000) +
                        ",\"queued\":" + QueuedKeys() +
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

                if (path == "/hook-reinstall")
                {
                    // 手动重装键盘钩子（自检救不回来时用，也给自动化测试验证这条路径）。
                    // 注意：SetWindowsHookEx 必须在有消息循环的主线程上调用，
                    // 这里只置标志，交给界面定时器去做，否则装上的钩子永远不会触发。
                    hookReinstallRequested = true;
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":true,\"queued\":true,\"reinstalls\":" + hookReinstalls + "}"));
                    connection.Close();
                    return;
                }

                if (path == "/activate")
                {
                    // 第二次启动 Keyworld 时由新进程调用：把已有实例的托盘卡片弹出来，
                    // 保证永远只有一个进程、一个托盘图标
                    bubbleRequested = true;
                    WriteResponse(stream, "200 OK", "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes("{\"ok\":true,\"instance\":\"primary\"}"));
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

        // 自检用的虚拟键：0xE8 没有分配功能，任何程序都不会有反应
        const int VK_SELFTEST = 0xE8;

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
                    hookTick = Environment.TickCount;
                    if (data.vkCode == VK_SELFTEST)
                    {
                        hookTestSeen = true;
                        return CallNextHookEx(hookId, nCode, wParam, lParam);
                    }
                    string code = VkToCode(data.vkCode, data.scanCode, (data.flags & LLKHF_EXTENDED) != 0);
                    if (code != null)
                    {
                        keyEventCount++;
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
                        // 回调里只入队：写注册表、写 socket、开声卡都放到工作线程，
                        // 保证回调几微秒就返回，微软那 1 秒超时就永远踩不到。
                        KeyEvt evt = new KeyEvt();
                        evt.Code = code;
                        evt.Down = down;
                        evt.Repeat = repeat;
                        lock (keyQueueLock)
                        {
                            if (keyQueue.Count < 128) keyQueue.Enqueue(evt);
                            Monitor.Pulse(keyQueueLock);
                        }
                    }
                }
            }
            return CallNextHookEx(hookId, nCode, wParam, lParam);
        }

        // 工作线程：统计、发声、给页面推送
        static void KeyWorkerLoop()
        {
            while (true)
            {
                KeyEvt evt = null;
                lock (keyQueueLock)
                {
                    if (keyQueue.Count == 0) Monitor.Wait(keyQueueLock, 1000);
                    if (keyQueue.Count > 0) evt = keyQueue.Dequeue();
                }
                if (evt == null) continue;
                try
                {
                    // 统计与后台音效开关无关，只要程序在跑就计数
                    if (evt.Down) CountKey(evt.Code);
                    if (!evt.Repeat && backgroundActive)
                    {
                        // 窗口在前台时由页面自己发声；其余情况由外壳直接输出到声卡，
                        // 这样把窗口收进托盘后声音仍然在。
                        if (!OwnWindowForeground())
                        {
                            try { audio.Play(evt.Code, !evt.Down); } catch { }
                        }
                        else
                        {
                            Broadcast("{\"type\":\"key\",\"code\":\"" + evt.Code + "\",\"down\":" + (evt.Down ? "true" : "false") + "}");
                        }
                    }
                }
                catch { }
            }
        }

        // 重装钩子：Windows 静默卸掉之后只能重新 SetWindowsHookEx
        static void ReinstallHook()
        {
            try { if (hookId != IntPtr.Zero) UnhookWindowsHookEx(hookId); } catch { }
            hookId = SetWindowsHookEx(WH_KEYBOARD_LL, hookDelegate, GetModuleHandle(null), 0);
            hookError = hookId == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            hookReinstalls++;
            hookTick = Environment.TickCount;
            lock (heldLock) heldCodes.Clear();
        }

        // 自检：安静超过 45 秒就注入一个无主按键，看钩子还活着没有
        static int QueuedKeys()
        {
            lock (keyQueueLock) return keyQueue.Count;
        }

        static void HookWatchdog()
        {
            if (hookTestPending)
            {
                hookTestPending = false;
                if (!hookTestSeen) ReinstallHook();
                return;
            }
            if (hookId == IntPtr.Zero)
            {
                ReinstallHook();
                return;
            }
            int idle = unchecked(Environment.TickCount - (int)hookTick);
            if (idle < 45000 || idle < 0) return;   // 刚有按键，肯定活着
            hookTestSeen = false;
            hookTestPending = true;
            SendSelfTestKey();
        }

        static void SendSelfTestKey()
        {
            try
            {
                INPUT[] arr = new INPUT[2];
                int size = Marshal.SizeOf(typeof(INPUT));
                arr[0].type = 1;   // INPUT_KEYBOARD
                arr[0].u.ki.wVk = (ushort)VK_SELFTEST;
                arr[1].type = 1;
                arr[1].u.ki.wVk = (ushort)VK_SELFTEST;
                arr[1].u.ki.dwFlags = 2;   // KEYEVENTF_KEYUP
                SendInput(2, arr, size);
            }
            catch { }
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

        const int WM_SETICON = 0x0080;

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        static Icon winIconBig, winIconSmall;

        // Edge 的 --app 窗口默认只拿网页 favicon（16px 级别）当窗口图标，
        // 系统缩放到任务栏尺寸就发虚。这里直接把 exe 目录的 app.ico 大尺寸
        // 强行贴到窗口上（ICON_BIG 用 64px，ICON_SMALL 用 32px）。
        static void SetWindowIcon(IntPtr h)
        {
            try
            {
                if (winIconBig == null)
                {
                    string p = Path.Combine(baseDir, "app.ico");
                    if (File.Exists(p))
                    {
                        winIconBig = new Icon(p, 64, 64);
                        winIconSmall = new Icon(p, 32, 32);
                    }
                    else
                    {
                        winIconBig = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                        winIconSmall = winIconBig;
                    }
                }
                SendMessage(h, WM_SETICON, (IntPtr)1, winIconBig.Handle);
                SendMessage(h, WM_SETICON, (IntPtr)0, winIconSmall.Handle);
            }
            catch { }
        }

        // 页面加载过程中 Chromium 会把图标换回 favicon，所以隔一阵补贴几次
        static void ApplyWindowIconLater()
        {
            Thread t = new Thread(new ThreadStart(delegate
            {
                int patched = 0;
                for (int i = 0; i < 24 && patched < 6; i++)
                {
                    Thread.Sleep(350);
                    try
                    {
                        if (edgeProcess == null || edgeProcess.HasExited) return;
                        edgeProcess.Refresh();
                        IntPtr h = edgeProcess.MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        SetWindowIcon(h);
                        patched++;
                    }
                    catch { }
                }
            }));
            t.IsBackground = true;
            t.Start();
        }

        static void PrepareBrowserProfile(string profileDir)
        {
            Directory.CreateDirectory(profileDir);

            // 这个独立窗口只用于本地界面，不允许复用 Edge 账号同步、登录或主浏览器配置。
            // 旧版本目录里若已经残留书签，启动前清掉，避免把账号书签继续带进来。
            string[] protectedFiles = new[]
            {
                "Bookmarks",
                "Bookmarks.bak"
            };
            foreach (string rel in protectedFiles)
            {
                try { File.Delete(Path.Combine(profileDir, rel)); } catch { }
            }
        }

        static void LaunchWindow()
        {
            string url = "http://127.0.0.1:" + port + "/index.html";
            string profileDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyworldWeb");
            PrepareBrowserProfile(profileDir);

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
                    " --disable-renderer-backgrounding --disable-features=msEdgeSidebarV2" +
                    " --disable-sync --disable-browser-signin --disable-features=SyncConsent,HistorySync,SendTabToSelf,PasswordSync,BookmarkSync" +
                    " --disable-features=SidebarSearchSidebar" +
                    " --disable-client-side-phishing-detection --disable-component-extensions-with-background-pages" +
                    " --disable-extensions --disable-default-apps";
                if (CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref si, out pi))
                {
                    try { edgeProcess = Process.GetProcessById(pi.dwProcessId); }
                    catch { }
                    ApplyWindowIconLater();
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









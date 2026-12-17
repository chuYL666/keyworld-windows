using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// Keyworld 安装程序：单文件 setup.exe，内嵌 payload（自定义容器，不依赖 zip）。
// 安装到当前用户目录，不需要管理员权限；支持 --silent 静默安装、--uninstall 卸载。
static class Program
{
    public const string AppName = "Keyworld";
    public const string AppVersion = "0.6.6";
    public const string Publisher = "chuYL666";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Keyworld";
    public const string SettingsKey = @"Software\Keyworld";

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool uninstall = false;
        bool silent = false;
        string dir = null;
        foreach (string raw in args)
        {
            string t = (raw ?? "").Trim();
            if (t.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("-uninstall", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("/uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
            if (t.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("/silent", StringComparison.OrdinalIgnoreCase) ||
                t.Equals("/s", StringComparison.OrdinalIgnoreCase)) silent = true;
            if (t.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)) dir = t.Substring(6).Trim('"');
            else if (t.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase)) dir = t.Substring(5).Trim('"');
        }

        try { Application.Run(new SetupForm(uninstall, dir, silent)); }
        catch (Exception ex) { MessageBox.Show(ex.Message, AppName + " 安装程序"); }
    }
}

static class Payload
{
    public static void Extract(string target, Action<int, string> report)
    {
        Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.bin");
        if (s == null) throw new Exception("安装包内容缺失（找不到内嵌数据）。");
        BinaryReader br = new BinaryReader(s);
        string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
        if (magic != "KWPACK01") throw new Exception("安装包内容损坏。");
        int count = br.ReadInt32();
        byte[] buf = new byte[256 * 1024];
        for (int i = 0; i < count; i++)
        {
            int nameLen = br.ReadInt32();
            string name = Encoding.UTF8.GetString(br.ReadBytes(nameLen));
            long size = br.ReadInt64();
            string path = Path.Combine(target, name.Replace('/', '\\'));
            string parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long left = size;
                while (left > 0)
                {
                    int want = (int)Math.Min((long)buf.Length, left);
                    int got = br.Read(buf, 0, want);
                    if (got <= 0) break;
                    fs.Write(buf, 0, got);
                    left -= got;
                }
            }
            if (report != null) report((i + 1) * 100 / count, name);
        }
    }
}

class SetupForm : Form
{
    float ui = 1f;
    int Sc(int v) { return (int)Math.Round(v * ui); }

    readonly bool uninstallMode;
    readonly bool silentMode;
    readonly string presetDir;

    TextBox pathBox;
    CheckBox cbDesktop, cbAuto, cbRun, cbWipe;
    Panel prog;
    Label statusLabel;
    Button btnGo, btnClose;
    bool busy;
    bool finished;
    double progress;

    public SetupForm(bool uninstall, string dir, bool silent)
    {
        uninstallMode = uninstall;
        silentMode = silent;
        presetDir = dir;

        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) ui = g.DpiX / 96f;

        Text = (uninstall ? "卸载 " : "安装 ") + Program.AppName;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Sc(620), Sc(uninstallMode ? 330 : 436));
        DoubleBuffered = true;

        BuildUi();
        if (silentMode)
        {
            Opacity = 0;
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (silentMode) RunSilent();
    }

    string DefaultDir()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Programs\Keyworld");
    }

    string ExistingDir()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.SettingsKey))
            {
                if (k != null)
                {
                    object v = k.GetValue("InstallDir");
                    if (v != null && v.ToString().Length > 0) return v.ToString();
                }
            }
        }
        catch { }
        return null;
    }

    string ExistingVersion()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Program.SettingsKey))
            {
                if (k != null)
                {
                    object v = k.GetValue("InstallVersion");
                    if (v != null) return v.ToString();
                }
            }
        }
        catch { }
        return "";
    }

    void BuildUi()
    {
        int pad = Sc(28);
        int wide = Sc(620) - pad * 2;

        if (!uninstallMode)
        {
            Label cap = MakeLabel("安装到", pad, Sc(124), Color.FromArgb(90, 90, 105), 9.5f);

            string dir = presetDir;
            if (string.IsNullOrEmpty(dir)) dir = ExistingDir();
            if (string.IsNullOrEmpty(dir)) dir = DefaultDir();

            pathBox = new TextBox();
            pathBox.Text = dir;
            pathBox.Font = new Font("Microsoft YaHei UI", 9.5f);
            pathBox.SetBounds(pad, Sc(148), wide - Sc(96), Sc(28));
            Controls.Add(pathBox);
            pathBox.Select(pathBox.Text.Length, 0);

            Button browse = MakeButton("浏览…", wide - Sc(84) + pad, Sc(147), Sc(84), Sc(30), false);
            browse.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "选择 Keyworld 的安装位置";
                    if (Directory.Exists(pathBox.Text)) d.SelectedPath = pathBox.Text;
                    if (d.ShowDialog(this) == DialogResult.OK && d.SelectedPath.Length > 0) pathBox.Text = d.SelectedPath;
                }
            };

            cbDesktop = MakeCheck("创建桌面快捷方式", pad, Sc(190), true);
            cbAuto = MakeCheck("开机自动启动（只驻留托盘，不弹窗）", pad, Sc(218), true);
            // 全新安装默认勾上；已经是安装版就按当前的实际情况显示
            cbAuto.Checked = ExistingDir() == null ? true : AutostartEnabled();
            cbRun = MakeCheck("安装完成后立即运行", pad, Sc(246), true);

            Label hint = MakeLabel("装到当前用户目录，不需要管理员权限；旧版本会被直接覆盖升级。",
                pad, Sc(282), Color.FromArgb(148, 143, 165), 8.5f);
        }
        else
        {
            string dir = presetDir;
            if (string.IsNullOrEmpty(dir)) dir = ExistingDir();
            if (string.IsNullOrEmpty(dir)) dir = DefaultDir();

            MakeLabel("安装位置", pad, Sc(124), Color.FromArgb(90, 90, 105), 9.5f);
            Label where = MakeLabel(dir, pad, Sc(148), Color.FromArgb(40, 40, 55), 9.5f);
            where.AutoEllipsis = true;
            where.SetBounds(pad, Sc(148), wide, Sc(22));

            MakeLabel("卸载会删除程序文件和快捷方式。", pad, Sc(182), Color.FromArgb(148, 143, 165), 8.5f);
            cbWipe = MakeCheck("同时删除我的设置和按键统计（轴体偏好、累计次数）", pad, Sc(210), false);
        }

        prog = new Panel();
        prog.SetBounds(pad, Sc(uninstallMode ? 252 : 320), wide, Sc(8));
        prog.BackColor = Color.White;
        prog.Paint += delegate(object s, PaintEventArgs pe)
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, prog.Width, prog.Height);
            using (GraphicsPath p = RoundRect(r, Sc(4)))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(238, 235, 250)))
                pe.Graphics.FillPath(b, p);
            int w = (int)(r.Width * progress);
            if (w > 2)
            {
                Rectangle r2 = new Rectangle(0, 0, w, r.Height);
                using (GraphicsPath p2 = RoundRect(r2, Sc(4)))
                using (LinearGradientBrush b2 = new LinearGradientBrush(r2,
                    Color.FromArgb(112, 88, 240), Color.FromArgb(164, 140, 246), LinearGradientMode.Horizontal))
                    pe.Graphics.FillPath(b2, p2);
            }
        };
        Controls.Add(prog);

        statusLabel = MakeLabel(uninstallMode ? "点「卸载」开始。" : "点「安装」开始。", pad,
            Sc(uninstallMode ? 266 : 334), Color.FromArgb(120, 115, 135), 8.5f);
        statusLabel.SetBounds(pad, Sc(uninstallMode ? 266 : 334), wide, Sc(20));

        btnGo = MakeButton(uninstallMode ? "卸载" : (ExistingDir() != null && ExistingVersion() != Program.AppVersion ? "升级" : "安装"),
            Sc(620) - pad - Sc(150), Sc(uninstallMode ? 276 : 366), Sc(150), Sc(42), true);
        btnGo.Click += delegate
        {
            if (busy) return;
            if (finished) { Close(); return; }
            if (uninstallMode) StartUninstall();
            else StartInstall();
        };

        btnClose = MakeButton("关闭", Sc(620) - pad - Sc(150) - Sc(12) - Sc(104),
            Sc(uninstallMode ? 276 : 366), Sc(104), Sc(42), false);
        btnClose.Click += delegate
        {
            if (busy) return;
            Close();
        };

        // 打开时不把焦点放在路径框上（否则整个路径被高亮），默认焦点给主按钮
        Shown += delegate { ActiveControl = btnGo; };
    }

    Label MakeLabel(string text, int x, int y, Color color, float size)
    {
        Label l = new Label();
        l.Text = text;
        l.AutoSize = false;
        l.ForeColor = color;
        l.BackColor = Color.Transparent;
        l.Font = new Font("Microsoft YaHei UI", size);
        l.SetBounds(x, y, Sc(620) - x * 2, Sc(20));
        Controls.Add(l);
        return l;
    }

    CheckBox MakeCheck(string text, int x, int y, bool value)
    {
        CheckBox c = new CheckBox();
        c.Text = text;
        c.Checked = value;
        c.ForeColor = Color.FromArgb(48, 48, 62);
        c.BackColor = Color.Transparent;
        c.Font = new Font("Microsoft YaHei UI", 9.5f);
        c.AutoSize = true;
        c.Location = new Point(x, y);
        Controls.Add(c);
        return c;
    }

    Button MakeButton(string text, int x, int y, int w, int h, bool primary)
    {
        Button b = new Button();
        b.Text = text;
        b.SetBounds(x, y, w, h);
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = primary ? 0 : 1;
        b.FlatAppearance.BorderColor = Color.FromArgb(224, 220, 240);
        b.BackColor = primary ? Color.FromArgb(124, 99, 240) : Color.White;
        b.ForeColor = primary ? Color.White : Color.FromArgb(70, 66, 92);
        b.Font = new Font("Microsoft YaHei UI", 10f, primary ? FontStyle.Bold : FontStyle.Regular);
        b.Cursor = Cursors.Hand;
        b.UseVisualStyleBackColor = false;
        Controls.Add(b);
        return b;
    }

    static GraphicsPath RoundRect(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        if (rad <= 0) { p.AddRectangle(r); return p; }
        int d = rad * 2;
        if (d > r.Height) d = r.Height;
        if (d > r.Width) d = r.Width;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Rectangle hr = new Rectangle(0, 0, Width, Sc(100));
        using (LinearGradientBrush br = new LinearGradientBrush(hr,
            Color.FromArgb(110, 86, 240), Color.FromArgb(160, 134, 245), LinearGradientMode.Horizontal))
            e.Graphics.FillRectangle(br, hr);

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (Font f = new Font("Microsoft YaHei UI", 21f, FontStyle.Bold))
            e.Graphics.DrawString(Program.AppName, f, Brushes.White, Sc(28), Sc(20));
        using (Font f2 = new Font("Microsoft YaHei UI", 9.5f))
            e.Graphics.DrawString(uninstallMode ? "卸载向导" : "机械轴实录 · 键盘声音实验室", f2,
                new SolidBrush(Color.FromArgb(232, 226, 255)), Sc(30), Sc(62));

        string tag = "v" + Program.AppVersion;
        using (Font f3 = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold))
        {
            SizeF sz = e.Graphics.MeasureString(tag, f3);
            Rectangle pill = new Rectangle(Width - Sc(28) - (int)sz.Width - Sc(22), Sc(26), (int)sz.Width + Sc(22), Sc(28));
            using (GraphicsPath p = RoundRect(pill, Sc(14)))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(56, 255, 255, 255)))
                e.Graphics.FillPath(b, p);
            e.Graphics.DrawString(tag, f3, Brushes.White, pill.X + Sc(11), pill.Y + Sc(4));
        }
    }

    // ---------------- 安装 ----------------

    void Report(int pct, string msg)
    {
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<int, string>(Report), new object[] { pct, msg }); } catch { }
            return;
        }
        if (pct >= 0) { progress = Math.Max(0, Math.Min(100, pct)) / 100.0; prog.Invalidate(); }
        if (msg != null) statusLabel.Text = msg;
    }

    void StartInstall()
    {
        busy = true;
        btnGo.Enabled = false;
        btnClose.Enabled = false;
        pathBox.Enabled = false;
        cbDesktop.Enabled = false;
        cbAuto.Enabled = false;
        cbRun.Enabled = false;
        string dir = pathBox.Text.Trim();
        bool desktop = cbDesktop.Checked, auto = cbAuto.Checked, run = cbRun.Checked;
        Thread t = new Thread(new ThreadStart(delegate
        {
            bool ok = InstallCore(dir, desktop, auto, run, new Action<int, string>(Report));
            OnDone(ok, false);
        }));
        t.IsBackground = true;
        t.Start();
    }

    void StartUninstall()
    {
        string dir = presetDir;
        if (string.IsNullOrEmpty(dir)) dir = ExistingDir();
        if (string.IsNullOrEmpty(dir)) dir = DefaultDir();
        if (MessageBox.Show(this, "确定要卸载 " + Program.AppName + " 吗？", Program.AppName,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

        busy = true;
        btnGo.Enabled = false;
        btnClose.Enabled = false;
        cbWipe.Enabled = false;
        bool wipe = cbWipe.Checked;
        Thread t = new Thread(new ThreadStart(delegate
        {
            bool ok = UninstallCore(dir, wipe, new Action<int, string>(Report));
            OnDone(ok, true);
        }));
        t.IsBackground = true;
        t.Start();
    }

    void OnDone(bool ok, bool wasUninstall)
    {
        if (InvokeRequired) { try { BeginInvoke(new Action<bool, bool>(OnDone), new object[] { ok, wasUninstall }); } catch { } return; }
        busy = false;
        finished = true;
        btnGo.Enabled = true;
        btnClose.Enabled = true;
        if (ok)
        {
            Report(100, wasUninstall ? "已卸载。" : "安装完成，可以开始用了。");
            btnGo.Text = "完成";
            btnGo.Focus();
        }
        else
        {
            btnGo.Enabled = true;
            btnGo.Text = wasUninstall ? "重试" : "重试";
        }
    }

    bool InstallCore(string dir, bool desktop, bool auto, bool run, Action<int, string> report)
    {
        try
        {
            if (string.IsNullOrEmpty(dir)) throw new Exception("安装位置为空。");
            if (report != null) report(2, "正在关闭已运行的 Keyworld…");
            KillRunning();

            if (report != null) report(4, "准备安装目录…");
            Directory.CreateDirectory(dir);

            if (report != null) report(6, "正在释放文件…");
            Payload.Extract(dir, delegate(int pct, string name)
            {
                if (report != null) report(6 + pct * 78 / 100, "正在安装 " + name);
            });

            string exe = Path.Combine(dir, "Keyworld.exe");
            string uninst = Path.Combine(dir, "uninstall.exe");
            try { File.Copy(Application.ExecutablePath, uninst, true); } catch { }

            if (report != null) report(88, "创建快捷方式…");
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string lnk = Path.Combine(desktopDir, "Keyworld.lnk");
            if (desktop) CreateShortcut(lnk, exe, "", dir, exe);
            else TryDelete(lnk);

            string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Keyworld");
            Directory.CreateDirectory(smDir);
            CreateShortcut(Path.Combine(smDir, "Keyworld.lnk"), exe, "", dir, exe);
            CreateShortcut(Path.Combine(smDir, "卸载 Keyworld.lnk"), uninst, "--uninstall", dir, uninst);

            if (report != null) report(92, "写入卸载信息…");
            WriteUninstallInfo(dir, exe, uninst);
            SetAutostart(exe, auto);
            SaveSettings(dir);

            if (report != null) report(97, "收尾…");
            if (run && !silentMode)
            {
                try { Process.Start(new ProcessStartInfo(exe, "--tray") { WorkingDirectory = dir }); } catch { }
            }

            if (report != null) report(100, "安装完成，可以开始用了。");
            return true;
        }
        catch (Exception ex)
        {
            if (report != null) report(-1, "安装失败：" + ex.Message);
            return false;
        }
    }

    bool UninstallCore(string dir, bool wipe, Action<int, string> report)
    {
        try
        {
            if (report != null) report(5, "正在关闭 Keyworld…");
            KillRunning();

            if (report != null) report(20, "删除快捷方式…");
            TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Keyworld.lnk"));
            string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Keyworld");
            TryDelete(Path.Combine(smDir, "Keyworld.lnk"));
            TryDelete(Path.Combine(smDir, "卸载 Keyworld.lnk"));
            try { if (Directory.Exists(smDir) && Directory.GetFileSystemEntries(smDir).Length == 0) Directory.Delete(smDir); } catch { }

            if (report != null) report(45, "清理注册表…");
            SetAutostart(null, false);
            try { Registry.CurrentUser.DeleteSubKeyTree(Program.UninstallKey, false); } catch { }
            if (wipe) { try { Registry.CurrentUser.DeleteSubKeyTree(Program.SettingsKey, false); } catch { } }
            else
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.SettingsKey))
                    {
                        if (k != null) { k.DeleteValue("InstallDir", false); k.DeleteValue("InstallVersion", false); }
                    }
                }
                catch { }
            }

            if (report != null) report(65, "删除程序文件…");
            string[] keep = new string[] { };
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f).ToLowerInvariant();
                if (name == "uninstall.exe") continue;
                try { File.Delete(f); } catch { }
            }
            foreach (string d in Directory.GetDirectories(dir))
            {
                try { Directory.Delete(d, true); } catch { }
            }

            // 自己在运行时删不掉自己，交给 cmd 等两秒再删目录
            string cmd = "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\"";
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmd);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            try { Process.Start(psi); } catch { }

            if (report != null) report(100, "已卸载。");
            return true;
        }
        catch (Exception ex)
        {
            if (report != null) report(-1, "卸载失败：" + ex.Message);
            return false;
        }
    }

    void RunSilent()
    {
        string dir = presetDir;
        if (string.IsNullOrEmpty(dir)) dir = ExistingDir();
        if (string.IsNullOrEmpty(dir)) dir = DefaultDir();
        bool ok;
        if (uninstallMode) ok = UninstallCore(dir, false, null);
        else ok = InstallCore(dir, true, true, false, null);
        if (!ok) Environment.Exit(1);
        Environment.Exit(0);
    }

    // ---------------- 系统集成 ----------------

    static void KillRunning()
    {
        Process[] ps = Process.GetProcessesByName("Keyworld");
        for (int i = 0; i < ps.Length; i++)
        {
            try { ps[i].Kill(); ps[i].WaitForExit(4000); } catch { }
        }
        // 内置页面是 Edge 的 --app 窗口，主程序被杀后可能留下孤儿窗口
        Process[] es = Process.GetProcessesByName("msedge");
        for (int i = 0; i < es.Length; i++)
        {
            try
            {
                string title = es[i].MainWindowTitle ?? "";
                if (title.IndexOf("Keyworld", StringComparison.OrdinalIgnoreCase) >= 0) { es[i].Kill(); }
            }
            catch { }
        }
        Thread.Sleep(400);
    }

    static void CreateShortcut(string lnkPath, string target, string args, string workDir, string icon)
    {
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return;
            dynamic shell = Activator.CreateInstance(t);
            dynamic sc = shell.CreateShortcut(lnkPath);
            sc.TargetPath = target;
            sc.Arguments = args;
            sc.WorkingDirectory = workDir;
            sc.IconLocation = icon + ",0";
            sc.Description = Program.AppName;
            sc.Save();
        }
        catch { }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    static bool AutostartEnabled()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", false))
            {
                if (k == null) return false;
                return k.GetValue("Keyworld") != null;
            }
        }
        catch { return false; }
    }

    static void SetAutostart(string exe, bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                if (k == null) return;
                if (on && !string.IsNullOrEmpty(exe)) k.SetValue("Keyworld", "\"" + exe + "\" --tray");
                else k.DeleteValue("Keyworld", false);
            }
        }
        catch { }
    }

    static void WriteUninstallInfo(string dir, string exe, string uninst)
    {
        long size = 0;
        try
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { size += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }

        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.UninstallKey))
        {
            if (k == null) return;
            k.SetValue("DisplayName", Program.AppName);
            k.SetValue("DisplayVersion", Program.AppVersion);
            k.SetValue("Publisher", Program.Publisher);
            k.SetValue("DisplayIcon", exe + ",0");
            k.SetValue("InstallLocation", dir);
            k.SetValue("UninstallString", "\"" + uninst + "\" --uninstall");
            k.SetValue("QuietUninstallString", "\"" + uninst + "\" --uninstall --silent");
            k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    static void SaveSettings(string dir)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Program.SettingsKey))
            {
                if (k == null) return;
                k.SetValue("InstallDir", dir);
                k.SetValue("InstallVersion", Program.AppVersion);
            }
        }
        catch { }
    }
}

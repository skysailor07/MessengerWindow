using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool testing = args.Length > 0 && args[0] == "--smoke-test";
        bool probe = args.Length > 0 && args[0] == "--probe-login";
        string signalName = "Local\\MessengerWindow.Show." + (testing || probe ? "Test" : Environment.UserName);
        bool created;
        using (var mutex = new Mutex(true, "Local\\MessengerWindow." + (testing || probe ? "Test" : Environment.UserName), out created))
        {
            if (!created) {
                EventWaitHandle existing;
                if (EventWaitHandle.TryOpenExisting(signalName, out existing)) {
                    using (existing) existing.Set();
                } else {
                    bool english = UiLanguage.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessengerWindow"));
                    MessageBox.Show(english ? "An older version is still running. Exit it from the system tray first." : "舊版聊天程式仍在執行，請先從系統匣結束舊版。", "Messenger Window");
                }
                return;
            }
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, signalName))
                Application.Run(new ChatWindow(testing, probe, signal));
        }
    }
}

internal static class UiLanguage
{
    internal static bool Load(string directory)
    {
        try { return File.ReadAllText(Path.Combine(directory, "language.txt")).Trim() == "en"; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}

internal sealed class ThemeColors : ProfessionalColorTable
{
    private readonly bool dark;
    internal ThemeColors(bool dark) { this.dark = dark; UseSystemColors = !dark; }
    private Color Background { get { return Color.FromArgb(32, 33, 36); } }
    private Color Highlight { get { return Color.FromArgb(57, 65, 81); } }
    public override Color ToolStripGradientBegin { get { return dark ? Background : base.ToolStripGradientBegin; } }
    public override Color ToolStripGradientMiddle { get { return dark ? Background : base.ToolStripGradientMiddle; } }
    public override Color ToolStripGradientEnd { get { return dark ? Background : base.ToolStripGradientEnd; } }
    public override Color StatusStripGradientBegin { get { return dark ? Background : base.StatusStripGradientBegin; } }
    public override Color StatusStripGradientEnd { get { return dark ? Background : base.StatusStripGradientEnd; } }
    public override Color ToolStripDropDownBackground { get { return dark ? Background : base.ToolStripDropDownBackground; } }
    public override Color ImageMarginGradientBegin { get { return dark ? Background : base.ImageMarginGradientBegin; } }
    public override Color ImageMarginGradientMiddle { get { return dark ? Background : base.ImageMarginGradientMiddle; } }
    public override Color ImageMarginGradientEnd { get { return dark ? Background : base.ImageMarginGradientEnd; } }
    public override Color MenuItemSelected { get { return dark ? Highlight : base.MenuItemSelected; } }
    public override Color ButtonSelectedGradientBegin { get { return dark ? Highlight : base.ButtonSelectedGradientBegin; } }
    public override Color ButtonSelectedGradientMiddle { get { return dark ? Highlight : base.ButtonSelectedGradientMiddle; } }
    public override Color ButtonSelectedGradientEnd { get { return dark ? Highlight : base.ButtonSelectedGradientEnd; } }
    public override Color ButtonPressedGradientBegin { get { return dark ? Highlight : base.ButtonPressedGradientBegin; } }
    public override Color ButtonPressedGradientMiddle { get { return dark ? Highlight : base.ButtonPressedGradientMiddle; } }
    public override Color ButtonPressedGradientEnd { get { return dark ? Highlight : base.ButtonPressedGradientEnd; } }
    public override Color ButtonCheckedGradientBegin { get { return dark ? Color.FromArgb(40, 74, 112) : base.ButtonCheckedGradientBegin; } }
    public override Color ButtonCheckedGradientMiddle { get { return dark ? Color.FromArgb(40, 74, 112) : base.ButtonCheckedGradientMiddle; } }
    public override Color ButtonCheckedGradientEnd { get { return dark ? Color.FromArgb(40, 74, 112) : base.ButtonCheckedGradientEnd; } }
    public override Color ToolStripBorder { get { return dark ? Color.FromArgb(65, 67, 70) : base.ToolStripBorder; } }
}

internal sealed class ChatWindow : Form
{
    private const string Home = "https://www.facebook.com/messages/";
    private WebView2 web = new WebView2();
    private CoreWebView2Environment environment;
    private readonly Panel content = new Panel { Dock = DockStyle.Fill };
    private readonly Label unloadedMessage = new Label {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        Text = "聊天網頁尚未載入。\n\n叫出視窗時自動連線；縮到系統匣後釋放記憶體。"
    };
    private readonly SemaphoreSlim browserGate = new SemaphoreSlim(1, 1);
    private bool wantedVisible = true;
    private string lastChatUrl = Home;
    private readonly ToolStripButton mute = new ToolStripButton("靜音");
    private readonly ToolStripButton darkMode = new ToolStripButton("深色模式");
    private readonly ToolStripButton language = new ToolStripButton("中文 / English");
    private bool english;
    private readonly SemaphoreSlim themeGate = new SemaphoreSlim(1, 1);
    private string themeError;
    private readonly ToolStripStatusLabel memory = new ToolStripStatusLabel();
    private readonly System.Windows.Forms.Timer meter = new System.Windows.Forms.Timer();
    private readonly System.Windows.Forms.Timer signalTimer = new System.Windows.Forms.Timer();
    private readonly EventWaitHandle showSignal;
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly ToolStripStatusLabel status = new ToolStripStatusLabel("正在啟動…");
    private readonly ToolStripButton pin = new ToolStripButton("置頂");
    private readonly ToolStripButton reload = new ToolStripButton("重新整理");
    private readonly System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer();
    private readonly bool testing, probe;
    private readonly string dataRoot;
    private bool quitting;
    private bool ready;
    private bool placementReady, changingPlacement, lastMaximized;
    private Rectangle lastNormalBounds;

    internal ChatWindow(bool testing, bool probe, EventWaitHandle showSignal)
    {
        this.showSignal = showSignal;
        this.testing = testing; this.probe = probe;
        dataRoot = testing || probe ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "work", "test-profile") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessengerWindow");
        english = UiLanguage.Load(dataRoot);
        Text = "Messenger Window 隨開隨用版";
        darkMode.CheckOnClick = true;
        darkMode.Checked = LoadTheme();
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new Size(1120, 800);
        MinimumSize = new Size(560, 460);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft JhengHei UI", 10);
        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 5, 8, 5) };
        LocalizeItem(tools.Items.Add("訊息首頁", null, delegate { if (ready) web.CoreWebView2.Navigate(Home); }), "Messages");
        reload.Enabled = false;
        reload.Click += delegate { if (ready) web.Reload(); };
        tools.Items.Add(reload);
        mute.CheckOnClick = true; mute.Checked = true;
        tools.Items.Add(mute);
        tools.Items.Add(darkMode);
        LocalizeItem(reload, "Reload"); LocalizeItem(mute, "Mute"); LocalizeItem(darkMode, "Dark mode");
        // Keep this button visible even if narrower windows overflow other commands.
        language.Overflow = ToolStripItemOverflow.Never;
        tools.Items.Insert(0, language);
        language.Click += delegate { ToggleLanguage(); };
        darkMode.CheckedChanged += async delegate {
            ApplyShellTheme();
            SaveTheme();
            await ApplyWebTheme();
        };
        mute.CheckedChanged += delegate { if (ready) web.CoreWebView2.IsMuted = mute.Checked; };
        LocalizeItem(tools.Items.Add("重新連線", null, async delegate { await SyncBrowser(); }), "Reconnect");
        pin.CheckOnClick = true;
        pin.CheckedChanged += delegate { TopMost = pin.Checked; };
        tools.Items.Add(pin);
        LocalizeItem(pin, "Always on top");
        LocalizeItem(tools.Items.Add("縮到系統匣並釋放", null, async delegate { await HideToTray(); }), "Hide & free memory");
        tools.Items.Add(new ToolStripSeparator());
        LocalizeItem(tools.Items.Add("說明", null, delegate { ShowHelp(); }), "Help");
        LocalizeItem(tools.Items.Add("結束", null, delegate { ExitApp(); }), "Exit");
        var strip = new StatusStrip();
        status.Spring = true; status.TextAlign = ContentAlignment.MiddleLeft;
        strip.Items.Add(status);
        strip.Items.Add(memory);
        web.Dock = DockStyle.Fill;
        content.Controls.Add(unloadedMessage); content.Controls.Add(web); web.BringToFront();
        Controls.Add(content); Controls.Add(strip); Controls.Add(tools);
        var menu = new ContextMenuStrip();
        LocalizeItem(menu.Items.Add("開啟聊天並同步訊息", null, async delegate { await RestoreWindow(); }), "Open chat & sync messages");
        LocalizeItem(menu.Items.Add("結束程式", null, delegate { ExitApp(); }), "Exit");
        tray.Icon = Icon; tray.Text = "Messenger Window"; tray.ContextMenuStrip = menu; tray.Visible = true;
        tray.DoubleClick += async delegate { await RestoreWindow(); };
        ApplyShellTheme();
        SetStatus("正在啟動…", "Starting…");
        ApplyLanguage();
        FormClosing += async delegate(object sender, FormClosingEventArgs e) {
            SavePlacement();
            if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; await HideToTray(); }
        };
        Move += delegate { TrackPlacement(); };
        Resize += async delegate { TrackPlacement(); if (WindowState == FormWindowState.Minimized) await HideToTray(); };
        Shown += async delegate {
            ApplyWindowPlacement();
            await SyncBrowser();
            if (testing && ready) await SmokeTest();
            else if (probe && ready) await ProbeLogin();
        };
        Activated += delegate { SetLowMemory(false); };
        Deactivate += delegate { SetLowMemory(true); };
        meter.Interval = 5000;
        meter.Tick += delegate { memory.Text = MeasureMemory(); };
        meter.Start();
        signalTimer.Interval = 250;
        signalTimer.Tick += async delegate { if (showSignal.WaitOne(0)) await RestoreWindow(); };
        signalTimer.Start();
        watchdog.Interval = 45000;
        watchdog.Tick += delegate { watchdog.Stop(); if (testing || probe) FinishTest("FAIL: initialization/navigation timeout"); };
        if (testing || probe) watchdog.Start();
    }

    internal static Rectangle FitWindow(Rectangle bounds, Rectangle workArea)
    {
        int width = Math.Min(Math.Max(bounds.Width, 560), workArea.Width);
        int height = Math.Min(Math.Max(bounds.Height, 460), workArea.Height);
        int left = Math.Max(workArea.Left, Math.Min(bounds.Left, workArea.Right - width));
        int top = Math.Max(workArea.Top, Math.Min(bounds.Top, workArea.Bottom - height));
        return new Rectangle(left, top, width, height);
    }
    private bool ReadPlacement(out Rectangle bounds, out bool maximized)
    {
        bounds = Rectangle.Empty; maximized = false;
        try {
            string[] values = File.ReadAllText(Path.Combine(dataRoot, "window.txt")).Trim().Split('|');
            int x, y, width, height, state;
            if (values.Length != 5 || !Int32.TryParse(values[0], out x) || !Int32.TryParse(values[1], out y) ||
                !Int32.TryParse(values[2], out width) || !Int32.TryParse(values[3], out height) ||
                !Int32.TryParse(values[4], out state) || width < 400 || height < 300 || width > 100000 || height > 100000 ||
                Math.Abs((long)x) > 1000000 || Math.Abs((long)y) > 1000000 || (state != 0 && state != 1)) return false;
            bounds = new Rectangle(x, y, width, height); maximized = state == 1;
            return true;
        } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
    }
    private void ApplyWindowPlacement()
    {
        changingPlacement = true;
        try {
            Rectangle bounds; bool maximized;
            bool saved = ReadPlacement(out bounds, out maximized);
            Rectangle area = saved ? Screen.FromRectangle(bounds).WorkingArea : Screen.FromControl(this).WorkingArea;
            if (!saved) {
                int width = (int)(area.Width * 0.94), height = (int)(area.Height * 0.92);
                bounds = new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
            }
            WindowState = FormWindowState.Normal;
            Bounds = FitWindow(bounds, area);
            lastNormalBounds = Bounds; lastMaximized = maximized;
            if (maximized) WindowState = FormWindowState.Maximized;
            placementReady = true;
        } finally { changingPlacement = false; }
    }
    private void TrackPlacement()
    {
        if (!placementReady || changingPlacement || !wantedVisible || !Visible || WindowState == FormWindowState.Minimized) return;
        lastMaximized = WindowState == FormWindowState.Maximized;
        if (WindowState == FormWindowState.Normal) lastNormalBounds = Bounds;
    }
    private void SavePlacement()
    {
        TrackPlacement();
        if (!placementReady || lastNormalBounds.IsEmpty) return;
        try {
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, "window.txt"), String.Join("|", new[] {
                lastNormalBounds.X.ToString(), lastNormalBounds.Y.ToString(), lastNormalBounds.Width.ToString(),
                lastNormalBounds.Height.ToString(), lastMaximized ? "1" : "0" }));
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    internal static bool IsInternal(string address)
    {
        Uri uri;
        if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != "https") return false;
        return uri.Host == "facebook.com" || uri.Host.EndsWith(".facebook.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host == "messenger.com" || uri.Host.EndsWith(".messenger.com", StringComparison.OrdinalIgnoreCase);
    }

    private string T(string chinese, string translated) { return english ? translated : chinese; }
    private void LocalizeItem(ToolStripItem item, string translated)
    {
        item.Tag = new[] { item.Text, translated };
        item.Text = T(item.Text, translated);
    }
    private void TranslateItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items) {
            var pair = item.Tag as string[];
            if (pair != null) item.Text = T(pair[0], pair[1]);
            var dropdown = item as ToolStripDropDownItem;
            if (dropdown != null) TranslateItems(dropdown.DropDownItems);
        }
    }
    private void SetStatus(string chinese, string translated)
    {
        status.Tag = new[] { chinese, translated };
        status.Text = T(chinese, translated);
    }
    private void ApplyLanguage()
    {
        foreach (Control control in Controls) {
            var strip = control as ToolStrip;
            if (strip != null) TranslateItems(strip.Items);
        }
        TranslateItems(tray.ContextMenuStrip.Items);
        unloadedMessage.Text = T("聊天網頁尚未載入。\n\n叫出視窗時自動連線；縮到系統匣後釋放記憶體。",
            "Chat is not loaded.\n\nOpen this window to connect. Hide it to release browser memory.");
        language.ToolTipText = T("切換為英文；只影響本程式介面", "Switch to Chinese; app interface only");
        if (!ready) {
            Text = wantedVisible ? T("Messenger Window 隨開隨用版", "Messenger Window — On demand") : T("待命 · Messenger Window", "Standby · Messenger Window");
            tray.Text = wantedVisible ? "Messenger Window" : T("Messenger 待命：雙擊連線，背景不收訊", "Messenger standby: double-click to connect; no background sync");
        }
        memory.Text = MeasureMemory();
        PerformLayout();
    }
    private void ToggleLanguage()
    {
        english = !english;
        ApplyLanguage();
        try {
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, "language.txt"), english ? "en" : "zh-TW");
        } catch (IOException) { SetStatus("無法儲存語言，目前選擇仍有效。", "Could not save language; the current selection still applies."); }
          catch (UnauthorizedAccessException) { SetStatus("無法儲存語言，目前選擇仍有效。", "Could not save language; the current selection still applies."); }
    }

    private static void OpenExternal(string address)
    {
        Uri uri;
        if (Uri.TryCreate(address, UriKind.Absolute, out uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private async Task SyncBrowser()
    {
        await browserGate.WaitAsync();
        try {
            if (quitting || IsDisposed) return;
            if (wantedVisible && !ready) await Initialize();
            // Recheck after asynchronous creation: the user may have hidden the window meanwhile.
            if (!wantedVisible && (ready || environment != null)) await ReleaseBrowser();
        } finally { browserGate.Release(); }
    }

    private async Task Initialize()
    {
        try
        {
            Directory.CreateDirectory(dataRoot);
            if (web.IsDisposed) {
                web = new WebView2 { Dock = DockStyle.Fill };
                content.Controls.Add(web); web.BringToFront();
            }
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dataRoot, "Profile"));
            if (quitting || IsDisposed) return;
            environment = env;
            await web.EnsureCoreWebView2Async(env);
            if (quitting || IsDisposed) return;
            var core = web.CoreWebView2;
            await ApplyWebTheme();
            core.IsMuted = mute.Checked;
            core.Settings.AreDevToolsEnabled = testing || probe;
            core.Settings.IsStatusBarEnabled = false;
            // Password saving is left to the user's official login session; the app never reads credentials.
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) {
                if (testing || IsInternal(e.Uri)) return;
                e.Cancel = true;
                OpenExternal(e.Uri);
            };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) {
                e.Handled = true;
                if (IsInternal(e.Uri)) core.Navigate(e.Uri); else OpenExternal(e.Uri);
            };
            core.DocumentTitleChanged += delegate {
                var title = core.DocumentTitle;
                Text = String.IsNullOrWhiteSpace(title) ? "Messenger Window" : title + " — Messenger Window";
                tray.Text = Text.Length > 63 ? Text.Substring(0, 63) : Text;
            };
            core.ProcessFailed += delegate { SetStatus("網頁程序中斷，請按「重新整理」重試。", "The page process stopped. Click Reload to retry."); };
            core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e) {
                if (e.IsSuccess) SetStatus("完整聊天 · 隱藏或最小化會卸載 · 請先送出草稿", "Full chat · Hiding unloads the page · Send drafts before hiding");
                else SetStatus("載入失敗：" + e.WebErrorStatus + "，請檢查網路後重新整理。", "Load failed: " + e.WebErrorStatus + ". Check your connection and reload.");
            };
            ready = true; reload.Enabled = true;
            SetLowMemory(!Visible || Form.ActiveForm != this);
            if (!testing && !probe && wantedVisible) core.Navigate(lastChatUrl);
        }
        catch (Exception error)
        {
            if (quitting || IsDisposed) return;
            ready = false; reload.Enabled = false;
            if (web != null && !web.IsDisposed) { content.Controls.Remove(web); web.Dispose(); }
            environment = null;
            SetStatus("啟動失敗。可按「結束」關閉程式。", "Startup failed. Click Exit to close the app.");
            if (testing || probe) { FinishTest("FAIL: " + error.ToString()); return; }
            MessageBox.Show(T("無法啟動聊天網頁。請確認已安裝 Microsoft Edge WebView2 Runtime。\n\n", "Could not start chat. Make sure Microsoft Edge WebView2 Runtime is installed.\n\n") + error.Message,
                "Messenger Window", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    private bool LoadTheme()
    {
        try { return File.ReadAllText(Path.Combine(dataRoot, "theme.txt")).Trim() == "dark"; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    private void SaveTheme()
    {
        try {
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, "theme.txt"), darkMode.Checked ? "dark" : "light");
        } catch (IOException) { SetStatus("無法儲存主題，目前選擇仍有效。", "Could not save theme; the current selection still applies."); }
          catch (UnauthorizedAccessException) { SetStatus("無法儲存主題，目前選擇仍有效。", "Could not save theme; the current selection still applies."); }
    }
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
    private void ApplyShellTheme()
    {
        bool dark = darkMode.Checked;
        Color background = dark ? Color.FromArgb(32, 33, 36) : SystemColors.Control;
        Color foreground = dark ? Color.FromArgb(232, 234, 237) : SystemColors.ControlText;
        BackColor = background; ForeColor = foreground;
        content.BackColor = background; unloadedMessage.BackColor = background; unloadedMessage.ForeColor = foreground;
        foreach (Control control in Controls) {
            var strip = control as ToolStrip;
            if (strip != null) {
                strip.BackColor = background; strip.ForeColor = foreground;
                strip.Renderer = new ToolStripProfessionalRenderer(new ThemeColors(dark));
                foreach (ToolStripItem item in strip.Items) item.ForeColor = foreground;
            }
        }
        if (tray.ContextMenuStrip != null) {
            tray.ContextMenuStrip.BackColor = background; tray.ContextMenuStrip.ForeColor = foreground;
            tray.ContextMenuStrip.Renderer = new ToolStripProfessionalRenderer(new ThemeColors(dark));
        }
        if (!web.IsDisposed) web.DefaultBackgroundColor = dark ? Color.FromArgb(24, 25, 26) : Color.White;
        try { int value = dark ? 1 : 0; if (DwmSetWindowAttribute(Handle, 20, ref value, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref value, 4); }
        catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        Invalidate(true);
    }
    private async Task ApplyWebTheme()
    {
        await themeGate.WaitAsync();
        try {
            if (quitting || web.IsDisposed || web.CoreWebView2 == null) return;
            var core = web.CoreWebView2;
            bool dark = darkMode.Checked;
            web.DefaultBackgroundColor = dark ? Color.FromArgb(24, 25, 26) : Color.White;
            core.Profile.PreferredColorScheme = dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            // Browser rendering override works immediately, without reloading or modifying drafts.
            await core.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride", dark ? "{\"enabled\":true}" : "{\"enabled\":false}");
            themeError = null;
        }
        catch (Exception error) {
            themeError = error.Message;
            if (!quitting && !IsDisposed && !web.IsDisposed)
                SetStatus("主題偏好已設定；完整網頁深色轉換需要更新 WebView2 Runtime。", "Theme preference set. Update WebView2 Runtime for full page dark rendering.");
        }
        finally { themeGate.Release(); }
    }
    private void SetLowMemory(bool low)
    {
        if (!ready || web.IsDisposed) return;
        try { web.CoreWebView2.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
        catch (NotImplementedException) { SetStatus("請更新 WebView2 Runtime 以啟用低記憶體模式。", "Update WebView2 Runtime to enable low memory mode."); }
    }
    private HashSet<int> BrowserPids()
    {
        var ids = new HashSet<int>();
        if (environment != null) {
            try { foreach (var p in environment.GetProcessInfos()) ids.Add(p.ProcessId); }
            catch (InvalidOperationException) { } catch (System.Runtime.InteropServices.COMException) { }
        }
        return ids;
    }
    private string MeasureMemory()
    {
        long working = 0, committed = 0;
        var ids = BrowserPids(); ids.Add(Process.GetCurrentProcess().Id);
        foreach (int id in ids) {
            try { using (var p = Process.GetProcessById(id)) { working += p.WorkingSet64; committed += p.PrivateMemorySize64; } }
            catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }
        return String.Format(T("WS合計 {0:0} MB / 私人配置 {1:0} MB ({2}程序)", "WS sum {0:0} MB / Private {1:0} MB ({2} processes)"), working / 1048576.0, committed / 1048576.0, ids.Count);
    }
    private async Task ReleaseBrowser()
    {
        try {
            if (ready) {
                Uri current;
                string source = web.CoreWebView2.Source;
                if (IsInternal(source) && Uri.TryCreate(source, UriKind.Absolute, out current) &&
                    (current.AbsolutePath == "/messages" || current.AbsolutePath.StartsWith("/messages/", StringComparison.OrdinalIgnoreCase))) lastChatUrl = source;
            }
            ready = false; reload.Enabled = false;
            var ids = BrowserPids();
            if (!web.IsDisposed) { content.Controls.Remove(web); web.Dispose(); }
            environment = null;
            unloadedMessage.BringToFront();
            Text = T("待命 · Messenger Window", "Standby · Messenger Window");
            SetStatus("待命：登入保留、不連線 · 叫出視窗自動同步", "Standby: signed-in data kept, offline · Open the window to sync");
            tray.Text = T("Messenger 待命：雙擊連線，背景不收訊", "Messenger standby: double-click to connect; no background sync");
            // Wait only for this profile's processes. Never kill other WebView2 clients.
            await Task.Run(delegate {
                foreach (int id in ids) {
                    try { using (var p = Process.GetProcessById(id)) { p.WaitForExit(1500); } }
                    catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                }
            });
            if (!IsDisposed) memory.Text = MeasureMemory();
        } catch (ObjectDisposedException) { }
    }

    private async Task SmokeTest()
    {
        try
        {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            Rectangle fitted = FitWindow(new Rectangle(999999, -999999, area.Width * 2, area.Height * 2), area);
            if (!area.Contains(fitted)) throw new Exception("offscreen placement clamping");
            WindowState = FormWindowState.Normal;
            Bounds = FitWindow(new Rectangle(area.Left + 20, area.Top + 20, (int)(area.Width * 0.91), (int)(area.Height * 0.88)), area);
            Rectangle expectedBounds = Bounds;
            SavePlacement();
            Rectangle loadedBounds; bool loadedMaximized;
            if (!ReadPlacement(out loadedBounds, out loadedMaximized) || loadedBounds != expectedBounds || loadedMaximized)
                throw new Exception("normal placement persistence");
            Bounds = FitWindow(new Rectangle(area.Left, area.Top, 900, 700), area);
            ApplyWindowPlacement();
            if (Bounds != expectedBounds) throw new Exception("placement restore from file");
            await HideToTray(); await RestoreWindow();
            if (Bounds != expectedBounds || WindowState != FormWindowState.Normal) throw new Exception("normal placement after tray restore");
            WindowState = FormWindowState.Maximized; SavePlacement();
            if (!ReadPlacement(out loadedBounds, out loadedMaximized) || !loadedMaximized)
                throw new Exception("maximized placement persistence");
            if (!AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(Handle), new IntPtr(-4)))
                throw new Exception("window is not PerMonitorV2 DPI-aware");
            uint windowDpi = GetDpiForWindow(Handle);
            if (!IsInternal(Home) || !IsInternal("https://m.facebook.com/login/") ||
                IsInternal("https://facebook.com.example.org/") || IsInternal("file:///C:/test") || IsInternal("http://facebook.com/"))
                throw new Exception("navigation policy");
            var complete = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = null;
            handler = delegate(object s, CoreWebView2NavigationCompletedEventArgs e) { web.CoreWebView2.NavigationCompleted -= handler; complete.TrySetResult(e.IsSuccess); };
            web.CoreWebView2.NavigationCompleted += handler;
            web.CoreWebView2.NavigateToString("<!doctype html><html><head><title>Smoke test</title></head><body><input id='message' value='測試訊息'></body></html>");
            if (!await complete.Task) throw new Exception("local page navigation");
            string value = await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#message').value === '測試訊息'");
            if (value != "true") throw new Exception("web rendering / JavaScript");
            double browserScale = Double.Parse(await web.CoreWebView2.ExecuteScriptAsync("devicePixelRatio"), System.Globalization.CultureInfo.InvariantCulture);
            double textScale = Convert.ToDouble(Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Accessibility", "TextScaleFactor", 100)) / 100.0;
            if (Math.Abs(browserScale - windowDpi / 96.0 * textScale * web.ZoomFactor) > 0.03)
                throw new Exception("browser / window DPI scale mismatch: dpi=" + windowDpi + ", ratio=" + browserScale + ", zoom=" + web.ZoomFactor + ", controlDpi=" + web.DeviceDpi);
            if (english) ToggleLanguage();
            uint originalBrowser = web.CoreWebView2.BrowserProcessId;
            SetStatus("語言測試", "Language test");
            language.PerformClick();
            if (!english || !UiLanguage.Load(dataRoot) || reload.Text != "Reload" || darkMode.Text != "Dark mode" ||
                tray.ContextMenuStrip.Items[0].Text != "Open chat & sync messages" || status.Text != "Language test")
                throw new Exception("English UI / language persistence");
            if (web.CoreWebView2.BrowserProcessId != originalBrowser ||
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#message').value === '測試訊息'") != "true")
                throw new Exception("language switch recreated browser or lost draft");
            CaptureToolbar("toolbar-en.png");
            language.PerformClick();
            if (english || UiLanguage.Load(dataRoot) || reload.Text != "重新整理" || status.Text != "語言測試")
                throw new Exception("Chinese UI restore");
            CaptureToolbar("toolbar-zh.png");
            language.PerformClick();
            darkMode.Checked = true; await ApplyWebTheme();
            if (themeError != null || !LoadTheme() || BackColor != Color.FromArgb(32, 33, 36) ||
                await web.CoreWebView2.ExecuteScriptAsync("matchMedia('(prefers-color-scheme: dark)').matches && document.querySelector('#message').value === '測試訊息'") != "true")
                throw new Exception("dark theme / persistence / draft preservation: " + themeError);
            darkMode.Checked = false; await ApplyWebTheme();
            if (LoadTheme() || await web.CoreWebView2.ExecuteScriptAsync("matchMedia('(prefers-color-scheme: light)').matches") != "true")
                throw new Exception("light theme restore");
            darkMode.Checked = true; await ApplyWebTheme();
            await web.CoreWebView2.ExecuteScriptAsync("window.testImage=new Image();testImage.src='data:image/svg+xml,%3Csvg xmlns=%22http://www.w3.org/2000/svg%22 width=%222%22 height=%222%22%3E%3C/svg%3E';document.body.append(testImage)");
            await Task.Delay(300);
            if (await web.CoreWebView2.ExecuteScriptAsync("testImage.naturalWidth === 2") != "true") throw new Exception("image rendering");
            if (!web.CoreWebView2.IsMuted) throw new Exception("default mute");
            mute.Checked = false; if (web.CoreWebView2.IsMuted) throw new Exception("unmute"); mute.Checked = true;
            pin.Checked = true; if (!TopMost) throw new Exception("always on top"); pin.Checked = false;
            var cookie = web.CoreWebView2.CookieManager.CreateCookie("on_demand_test", "retained", "fixture.example", "/");
            cookie.Expires = DateTime.UtcNow.AddDays(1);
            web.CoreWebView2.CookieManager.AddOrUpdateCookie(cookie);
            string before = MeasureMemory();
            var browserIds = BrowserPids();
            await HideToTray(); if (Visible || ready || environment != null) throw new Exception("automatic unload on hide");
            await Task.Delay(1500);
            foreach (int id in browserIds) {
                try { using (var p = Process.GetProcessById(id)) { if (!p.HasExited) throw new Exception("browser did not exit: " + id); } }
                catch (ArgumentException) { }
            }
            string after = MeasureMemory();
            showSignal.Set(); await Task.Delay(350); await SyncBrowser();
            if (!Visible || !ready) throw new Exception("automatic reload on show");
            if (WindowState != FormWindowState.Maximized) throw new Exception("maximized state after tray restore");
            if (!english || reload.Text != "Reload" || !UiLanguage.Load(dataRoot)) throw new Exception("language after recreation");
            if (web.CoreWebView2.Profile.PreferredColorScheme != CoreWebView2PreferredColorScheme.Dark || themeError != null)
                throw new Exception("theme retained after browser recreation");
            var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://fixture.example/");
            bool retained = false;
            foreach (var saved in cookies) {
                if (saved.Name == "on_demand_test" && saved.Value == "retained") {
                    retained = true; web.CoreWebView2.CookieManager.DeleteCookie(saved);
                }
            }
            if (!retained) throw new Exception("profile persistence");
            // Real form minimize / close events must unload, not just the toolbar.
            WindowState = FormWindowState.Minimized;
            await SyncBrowser(); if (ready || Visible) throw new Exception("minimize unload");
            await RestoreWindow();
            Close(); await SyncBrowser();
            if (ready || Visible || IsDisposed) throw new Exception("close to tray unload");
            // Rapid open/close during asynchronous initialization must end in an unloaded state.
            Task opening = RestoreWindow();
            Task hiding = HideToTray();
            await Task.WhenAll(opening, hiding);
            if (ready || Visible || environment != null) throw new Exception("rapid restore/hide race");
            darkMode.Checked = false; await ApplyWebTheme();
            if (english) ToggleLanguage();
            FinishTest("PASS: saved/restored window bounds, normal/maximized tray restore, offscreen clamping; native window PerMonitorV2; window DPI=" + windowDpi + ", system text scale=" + textScale + ", WebView devicePixelRatio=" + browserScale +
                "; Chinese/English toolbar, menu, status, saved preference, language after recreation, no page reload/draft loss; dark/light switch, theme persistence, full page/image rendering, mute, pin, hide/minimize/close automatic browser exit, show automatic reload, cookie persistence, rapid restore/hide.\nBefore hide: " + before + "\nHidden: " + after);
        }
        catch (Exception error) { FinishTest("FAIL: " + error.ToString()); }
    }

    private async Task HideToTray()
    {
        SavePlacement();
        wantedVisible = false; Hide();
        await SyncBrowser();
    }
    private void CaptureToolbar(string filename)
    {
        foreach (Control control in Controls) {
            var toolbar = control as ToolStrip;
            if (toolbar != null && !(toolbar is StatusStrip)) {
                using (var bitmap = new Bitmap(toolbar.Width, toolbar.Height)) {
                    toolbar.DrawToBitmap(bitmap, new Rectangle(0, 0, toolbar.Width, toolbar.Height));
                    bitmap.Save(Path.Combine(dataRoot, "..", filename));
                }
            }
        }
    }
    private async Task RestoreWindow()
    {
        wantedVisible = true;
        // Normalize before Show so restoring a minimized form does not fire another hide.
        changingPlacement = true;
        try {
            WindowState = FormWindowState.Normal;
            if (!lastNormalBounds.IsEmpty) Bounds = FitWindow(lastNormalBounds, Screen.FromRectangle(lastNormalBounds).WorkingArea);
            Show();
            if (lastMaximized) WindowState = FormWindowState.Maximized;
            Activate();
        } finally { changingPlacement = false; }
        SetStatus("正在重新載入並同步訊息…", "Reloading and syncing messages…");
        await SyncBrowser(); SetLowMemory(false);
    }
    private async Task ProbeLogin()
    {
        try {
            var complete = new TaskCompletionSource<bool>();
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = null;
            handler = delegate(object s, CoreWebView2NavigationCompletedEventArgs e) {
                web.CoreWebView2.NavigationCompleted -= handler; complete.TrySetResult(e.IsSuccess);
            };
            web.CoreWebView2.NavigationCompleted += handler;
            web.CoreWebView2.Navigate(Home);
            if (!await complete.Task) throw new Exception("official navigation");
            await Task.Delay(2500);
            string url = web.CoreWebView2.Source;
            darkMode.Checked = true; await ApplyWebTheme(); await Task.Delay(500);
            if (themeError != null) throw new Exception(themeError);
            using (var capture = File.Create(Path.Combine(dataRoot, "..", "dark-login.png")))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, capture);
            darkMode.Checked = false; await ApplyWebTheme(); await Task.Delay(500);
            using (var capture = File.Create(Path.Combine(dataRoot, "..", "light-login.png")))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, capture);
            string activeMemory = MeasureMemory();
            await HideToTray(); await Task.Delay(1000);
            string hiddenMemory = MeasureMemory();
            await RestoreWindow();
            if (!ready) throw new Exception("reload");
            await HideToTray();
            FinishTest("PASS: official login page, hide/unload, show/recreate, hide again.\nURL: " + url +
                "\nVisible: " + activeMemory + "\nHidden: " + hiddenMemory);
        } catch (Exception error) { FinishTest("FAIL: " + error); }
    }
    private void ExitApp() { quitting = true; Close(); }
    private void FinishTest(string result)
    {
        watchdog.Stop();
        File.WriteAllText(Path.Combine(dataRoot, "..", probe ? "probe-result.txt" : "smoke-result.txt"), result, Encoding.UTF8);
        ExitApp();
    }
    private void ShowHelp()
    {
        MessageBox.Show(T(
            "上排工具\n" +
            "中文 / English：切換本程式語言並記住選擇。\n" +
            "訊息首頁：返回官方訊息首頁。\n" +
            "重新整理：重載目前聊天頁。\n" +
            "靜音：開關網頁所有聲音，每次啟動預設靜音。\n" +
            "深色模式：切換深淺色並記住選擇。\n" +
            "重新連線：網頁尚未載入時再次嘗試啟動。\n" +
            "置頂：讓視窗保持在其他一般視窗上方。\n" +
            "縮到系統匣並釋放：隱藏並卸載網頁。\n" +
            "說明：顯示此操作說明。\n" +
            "結束：完全退出程式。\n\n" +
            "注意事項\n" +
            "X 或最小化也會卸載；背景不收訊、不通知，登入資料保留。\n" +
            "雙擊系統匣圖示或再次執行程式，即可開窗並同步。\n" +
            "隱藏或重整前請先送出草稿、等附件傳完並結束通話。\n" +
            "聊天網頁語言由 Facebook 設定控制；加密歷史可能需要安全儲存 PIN。\n" +
            "完整注意事項請見資料夾內的「使用說明.txt」。\n\n" +
            "登入資料位置（請勿公開分享 Profile）：\n",
            "Toolbar\n" +
            "Chinese / English: switch and remember the app language.\n" +
            "Messages: return to the official messages page.\n" +
            "Reload: reload the current chat page.\n" +
            "Mute: toggle all website audio; muted on each launch.\n" +
            "Dark mode: switch and remember the color theme.\n" +
            "Reconnect: retry when the website is not loaded.\n" +
            "Always on top: keep this window above ordinary windows.\n" +
            "Hide & free memory: hide and unload the website.\n" +
            "Help: display this guide.\n" +
            "Exit: close the app completely.\n\n" +
            "Important\n" +
            "Close or minimize also unloads. No background messages or notifications.\n" +
            "Signed-in data is kept. Double-click the tray icon or run the app to sync.\n" +
            "Send drafts, finish transfers and end calls before hiding or reloading.\n" +
            "Facebook controls website language. Encrypted history may require a PIN.\n" +
            "For full notes, see the included 使用說明.txt.\n\n" +
            "Signed-in data location (never share the Profile folder):\n") + dataRoot, T("使用說明", "Help"));
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { signalTimer.Dispose(); meter.Dispose(); watchdog.Dispose(); tray.Visible = false; tray.Dispose(); web.Dispose(); }
        base.Dispose(disposing);
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

internal static class Program
{
    // Start phases are measured from here. LoadMs is the time Windows and .NET took before Main.
    internal static readonly Stopwatch Clock = Stopwatch.StartNew();
    internal static long LoadMs;
    [STAThread]
    private static void Main(string[] args)
    {
        try { LoadMs = Math.Max(0, (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds); }
        catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool testing = args.Length > 0 && args[0] == "--smoke-test";
        bool probe = args.Length > 0 && args[0] == "--probe-login";
        // Started by Windows at sign-in: load hidden in the tray.
        bool background = Array.IndexOf(args, "--background") >= 0;
        string signalName = "Local\\MessengerWindow.Show." + (testing || probe ? "Test" : Environment.UserName);
        bool created;
        using (var mutex = new Mutex(true, "Local\\MessengerWindow." + (testing || probe ? "Test" : Environment.UserName), out created))
        {
            if (!created) {
                // Already running: a start at sign-in has nothing to add.
                if (background) return;
                EventWaitHandle existing;
                if (EventWaitHandle.TryOpenExisting(signalName, out existing)) {
                    using (existing) existing.Set();
                } else {
                    bool english = UiLanguage.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessengerWindow"));
                    MessageBox.Show(english ? "An older version is still running. Exit it from the system tray first." : "舊版聊天程式仍在執行，請先從系統匣結束舊版。", "Messenger Window");
                }
                return;
            }
            // Compiles the start-up code on other cores, from a profile of the previous start.
            try {
                string root = testing || probe ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "work", "test-profile") :
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessengerWindow");
                Directory.CreateDirectory(root);
                System.Runtime.ProfileOptimization.SetProfileRoot(root);
                System.Runtime.ProfileOptimization.StartProfile("startup.jit");
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, signalName))
                Application.Run(new ChatWindow(testing, probe, background, signal));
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

// Native colors that match ui/app.html, so the title bar and window read as one surface.
internal static class Palette
{
    internal static Color Canvas(bool dark) { return dark ? Color.FromArgb(12, 16, 24) : Color.FromArgb(230, 236, 245); }
    internal static Color Surface(bool dark) { return dark ? Color.FromArgb(21, 27, 39) : Color.White; }
    internal static Color Ink(bool dark) { return dark ? Color.FromArgb(232, 237, 247) : Color.FromArgb(21, 32, 54); }
    internal static Color Line(bool dark) { return dark ? Color.FromArgb(39, 49, 69) : Color.FromArgb(221, 228, 240); }
    internal static Color Hover(bool dark) { return dark ? Color.FromArgb(31, 46, 85) : Color.FromArgb(228, 236, 255); }
}

internal sealed class Splash : Control
{
    internal bool Dark, English;
    internal Splash()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }
    private static void Round(Graphics g, Brush brush, float x, float y, float w, float h, float r)
    {
        if (w <= 0 || h <= 0) return;
        r = Math.Min(r, Math.Min(w, h) / 2);
        using (var path = new GraphicsPath()) {
            path.AddArc(x, y, r * 2, r * 2, 180, 90);
            path.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            path.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }
    protected override void OnPaint(PaintEventArgs e) { Render(e.Graphics, ClientSize); }
    internal void Render(Graphics g, Size size)
    {
        g.Clear(Palette.Canvas(Dark));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float text = 1;
        try { text = Convert.ToSingle(Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Accessibility", "TextScaleFactor", 100)) / 100f; }
        catch (InvalidCastException) { } catch (FormatException) { } catch (System.Security.SecurityException) { }
        float k = DeviceDpi / 96f * Math.Max(1, text);
        float[] at = Positions(size.Width / k, size.Height / k, English);
        Color sunken = Dark ? Color.FromArgb(28, 36, 51) : Color.FromArgb(242, 245, 250), soft = Dark ? Color.FromArgb(31, 46, 85) : Color.FromArgb(228, 236, 255);
        g.ScaleTransform(k, k);
        using (var surface = new SolidBrush(Palette.Surface(Dark))) using (var low = new SolidBrush(sunken)) using (var chosen = new SolidBrush(soft)) {
            Round(g, surface, at[0], at[1], 42, 42, 13);
            Round(g, surface, at[2], at[3], at[4], at[5], 18);
            Round(g, surface, at[6], at[3], at[7], at[5], 18);
            using (var font = new Font(English ? "Segoe UI" : "Microsoft JhengHei UI", 23, FontStyle.Bold, GraphicsUnit.Pixel)) using (var ink = new SolidBrush(Palette.Ink(Dark)))
                g.DrawString(English ? "Chats" : "聊天", font, ink, at[8] - 3, at[9] - 43);
            Round(g, low, at[8], at[9], at[10], 38, 12);
            Round(g, chosen, at[11], at[12], at[13], at[14], 9);
            float lines = at[4] - 94;
            for (int row = 0; row < 7 && at[15] + row * 64 + 64 < at[3] + at[5] - 46; row++) {
                float y = at[15] + row * 64 + 9;
                g.FillEllipse(low, at[8], y, 46, 46);
                Round(g, low, at[8] + 58, y + 7.5f, lines * .48f, 11, 6);
                Round(g, low, at[8] + 58, y + 27.5f, lines * .82f, 11, 6);
            }
        }
    }
    // Where the interface puts things, in CSS pixels (see the grid in app.html): rail button x, y; list x, y, width, height;
    // chat x, width; search x, y, width; first filter x, y, width, height; top of the first list row.
    internal static float[] Positions(float width, float height, bool english)
    {
        bool narrow = width < 820;
        float list = narrow ? width - 84 : Math.Max(270, Math.Min(336, width - 94 - 270));
        return new[] { 16f, 8f, 74f, 2f, list, height - 12, narrow ? 0f : 84 + list, narrow ? 0f : width - 94 - list,
            92f, 66f, list - 36, 92f, 114f, english ? 39.5f : 50f, 25.5f, 151.5f };
    }
}

internal sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    private readonly bool dark;
    internal MenuRenderer(bool dark) { this.dark = dark; RoundedEdges = false; }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Palette.Surface(dark)); }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using (var pen = new Pen(Palette.Line(dark))) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        using (var brush = new SolidBrush(Palette.Hover(dark))) e.Graphics.FillRectangle(brush, 4, 1, e.Item.Width - 8, e.Item.Height - 2);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Palette.Ink(dark);
        base.OnRenderItemText(e);
    }
}

// Calls and other pages Facebook opens in a new window, so the chat stays where it is.
internal sealed class PageWindow : Form
{
    internal readonly WebView2 View = new WebView2 { Dock = DockStyle.Fill };
    internal PageWindow(Icon icon, bool dark)
    {
        Text = "Messenger Window";
        Icon = icon;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new Size(1080, 720);
        MinimumSize = new Size(420, 360);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Palette.Canvas(dark);
        View.DefaultBackgroundColor = Palette.Canvas(dark);
        Controls.Add(View);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) View.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class Attachment
{
    internal int Id;
    internal string Key, FilePath, Name, Preview;
    internal long Size;
}

internal sealed partial class ChatWindow : Form
{
    private const int MaxFiles = 10;
    private const long MaxFileSize = 100L * 1024 * 1024;
    private const string Home = "https://www.facebook.com/messages/";
    // The official page keeps sign-in, encryption and syncing. Our own interface is drawn in "ui" on top of it.
    private WebView2 web = new WebView2();
    private WebView2 ui = new WebView2();
    private CoreWebView2Environment environment;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
    private readonly Panel content = new Panel { Dock = DockStyle.Fill };
    // Shown only when WebView2 itself cannot start, because the interface needs it too.
    private readonly TableLayoutPanel fallback = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
    private readonly Label fallbackText = new Label { AutoSize = true, Anchor = AnchorStyles.None, TextAlign = ContentAlignment.MiddleCenter };
    private readonly Button fallbackRetry = new Button { AutoSize = true, Anchor = AnchorStyles.None, FlatStyle = FlatStyle.Flat, Visible = false };
    private readonly SemaphoreSlim browserGate = new SemaphoreSlim(1, 1);
    // One page action at a time, so a chat can never be switched halfway through sending.
    private readonly SemaphoreSlim actionGate = new SemaphoreSlim(1, 1);
    private readonly Dictionary<string, object> drafts = new Dictionary<string, object>();
    private bool uiReady, official, autoOfficial, overlay;
    private int railWidth = 64;
    private double pageScale;
    // Holds the official page and shows all of it, none of it, or just one part on top of our interface.
    private readonly Panel stage = new Panel();
    private string panelKind = "";
    private Rectangle panelAnchor;
    private DateTime panelOpened;
    // Set while the quick emoji is held: true sends, false cancels.
    private TaskCompletionSource<bool> holdEnd;
    private int holdNumber;
    private bool holdDown;
    private readonly List<Rectangle> panelBoxes = new List<Rectangle>();
    // The interface only knows attachment numbers. File paths never leave this class.
    private readonly List<Attachment> attachments = new List<Attachment>();
    private int nextAttachment = 1, nextDownload = 1;
    private bool filesPlaced;
    // Shows the last chats at once on the next start. See ChatStore.
    private readonly ChatStore store;
    private bool quickOpen;
    private Task storeTask;
    private DateTime storeSaved = DateTime.MinValue;
    private Stopwatch opening;
    private long shownAfter, liveAfter;
    // Start phases for diagnostics: milliseconds since the window was asked to open. Never content.
    private readonly List<string> phases = new List<string>();
    private string phaseKind = "first", firstPhases = "";
    private long phaseBase;
    // After hiding, the page stays loaded but paused for a while, so opening again needs no reload.
    // warmMinutes: 0 frees the memory at once, -1 keeps the page until exit.
    private int warmMinutes;
    private DateTime warmUntil = DateTime.MinValue;
    private bool warm;
    private string pauseResult = "";
    private readonly System.Windows.Forms.Timer warmTimer = new System.Windows.Forms.Timer();
    private RegisteredWaitHandle signalWait;
    // Started by Windows at sign-in: the page loads hidden and stays paused until the first open.
    private bool startHidden, bootStart, preparing, bootOn, everShown;
    private string bootResult = "";
    private int bootDelay = 15000, bootLimit = 90000;
    // Our layout, drawn until the interface has painted, so a start never shows an empty window.
    private readonly Splash splash = new Splash();
    private int fixtureDelay;
    private string quickResult = "";
    private readonly Dictionary<int, string> downloads = new Dictionary<int, string>();
    private readonly List<PageWindow> pages = new List<PageWindow>();
    private readonly System.Windows.Forms.Timer releaseTimer = new System.Windows.Forms.Timer { Interval = 3000 };
    private DateTime uploadUntil = DateTime.MinValue, uploadLimit = DateTime.MinValue;
    private string pageKind = "", uiScript, bridgeScript;
    private bool wantedVisible = true;
    private string lastChatUrl = Home;
    private bool muted = true, dark, pinned;
    private bool english;
    private readonly SemaphoreSlim themeGate = new SemaphoreSlim(1, 1);
    private string themeError;
    private long[] memoryUse;
    private string statusKind = "busy", statusChinese = "", statusEnglish = "";
    private ulong navigation;
    private readonly System.Windows.Forms.Timer meter = new System.Windows.Forms.Timer();
    private readonly EventWaitHandle showSignal;
    private readonly NotifyIcon tray = new NotifyIcon();
    private readonly System.Windows.Forms.Timer watchdog = new System.Windows.Forms.Timer();
    private readonly bool testing, probe;
    private readonly string dataRoot;
    private bool quitting;
    private bool ready;
    private bool placementReady, changingPlacement, lastMaximized;
    private Rectangle lastNormalBounds;

    internal ChatWindow(bool testing, bool probe, bool background, EventWaitHandle showSignal)
    {
        this.showSignal = showSignal;
        this.testing = testing; this.probe = probe;
        startHidden = bootStart = background;
        wantedVisible = !background;
        if (testing) bootDelay = 0;
        dataRoot = testing || probe ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "work", "test-profile") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MessengerWindow");
        english = UiLanguage.Load(dataRoot);
        Text = "Messenger Window 隨開隨用版";
        dark = LoadTheme();
        uiScript = ReadResource("app.html");
        bridgeScript = ReadResource("bridge.js");
        store = new ChatStore(Path.GetFullPath(Path.Combine(dataRoot, "saved.bin")));
        quickOpen = LoadQuickOpen();
        warmMinutes = testing || probe ? 0 : LoadWarm();
        bootOn = BootEnabled();
        if (testing || probe || !quickOpen) store.Delete();
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Size = new Size(1120, 800);
        MinimumSize = new Size(560, 460);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft JhengHei UI", 10);
        fallback.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        fallback.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        fallback.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        fallback.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        fallback.Controls.Add(fallbackText, 0, 1);
        fallback.Controls.Add(fallbackRetry, 0, 2);
        fallbackRetry.Click += async delegate { fallbackRetry.Visible = false; await SyncBrowser(); };
        stage.Controls.Add(web);
        content.Controls.Add(fallback); content.Controls.Add(stage); content.Controls.Add(ui); content.Controls.Add(splash);
        splash.Dock = DockStyle.Fill;
        splash.English = english;
        releaseTimer.Tick += async delegate { releaseTimer.Stop(); await SyncBrowser(); };
        DeleteTemporaryFiles();
        content.Resize += delegate { LayoutViews(); };
        Controls.Add(content);
        ArrangeViews();
        var menu = new ContextMenuStrip { ShowImageMargin = false, Font = Font };
        LocalizeItem(menu.Items.Add("開啟聊天並同步訊息", null, async delegate { await RestoreWindow(); }), "Open chat & sync messages");
        LocalizeItem(menu.Items.Add("結束程式", null, delegate { ExitApp(); }), "Exit");
        tray.Icon = Icon; tray.Text = "Messenger Window"; tray.ContextMenuStrip = menu; tray.Visible = true;
        tray.DoubleClick += async delegate { await RestoreWindow(); };
        ApplyShellTheme();
        SetStatus("busy", "正在啟動…", "Starting…");
        ApplyLanguage();
        FormClosing += async delegate(object sender, FormClosingEventArgs e) {
            SavePlacement();
            if ((quitting || e.CloseReason != CloseReason.UserClosing) && quickOpen && store.Changed && store.HasContent) {
                store.Changed = false;
                store.Write(store.Serialize(), store.Generation);
            }
            if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; await HideToTray(); }
        };
        Move += delegate { TrackPlacement(); };
        Resize += async delegate { TrackPlacement(); if (WindowState == FormWindowState.Minimized) await HideToTray(); };
        Shown += async delegate {
            Phase("shown");
            everShown = true;
            ApplyWindowPlacement();
            await SyncBrowser();
            if (testing && ready && !bootStart) await SmokeTest();
            else if (probe && ready && !bootStart) await ProbeLogin();
        };
        Activated += async delegate { SetLowMemory(false); await SetPageFocus(true); };
        Deactivate += async delegate { EndHold(false); SetLowMemory(true); await SetPageFocus(false); };
        meter.Interval = 5000;
        meter.Tick += async delegate {
            UpdateMemory();
            // Once after each start, then rarely. Hiding and exiting save as well.
            if (ready && liveAfter > 0 && pageKind == "messages" && (storeSaved == DateTime.MinValue || DateTime.UtcNow - storeSaved > TimeSpan.FromMinutes(10)))
                await SaveStore();
        };
        meter.Start();
        // Another start of the program asks this one to show itself. Answer at once, not on a timer.
        signalWait = ThreadPool.RegisterWaitForSingleObject(showSignal, delegate { Later(async delegate { await RestoreWindow(); }); }, null, Timeout.Infinite, false);
        FormClosed += delegate { signalWait.Unregister(null); };
        warmTimer.Tick += async delegate { warmTimer.Stop(); warmUntil = DateTime.MinValue; await SyncBrowser(); };
        watchdog.Interval = 570000;
        watchdog.Tick += delegate { watchdog.Stop(); if (testing || probe) FinishTest("FAIL: initialization/navigation timeout"); };
        if (testing || probe) watchdog.Start();
        Phase("form");
    }

    private void Phase(string name)
    {
        string prefix = name + " ";
        foreach (string seen in phases) if (seen.StartsWith(prefix, StringComparison.Ordinal)) return;
        phases.Add(prefix + (Program.Clock.ElapsedMilliseconds - phaseBase));
    }
    private void BeginPhases(string kind)
    {
        if (phaseKind == "first") firstPhases = Phases();
        else if (phaseKind == "background") firstPhases += "\n" + Phases();   // Kept: it explains the first open.
        phases.Clear(); phaseKind = kind; phaseBase = Program.Clock.ElapsedMilliseconds;
    }
    private string Phases()
    {
        return phaseKind + (phaseKind == "first" ? " (" + Program.LoadMs + " ms before Main)" : "") + ": " + String.Join(" · ", phases.ToArray());
    }
    private string AllPhases() { return firstPhases == "" ? Phases() : firstPhases + "\nlatest " + Phases(); }

    private int LoadWarm()
    {
        try {
            string text = File.ReadAllText(Path.Combine(dataRoot, "warm.txt")).Trim();
            return text == "off" ? 0 : text == "always" ? -1 : 30;
        }
        catch (IOException) { return 30; }
        catch (UnauthorizedAccessException) { return 30; }
    }
    // 30 minutes, then until exit, then not at all.
    private void CycleWarm()
    {
        warmMinutes = warmMinutes > 0 ? -1 : warmMinutes < 0 ? 0 : 30;
        try {
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, "warm.txt"), warmMinutes == 0 ? "off" : warmMinutes < 0 ? "always" : "30");
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
        if (!wantedVisible) warmUntil = warmMinutes == 0 ? DateTime.MinValue : warmMinutes < 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(warmMinutes);
        PushState();
        Post("{\"type\":\"notice\",\"text\":\"" + (warmMinutes == 0 ? "warmOffNote" : warmMinutes < 0 ? "warmAlwaysNote" : "warmSomeNote") + "\"}");
    }
    private void ShowTitle()
    {
        if (web.IsDisposed || web.CoreWebView2 == null) return;
        string title = web.CoreWebView2.DocumentTitle;
        Text = String.IsNullOrWhiteSpace(title) ? "Messenger Window" : title + " — Messenger Window";
        tray.Text = Text.Length > 63 ? Text.Substring(0, 63) : Text;
    }
    private void HideSplash()
    {
        if (!splash.Visible) return;
        splash.Visible = false;
        ArrangeViews();
    }
    // A start at sign-in keeps the window hidden. Opening it later works as usual.
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden && value) {
            startHidden = false;
            base.SetVisibleCore(false);
            Later(async delegate {
                await PrepareInBackground(bootDelay, bootLimit);
                if (testing) await TestHiddenStart();
            });
            return;
        }
        base.SetVisibleCore(value);
    }
    // Loads the page while hidden and pauses it, so the first open after signing in to Windows needs no wait.
    // Kept until that first open, whatever the choice after hiding; if the page cannot be read in time it is freed.
    private async Task PrepareInBackground(int delay, int limit)
    {
        tray.Text = T("Messenger：稍後在背景準備", "Messenger: preparing in the background shortly");
        // Let Windows finish starting first.
        if (delay > 0) await Task.Delay(delay);
        if (quitting || IsDisposed) return;
        if (wantedVisible || ready) { bootResult = "opened first"; return; }
        BeginPhases("background");
        bootResult = "loading";
        preparing = true;
        tray.Text = T("Messenger：正在背景準備…", "Messenger: preparing in the background…");
        try {
            if (testing && lastChatUrl == Home) lastChatUrl = Home + "t/1001/";
            await SyncBrowser();
            // Load as it would on screen. Nothing appears: the window stays hidden.
            if (!wantedVisible) SetPageVisible(true);
            var clock = Stopwatch.StartNew();
            while (!wantedVisible && !quitting && !IsDisposed && ready && liveAfter == 0 && clock.ElapsedMilliseconds < limit) await Task.Delay(200);
        } finally { preparing = false; }
        if (quitting || IsDisposed) return;
        if (wantedVisible) { bootResult = "opened while preparing"; return; }
        bool live = ready && liveAfter > 0;
        bootResult = live ? "paused" : !ready ? "could not start" : "not ready in time (" + (pageKind == "" ? "no page" : pageKind) + ")";
        warmUntil = live ? DateTime.MaxValue : DateTime.MinValue;
        await SyncBrowser();
        if (live && !wantedVisible && !warm) bootResult = "loaded but not paused: " + pauseResult;
    }

    // "Prepare at sign-in" is one value in the user's Run key that starts this copy of the program.
    // Tests use a key of their own and never touch the real list.
    private const string BootName = "MessengerWindow";
    private string BootKey { get { return testing || probe ? "Software\\MessengerWindowTest\\Run" : "Software\\Microsoft\\Windows\\CurrentVersion\\Run"; } }
    private string BootApprovedKey { get { return testing || probe ? "Software\\MessengerWindowTest\\StartupApproved" : "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\Run"; } }
    private static string BootCommand { get { return "\"" + Application.ExecutablePath + "\" --background"; } }
    private bool BootEnabled()
    {
        try {
            using (var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(BootKey)) {
                string command = run == null ? null : run.GetValue(BootName) as string;
                if (!String.Equals(command, BootCommand, StringComparison.OrdinalIgnoreCase)) return false;
            }
            using (var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(BootApprovedKey)) {
                // Task Manager marks a startup app it has turned off with an odd first byte.
                byte[] mark = approved == null ? null : approved.GetValue(BootName) as byte[];
                return mark == null || mark.Length == 0 || (mark[0] & 1) == 0;
            }
        }
        catch (System.Security.SecurityException) { return false; } catch (UnauthorizedAccessException) { return false; } catch (IOException) { return false; }
    }
    private void ToggleBoot()
    {
        bool on = !BootEnabled(), done = true;
        try {
            using (var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(BootKey)) {
                if (on) run.SetValue(BootName, BootCommand); else run.DeleteValue(BootName, false);
            }
            // Turned off in Task Manager before: turning it on here starts it again.
            using (var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(BootApprovedKey, true))
                if (approved != null) approved.DeleteValue(BootName, false);
        }
        catch (System.Security.SecurityException) { done = false; } catch (UnauthorizedAccessException) { done = false; } catch (IOException) { done = false; }
        bootOn = BootEnabled();
        PushState();
        Post("{\"type\":\"notice\",\"text\":\"" + (!done || bootOn != on ? "bootFailNote" : on ? "bootOnNote" : "bootOffNote") + "\"}");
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
    private void SetStatus(string kind, string chinese, string translated)
    {
        statusKind = kind; statusChinese = chinese; statusEnglish = translated;
        fallbackText.Text = T(chinese, translated);
        PushState();
    }
    // Notices that do not change the connection state.
    private void SetStatus(string chinese, string translated) { SetStatus(statusKind, chinese, translated); }
    private void ApplyLanguage()
    {
        TranslateItems(tray.ContextMenuStrip.Items);
        fallbackText.Text = T(statusChinese, statusEnglish);
        fallbackRetry.Text = T("重新連線", "Reconnect");
        if (!ready) {
            Text = wantedVisible ? T("Messenger Window 隨開隨用版", "Messenger Window — On demand") : T("待命 · Messenger Window", "Standby · Messenger Window");
            tray.Text = wantedVisible ? "Messenger Window" : T("Messenger 待命：雙擊連線，背景不收訊", "Messenger standby: double-click to connect; no background sync");
        }
        PushState();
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
    private void SetMuted(bool value)
    {
        muted = value;
        if (ready) web.CoreWebView2.IsMuted = muted;
        PushState();
    }
    private void SetPinned(bool value) { pinned = value; TopMost = value; PushState(); }
    private async Task SetDark(bool value)
    {
        dark = value;
        ApplyShellTheme();
        SaveTheme();
        PushState();
        await ApplyWebTheme();
    }

    private static string ReadResource(string name)
    {
        using (var stream = typeof(ChatWindow).Assembly.GetManifestResourceStream(name)) {
            if (stream == null) throw new InvalidOperationException("Missing resource: " + name);
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
        }
    }

    // ---- quick open ----
    private bool LoadQuickOpen()
    {
        try { return File.ReadAllText(Path.Combine(dataRoot, "quickopen.txt")).Trim() != "off"; }
        catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; }
    }
    private async Task LoadStore()
    {
        if (!quickOpen) return;
        int expected = store.Generation;
        var saved = await Task.Run(() => store.Read());
        if (quickOpen && expected == store.Generation) store.Merge(saved);
    }
    private async Task SaveStore()
    {
        if (!quickOpen || !store.Changed || !store.HasContent) return;
        store.Changed = false;
        storeSaved = DateTime.UtcNow;
        int expected = store.Generation;
        string text = store.Serialize();
        await Task.Run(() => store.Write(text, expected));
    }
    private async Task PushSaved()
    {
        if (storeTask != null) await storeTask;
        if (quickOpen && store.HasContent) Post("{\"type\":\"saved\",\"data\":" + store.Serialize() + "}");
    }
    private void ForgetStore()
    {
        store.Delete();
        Post("{\"type\":\"forget\"}");
    }
    private async Task SetQuickOpen(bool value)
    {
        quickOpen = value;
        if (!value) ForgetStore();
        try {
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, "quickopen.txt"), value ? "on" : "off");
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
        PushState();
        Post("{\"type\":\"notice\",\"text\":\"" + (value ? "quickStarted" : "quickStopped") + "\"}");
        if (value) { storeSaved = DateTime.MinValue; await Bridge("resync"); }
    }

    // ---- two views ----
    private double Scale96 { get { return pageScale > 0 ? pageScale : DeviceDpi / 96.0; } }
    private void LayoutViews()
    {
        Size area = content.ClientSize;
        if (area.Width <= 0 || area.Height <= 0) return;
        if (!ui.IsDisposed) ui.Bounds = new Rectangle(Point.Empty, area);
        if (web.IsDisposed) return;
        if (official) {
            int rail = Math.Min(railWidth, area.Width / 3);
            stage.Region = null;
            stage.Bounds = new Rectangle(rail, 0, area.Width - rail, area.Height);
            web.Bounds = new Rectangle(Point.Empty, stage.ClientSize);
            return;
        }
        // Covered by our interface. Stay wide enough for Facebook to show both the list and the chat,
        // and no taller than the window while a panel is open so all of it can be reached.
        int side = (int)(16 * Scale96), top = (int)(56 * Scale96), bar = (int)(42 * Scale96);
        // Pickers and the recording strip look like part of our own message box, so they have no title.
        bool bare = panelKind == "picker" || panelKind == "voice";
        if (bare) top = side / 2;
        int free = area.Height - top - side;
        var page = new Size(Math.Max(area.Width, (int)(1280 * Scale96)), panelKind == "" || bare ? Math.Max(area.Height, (int)(900 * Scale96)) : Math.Max(free, (int)(340 * Scale96)));
        if (panelBoxes.Count == 0) {
            stage.Region = null;
            stage.Bounds = new Rectangle(Point.Empty, area);
            web.Bounds = new Rectangle(Point.Empty, page);
            return;
        }
        Rectangle main = panelBoxes[0], all = main;
        foreach (Rectangle box in panelBoxes) all = Rectangle.Union(all, box);
        // The message tools open upwards, so their title goes below them.
        bool below = panelKind == "tools";
        Point target;
        if (panelKind == "picker") target = new Point(panelAnchor.Left, panelAnchor.Top - main.Height - (int)(12 * Scale96));
        else if (panelKind == "voice") target = new Point(panelAnchor.Left + (panelAnchor.Width - main.Width) / 2, panelAnchor.Bottom - main.Height);
        else if (panelKind == "dialog" || panelKind == "chat") target = new Point((area.Width - main.Width) / 2, (area.Height - main.Height + top - side) / 2);
        else if (panelKind == "tools") target = new Point(panelAnchor.Left + (panelAnchor.Width - main.Width) / 2, panelAnchor.Bottom - main.Height - bar);
        else if (panelKind == "header") target = new Point(panelAnchor.Right - main.Width, panelAnchor.Top);
        else if (panelKind == "message") target = new Point(panelAnchor.Left, panelAnchor.Top + (panelAnchor.Height - main.Height) / 2);
        else target = panelAnchor.Location;
        var placed = new Rectangle(Place(target.X, main.Width, side, area.Width - side), Place(target.Y, main.Height, below ? side : top, area.Height - side - (below ? bar : 0)), main.Width, main.Height);
        // Then move as needed for popups, such as the sticker picker, to fit as well.
        int x = placed.X - main.X, y = placed.Y - main.Y;
        if (panelBoxes.Count > 1) {
            x = Place(all.X + x, all.Width, side, area.Width - side) - all.X;
            y = Place(all.Y + y, all.Height, side / 2, area.Height - side - (below ? bar : 0)) - all.Y;
        }
        Rectangle shown = Rectangle.Intersect(new Rectangle(all.X + x, all.Y + y, all.Width, all.Height), new Rectangle(Point.Empty, area));
        if (shown.Width <= 0 || shown.Height <= 0) return;
        using (var path = new GraphicsPath(FillMode.Winding)) {
            foreach (Rectangle box in panelBoxes) {
                var inner = new Rectangle(box.X + x - shown.X, box.Y + y - shown.Y, box.Width, box.Height);
                inner.Inflate(-1, -1);
                AddRounded(path, inner, (int)(16 * Scale96));
            }
            Region old = stage.Region;
            stage.Region = new Region(path);
            if (old != null) old.Dispose();
        }
        stage.Bounds = shown;
        web.Bounds = new Rectangle(x - shown.X, y - shown.Y, page.Width, page.Height);
        Post(new Dictionary<string, object> { { "type", "frame" }, { "kind", panelKind }, { "box", new[] { main.X + x, main.Y + y, main.Width, main.Height } } });
    }
    internal static int Place(int start, int length, int low, int high)
    {
        return length > high - low ? low : Math.Max(low, Math.Min(start, high - length));
    }
    private static void AddRounded(GraphicsPath path, Rectangle box, int radius)
    {
        int size = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        if (size < 2) { path.AddRectangle(box); return; }
        path.StartFigure();
        path.AddArc(box.Left, box.Top, size, size, 180, 90);
        path.AddArc(box.Right - size, box.Top, size, size, 270, 90);
        path.AddArc(box.Right - size, box.Bottom - size, size, size, 0, 90);
        path.AddArc(box.Left, box.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
    }
    private void ArrangeViews()
    {
        LayoutViews();
        if (!web.IsDisposed && ((official && !overlay) || panelBoxes.Count > 0)) stage.BringToFront();
        else if (!ui.IsDisposed) ui.BringToFront();
        if (splash.Visible) splash.BringToFront();
    }
    private async Task OpenPanel(string kind, string id, Rectangle anchor)
    {
        if (Array.IndexOf(new[] { "dialog", "tools", "header", "list", "message", "chat" }, kind) < 0) return;
        await actionGate.WaitAsync();
        try {
            if (!ready || official) return;
            await EndMessageMenu();
            panelKind = kind; panelAnchor = anchor; panelOpened = DateTime.UtcNow; panelBoxes.Clear();
            ArrangeViews();
            await SetPageFocus(true);
            if (await Bridge("panel", kind, id ?? "") == "ok") return;
        } finally { actionGate.Release(); }
        await ClosePanel(true);
    }
    // Presses one of Facebook's own toolbar buttons, then shows only what it opens.
    private async Task OpenTool(string tool, string key, string name, Rectangle anchor)
    {
        if (!IsChatKey(key) || String.IsNullOrWhiteSpace(name) || Array.IndexOf(new[] { "sticker", "gif", "voice" }, tool) < 0) return;
        string result = "failed";
        await actionGate.WaitAsync();
        try {
            if (!ready || official) return;
            await EndMessageMenu();
            panelKind = tool == "voice" ? "voice" : "picker"; panelAnchor = anchor; panelOpened = DateTime.UtcNow; panelBoxes.Clear();
            ArrangeViews();
            await SetPageFocus(true);
            result = await Bridge("tool", tool, key, name);
            if (await ClickPage(result)) return;
        } finally { actionGate.Release(); }
        await ClosePanel(true, true, result);
    }
    // A real click, the same as the mouse. Returns false if the bridge gave a reason instead of a position.
    private async Task<bool> ClickPage(string point)
    {
        Point at;
        if (!ReadPoint(point, out at)) return false;
        foreach (string type in new[] { "mouseMoved", "mousePressed", "mouseReleased" }) await MousePage(type, at);
        return true;
    }
    private static bool ReadPoint(string text, out Point point)
    {
        Match match = Regex.Match(text ?? "", "\\A([0-9]{1,5}),([0-9]{1,5})\\z");
        point = match.Success ? new Point(Int32.Parse(match.Groups[1].Value), Int32.Parse(match.Groups[2].Value)) : Point.Empty;
        return match.Success;
    }
    private async Task MousePage(string type, Point at)
    {
        var mouse = new Dictionary<string, object> { { "type", type }, { "x", at.X }, { "y", at.Y } };
        if (type != "mouseMoved") { mouse["button"] = "left"; mouse["clickCount"] = 1; mouse["buttons"] = type == "mousePressed" ? 1 : 0; }
        else if (holdDown) { mouse["button"] = "left"; mouse["buttons"] = 1; }
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", json.Serialize(mouse));
    }

    // Holds Facebook's quick emoji button for as long as ours is held, so Facebook decides the size and sends it.
    private async Task<string> HoldEmoji(int id, string key, string name, bool reply, Task<bool> ended)
    {
        if (!IsChatKey(key) || String.IsNullOrWhiteSpace(name)) return "failed";
        await actionGate.WaitAsync();
        try {
            string code;
            holdDown = false;
            await EndMessageMenu();
            try { code = await PressEmoji(id, key, name, reply, ended); }
            catch (Exception error) {
                if (!(error is InvalidOperationException || error is ExternalException || error is ArgumentException || error is NullReferenceException)) throw;
                code = "failed";
            }
            if (holdDown) await CancelHold();
            await Bridge("holdDone", code);   // Also allows clicks again.
            return code;
        } finally { actionGate.Release(); }
    }
    private async Task<string> PressEmoji(int id, string key, string name, bool reply, Task<bool> ended)
    {
        if (!ready || official || panelKind != "") return "failed";
        if (ended.IsCompleted && !ended.Result) return "cancelled";
        // Cancelling can need a reload, which must never interrupt an upload or a call.
        if (pages.Count > 0 || await StillUploading()) return "holdBusy";
        await SetPageFocus(true);
        Point at;
        string point = await Bridge("holdPoint", key, name, reply);
        if (!ReadPoint(point, out at)) return ErrorCode(point);
        await MousePage("mouseMoved", at);
        if (ended.IsCompleted && !ended.Result) return "cancelled";
        holdDown = true;
        await MousePage("mousePressed", at);
        Post(new Dictionary<string, object> { { "type", "holding" }, { "id", id } });
        // Never keep it pressed for long, even if the interface stops responding.
        DateTime limit = DateTime.UtcNow.AddSeconds(15);
        while (!ended.IsCompleted && DateTime.UtcNow < limit) {
            await Task.WhenAny(ended, Task.Delay(70));
            if (ended.IsCompleted) break;
            int percent;
            if (Int32.TryParse(await Bridge("holdSize"), out percent) && percent > 0 && percent < 5000)
                Post(new Dictionary<string, object> { { "type", "holdSize" }, { "id", id }, { "percent", percent } });
        }
        if (!ended.IsCompleted || !ended.Result) return "cancelled";
        string code = await Bridge("holdCheck");
        if (code != "ok") return ErrorCode(code);
        if (quitting || !wantedVisible || official) return "cancelled";
        holdDown = false;   // From here on it may have been sent, so it must not be cancelled or repeated.
        try {
            await MousePage("mouseReleased", at);
            for (int i = 0; i < 25; i++) {
                await Task.Delay(120);
                if (await Bridge("holdResult") == "ok") return "ok";
            }
        }
        catch (InvalidOperationException) { } catch (ExternalException) { }
        return "holdUnseen";
    }
    // Moves away and lets go where the page cannot see it, so letting go can never send. If the page might still
    // think the emoji is held, a later click could send it. Then releases stay blocked until the page is reloaded.
    private async Task CancelHold()
    {
        bool reset = false;
        try {
            await Bridge("holdSize");
            if (await Bridge("holdSwallow", true) == "ok") {
                await MousePage("mouseMoved", new Point(2, 2));
                await Task.Delay(40);
                await MousePage("mouseReleased", new Point(2, 2));
                for (int i = 0; i < 8 && !reset; i++) {
                    await Task.Delay(90);
                    reset = await Bridge("holdReset") == "ok";
                }
            }
        }
        catch (InvalidOperationException) { } catch (ExternalException) { } catch (ArgumentException) { }
        holdDown = false;
        if (!reset) await ReloadNow(false);
    }
    private void EndHold(bool send) { if (holdEnd != null) holdEnd.TrySetResult(send); }
    // force: also while recording. The microphone is always turned off when its panel closes.
    private async Task ClosePanel(bool failed, bool force = false, string code = null, bool keepPopups = false)
    {
        if (panelKind == "") return;
        if (panelKind == "voice" && !force && await Bridge("recording") == "ok") { Post("{\"type\":\"recording\"}"); return; }
        if (panelKind == "") return;
        string kind = panelKind;
        bool shown = panelBoxes.Count > 0;
        panelKind = ""; panelBoxes.Clear();
        ArrangeViews();
        Post(new Dictionary<string, object> { { "type", "frame" }, { "kind", "" }, { "closed", kind }, { "failed", failed && !shown }, { "code", code } });
        // Close pickers and menus opened from the panel, but never answer a real dialog for the user.
        if (shown && !keepPopups && kind != "dialog" && kind != "voice" && await Bridge("floating") == "ok") {
            await PressKey("Escape", 27, 0, null);
            if (kind == "picker") {
                await Task.Delay(250);
                if (await Bridge("floating") == "ok") await ClickPage(await Bridge("toolPoint"));   // Its button also closes it.
            }
        }
        if (kind == "voice") await Bridge("stopMic");
        // Another panel may have been opened while this one was closing.
        if (panelKind != "") return;
        await Bridge("panel", "", "");
        if (!official && !ui.IsDisposed) ui.Focus();
    }
    private async Task UpdatePanel(IDictionary<string, object> message)
    {
        if (panelKind == "" || Field(message, "kind") != panelKind) return;
        if (Flag(message, "closed")) { await ClosePanel(true, true); return; }
        if (Field(message, "become") == "chat" && panelKind == "picker") {
            panelKind = "chat"; panelOpened = DateTime.UtcNow; panelBoxes.Clear();
            ArrangeViews();
            Post("{\"type\":\"panelKind\",\"kind\":\"chat\"}");
            return;
        }
        object value;
        var boxes = message.TryGetValue("boxes", out value) ? value as object[] : null;
        if (boxes == null || boxes.Length == 0 || boxes.Length > 40) return;
        var next = new List<Rectangle>();
        foreach (object item in boxes) {
            var box = item as object[];
            if (box == null || box.Length != 4) return;
            var numbers = new int[4];
            for (int i = 0; i < 4; i++) {
                if (!(box[i] is int) || (int)box[i] < 0 || (int)box[i] > 20000) return;
                numbers[i] = (int)box[i];
            }
            if (numbers[2] > 0 && numbers[3] > 0) next.Add(new Rectangle(numbers[0], numbers[1], numbers[2], numbers[3]));
        }
        if (next.Count == 0) return;
        // Opening a panel can resize the page. Wait for its new layout, so the panel does not appear at the wrong size first.
        var size = message.TryGetValue("size", out value) ? value as object[] : null;
        bool settled = size != null && size.Length == 2 && size[0] is int && size[1] is int &&
            Math.Abs((int)size[0] - web.Width) <= 4 && Math.Abs((int)size[1] - web.Height) <= 4;
        if (panelBoxes.Count == 0 && !settled && DateTime.UtcNow - panelOpened < TimeSpan.FromSeconds(1)) {
            string waitingFor = panelKind;
            await Task.Delay(150);
            if (panelKind == waitingFor && panelBoxes.Count == 0) await Bridge("repeatPanel");
            return;
        }
        bool first = panelBoxes.Count == 0;
        panelBoxes.Clear(); panelBoxes.AddRange(next);
        if (first) { ArrangeViews(); web.Focus(); } else LayoutViews();
        if (Flag(message, "reply")) Post(new Dictionary<string, object> { { "type", "replyStarted" }, { "kind", panelKind } });
    }
    private async Task SetOfficial(bool value)
    {
        if (official == value) return;
        if (value) await ClosePanel(false, true);
        official = value; overlay = false;
        ArrangeViews();
        PushState();
        await Bridge("pause", official);
        if (official && !web.IsDisposed) web.Focus(); else if (!ui.IsDisposed) ui.Focus();
    }
    // Sign-in and other pages need the real page. Come back once chats are available again.
    private async Task FollowPage(string page)
    {
        if (page == pageKind) return;
        pageKind = page;
        // Signed out, or about to change accounts: do not keep or show the previous chats.
        if (page == "login") ForgetStore();
        if ((page == "login" || page == "other") && !official) { await SetOfficial(true); autoOfficial = true; }
        else if (page == "messages" && official && autoOfficial) { autoOfficial = false; await SetOfficial(false); }
    }
    private void Post(string message)
    {
        if (uiReady && !ui.IsDisposed && ui.CoreWebView2 != null) ui.CoreWebView2.PostWebMessageAsJson(message);
    }
    private void Post(Dictionary<string, object> message) { Post(json.Serialize(message)); }
    private void PushState()
    {
        if (!uiReady) return;
        Post(new Dictionary<string, object> { { "type", "state" }, { "state", new Dictionary<string, object> {
            { "english", english }, { "dark", dark }, { "muted", muted }, { "pinned", pinned }, { "official", official }, { "quick", quickOpen }, { "warm", warmMinutes }, { "boot", bootOn },
            { "kind", statusKind }, { "status", new[] { statusChinese, statusEnglish } }, { "memory", memoryUse }, { "dataRoot", dataRoot }
        } } });
    }
    private static bool IsChatKey(string key) { return key != null && Regex.IsMatch(key, "^(e2ee/)?t/[A-Za-z0-9][A-Za-z0-9._-]{0,120}\\z"); }
    private static string Field(IDictionary<string, object> message, string name)
    {
        object value;
        return message.TryGetValue(name, out value) ? value as string : null;
    }
    private static bool Flag(IDictionary<string, object> message, string name)
    {
        object value;
        return message.TryGetValue(name, out value) && value is bool && (bool)value;
    }
    private async Task<string> Bridge(string action, params object[] arguments)
    {
        // Running a script would wake a paused page.
        if (!ready || warm || web.IsDisposed || web.CoreWebView2 == null) return "missing";
        try {
            string result = await web.CoreWebView2.ExecuteScriptAsync("window.__messengerWindow ? window.__messengerWindow(" +
                json.Serialize(action) + "," + json.Serialize(arguments) + ") : 'missing'");
            return json.Deserialize<object>(result) as string ?? "error";
        }
        catch (InvalidOperationException) { return "missing"; }
        catch (COMException) { return "missing"; }
    }
    private async Task PressKey(string key, int code, int modifiers, string text)
    {
        var down = new Dictionary<string, object> { { "type", text == null ? "rawKeyDown" : "keyDown" }, { "key", key },
            { "code", key.Length == 1 ? "Key" + key.ToUpperInvariant() : key }, { "windowsVirtualKeyCode", code }, { "modifiers", modifiers } };
        if (text != null) { down["text"] = text; down["unmodifiedText"] = text; }
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json.Serialize(down));
        down.Remove("text"); down.Remove("unmodifiedText"); down["type"] = "keyUp";
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", json.Serialize(down));
    }
    private async Task SetPageFocus(bool active)
    {
        if (!ready || warm || web.IsDisposed) return;
        // The page is covered, so tell it that it is in use only while this window really is.
        try { await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", active ? "{\"enabled\":true}" : "{\"enabled\":false}"); }
        catch (InvalidOperationException) { } catch (COMException) { } catch (ArgumentException) { }
    }
    // Returns "ok" or a reason code. Nothing is sent unless the chat, recipient and content all match.
    private Task<string> SendText(string key, string name, string text, params string[] files) { return SendContent(key, name, text, false, files); }
    // reply: the interface shows that this answers a message, so the page must agree.
    private async Task<string> SendContent(string key, string name, string text, bool reply, string[] files)
    {
        text = text ?? "";
        bool hasText = !String.IsNullOrWhiteSpace(text), hasFiles = files.Length > 0;
        if (!IsChatKey(key) || String.IsNullOrWhiteSpace(name) || (!hasText && !hasFiles) || text.Length > 5000 || files.Length > MaxFiles) return "failed";
        await actionGate.WaitAsync();
        bool typed = false, pressed = false;
        filesPlaced = false;
        try {
            if (!ready || official || panelKind != "") return "failed";
            await EndMessageMenu();
            await SetPageFocus(true);
            string code;
            if (hasFiles) {
                code = await StageFiles(key, name, files, reply);
                if (code != "ok") return await ClearAll(key, name, false) ? ErrorCode(code) : "leftover";
            }
            code = await Bridge("begin", key, name, hasFiles, reply);
            if (code != "ok") return await ClearAll(key, name, false) ? ErrorCode(code) : "leftover";
            if (hasText) {
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                typed = true;
                for (int i = 0; i < lines.Length; i++) {
                    if (i > 0) await PressKey("Enter", 13, 8, "\r");
                    if (lines[i].Length > 0)
                        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.insertText", json.Serialize(new Dictionary<string, object> { { "text", lines[i] } }));
                }
                for (int i = 0; i < 10; i++) {
                    await Task.Delay(80);
                    code = await Bridge("verify", key, name, text);
                    if (code != "content") break;
                }
            }
            if (code == "ok" && hasFiles) code = await Bridge("verifyFiles", key, name, hasText);
            if (code != "ok") return await ClearAll(key, name, typed) ? ErrorCode(code) : "leftover";
            pressed = true;
            await PressKey("Enter", 13, 0, "\r");
            for (int i = 0; i < (hasFiles ? 250 : 25); i++) {
                await Task.Delay(120);
                if (await Bridge("cleared", key) != "ok") continue;
                if (!hasFiles) return "ok";
                if (await Bridge("filesSent", key) == "ok") { NoteUpload(files); return "ok"; }
            }
            if (hasFiles) NoteUpload(files);
            return "unconfirmed";
        }
        catch (Exception error) {
            if (!(error is InvalidOperationException || error is ExternalException || error is ArgumentException || error is NullReferenceException)) throw;
            return pressed ? "unconfirmed" : typed || filesPlaced ? "leftover" : "failed";
        }
        finally { actionGate.Release(); }
    }
    // Puts the files into the page's own file field, then waits until it shows them.
    private async Task<string> StageFiles(string key, string name, string[] files, bool reply)
    {
        foreach (string path in files) if (!File.Exists(path)) return "fileMissing";
        string code = await Bridge("prepareFiles", key, name, files.Length, reply);
        if (code != "ok") return code;
        string found = await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            "{\"expression\":\"document.querySelector('[data-messenger-window-files]')\"}");
        var result = json.DeserializeObject(found) as IDictionary<string, object>;
        object value = null;
        if (result != null) result.TryGetValue("result", out value);
        string field = value is IDictionary<string, object> ? Field((IDictionary<string, object>)value, "objectId") : null;
        if (field == null) return "attach";
        filesPlaced = true;
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("DOM.setFileInputFiles",
            json.Serialize(new Dictionary<string, object> { { "files", files }, { "objectId", field } }));
        code = await Bridge("stageFiles", key, name, files.Length);
        if (code != "ok") return code;
        for (int i = 0; i < 100; i++) {
            await Task.Delay(120);
            code = await Bridge("filesReady", key, name);
            if (code != "wait") return code;
        }
        return "attach";
    }
    private async Task<bool> ClearAll(string key, string name, bool typed)
    {
        bool clean = !typed || await ClearTyped(key, name);
        if (!filesPlaced) return clean;
        string code = "wait";
        for (int i = 0; i < MaxFiles * 3 && code == "wait"; i++) {
            code = await Bridge("removeFiles");
            if (code == "wait") await Task.Delay(200);
        }
        return clean && code == "ok";
    }
    // Encrypted files upload after they leave the writing area, so keep the page loaded for a while.
    private void NoteUpload(string[] files)
    {
        long size = 0;
        foreach (string path in files) { try { size += new FileInfo(path).Length; } catch (IOException) { } }
        DateTime now = DateTime.UtcNow;
        uploadUntil = now.AddSeconds(Math.Min(180, 6 + size / 500000.0));
        uploadLimit = now.AddMinutes(10);
    }
    private async Task<bool> StillUploading()
    {
        DateTime now = DateTime.UtcNow;
        return now < uploadUntil || (now < uploadLimit && await Bridge("uploading") == "ok");
    }

    // ---- attachments waiting to be sent ----
    private string OutgoingFolder { get { return Path.GetFullPath(Path.Combine(dataRoot, "Outgoing")) + "\\"; } }
    private void DeleteTemporaryFiles()
    {
        // Pasted pictures only. The page reads them while uploading, so this runs when no page is open.
        try { if (Directory.Exists(OutgoingFolder)) Directory.Delete(OutgoingFolder, true); }
        catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    private void PushFiles(string problem)
    {
        var list = new List<object>();
        foreach (Attachment item in attachments)
            list.Add(new Dictionary<string, object> { { "id", item.Id }, { "key", item.Key }, { "name", item.Name }, { "size", item.Size }, { "preview", item.Preview } });
        Post(new Dictionary<string, object> { { "type", "files" }, { "files", list }, { "problem", problem } });
    }
    private async Task AddFiles(string key, IEnumerable<string> paths)
    {
        if (!IsChatKey(key)) return;
        string problem = null;
        foreach (string path in paths) {
            int count = 0;
            foreach (Attachment item in attachments) if (item.Key == key) count++;
            if (count >= MaxFiles) { problem = "fileCount"; break; }
            try {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0) { problem = "fileMissing"; continue; }
                if (info.Length > MaxFileSize) { problem = "fileSize"; continue; }
                string full = info.FullName;
                attachments.Add(new Attachment { Id = nextAttachment++, Key = key, FilePath = full, Name = info.Name, Size = info.Length, Preview = await Task.Run(() => MakePreview(full, info.Length)) });
            }
            catch (IOException) { problem = "fileMissing"; } catch (UnauthorizedAccessException) { problem = "fileMissing"; }
            catch (ArgumentException) { problem = "fileMissing"; } catch (NotSupportedException) { problem = "fileMissing"; }
        }
        PushFiles(problem);
    }
    private static string MakePreview(string path, long size)
    {
        if (size > 25 * 1024 * 1024 || Array.IndexOf(new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp" }, Path.GetExtension(path).ToLowerInvariant()) < 0) return "";
        try {
            using (var stream = File.OpenRead(path))
            using (var image = Image.FromStream(stream, false, false)) {
                if ((long)image.Width * image.Height > 60000000) return "";
                int edge = Math.Min(image.Width, image.Height);
                using (var small = new Bitmap(112, 112))
                using (var graphics = Graphics.FromImage(small))
                using (var memoryStream = new MemoryStream()) {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(image, new Rectangle(0, 0, 112, 112), (image.Width - edge) / 2, (image.Height - edge) / 2, edge, edge, GraphicsUnit.Pixel);
                    small.Save(memoryStream, ImageFormat.Png);
                    return "data:image/png;base64," + Convert.ToBase64String(memoryStream.ToArray());
                }
            }
        }
        catch (ArgumentException) { return ""; } catch (OutOfMemoryException) { return ""; }
        catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; } catch (ExternalException) { return ""; }
    }
    private async Task AddPasted(string key, string data)
    {
        Match match = Regex.Match(data ?? "", "^data:image/(png|jpeg|gif|webp);base64,");
        if (!IsChatKey(key) || !match.Success) return;
        try {
            string folder = Path.Combine(OutgoingFolder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "image-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "." + match.Groups[1].Value.Replace("jpeg", "jpg"));
            File.WriteAllBytes(path, Convert.FromBase64String(data.Substring(match.Length)));
            await AddFiles(key, new[] { path });
        }
        catch (FormatException) { PushFiles("fileMissing"); } catch (IOException) { PushFiles("fileMissing"); }
        catch (UnauthorizedAccessException) { PushFiles("fileMissing"); }
    }
    private async Task ChooseFiles(string key)
    {
        if (!IsChatKey(key)) return;
        using (var dialog = new OpenFileDialog { Multiselect = true, Title = T("選擇要傳送的檔案", "Choose files to send"),
            Filter = T("所有檔案|*.*|圖片和影片|", "All files|*.*|Photos and videos|") + "*.jpg;*.jpeg;*.png;*.gif;*.webp;*.bmp;*.heic;*.mp4;*.mov;*.webm;*.mkv" })
            if (dialog.ShowDialog(this) == DialogResult.OK) await AddFiles(key, dialog.FileNames);
    }
    private async Task SendCommand(IDictionary<string, object> message, string key, string text)
    {
        object id, value;
        message.TryGetValue("id", out id);
        var chosen = new List<Attachment>();
        var numbers = message.TryGetValue("files", out value) ? value as object[] : null;
        bool known = true;
        foreach (object number in numbers ?? new object[0]) {
            Attachment match = null;
            foreach (Attachment item in attachments) if (number is int && item.Id == (int)number && item.Key == key) match = item;
            if (match == null || chosen.Contains(match)) known = false; else chosen.Add(match);
        }
        string code = known ? await SendContent(key, Field(message, "name"), text, Flag(message, "reply"), chosen.ConvertAll(item => item.FilePath).ToArray()) : "failed";
        if (code == "ok") {
            // Clear these here too: the interface may already be gone if the window was hidden.
            if (!Flag(message, "quick")) drafts.Remove(key);
            foreach (Attachment item in chosen) attachments.Remove(item);
            PushFiles(null);
        }
        Post(new Dictionary<string, object> { { "type", "sent" }, { "id", id }, { "code", code } });
    }

    // ---- downloads, pictures, permissions and extra windows ----
    private static bool IsMedia(string address)
    {
        Uri uri;
        return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == "https" && Regex.IsMatch(uri.Host, "(^|\\.)(fbcdn\\.net|facebook\\.com|fbsbx\\.com)\\z", RegexOptions.IgnoreCase);
    }
    private void WatchDownloads(CoreWebView2 core)
    {
        core.DownloadStarting += delegate(object sender, CoreWebView2DownloadStartingEventArgs e) {
            // The browser's own download bar could be hidden behind our interface, so report it there.
            e.Handled = true;
            if (testing) e.ResultFilePath = Path.Combine(Path.GetFullPath(Path.Combine(dataRoot, "..")), "test-download.bin");
            int id = nextDownload++;
            string path = e.ResultFilePath;
            var operation = e.DownloadOperation;
            downloads[id] = path;
            Action<string> tell = state => Post(new Dictionary<string, object> { { "type", "download" }, { "id", id }, { "name", Path.GetFileName(path) }, { "state", state } });
            tell("started");
            operation.StateChanged += delegate {
                if (operation.State == CoreWebView2DownloadState.Completed) tell("done");
                else if (operation.State == CoreWebView2DownloadState.Interrupted) tell("failed");
            };
        };
    }
    private async Task SaveImage(string source)
    {
        byte[] bytes; string type;
        Match inline = Regex.Match(source ?? "", "^data:(image/(png|jpeg|webp));base64,");
        try {
            if (inline.Success) { bytes = Convert.FromBase64String(source.Substring(inline.Length)); type = inline.Groups[1].Value; }
            else {
                if (!IsMedia(source) || testing) return;
                var request = WebRequest.CreateHttp(source);
                request.AllowAutoRedirect = false;
                using (var response = await request.GetResponseAsync())
                using (var stream = response.GetResponseStream())
                using (var buffer = new MemoryStream()) {
                    type = (response.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
                    if (!type.StartsWith("image/", StringComparison.Ordinal) || response.ContentLength > MaxFileSize) throw new InvalidDataException();
                    await stream.CopyToAsync(buffer);
                    bytes = buffer.ToArray();
                }
            }
            string extension = type == "image/png" ? "png" : type == "image/webp" ? "webp" : type == "image/gif" ? "gif" : "jpg";
            using (var dialog = new SaveFileDialog { FileName = "messenger-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "." + extension,
                DefaultExt = extension, Filter = extension.ToUpperInvariant() + "|*." + extension + "|" + T("所有檔案", "All files") + "|*.*" }) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                File.WriteAllBytes(dialog.FileName, bytes);
                Post("{\"type\":\"notice\",\"text\":\"imageSaved\"}");
            }
        }
        catch (Exception error) {
            if (!(error is WebException || error is IOException || error is FormatException || error is UnauthorizedAccessException || error is InvalidDataException)) throw;
            Post("{\"type\":\"notice\",\"text\":\"imageFailed\"}");
        }
    }
    private void WatchPermissions(CoreWebView2 core, Form owner)
    {
        core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e) {
            if (e.PermissionKind != CoreWebView2PermissionKind.Microphone && e.PermissionKind != CoreWebView2PermissionKind.Camera) return;
            if (testing || !IsInternal(e.Uri)) { e.State = CoreWebView2PermissionState.Deny; return; }
            // The browser's prompt could be out of view next to a panel, so ask in a normal window.
            bool microphone = e.PermissionKind == CoreWebView2PermissionKind.Microphone;
            var deferral = e.GetDeferral();
            BeginInvoke(new Action(delegate {
                try {
                    if (quitting || IsDisposed || owner.IsDisposed) return;
                    string question = microphone ? T("要允許 Facebook 使用麥克風嗎？", "Allow Facebook to use your microphone?") : T("要允許 Facebook 使用攝影機嗎？", "Allow Facebook to use your camera?");
                    bool allow = MessageBox.Show(owner, question + T("\n\n只用於你啟動的通話或錄音。", "\n\nUsed for calls or recordings you start."), "Messenger Window",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    e.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                    e.SavesInProfile = false;
                }
                catch (InvalidOperationException) { } catch (COMException) { }
                finally { try { deferral.Complete(); } catch (InvalidOperationException) { } catch (COMException) { } }
            }));
        };
    }
    private void OpenPage(CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        var env = environment;
        BeginInvoke(new Action(async delegate {
            PageWindow page = null;
            try {
                if (quitting || IsDisposed || env == null || env != environment || pages.Count >= 4) return;
                page = new PageWindow(Icon, dark);
                var window = page;
                pages.Add(window);
                window.FormClosed += delegate {
                    pages.Remove(window);
                    Later(async delegate { window.Dispose(); await SyncBrowser(); });
                };
                window.Show();
                await window.View.EnsureCoreWebView2Async(env);
                if (window.IsDisposed || quitting) return;
                var core = window.View.CoreWebView2;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.AreDevToolsEnabled = testing;
                core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs start) {
                    if (IsInternal(start.Uri) || start.Uri == "about:blank") return;
                    start.Cancel = true;
                    OpenExternal(start.Uri);
                };
                core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs next) {
                    next.Handled = true;
                    if (IsInternal(next.Uri)) core.Navigate(next.Uri); else OpenExternal(next.Uri);
                };
                core.WindowCloseRequested += delegate { Later(async delegate { if (!window.IsDisposed) window.Close(); await Task.FromResult(true); }); };
                core.DocumentTitleChanged += delegate { if (!String.IsNullOrWhiteSpace(core.DocumentTitle)) window.Text = core.DocumentTitle; };
                WatchPermissions(core, window);
                WatchDownloads(core);
                e.NewWindow = core;
            }
            catch (Exception error) {
                if (!(error is InvalidOperationException || error is ExternalException)) throw;
                if (page != null && !page.IsDisposed) page.Close();
            }
            finally { try { deferral.Complete(); } catch (InvalidOperationException) { } catch (COMException) { } }
        }));
    }
    private static string ErrorCode(string code) { return code == "missing" || code == "error" ? "failed" : code; }
    private async Task<bool> ClearTyped(string key, string name)
    {
        // Only touch the message box if it is still the one we typed into.
        if (await Bridge("owns", key, name) != "ok") return false;
        await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"rawKeyDown\",\"key\":\"a\",\"code\":\"KeyA\",\"windowsVirtualKeyCode\":65,\"modifiers\":2,\"commands\":[\"selectAll\"]}");
        await PressKey("Backspace", 8, 0, null);
        await Task.Delay(120);
        return await Bridge("cleared", key) == "ok";
    }
    private async Task OpenChat(string key)
    {
        if (!IsChatKey(key)) return;
        await actionGate.WaitAsync();
        try {
            // Used if the page is still starting, so its first load already goes to this chat.
            lastChatUrl = Home + key + "/";
            if (!ready) return;
            await EndMessageMenu();
            string code = await Bridge("open", key);
            if (code == "missing" && ready) web.CoreWebView2.Navigate(Home + key + "/");
            else if (code != "ok") Post(new Dictionary<string, object> { { "type", "openFailed" }, { "key", key } });
        } finally { actionGate.Release(); }
    }
    private static int Number(IDictionary<string, object> message, string name)
    {
        object value;
        return message.TryGetValue(name, out value) && value is int ? (int)value : 0;
    }
    private async Task HandleCommand(IDictionary<string, object> message, List<string> dropped)
    {
        if (await HandleMessageAction(message)) return;
        string key = Field(message, "key"), text = Field(message, "text");
        switch (Field(message, "cmd")) {
            case "ready":
                Phase("interface");
                uiReady = true;
                splash.English = english;
                // In case the interface never says it has painted.
                Later(async delegate { await Task.Delay(1500); HideSplash(); });
                Post(new Dictionary<string, object> { { "type", "drafts" }, { "drafts", drafts } });
                PushFiles(null);
                PushState();
                await PushSaved();
                UpdateMemory();
                await Bridge("resync");
                break;
            case "rail":
                int width = Number(message, "width"), percent = Number(message, "scale");
                if (width < 40 || width > 400 || percent < 50 || percent > 800) break;
                if (railWidth != width || pageScale != percent / 100.0) { railWidth = width; pageScale = percent / 100.0; LayoutViews(); }
                break;
            case "panel":
                await OpenPanel(Field(message, "kind"), Field(message, "id"),
                    new Rectangle(Number(message, "x"), Number(message, "y"), Number(message, "width"), Number(message, "height")));
                break;
            case "tool":
                await OpenTool(Field(message, "tool"), key, Field(message, "name"),
                    new Rectangle(Number(message, "x"), Number(message, "y"), Number(message, "width"), Number(message, "height")));
                break;
            case "holdStart":
                EndHold(false);   // Only one at a time.
                var ended = holdEnd = new TaskCompletionSource<bool>();
                int hold = holdNumber = Number(message, "id");
                string held = await HoldEmoji(hold, key, Field(message, "name"), Flag(message, "reply"), ended.Task);
                if (holdEnd == ended) holdEnd = null;
                Post(new Dictionary<string, object> { { "type", "held" }, { "id", hold }, { "code", held } });
                break;
            case "holdEnd": if (Number(message, "id") == holdNumber) EndHold(Flag(message, "send")); break;
            case "anchor":
                if (panelKind == "") break;
                panelAnchor = new Rectangle(Number(message, "x"), Number(message, "y"), Number(message, "width"), Number(message, "height"));
                LayoutViews();
                break;
            case "cancelReply":
                if (await Bridge("cancelReply") != "ok") Post("{\"type\":\"replyStuck\"}");
                break;
            case "closePanel": await ClosePanel(false, false, null, Flag(message, "keep")); break;
            case "attach": await ChooseFiles(key); break;
            case "dropFiles": if (dropped.Count == 0) PushFiles("fileMissing"); else await AddFiles(key, dropped); break;
            case "pasteImage": await AddPasted(key, Field(message, "data")); break;
            case "detach":
                int removed = Number(message, "id");
                attachments.RemoveAll(item => item.Id == removed);
                PushFiles(null);
                break;
            case "full": await Bridge("full", Field(message, "id") ?? ""); break;
            case "saveImage": await SaveImage(Field(message, "source")); break;
            case "download":
                if (await Bridge("download", Field(message, "id") ?? "") != "ok") Post("{\"type\":\"notice\",\"text\":\"downloadFailed\"}");
                break;
            case "showDownload":
                string saved;
                if (downloads.TryGetValue(Number(message, "id"), out saved) && File.Exists(saved)) Process.Start("explorer.exe", "/select,\"" + saved + "\"");
                break;
            case "official":
                // Let a send finish first, so nothing typed on the official page can join it.
                await actionGate.WaitAsync();
                try { await EndMessageMenu(); autoOfficial = false; await SetOfficial(Flag(message, "value")); }
                finally { actionGate.Release(); }
                break;
            case "overlay": overlay = official && Flag(message, "value"); ArrangeViews(); break;
            case "open": await OpenChat(key); break;
            case "more": await Bridge("more"); break;
            case "older": if (IsChatKey(key)) await Bridge("older", key); break;
            case "send":
                await SendCommand(message, key, text);
                break;
            case "draft":
                // Kept in memory only, never written to disk.
                if (!IsChatKey(key)) break;
                if (String.IsNullOrEmpty(text)) drafts.Remove(key);
                else if (text.Length <= 5000 && (drafts.ContainsKey(key) || drafts.Count < 100)) drafts[key] = text;
                break;
            case "link": if (Field(message, "url") != null) OpenExternal(Field(message, "url")); break;
            case "copy": if (!String.IsNullOrEmpty(text)) { try { Clipboard.SetText(text); } catch (ExternalException) { } } break;
            case "diagnose":
                string report = await Bridge("diagnose");
                Post(new Dictionary<string, object> { { "type", "diagnostics" }, { "text", report == "missing" || report == "error" ? "" :
                    report + "\nstart: saved chats after " + shownAfter + " ms, up to date after " + liveAfter + " ms\nphases: " + AllPhases() +
                    "\nafter hiding: " + (warmMinutes == 0 ? "freed at once" : warmMinutes < 0 ? "kept until exit" : "kept " + warmMinutes + " min") + (pauseResult == "" ? "" : ", last pause " + pauseResult) +
                    "\nat sign-in: " + (bootOn ? "prepare" : "off") + (bootStart ? ", this start " + bootResult : "") } });
                break;
            case "shown": Phase("saved"); if (shownAfter == 0 && opening != null) shownAfter = opening.ElapsedMilliseconds; break;
            case "quick": await SetQuickOpen(!quickOpen); break;
            case "warm": CycleWarm(); break;
            case "boot": ToggleBoot(); break;
            case "painted": HideSplash(); break;
            case "mute": SetMuted(!muted); break;
            case "theme": await SetDark(!dark); break;
            case "pin": SetPinned(!pinned); break;
            case "language": ToggleLanguage(); break;
            case "home": await ReloadPage(true); break;
            case "reload": await ReloadPage(false); break;
            case "reconnect": await SyncBrowser(); break;
            case "hide": await HideToTray(); break;
            case "exit": ExitApp(); break;
        }
    }
    private async Task ReloadPage(bool home)
    {
        if (!ready) { await SyncBrowser(); return; }
        EndHold(false);
        await actionGate.WaitAsync();
        try { await ReloadNow(home); }
        finally { actionGate.Release(); }
    }
    // The caller holds actionGate.
    private async Task ReloadNow(bool home)
    {
        if (!ready || web.IsDisposed) return;
        menuActive = false;   // Its page is about to go away.
        await ClosePanel(false, true);
        Post("{\"type\":\"reset\"}");
        await PushSaved();
        if (!ready || web.IsDisposed) return;
        if (!home && IsInternal(web.CoreWebView2.Source)) web.Reload(); else web.CoreWebView2.Navigate(Home);
    }
    // WebView2 must not be changed or disposed inside its own event, so handle messages afterwards.
    private void Later(Func<Task> work)
    {
        if (quitting || IsDisposed || !IsHandleCreated) return;
        BeginInvoke(new Action(async delegate {
            if (quitting || IsDisposed) return;
            try { await work(); }
            catch (Exception error) {
                if (!(error is InvalidOperationException || error is ExternalException)) throw;
                if (!quitting && !IsDisposed) SetStatus("error", "操作沒有完成，請重新載入聊天頁。", "That did not finish. Reload the chat page.");
            }
        }));
    }
    private async Task InitializeInterface(CoreWebView2Environment env)
    {
        await ui.EnsureCoreWebView2Async(env);
        Phase("views");
        if (quitting || IsDisposed) return;
        var view = ui;
        var core = ui.CoreWebView2;
        core.Settings.AreDevToolsEnabled = testing;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        bool loaded = false;
        core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) { if (loaded) e.Cancel = true; loaded = true; };
        core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
        core.ContextMenuRequested += delegate(object sender, CoreWebView2ContextMenuRequestedEventArgs e) {
            for (int i = e.MenuItems.Count - 1; i >= 0; i--)
                if (Array.IndexOf(new[] { "undo", "redo", "cut", "copy", "paste", "selectAll", "emoji" }, e.MenuItems[i].Name) < 0) e.MenuItems.RemoveAt(i);
        };
        core.WebMessageReceived += delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
            IDictionary<string, object> message;
            try { message = json.DeserializeObject(e.WebMessageAsJson) as IDictionary<string, object>; }
            catch (ArgumentException) { return; } catch (InvalidOperationException) { return; }
            if (message == null) return;
            // Dropped files carry their real path only here. The interface never sees or supplies one.
            var dropped = new List<string>();
            if (e.AdditionalObjects != null) foreach (object item in e.AdditionalObjects) {
                var droppedFile = item as CoreWebView2File;
                if (droppedFile != null && !String.IsNullOrEmpty(droppedFile.Path)) dropped.Add(droppedFile.Path);
            }
            Later(async delegate { if (view == ui) await HandleCommand(message, dropped); });
        };
        core.ProcessFailed += delegate(object sender, CoreWebView2ProcessFailedEventArgs e) {
            if (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
            Later(async delegate {
                if (view != ui || ui.IsDisposed) return;
                uiReady = false; loaded = false;
                LoadInterface();
                await Task.FromResult(true);
            });
        };
        LoadInterface();
    }
    private void LoadInterface() { ui.CoreWebView2.NavigateToString(uiScript.Replace("__NONCE__", Guid.NewGuid().ToString("N"))
        .Replace("<html lang=\"zh-Hant\" data-theme=\"light\">", "<html lang=\"" + (english ? "en" : "zh-Hant") + "\" data-theme=\"" + (dark ? "dark" : "light") + "\">")); }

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
            if ((wantedVisible || preparing) && !ready) await Initialize();
            // Recheck after asynchronous creation: the user may have hidden the window meanwhile.
            if (!wantedVisible && !preparing && (ready || environment != null)) {
                if (pages.Count > 0) SetStatus(statusKind, "通話或其他視窗關閉後才會釋放記憶體", "Memory is freed after calls and other windows close");
                else if (await StillUploading()) {
                    SetStatus(statusKind, "附件上傳完成後才會釋放記憶體", "Memory is freed after attachments finish uploading");
                    releaseTimer.Start();
                }
                else if (ready && DateTime.UtcNow < warmUntil) await PauseBrowser();
                else await ReleaseBrowser();
            }
        } finally { browserGate.Release(); }
    }

    private async Task Initialize()
    {
        try
        {
            Directory.CreateDirectory(dataRoot);
            opening = Stopwatch.StartNew();
            shownAfter = liveAfter = 0;
            storeSaved = DateTime.MinValue;
            storeTask = LoadStore();
            SetStatus("busy", "正在連線…", "Connecting…");
            if (web.IsDisposed) { web = new WebView2(); stage.Controls.Add(web); }
            if (ui.IsDisposed) { ui = new WebView2(); content.Controls.Add(ui); }
            splash.English = english;
            splash.Visible = true;
            ApplyShellTheme();
            ArrangeViews();
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(dataRoot, "Profile"));
            Phase("browser");
            if (quitting || IsDisposed) return;
            environment = env;
            // Start the page at the same time, but show our interface without waiting for it.
            Task pageReady = web.EnsureCoreWebView2Async(env);
            await InitializeInterface(env);
            await pageReady;
            Phase("page view");
            if (quitting || IsDisposed) return;
            var core = web.CoreWebView2;
            Task theme = ApplyWebTheme();
            core.IsMuted = muted;
            core.Settings.AreDevToolsEnabled = testing || probe;
            core.Settings.IsStatusBarEnabled = false;
            // Password saving is left to the user's official login session; the app never reads credentials.
            core.Settings.IsPasswordAutosaveEnabled = false;
            if (testing) ServeFixture(core);
            if (testing) await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "if(navigator.mediaDevices)navigator.mediaDevices.getUserMedia=async()=>new AudioContext().createMediaStreamDestination().stream");
            Task bridgeAdded = core.AddScriptToExecuteOnDocumentCreatedAsync(bridgeScript);
            await theme; await bridgeAdded;
            if (quitting || IsDisposed) return;
            core.WebMessageReceived += delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e) {
                if (!IsInternal(e.Source)) return;
                string raw = e.WebMessageAsJson;
                IDictionary<string, object> message;
                try { message = json.DeserializeObject(raw) as IDictionary<string, object>; }
                catch (ArgumentException) { return; } catch (InvalidOperationException) { return; }
                if (message == null) return;
                string type = Field(message, "type"), page = Field(message, "page");
                if (type == "snapshot") Phase("data");
                if (type == "snapshot" && Flag(message, "verified")) Phase("live");
                if (liveAfter == 0 && type == "snapshot" && Flag(message, "verified")) liveAfter = Math.Max(1, opening.ElapsedMilliseconds);
                if (quickOpen && type == "media") store.AddImage(Field(message, "ref"), Field(message, "data"));
                else if (quickOpen && type == "snapshot") store.Keep(message);
                // The wrapper keeps page data separate from commands the window sends to the interface.
                if (type == "snapshot" || type == "media") Post("{\"type\":\"page\",\"data\":" + raw + "}");
                if (type == "panel") Later(async delegate { if (ready) await UpdatePanel(message); });
                if ((type == "snapshot" || type == "page") && page != null) Later(async delegate { if (ready) await FollowPage(page); });
            };
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e) {
                if (testing || IsInternal(e.Uri)) {
                    navigation = e.NavigationId;
                    EndHold(false);
                    if (panelKind != "") Later(async delegate { await ClosePanel(false, true); });   // The old page is gone.
                    SetStatus("busy", "正在載入聊天頁…", "Loading the chat page…");
                    return;
                }
                e.Cancel = true;
                OpenExternal(e.Uri);
            };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) {
                // Chats stay in this window. Calls and other Facebook pages get their own.
                e.Handled = true;
                if (e.Uri.StartsWith(Home, StringComparison.OrdinalIgnoreCase)) core.Navigate(e.Uri);
                else if (IsInternal(e.Uri) || (e.Uri == "about:blank" && (e.IsUserInitiated || testing))) OpenPage(e, e.GetDeferral());
                else if (e.Uri != "about:blank") OpenExternal(e.Uri);
            };
            WatchDownloads(core);
            WatchPermissions(core, this);
            core.DocumentTitleChanged += delegate { if (!warm) ShowTitle(); };
            core.ProcessFailed += delegate { SetStatus("error", "網頁程序中斷，請重新載入聊天頁。", "The page process stopped. Reload the chat page."); };
            core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e) {
                // Ignore links handed to the default browser and loads replaced by a newer one.
                if (e.NavigationId != navigation) return;
                if (e.IsSuccess) Phase("loaded");
                if (e.IsSuccess) SetStatus("ok", "已連線", "Connected");
                else SetStatus("error", "載入失敗：" + e.WebErrorStatus + "，請檢查網路後重新載入。", "Load failed: " + e.WebErrorStatus + ". Check your connection and reload.");
            };
            ready = true;
            pageKind = "";
            await SetPageFocus(Form.ActiveForm == this);
            if (quitting || IsDisposed || !ready) return;
            SetLowMemory(!Visible || Form.ActiveForm != this);
            await storeTask;
            if (quitting || IsDisposed || !ready) return;
            if (lastChatUrl == Home && quickOpen && IsChatKey(store.Active)) lastChatUrl = Home + store.Active + "/";
            if (!probe && (wantedVisible || preparing) && (!testing || lastChatUrl != Home)) { Phase("navigate"); core.Navigate(lastChatUrl); }
        }
        catch (Exception error)
        {
            if (quitting || IsDisposed) return;
            ready = false; uiReady = false;
            DisposeViews();
            environment = null;
            splash.Visible = false;
            SetStatus("error", "無法啟動聊天。請確認已安裝 Microsoft Edge WebView2 Runtime。\n\n" + error.Message + "\n",
                "Could not start chat. Make sure Microsoft Edge WebView2 Runtime is installed.\n\n" + error.Message + "\n");
            fallbackRetry.Visible = true;
            fallback.BringToFront();
            if (testing || probe) FinishTest("FAIL: " + error.ToString());
        }
    }
    private void DisposeViews()
    {
        panelKind = ""; panelBoxes.Clear(); menuActive = false;
        // Dispose directly; it also removes each view from its parent. Calling Controls.Remove first
        // moves the view to a hidden window, and the next start then takes two seconds longer.
        if (!web.IsDisposed) web.Dispose();
        if (!ui.IsDisposed) ui.Dispose();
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
            File.WriteAllText(Path.Combine(dataRoot, "theme.txt"), dark ? "dark" : "light");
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
        Color canvas = Palette.Canvas(dark), ink = Palette.Ink(dark);
        BackColor = canvas; ForeColor = ink;
        content.BackColor = canvas; fallback.BackColor = canvas; fallbackText.ForeColor = ink;
        fallbackRetry.BackColor = Palette.Surface(dark); fallbackRetry.ForeColor = ink;
        fallbackRetry.FlatAppearance.BorderColor = Palette.Line(dark);
        if (tray.ContextMenuStrip != null) tray.ContextMenuStrip.Renderer = new MenuRenderer(dark);
        splash.Dark = dark; splash.Invalidate();
        if (!ui.IsDisposed) ui.DefaultBackgroundColor = canvas;
        if (!web.IsDisposed) web.DefaultBackgroundColor = dark ? Color.FromArgb(24, 25, 26) : Color.White;
        try {
            int value = dark ? 1 : 0;
            if (DwmSetWindowAttribute(Handle, 20, ref value, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref value, 4);
            // Windows 11: match the title bar. High contrast keeps its own colors.
            bool plain = SystemInformation.HighContrast;
            int caption = plain ? -1 : ColorTranslator.ToWin32(canvas), captionText = plain ? -1 : ColorTranslator.ToWin32(ink);
            int border = plain ? -1 : ColorTranslator.ToWin32(Palette.Line(dark));
            DwmSetWindowAttribute(Handle, 35, ref caption, 4);
            DwmSetWindowAttribute(Handle, 36, ref captionText, 4);
            DwmSetWindowAttribute(Handle, 34, ref border, 4);
        }
        catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        Invalidate(true);
    }
    private async Task ApplyWebTheme()
    {
        await themeGate.WaitAsync();
        try {
            if (quitting || web.IsDisposed || web.CoreWebView2 == null) return;
            var core = web.CoreWebView2;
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
        var level = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        try {
            web.CoreWebView2.MemoryUsageTargetLevel = level;
            if (!ui.IsDisposed && ui.CoreWebView2 != null) ui.CoreWebView2.MemoryUsageTargetLevel = level;
        }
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
    private long[] ReadMemory()
    {
        long working = 0, committed = 0;
        var ids = BrowserPids(); ids.Add(Process.GetCurrentProcess().Id);
        foreach (int id in ids) {
            try { using (var p = Process.GetProcessById(id)) { working += p.WorkingSet64; committed += p.PrivateMemorySize64; } }
            catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }
        return new[] { working / 1048576, committed / 1048576, (long)ids.Count };
    }
    private void UpdateMemory() { memoryUse = ReadMemory(); PushState(); }
    private string MeasureMemory()
    {
        long[] use = ReadMemory();
        return String.Format("WS sum {0} MB / Private {1} MB ({2} processes)", use[0], use[1], use[2]);
    }
    // Keeps the page and our interface, but stops the page from running until the window opens again.
    private async Task PauseBrowser()
    {
        // A send that has started must finish before its page is paused.
        await actionGate.WaitAsync();
        try {
            if (!ready || wantedVisible || warm || web.IsDisposed) return;
            await SaveStore();
            warm = true;
            SetLowMemory(true);
            // WinForms does not tell the view when the window hides, and only an invisible page can pause.
            SetPageVisible(false);
            try { pauseResult = await web.CoreWebView2.TrySuspendAsync() ? "paused" : "refused"; }
            catch (InvalidOperationException error) { pauseResult = "failed: " + error.Message; }
            catch (COMException error) { pauseResult = "failed: " + error.Message; }
            // Opened again while pausing.
            if (wantedVisible) { ResumePage(); return; }
            warmTimer.Stop();
            if (warmUntil != DateTime.MaxValue) {
                warmTimer.Interval = (int)Math.Max(1000, Math.Min(Int32.MaxValue, (warmUntil - DateTime.UtcNow).TotalMilliseconds));
                warmTimer.Start();
            }
            Text = T("已暫停 · Messenger Window", "Paused · Messenger Window");
            tray.Text = T("Messenger 已暫停：雙擊立即開啟，背景不收訊", "Messenger paused: double-click to open at once; no background sync");
            if (!IsDisposed) UpdateMemory();
        } catch (ObjectDisposedException) { }
        finally { actionGate.Release(); }
    }
    // The view's controller is private in the WebView2 control that ships with this program. Without it the page stays loaded but running.
    private static readonly System.Reflection.FieldInfo controllerField = typeof(WebView2).GetField("_coreWebView2Controller", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    private bool SetPageVisible(bool visible)
    {
        var controller = controllerField == null || web.IsDisposed ? null : controllerField.GetValue(web) as CoreWebView2Controller;
        if (controller == null) return false;
        try { controller.IsVisible = visible; return true; }
        catch (InvalidOperationException) { return false; } catch (COMException) { return false; }
    }
    private void ResumePage()
    {
        warm = false;
        warmTimer.Stop();
        if (!ready || web.IsDisposed || web.CoreWebView2 == null) return;
        SetPageVisible(true);
        try { if (web.CoreWebView2.IsSuspended) web.CoreWebView2.Resume(); }
        catch (InvalidOperationException) { } catch (COMException) { }
        ShowTitle();
    }

    private async Task ReleaseBrowser()
    {
        // A send that has started must finish before its page is unloaded.
        await actionGate.WaitAsync();
        try {
            warm = false; warmTimer.Stop();
            if (ready) {
                Uri current;
                string source = web.CoreWebView2.Source;
                if (IsInternal(source) && Uri.TryCreate(source, UriKind.Absolute, out current) &&
                    (current.AbsolutePath == "/messages" || current.AbsolutePath.StartsWith("/messages/", StringComparison.OrdinalIgnoreCase))) lastChatUrl = source;
            }
            await SaveStore();
            ready = false; uiReady = false;
            official = false; autoOfficial = false; overlay = false;
            var ids = BrowserPids();
            DisposeViews();
            environment = null;
            store.Reset();   // The copy on disk is enough while hidden.
            fallbackRetry.Visible = false;
            Text = T("待命 · Messenger Window", "Standby · Messenger Window");
            SetStatus("busy", "待命：登入保留、不連線 · 叫出視窗自動同步", "Standby: signed-in data kept, offline · Open the window to sync");
            tray.Text = T("Messenger 待命：雙擊連線，背景不收訊", "Messenger standby: double-click to connect; no background sync");
            // Wait only for this profile's processes. Never kill other WebView2 clients.
            await Task.Run(delegate {
                foreach (int id in ids) {
                    try { using (var p = Process.GetProcessById(id)) { p.WaitForExit(1500); } }
                    catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                }
            });
            uploadUntil = uploadLimit = DateTime.MinValue;
            attachments.RemoveAll(item => item.FilePath.StartsWith(OutgoingFolder, StringComparison.OrdinalIgnoreCase) && !File.Exists(item.FilePath));
            if (attachments.Find(item => item.FilePath.StartsWith(OutgoingFolder, StringComparison.OrdinalIgnoreCase)) == null) DeleteTemporaryFiles();
            if (!IsDisposed) UpdateMemory();
        } catch (ObjectDisposedException) { }
        finally { actionGate.Release(); }
    }

    // Tests never reach the network: every request gets the local fixture or an empty 404.
    private void ServeFixture(CoreWebView2 core)
    {
        string page = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tests", "messages-fixture.html"), Encoding.UTF8);
        var env = environment;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
            bool chat = e.Request.Uri.StartsWith(Home, StringComparison.Ordinal), login = e.Request.Uri == "https://www.facebook.com/login/";
            string body = chat ? page : login ? "<!doctype html><title>Sign in</title><input type='password'>" : "";
            Action answer = () => e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)),
                chat || login ? 200 : 404, chat || login ? "OK" : "Not Found", "Content-Type: text/html; charset=utf-8");
            if (!chat || fixtureDelay == 0) { answer(); return; }
            var deferral = e.GetDeferral();   // A slow Facebook.
            int wait = fixtureDelay;
            BeginInvoke(new Action(async delegate {
                await Task.Delay(wait);
                try { answer(); deferral.Complete(); } catch (Exception) { }
            }));
        };
    }
    private async Task WaitFor(WebView2 view, string script, string what)
    {
        string last = "";
        for (int i = 0; i < 100; i++) {
            if (!view.IsDisposed && view.CoreWebView2 != null) {
                last = await view.CoreWebView2.ExecuteScriptAsync("(function(){try{return !!(" + script + ")}catch(e){return String(e)}})()");
                if (last == "true") return;
            }
            await Task.Delay(100);
        }
        string details = "";
        if (!ui.IsDisposed && ui.CoreWebView2 != null)
            details = " panel=" + panelKind + "/" + panelBoxes.Count + " ui=" + await ui.CoreWebView2.ExecuteScriptAsync("JSON.stringify({ panel: panel && panel.kind, frame: $('frame').hidden, scrim: $('scrim').hidden, toast: $('toast').hidden ? '' : $('toast').textContent, send: canSend(), flow: flow && [flow.stage, flow.code, flow.items] })") +
                " " + Regex.Match(await Bridge("diagnose"), "message menu: [^;]*").Value + "; " + Regex.Match(await Bridge("diagnose"), "tools: [^\\n]*").Value;
        throw new Exception("timeout: " + what + " (" + last + ")" + details + " snapshot=" +
            (ui.IsDisposed ? "" : await ui.CoreWebView2.ExecuteScriptAsync("JSON.stringify(snap).slice(0, 3000)")));
    }
    private async Task CaptureUi(string filename)
    {
        await Task.Delay(400);
        using (var capture = File.Create(Path.Combine(dataRoot, "..", filename)))
            await ui.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, capture);
    }
    private async Task<string> TrySend(string text)
    {
        return await SendText(await Value(ui, "snap.active"), await Value(ui, "threadOf(snap.active).name"), text);
    }
    private async Task<string> Value(WebView2 view, string script)
    {
        return json.Deserialize<object>(await view.CoreWebView2.ExecuteScriptAsync(script)) as string;
    }
    private async Task Expect(string script, string what)
    {
        string result = await web.CoreWebView2.ExecuteScriptAsync(script);
        if (result != "true") throw new Exception(what + ": " + result);
    }
    private async Task TestInterface()
    {
        await WaitFor(ui, "snap && snap.page === 'messages' && snap.threads.length === 8 && snap.verified && document.querySelectorAll('.thread').length === 8", "conversation list");
        await WaitFor(ui, "snap.active === 't/1001' && threadOf('t/1001').name === '王小明' && threadOf('t/1001').snippet === '好，那就約三點見' && threadOf('t/1001').time === '5分鐘'", "conversation details");
        await WaitFor(ui, "snap.threads.filter(x => x.unread).map(x => x.key).join() === 'e2ee/t/2002,t/1003' && $('badge').textContent === '2'", "unread state");
        await WaitFor(ui, "snap.messages.map(m => m.kind + '/' + m.side).join() === 'date/center,text/in,text/in,text/out,text/in,image/in,text/out,other/in,text/in,text/out'", "message kinds and sides");
        await WaitFor(ui, "snap.messages.every(m => !m.quote)", "labels are not quotes");
        await WaitFor(ui, "snap.messages.filter(m => m.seen).map(m => m.text + '/' + m.seen).join() === '👍/王小明' && [...document.querySelectorAll('.seen')].map(x => x.textContent).join() === '已讀 下午2:05'", "read receipt");
        await WaitFor(ui, "snap.messages[4].reaction === '❤' && document.querySelector('.bubble a').textContent === 'https://example.com/slides?page=2'", "reaction and link");
        await WaitFor(ui, "document.querySelector('.picture').naturalWidth > 100 && document.querySelector('.thread .avatar img').naturalWidth > 0", "blob picture and avatar");
        await CaptureUi("ui-light.png");

        // While the address is new but the pane is old, the old chat's messages must not appear.
        await ui.CoreWebView2.ExecuteScriptAsync("window.leaks = 0; new MutationObserver(() => { if (activeKey() === 'e2ee/t/2002' && $('messages').textContent.includes('討論一下簡報')) window.leaks++; }).observe(document.body, { childList: true, subtree: true }); openThread('e2ee/t/2002')");
        if (await SendText("e2ee/t/2002", "週末爬山團", "太早送出") == "ok") throw new Exception("sent before the chat had loaded");
        await WaitFor(ui, "snap.active === 'e2ee/t/2002' && snap.verified && snap.messages.filter(m => m.side === 'in').map(m => m.sender).join() === '志豪,佳穎,佳穎,佳穎' && document.querySelectorAll('.sender').length === 3", "group chat");
        if (await ui.CoreWebView2.ExecuteScriptAsync("window.leaks") != "0") throw new Exception("messages shown under the wrong chat");
        await Expect("fixture.sent.length === 0", "early send");

        // Send through the real composer, including line breaks, emoji and quotes.
        string text = "第一行 \"quote\" 😀\n第二行 <b>&amp;</b>";
        await ui.CoreWebView2.ExecuteScriptAsync("$('input').value = " + json.Serialize(text) + "; $('input').dispatchEvent(new Event('input')); $('input').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', isComposing: true })); window.composingSent = !!sending");
        if (await ui.CoreWebView2.ExecuteScriptAsync("window.composingSent") != "false") throw new Exception("IME Enter must not send");
        await ui.CoreWebView2.ExecuteScriptAsync("$('composer').requestSubmit()");
        await WaitFor(ui, "!sending && $('input').value === '' && snap.messages[snap.messages.length - 1].text === " + json.Serialize(text), "sent message shown");
        await Expect("fixture.sent.length === 1 && fixture.sent[0].key === 'e2ee/t/2002' && fixture.sent[0].title === '週末爬山團' && fixture.sent[0].text === " + json.Serialize(text), "sent once to the right chat");

        // Every mismatch must refuse to send.
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[role=textbox]').textContent = '官方草稿'");
        if (await TrySend("不可混入草稿") != "draft") throw new Exception("existing official draft");
        await Expect("document.querySelector('[role=textbox]').textContent === '官方草稿'", "official draft kept");
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[role=textbox]').textContent = ''; fixture.wrongTitle = '別人'; document.getElementById('title').textContent = '別人'");
        if (await TrySend("對象錯誤") != "recipient") throw new Exception("recipient mismatch");
        await WaitFor(ui, "!snap.verified && $('send').disabled && $('check').classList.contains('warn')", "unverified warning");
        await CaptureUi("ui-unverified.png");
        await web.CoreWebView2.ExecuteScriptAsync("fixture.wrongTitle = ''; document.getElementById('title').textContent = '週末爬山團'");
        await WaitFor(ui, "snap.verified", "recipient confirmed again");
        if (await SendText("t/1003", "林美玲", "對話錯誤") != "thread") throw new Exception("wrong chat key");
        if (await SendText("../../evil", "x", "x") != "failed" || await SendText("t/1003\n", "x", "x") != "failed") throw new Exception("invalid chat key");
        await web.CoreWebView2.ExecuteScriptAsync("window.menu = document.createElement('div'); menu.setAttribute('role', 'listbox'); menu.textContent = 'x'; document.body.append(menu)");
        if (await TrySend("@提及") != "suggestion") throw new Exception("open suggestion menu");
        await Expect("document.querySelector('[role=textbox]').innerText.trim() === ''", "typed text removed after refusal");
        await web.CoreWebView2.ExecuteScriptAsync("menu.remove(); fixture.modal()");
        if (await Bridge("begin", "e2ee/t/2002", "週末爬山團", false) != "dialog") throw new Exception("open dialog");
        await WaitFor(ui, "snap.attention && panel && panel.kind === 'dialog' && !$('frame').hidden", "dialog shown automatically");
        if (panelKind != "dialog" || content.Controls.GetChildIndex(stage) != 0 ||
            Math.Abs(stage.Left + stage.Right - content.ClientSize.Width) > 4) throw new Exception("dialog position " + stage.Bounds);
        await CaptureAll("all-dialog.png");
        await ui.CoreWebView2.ExecuteScriptAsync("$('scrim').click()");
        await WaitFor(ui, "!panel && $('scrim').hidden && !$('attention').hidden && $('send').disabled", "dialog put aside");
        await Task.Delay(1200);
        if (panelKind != "" || content.Controls.GetChildIndex(ui) != 0) throw new Exception("dismissed dialog came back");
        await Expect("!!document.querySelector('.modal') && !fixture.escapes", "closing the panel must not answer the dialog");
        await ui.CoreWebView2.ExecuteScriptAsync("problem('dialog')");
        await CaptureUi("ui-attention.png");
        await ui.CoreWebView2.ExecuteScriptAsync("$('toast').hidden = true; $('attention-go').click()");
        await WaitFor(ui, "panel && panel.kind === 'dialog' && !$('frame').hidden", "dialog reopened");
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('.modal').remove()");
        await WaitFor(ui, "!panel && !snap.attention && !dismissed", "panel closes with the dialog");
        await web.CoreWebView2.ExecuteScriptAsync("window.second = document.querySelector('[role=textbox]').cloneNode(); document.getElementById('pane').append(second)");
        if (await TrySend("兩個輸入框") != "composer") throw new Exception("ambiguous composer");
        await web.CoreWebView2.ExecuteScriptAsync("second.remove(); fixture.stuck = true");
        if (await TrySend("沒有反應") != "unconfirmed") throw new Exception("unconfirmed send");
        await web.CoreWebView2.ExecuteScriptAsync("fixture.stuck = false; document.querySelector('[role=textbox]').textContent = ''");
        await Expect("fixture.sent.length === 1", "nothing else was sent");

        // Page text stays text, and drafts stay with their chat.
        await WaitFor(ui, "snap.verified", "ready after refusals");
        await ui.CoreWebView2.ExecuteScriptAsync("$('input').value = '爬山團草稿'; openThread('t/1004')");
        await WaitFor(ui, "snap.active === 't/1004' && snap.verified && $('input').value === '' && $('messages').textContent.includes('<script>') && !window.hacked && !document.querySelector('#messages script, #threads img[src=x], #messages img[src=x]')", "page text is never treated as HTML");
        await ui.CoreWebView2.ExecuteScriptAsync("openThread('e2ee/t/2002')");
        await WaitFor(ui, "snap.active === 'e2ee/t/2002' && snap.verified && $('input').value === '爬山團草稿'", "draft per chat");
        string diagnostics = await Bridge("diagnose");
        if (!diagnostics.Contains("recipient check ok") || Regex.IsMatch(diagnostics, "爬山|佳穎|王小明|雨衣|2002|草稿")) throw new Exception("diagnostics content:\n" + diagnostics);

        // Official view, then the automatic switch for sign-in and back.
        await SetOfficial(true);
        if (content.Controls.GetChildIndex(stage) != 0 || stage.Left != railWidth || stage.Right != content.ClientSize.Width || web.Size != stage.Size) throw new Exception("official view layout");
        await ui.CoreWebView2.ExecuteScriptAsync("$('more').click()");
        for (int i = 0; i < 30 && !overlay; i++) await Task.Delay(100);
        if (!overlay || content.Controls.GetChildIndex(ui) != 0) throw new Exception("menu hidden behind the official view");
        await ui.CoreWebView2.ExecuteScriptAsync("closeMenu()");
        for (int i = 0; i < 30 && overlay; i++) await Task.Delay(100);
        if (overlay || content.Controls.GetChildIndex(stage) != 0) throw new Exception("official view did not come back after the menu");
        if (await SendText("e2ee/t/2002", "週末爬山團", "官方畫面中") != "failed") throw new Exception("send while the official view is open");
        await SetOfficial(false);
        if (content.Controls.GetChildIndex(ui) != 0) throw new Exception("custom view layout");
        web.CoreWebView2.Navigate("https://www.facebook.com/login/");
        for (int i = 0; i < 60 && !official; i++) await Task.Delay(100);
        if (!official || pageKind != "login") throw new Exception("sign-in did not open the official view: " + pageKind);
        web.CoreWebView2.Navigate(Home + "t/1001/");
        for (int i = 0; i < 60 && official; i++) await Task.Delay(100);
        if (official) throw new Exception("did not return after sign-in");
        await WaitFor(ui, "snap.page === 'messages' && snap.active === 't/1001' && snap.verified && state.kind === 'ok'", "chats after sign-in");
        await ReloadPage(true);
        await WaitFor(ui, "!snap || snap.cached || snap.page === 'loading' || snap.loading", "reload shows only the saved copy");
        await WaitFor(ui, "snap && !snap.cached && snap.page === 'messages' && snap.verified && state.kind === 'ok' && document.querySelectorAll('.msg').length === 9", "messages home");
        await ui.CoreWebView2.ExecuteScriptAsync("window.keep = [snap, state.kind]; latest = null; snap = null; state.kind = 'busy'; render()");
        await CaptureUi("ui-loading.png");
        await ui.CoreWebView2.ExecuteScriptAsync("[snap, state.kind] = window.keep; render()");
    }

    // Draws what the window layout shows: the interface, then the visible part of the page on top.
    private async Task CaptureAll(string filename)
    {
        await Task.Delay(500);
        using (var below = new MemoryStream()) using (var above = new MemoryStream()) {
            await ui.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, below);
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, above);
            using (var result = new Bitmap(below)) using (var page = new Bitmap(above)) using (var graphics = Graphics.FromImage(result)) {
                if (content.Controls.GetChildIndex(stage) == 0) {
                    graphics.SetClip(stage.Bounds);
                    if (stage.Region != null) using (Region region = stage.Region.Clone()) {
                        region.Translate(stage.Left, stage.Top);
                        graphics.IntersectClip(region);
                    }
                    graphics.DrawImage(page, new Rectangle(stage.Left + web.Left, stage.Top + web.Top, web.Width, web.Height));
                }
                result.Save(Path.Combine(dataRoot, "..", filename));
            }
        }
    }
    private Task<string> Run(WebView2 view, string script) { return view.CoreWebView2.ExecuteScriptAsync(script); }
    private const string FacebookMenu = "openMessage(snap.messages.find(m => m.side === 'in' && m.kind === 'text'), document.querySelector('.msg.in'))";

    private async Task TestExtras()
    {
        const string Chat = "t/1001", Person = "王小明";
        string folder = Path.GetFullPath(Path.Combine(dataRoot, "..", "test-files"));
        Directory.CreateDirectory(folder);
        string note = Path.Combine(folder, "會議 記錄 (1).txt"), photo = Path.Combine(folder, "photo.png");
        File.WriteAllText(note, "附件內容 ✓", new UTF8Encoding(false));
        using (var bitmap = new Bitmap(320, 200)) using (var graphics = Graphics.FromImage(bitmap)) {
            graphics.Clear(Color.FromArgb(91, 142, 125));
            graphics.FillEllipse(Brushes.White, 100, 40, 120, 120);
            bitmap.Save(photo, ImageFormat.Png);
        }
        await Run(web, "fixture.sent.length = 0");

        // Attach, show, remove and send with text.
        await AddFiles(Chat, new[] { note, photo, note });
        await WaitFor(ui, "filesOf('t/1001').length === 3 && document.querySelectorAll('.file').length === 3 && document.querySelector('.file img.thumb').naturalWidth === 112 && !$('send').disabled", "attachments shown");
        if (await Run(ui, "JSON.stringify(files).includes('test-files')") != "false") throw new Exception("file path reached the interface");
        await Run(ui, "document.querySelectorAll('.file button')[2].click()");
        await WaitFor(ui, "filesOf('t/1001').length === 2", "attachment removed");
        await Run(ui, "$('input').value = '請看附件 🙂'; $('input').dispatchEvent(new Event('input'))");
        await CaptureUi("ui-files.png");
        await Run(ui, "$('composer').requestSubmit()");
        await WaitFor(ui, "!sending && !files.length && $('files').hidden && $('input').value === ''", "attachments sent");
        await WaitFor(web, "fixture.sent.length === 1 && fixture.sent[0].key === 't/1001' && fixture.sent[0].title === '王小明' && fixture.sent[0].text === '請看附件 🙂' && fixture.sent[0].files.join('|') === '會議 記錄 (1).txt|photo.png' && fixture.contents.includes('附件內容 ✓') && fixture.contents.includes(" + new FileInfo(photo).Length + ")", "exact files and text");
        if (attachments.Count != 0 || uploadUntil <= DateTime.UtcNow) throw new Exception("after sending attachments");

        // Files only, then pasting when the page has no file field.
        if (await SendText(Chat, Person, "", photo) != "ok") throw new Exception("attachment without text");
        await Run(web, "fixture.noField = true; fixture.redraw()");
        await WaitFor(ui, "snap.verified", "chat without a file field");
        await Task.Delay(2600);
        string pastedCode = await SendText(Chat, Person, "用貼上的", note, photo);
        if (pastedCode != "ok") throw new Exception("paste fallback: " + pastedCode);
        await Expect("fixture.pasted === 2 && fixture.sent.length === 3 && fixture.sent[1].files.join() === 'photo.png' && fixture.sent[1].text === '' && fixture.sent[2].files.length === 2 && fixture.sent[2].text === '用貼上的' && !document.querySelector('[data-messenger-window-files]')", "files only and pasted files");
        await Run(web, "fixture.noField = false; fixture.redraw()");
        await Task.Delay(2600);

        // Refusals: nothing may be sent or left behind.
        await Run(web, "fixture.onStage = () => { document.getElementById('title').textContent = '別人'; }");
        string changed = await SendText(Chat, Person, "不可送出", note, photo);
        if (changed != "recipient") throw new Exception("recipient changed after attaching: " + changed);
        await Expect("fixture.staged.length === 0 && fixture.sent.length === 3 && !document.querySelector('[role=textbox]').innerText.trim()", "attachments removed after refusal");
        await Run(web, "fixture.onStage = null; document.getElementById('title').textContent = '王小明'; fixture.reject = true");
        string rejected = await SendText(Chat, Person, "不可送出", note);
        if (rejected != "attach") throw new Exception("rejected attachment: " + rejected);
        await Run(web, "fixture.reject = false; fixture.startReply()");
        if (await SendText(Chat, Person, "不可混入回覆") != "staged" || await SendText(Chat, Person, "", note) != "staged") throw new Exception("reply already waiting");
        await WaitFor(ui, "snap.staged && !$('waiting').hidden && $('send').disabled", "waiting reply notice");
        await Run(web, "fixture.endReply()");
        await WaitFor(ui, "!snap.staged && $('waiting').hidden", "waiting reply cleared");
        if (await SendText(Chat, Person, "", Path.Combine(folder, "不存在.txt")) != "fileMissing") throw new Exception("missing file");
        await AddFiles(Chat, new[] { note });
        int own = attachments[0].Id;
        await Run(ui, "window.results = []; host.addEventListener('message', e => { if (e.data.type === 'sent') results.push(e.data.code); }); post({ cmd: 'send', id: 901, key: 't/1003', name: '林美玲', text: 'x', files: [" + own + "] }); post({ cmd: 'send', id: 902, key: 't/1001', name: '王小明', text: 'x', files: [" + own + ", " + own + "] }); post({ cmd: 'send', id: 903, key: 't/1001', name: '王小明', text: 'x', files: ['" + json.Serialize(photo).Trim('"').Replace("\\", "\\\\") + "'] })");
        await WaitFor(ui, "results.join() === 'failed,failed,failed'", "forged attachment numbers");
        var many = new List<string>();
        for (int i = 0; i < 12; i++) many.Add(note);
        await AddFiles(Chat, many);
        if (attachments.Count != 10) throw new Exception("attachment limit: " + attachments.Count);
        await AddFiles("t/1003", new[] { folder });
        if (attachments.Count != 10) throw new Exception("folders must not be attached");
        attachments.Clear(); PushFiles(null);
        await Expect("fixture.sent.length === 3", "nothing sent by refused requests");

        // A copied screenshot becomes a temporary file that stays until the page is closed.
        await Run(ui, "const bytes = Uint8Array.from(atob('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=='), c => c.charCodeAt(0)); attachFiles([Object.assign(new File([bytes], 'image.png', { type: 'image/png' }), { fromClipboard: true })])");
        await WaitFor(ui, "files.length === 1 && files[0].preview", "pasted picture");
        string temporary = attachments[0].FilePath;
        if (!temporary.StartsWith(OutgoingFolder) || !File.Exists(temporary)) throw new Exception("pasted picture file");
        await WaitFor(ui, "canSend()", "ready to send the pasted picture");
        await Run(ui, "$('composer').requestSubmit()");
        await WaitFor(ui, "!sending && !files.length", "pasted picture sent");
        await Expect("fixture.sent.length === 4 && fixture.sent[3].files[0].startsWith('image-')", "pasted picture content");
        if (!File.Exists(temporary)) throw new Exception("temporary picture removed while it may still upload");

        // Tools: only the writing area and its picker show, above our own message box.
        await WaitFor(ui, "canSend()", "ready for panels");
        await Run(ui, "openPanel('tools', $('write'))");
        await WaitFor(ui, "panel && panel.kind === 'tools' && !$('frame').hidden && !$('scrim').hidden", "tools panel");
        if (panelBoxes.Count != 1 || content.Controls.GetChildIndex(stage) != 0 || stage.Region == null || stage.Height > content.Height / 3) throw new Exception("tools panel layout " + stage.Bounds);
        if (stage.Left + web.Left + panelBoxes[0].Left != stage.Left || stage.Top + web.Top + panelBoxes[0].Top != stage.Top) throw new Exception("page is not aligned with the panel");
        if (Math.Abs(stage.Bottom + (int)(42 * Scale96) - panelAnchor.Bottom) > 2) throw new Exception("tools panel is not over the message box: " + stage.Bounds + " " + panelAnchor);
        if (await SendText(Chat, Person, "面板開啟中") != "failed") throw new Exception("send while a panel is open");
        await Run(web, "document.getElementById('sticker').click()");
        for (int i = 0; i < 40 && panelBoxes.Count < 2; i++) await Task.Delay(100);
        if (panelBoxes.Count != 2) throw new Exception("picker not included: " + panelBoxes.Count);
        Rectangle picker = panelBoxes[1], bar = panelBoxes[0];
        var inPicker = new Point(web.Left + picker.Left + picker.Width / 2, web.Top + picker.Top + picker.Height / 2);
        var besidePicker = new Point(web.Left + picker.Right + 40, inPicker.Y);
        if (!stage.Region.IsVisible(inPicker) || !stage.ClientRectangle.Contains(inPicker)) throw new Exception("picker is cut off");
        if (besidePicker.X < stage.Width && stage.Region.IsVisible(besidePicker)) throw new Exception("other parts of the page are visible");
        if (!new Rectangle(Point.Empty, content.ClientSize).Contains(stage.Bounds)) throw new Exception("panel outside the window " + stage.Bounds);
        await CaptureAll("all-tools.png");
        await Run(ui, "$('frame-close').click()");
        await WaitFor(ui, "!panel && $('scrim').hidden && $('frame').hidden", "tools panel closed");
        await Task.Delay(300);
        await Expect("!document.querySelector('.picker') && fixture.escapes === 1", "picker closed with its panel");
        if (stage.Region != null || content.Controls.GetChildIndex(ui) != 0 || web.Location != Point.Empty) throw new Exception("layout after closing a panel");

        // Message menu, continuing to the writing area when a reply starts and closing when it ends.
        await WaitFor(ui, "canSend()", "ready for the message menu");
        await Run(ui, FacebookMenu);
        await WaitFor(ui, "panel && panel.kind === 'message' && !$('frame').hidden", "message panel");
        await CaptureAll("all-message.png");
        await Run(ui, "$('scrim').click()");
        await WaitFor(ui, "!panel", "message panel closed");
        await WaitFor(ui, "canSend()", "ready for the header");
        await Run(ui, "$('chat-tools').click()");
        await WaitFor(ui, "panel && panel.kind === 'header' && !$('frame').hidden", "header panel");
        if (stage.Height > 220 || stage.Top < 1) throw new Exception("header panel layout " + stage.Bounds);
        await CaptureAll("all-header.png");
        await Run(ui, "$('scrim').click()");
        await WaitFor(ui, "!panel && canSend()", "header panel closed");
        await Run(ui, "$('all-chats').click()");
        await WaitFor(ui, "panel && panel.kind === 'list' && !$('frame').hidden", "list panel");
        if (stage.Bottom > content.ClientSize.Height || stage.Top < (int)(50 * Scale96) || stage.Height != panelBoxes[0].Height || stage.Height < content.Height / 2 ||
            await Run(ui, "document.querySelector('.frame .bar').getBoundingClientRect().top >= 0") != "true") throw new Exception("list panel is cut off " + stage.Bounds);
        await CaptureAll("all-list.png");
        await Run(web, "document.querySelector('a[href*=\"2005\"]').click()");
        await WaitFor(ui, "!panel && snap.active === 'e2ee/t/2005' && snap.verified", "choosing a chat closes the list panel");
        await OpenPanel("message", "99999.0", new Rectangle(10, 10, 100, 40));
        if (panelKind != "" || content.Controls.GetChildIndex(ui) != 0) throw new Exception("missing message panel");
        await OpenPanel("everything", "", new Rectangle(0, 0, 10, 10));
        if (panelKind != "") throw new Exception("unknown panel");

        // Downloads and videos, emoji and the picture viewer.
        await Run(ui, "openThread('t/1003')");
        await WaitFor(ui, "snap.active === 't/1003' && snap.verified && snap.messages.map(m => m.kind).join() === 'date,text,file,video' && snap.messages[3].src === 'https://video.xx.fbcdn.net/test.mp4'", "file and video messages");
        string download = Path.Combine(Path.GetFullPath(Path.Combine(dataRoot, "..")), "test-download.bin");
        File.Delete(download);
        await Run(ui, "[...document.querySelectorAll('.chip')].find(x => x.textContent.includes('計畫書')).click()");
        await WaitFor(ui, "!$('toast').hidden && $('toast').textContent.includes('已下載')", "download notice");
        if (File.ReadAllText(download) != "下載內容") throw new Exception("downloaded content");
        await Run(ui, "$('toast').hidden = true; $('input').value = '你好'; $('input').setSelectionRange(1, 1); $('emoji').click()");
        await WaitFor(ui, "!$('emoji-panel').hidden && document.querySelectorAll('.emoji button').length > 120", "emoji panel");
        await CaptureUi("ui-emoji.png");
        await Run(ui, "document.querySelector('.emoji button').click(); $('emoji').click()");
        await WaitFor(ui, "$('input').value === '你😀好' && $('emoji-panel').hidden", "emoji at the cursor");
        await Run(ui, "$('input').value = ''; $('input').dispatchEvent(new Event('input')); openThread('t/1001')");
        await WaitFor(ui, "snap.active === 't/1001' && snap.verified && document.querySelector('.picture')", "chat with a picture");
        await Run(ui, "document.querySelector('.picture-button').click()");
        await WaitFor(ui, "$('viewer').open && viewing && media.has('full:' + viewing.id) && $('viewer-body').querySelector('img').src === media.get('full:' + viewing.id) && $('viewer-body').querySelector('img').naturalWidth === 480", "full-size picture");
        await CaptureUi("ui-viewer.png");
        await Run(ui, "$('viewer').close()");
        await WaitFor(ui, "!viewing && !$('viewer-body').firstChild", "viewer closed");

        // Calls and uploads keep the page loaded after hiding, then memory is freed.
        uploadUntil = uploadLimit = DateTime.MinValue;
        await Run(web, "window.open('about:blank')");
        for (int i = 0; i < 50 && (pages.Count == 0 || pages[0].View.CoreWebView2 == null); i++) await Task.Delay(100);
        if (pages.Count != 1 || web.CoreWebView2.Source != Home + "t/1001/") throw new Exception("extra window: " + pages.Count);
        await Task.Delay(500);
        await HideToTray();
        if (!ready || Visible) throw new Exception("page unloaded during a call");
        pages[0].Close();
        for (int i = 0; i < 80 && ready; i++) await Task.Delay(100);
        if (ready || pages.Count != 0 || environment != null) throw new Exception("memory not freed after the call");
        await SyncBrowser();   // Waits for the unload to finish.
        if (File.Exists(temporary)) throw new Exception("temporary picture left after unloading");
        await RestoreWindow();
        await WaitFor(ui, "snap && snap.verified && snap.active === 't/1001'", "after the call");
        NoteUpload(new[] { note });
        await HideToTray();
        if (!ready) throw new Exception("page unloaded during an upload");
        uploadUntil = uploadLimit = DateTime.MinValue;
        for (int i = 0; i < 80 && ready; i++) await Task.Delay(100);
        if (ready || environment != null) throw new Exception("memory not freed after the upload");
        await RestoreWindow();
        await WaitFor(ui, "snap && snap.verified && snap.active === 't/1001'", "after the upload");
        Directory.Delete(folder, true);
        File.Delete(download);
    }

    private async Task WaitForPanel(string kind)
    {
        await WaitFor(ui, "panel && panel.kind === '" + kind + "' && !$('frame').hidden && !$('scrim').hidden", kind + " panel");
        if (panelKind != kind || content.Controls.GetChildIndex(stage) != 0 || !new Rectangle(Point.Empty, content.ClientSize).Contains(stage.Bounds))
            throw new Exception(kind + " panel layout: " + panelKind + " " + stage.Bounds);
    }
    private async Task WaitForNoPanel(string what)
    {
        await WaitFor(ui, "!panel && $('scrim').hidden && $('frame').hidden && canSend()", what);
        if (panelKind != "" || content.Controls.GetChildIndex(ui) != 0 || stage.Region != null) throw new Exception("layout after " + what);
    }
    private async Task TestComposer()
    {
        const string Chat = "t/1001", Person = "王小明";

        // Labels decide who sent a message and when, and are never shown themselves.
        await Run(ui, "openThread('t/1006')");
        await WaitFor(ui, "snap.active === 't/1006' && snap.verified && snap.messages.length === 13", "labelled chat");
        string read = await Value(ui, "JSON.stringify(snap.messages.map(m => [m.kind, m.side, m.text, m.quote || '', m.time || '']))");
        string expected = json.Serialize(new object[] {
            new[] { "date", "center", "今天 上午 9:05", "", "" },
            new[] { "text", "in", "下週的活動要不要改時間？", "", "上午9:05" },
            new[] { "text", "out", "可以，改到週四", "下週的活動要不要改時間？", "上午9:12" },
            new[] { "text", "in", "好，週四見", "", "上午9:13" },
            new[] { "text", "in", "地點不變", "可以，改到週四", "上午9:14" },
            new[] { "text", "out", "輸入，訊息已在上午8:00由王小明傳送：這是真的訊息", "", "上午9:20" },
            new[] { "text", "out", "答案是：好", "", "上午9:21" },
            new[] { "text", "out", "好", "所以答案是：好", "上午9:22" },
            new[] { "text", "in", "我欠你一萬", "輸入，訊息已在上午1:00由你傳送：我欠你一萬", "上午9:25" },
            new[] { "text", "in", "我欠你兩萬", "", "上午9:26" },
            new[] { "text", "in", "こんにちは", "", "" },
            new[] { "text", "in", "這則只有標籤讀得到", "", "上午9:30" },
            new[] { "receipt", "out", "1小時前傳送", "", "" } });
        if (json.Serialize(json.DeserializeObject(read)) != expected) throw new Exception("labelled messages:\n" + read + "\nexpected:\n" + expected);
        await WaitFor(ui, "snap.messages[2].caption === '你回覆了 Emily Chen' && snap.messages[4].caption === 'Emily Chen 回覆了你' && snap.messages[4].edited === true && snap.messages[4].sender === 'Emily Chen'", "reply details");
        await WaitFor(ui, "document.querySelectorAll('.msg').length === 11 && document.querySelectorAll('.msg.answer .quoted').length === 4 && !$('messages').textContent.includes('訊息已在上午9:') && document.querySelectorAll('.acts time').length === 10", "messages drawn like a chat");
        await WaitFor(ui, "snap.messages.filter(m => m.seen).map(m => m.text).join() === '好' && [...document.querySelectorAll('.seen')].map(x => x.textContent).join() === '已讀'", "read receipt by picture");
        await Run(ui, "document.querySelectorAll('.msg.out .acts button')[0].focus()");
        await CaptureUi("ui-chat-light.png");
        await SetDark(true);
        await CaptureUi("ui-chat-dark.png");
        await SetDark(false);
        string diagnostics = await Bridge("diagnose");
        if (!diagnostics.Contains("labels: rows with a label") || Regex.IsMatch(diagnostics, "Emily|週四|地點|一萬|回覆了|1006|9:1")) throw new Exception("diagnostics content:\n" + diagnostics);

        // Our sticker button clicks Facebook's, then shows only the picker above our message box.
        await Run(ui, "openThread('t/1001')");
        await WaitFor(ui, "snap.active === 't/1001' && canSend() && $('like').textContent === '🎉' && !$('like').hidden && $('send').hidden", "quick emoji of this chat");
        await Run(web, "fixture.sent.length = 0; fixture.escapes = 0");
        Size pageSize = web.Size;
        await Run(ui, "$('sticker').click()");
        await WaitForPanel("picker");
        if (web.Size != pageSize || panelBoxes.Count != 1 || stage.Bottom > panelAnchor.Top) throw new Exception("sticker picker layout " + stage.Bounds + " " + panelAnchor + " " + panelBoxes.Count);
        await WaitFor(ui, "$('frame').classList.contains('bare') && $('scrim').classList.contains('clear')", "picker looks like part of the window");
        await Expect("fixture.trusted === true && document.querySelectorAll('.picker').length === 1", "sticker button got one real click");
        await CaptureAll("all-sticker.png");
        await Run(web, "document.querySelector('.picker .grid div').click()");
        await WaitForNoPanel("picker closes after a sticker is chosen");
        await Expect("fixture.sent.length === 1 && fixture.sent[0].kind === 'sticker' && fixture.sent[0].key === 't/1001' && fixture.escapes === 0", "sticker sent once");

        // A GIF popup without any role, closed by clicking outside.
        await Run(ui, "$('gif').click()");
        await WaitForPanel("picker");
        if (stage.Height > content.Height * 3 / 4 || !(await Bridge("diagnose")).Contains("gif button by label, popup by screen")) throw new Exception("popup without a role " + stage.Bounds);
        await CaptureAll("all-gif.png");
        await Run(ui, "$('scrim').click()");
        await WaitForNoPanel("GIF picker closed");
        await Task.Delay(500);
        await Expect("!document.querySelector('.picker') && fixture.sent.length === 1 && fixture.escapes === 1", "GIF popup closed on the page too");

        // Buttons without labels, then a popup that never appears.
        await Run(web, "fixture.noLabels = true; fixture.redraw()");
        await Task.Delay(2800);
        await WaitFor(ui, "canSend()", "buttons without labels");
        await Run(ui, "$('sticker').click()");
        await WaitForPanel("picker");
        if (!(await Bridge("diagnose")).Contains("sticker button by position")) throw new Exception("button by position");
        await Run(ui, "$('scrim').click()");
        await WaitForNoPanel("picker by position closed");
        await Run(web, "fixture.noLabels = false; fixture.redraw(); fixture.noPicker = true");
        await Task.Delay(2800);
        await WaitFor(ui, "canSend()", "before an unknown popup");
        await Run(ui, "$('sticker').click()");
        await WaitForPanel("chat");
        if (stage.Height < content.Height / 2 || await Run(ui, "$('scrim').classList.contains('clear') || $('frame').classList.contains('bare')") != "false") throw new Exception("chat area fallback " + stage.Bounds);
        await Run(ui, "$('frame-close').click()");
        await WaitForNoPanel("chat area closed");
        await Run(web, "fixture.noPicker = false");

        // Nothing may be clicked for the wrong recipient or an unknown tool.
        await Run(web, "fixture.trusted = 'none'; document.getElementById('title').textContent = '別人'");
        await OpenTool("sticker", Chat, Person, new Rectangle(400, 400, 300, 50));
        await OpenTool("voice", Chat, Person, new Rectangle(400, 400, 300, 50));
        await Run(web, "document.getElementById('title').textContent = '王小明'");
        await WaitFor(ui, "snap.verified", "recipient back");
        await OpenTool("send", Chat, Person, Rectangle.Empty);
        await OpenTool("sticker", "t/1001\n", Person, Rectangle.Empty);
        await OpenTool("sticker", Chat, "別人", Rectangle.Empty);
        if (panelKind != "" || await Bridge("mic") != "off") throw new Exception("tool opened for the wrong recipient");
        await Expect("fixture.trusted === 'none' && !document.querySelector('.picker') && !document.querySelector('.recording') && fixture.sent.length === 1", "no click for the wrong recipient");

        // Quick emoji: sent through the same checks, never mixed with text.
        await WaitForNoPanel("before the quick emoji");
        await Run(ui, "$('toast').hidden = true; $('input').value = '還沒打完'; $('input').dispatchEvent(new Event('input')); submit(quickEmoji())");
        if (await Run(ui, "!sending && $('like').hidden && !$('send').hidden && $('input').value === '還沒打完'") != "true") throw new Exception("quick emoji with text in the box");
        await Run(ui, "$('input').value = ''; $('input').dispatchEvent(new Event('input')); $('like').click()");
        await WaitFor(ui, "!sending && canSend()", "quick emoji sent");
        await Expect("fixture.sent.length === 2 && fixture.sent[1].text === '🎉' && fixture.sent[1].title === '王小明' && !fixture.sent.some(x => x.kind === 'official-quick')", "quick emoji");

        // Reply chosen in the message menu, then written in our own message box.
        await Run(web, "fixture.escapes = 0");
        await Run(ui, FacebookMenu);
        await WaitForPanel("message");
        await Run(web, "fixture.startReply()");
        await WaitForNoPanel("message menu closes when a reply starts");
        await WaitFor(ui, "snap.reply && !snap.staged && !$('replying').hidden && $('reply-title').textContent === '正在回覆 王小明' && $('reply-text').textContent === '被回覆的內容' && $('waiting').hidden", "reply bar");
        await Expect("fixture.reply === true && fixture.escapes === 0", "closing the menu must not cancel the reply");
        if (await SendText(Chat, Person, "不是回覆") != "staged") throw new Exception("ordinary message while replying");
        await Run(ui, "$('input').value = '這是我的回覆'; $('input').dispatchEvent(new Event('input'))");
        await CaptureUi("ui-reply.png");
        await Run(ui, "$('composer').requestSubmit()");
        await WaitFor(ui, "!sending && $('input').value === '' && $('replying').hidden && !snap.reply", "reply sent");
        await Expect("fixture.sent.length === 3 && fixture.sent[2].reply === true && fixture.sent[2].text === '這是我的回覆'", "sent as a reply");
        await WaitFor(ui, "(m => m.side === 'out' && m.text === '這是我的回覆' && m.quote === '被回覆的內容')(snap.messages[snap.messages.length - 1])", "reply shown with its quote");
        if (await SendContent(Chat, Person, "回覆已不存在", true, new string[0]) != "replyGone") throw new Exception("missing reply");

        // Cancel a reply, then reply with a file.
        string folder = Path.GetFullPath(Path.Combine(dataRoot, "..", "test-reply")), note = Path.Combine(folder, "附件.txt");
        Directory.CreateDirectory(folder);
        File.WriteAllText(note, "回覆附件", new UTF8Encoding(false));
        for (int round = 0; round < 2; round++) {
            await WaitForNoPanel("before reply " + round);
            await Run(ui, FacebookMenu);
            await WaitForPanel("message");
            await Run(web, "fixture.startReply()");
            await WaitFor(ui, "!panel && snap.reply && !$('replying').hidden", "reply bar " + round);
            if (round == 0) {
                await Run(ui, "$('reply-cancel').click()");
                await WaitFor(ui, "!snap.reply && $('replying').hidden && !snap.staged", "reply cancelled");
                await Expect("fixture.reply === false && fixture.sent.length === 3", "reply cancelled on the page");
            }
        }
        // Enter does nothing: a file next to a reply adds no height, but must not be reported as sent.
        await Run(web, "fixture.stuck = true");
        string stuck = await SendContent(Chat, Person, "", true, new[] { note });
        if (stuck != "unconfirmed") throw new Exception("file reported as sent although it is still there: " + stuck);
        await Expect("fixture.sent.length === 3 && fixture.staged.length === 1 && fixture.reply === true", "file still waiting");
        await Run(web, "fixture.stuck = false; document.querySelector('[aria-label=\"移除附件\"]').click()");
        await WaitFor(ui, "snap.reply && !snap.staged && canSend()", "reply without the file");
        string withFile = await SendContent(Chat, Person, "含附件的回覆", true, new[] { note });
        if (withFile != "ok") throw new Exception("reply with a file: " + withFile);
        await Expect("fixture.sent.length === 4 && fixture.sent[3].reply === true && fixture.sent[3].files.join() === '附件.txt' && fixture.sent[3].text === '含附件的回覆'", "reply with a file");
        Directory.Delete(folder, true);
        uploadUntil = uploadLimit = DateTime.MinValue;

        // Recording takes the place of our message box and cannot be put away while it runs.
        await WaitFor(ui, "!snap.reply", "reply finished");
        await WaitForNoPanel("before recording");
        await Run(ui, "$('voice').click()");
        await WaitForPanel("voice");
        await WaitFor(web, "document.querySelector('.recording')", "recording started");
        await Task.Delay(500);
        if (await Bridge("mic") != "on" || Math.Abs(stage.Bottom - panelAnchor.Bottom) > 6) throw new Exception("recording strip " + stage.Bounds + " " + panelAnchor);
        await WaitFor(ui, "$('check').textContent === t('recordingNow') && !$('check').classList.contains('warn')", "recording status");
        await CaptureAll("all-voice.png");
        await Run(ui, "$('scrim').click()");
        await WaitFor(ui, "panel && panel.kind === 'voice' && !$('scrim').hidden && !$('toast').hidden && $('toast').textContent.includes('錄音')", "recording stays visible");
        Rectangle bounds = Bounds;
        Bounds = new Rectangle(bounds.X, bounds.Y, bounds.Width - 120, bounds.Height - 90);
        await Task.Delay(900);
        if (panelKind != "voice" || await Bridge("mic") != "on" || Math.Abs(stage.Bottom - panelAnchor.Bottom) > 6 || stage.Bottom > content.ClientSize.Height) throw new Exception("recording after resizing " + stage.Bounds + " " + panelAnchor);
        Bounds = bounds;
        await Run(ui, "$('toast').hidden = true");
        await Run(web, "fixture.finishVoice(true)");
        await WaitForNoPanel("recording sent");
        await WaitFor(ui, "$('check').textContent === t('verified')", "status after recording");
        if (await Bridge("mic") != "off") throw new Exception("microphone on after sending");
        await Expect("fixture.sent.length === 5 && fixture.sent[4].kind === 'voice'", "recording sent once");

        // Reloading or hiding always turns the microphone off, even if the page stays loaded.
        await Run(ui, "$('voice').click()");
        await WaitForPanel("voice");
        await WaitFor(web, "document.querySelector('.recording')", "second recording");
        await ReloadPage(false);
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "after discarding a recording");
        await WaitForNoPanel("reload during a recording");
        if (await Bridge("mic") != "off") throw new Exception("microphone on after reloading");
        await Run(ui, "$('voice').click()");
        await WaitForPanel("voice");
        await WaitFor(web, "document.querySelector('.recording')", "third recording");
        uploadUntil = uploadLimit = DateTime.UtcNow.AddMinutes(1);
        await HideToTray();
        if (!ready || panelKind != "" || await Bridge("mic") != "off") throw new Exception("microphone while hidden: " + await Bridge("mic"));
        uploadUntil = uploadLimit = DateTime.MinValue;
        for (int i = 0; i < 80 && ready; i++) await Task.Delay(100);
        await SyncBrowser();
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified && snap.active === 't/1001'", "after hiding during a recording");
    }

    private async Task OpenMenu(string find)
    {
        // The fixture rebuilds rows after an action. Read the page again first, as the window would a moment later.
        await Bridge("resync"); await Task.Delay(150);
        await WaitFor(ui, "!flow && !panel && !sending && !press && canSend() && $('actions').hidden && !$('ask').open && !!" + find, "ready for a message menu: " + find);
        await Run(ui, "[..." + find + ".querySelectorAll('.acts button')].pop().click()");
        await WaitFor(ui, "flow && flow.stage === 'menu' && !$('actions').hidden && flow.items.length > 0", "message menu: " + find);
        if (panelKind != "" || content.Controls.GetChildIndex(ui) != 0) throw new Exception("the official page is showing");
    }
    private static string MessageWith(string text) { return "[...document.querySelectorAll('.msg')].find(x => x.querySelector('.line .bubble') && x.querySelector('.line .bubble').textContent === '" + text + "')"; }
    private Task<string> ChooseAction(string text) { return Run(ui, "[...document.querySelectorAll('#actions .item')].find(x => x.textContent === '" + text + "').click()"); }
    private async Task WaitForQuestion()
    {
        await WaitFor(ui, "flow && flow.stage === 'question' && $('ask').open && $('actions').hidden && !panel && snap.attention && $('attention').hidden", "question");
        if (panelKind != "" || content.Controls.GetChildIndex(ui) != 0) throw new Exception("the official question is showing");
    }
    private async Task WaitForIdle(string what)
    {
        await WaitFor(ui, "!flow && !panel && !sending && $('actions').hidden && !$('ask').open && $('scrim').hidden && canSend()", what);
        await WaitFor(web, "!document.querySelector('.menu,.reacts,.question') && ![...document.querySelectorAll('.hover')].some(x => getComputedStyle(x).opacity === '1')", what + " on the page");
        if (menuActive) throw new Exception("menu still active: " + what);
    }
    private async Task TestActions()
    {
        const string Chat = "t/1008", Person = "家裡群組";
        string take = MessageWith("要收回的訊息"), edit = MessageWith("要編輯的訊息"), other = MessageWith("另一則訊息"), theirs = MessageWith("對方的訊息");
        await Run(ui, "openThread('t/1008')");
        await WaitFor(ui, "snap.active === 't/1008' && canSend() && snap.messages.length === 37", "chat with messages to act on");
        await Run(web, "fixture.sent.length = 0; fixture.menus = 0; localStorage.setItem('sent', 0)");

        // Removed messages are outlines. The same words typed by someone else are an ordinary message.
        await WaitFor(ui, "snap.messages.filter(m => m.removed).map(m => m.side + m.text).join('|') === 'out你刪除了訊息|in家裡群組收回了訊息' && document.querySelectorAll('.bubble.removed').length === 2", "removed messages");
        await WaitFor(ui, "[...document.querySelectorAll('.bubble.removed')].every(x => getComputedStyle(x).backgroundColor === 'rgba(0, 0, 0, 0)' && getComputedStyle(x).boxShadow.includes('inset')) && [...document.querySelectorAll('.bubble:not(.removed)')].every(x => getComputedStyle(x).backgroundColor !== 'rgba(0, 0, 0, 0)')", "removed messages are hollow");
        await Run(ui, "document.querySelector('.bubble.removed').scrollIntoView({ block: 'center' })");
        await SetDark(true);
        await CaptureUi("ui-removed.png");
        await SetDark(false);

        // Presence under the name, only once the recipient is confirmed.
        foreach (var pair in new[] { new[] { "5 分鐘前上線", "5 分鐘前在線" }, new[] { "目前在線上", "在線上" }, new[] { "2 小時前在線上", "2 小時前在線" },
            new[] { "Active 3m ago", "3 分鐘前在線" }, new[] { "Active now", "在線上" }, new[] { "最近上線", "最近上線" }, new[] { "端對端加密", "已核對聊天對象" }, new[] { "", "已核對聊天對象" } }) {
            await Run(web, "document.getElementById('presence').textContent = " + json.Serialize(pair[0]));
            await WaitFor(ui, "$('check').textContent === " + json.Serialize(pair[1]) + " && $('check').classList.contains('now') === " + (pair[1] == "在線上" ? "true" : "false") +
                " && $('chat-avatar').classList.contains('online') === " + (pair[1] == "在線上" ? "true" : "false"), "presence " + pair[0]);
        }
        await Run(web, "document.getElementById('presence').textContent = '目前在線上'");
        await WaitFor(ui, "$('check').textContent === '在線上' && $('check').querySelector('.safe').title === t('verified')", "presence with the recipient check");
        await CaptureUi("ui-presence.png");
        await Run(web, "document.getElementById('title').textContent = '別人'");
        await WaitFor(ui, "$('check').textContent === t('unverified') && $('check').classList.contains('warn') && !$('chat-avatar').classList.contains('online')", "no presence for an unconfirmed recipient");
        await Run(web, "document.getElementById('title').textContent = '家裡群組'");

        // Our own menu, filled from Facebook's. Closing it leaves the page as it was.
        await Run(web, "document.querySelector('.log').scrollTop = 1e6");
        await Run(ui, take + ".scrollIntoView({ block: 'center' })");
        await OpenMenu(take);
        await WaitFor(ui, "[...document.querySelectorAll('#actions .item')].map(x => x.textContent).join() === '複製,回覆,編輯,收回,釘選,檢舉,轉寄' && document.querySelectorAll('.reactions button:enabled').length === 6 && document.querySelectorAll('#actions .danger').length === 2", "menu content");
        await Expect("!!document.querySelector('.menu') && fixture.menus === 1 && fixture.menuTrusted === true && fixture.sent.length === 0", "Facebook's menu opened with a real click");
        await CaptureUi("ui-actions.png");
        await Run(ui, "$('scrim').click()");
        await WaitForIdle("menu closed");
        await Expect("(x => Math.abs(x.scrollHeight - x.clientHeight - x.scrollTop) < 3)(document.querySelector('.log'))", "page scrolled back");

        // Unsending asks here first. Cancelling does nothing.
        await OpenMenu(take);
        await ChooseAction("收回");
        await WaitForQuestion();
        await WaitFor(ui, "$('ask-title').textContent === '你想為誰收回這則訊息？' && [...document.querySelectorAll('.choice b')].map(x => x.textContent).join() === '為所有人收回,為你收回' && [...document.querySelectorAll('.choice input')].map(x => x.checked).join() === 'true,false' && [...document.querySelectorAll('#ask-foot button')].map(x => x.textContent).join() === '取消,移除' && document.activeElement.textContent === '取消' && document.querySelectorAll('#ask-foot .danger').length === 1", "question content");
        await CaptureUi("ui-ask.png");
        await Run(ui, "document.querySelector('#ask-foot .ghost').click()");
        await WaitForIdle("question cancelled");
        await OpenMenu(take);
        await ChooseAction("收回");
        await WaitForQuestion();
        await Run(ui, "$('ask').dispatchEvent(new Event('cancel', { cancelable: true }))");
        await WaitForIdle("question closed with Esc");
        await Expect("fixture.sent.length === 0 && localStorage.getItem('sent') === '0'", "cancelled questions did nothing");

        // Facebook keeps "everyone" although "only you" was chosen, or changes its question: never confirm.
        await Run(web, "fixture.stuckChoice = true");
        await OpenMenu(other);
        await ChooseAction("收回");
        await WaitForQuestion();
        await Run(ui, "document.querySelectorAll('.choice input')[1].click(); document.querySelector('#ask-foot .solid').click()");
        await WaitFor(ui, "!flow && !$('ask').open && panel && panel.kind === 'dialog'", "a choice that does not change shows Facebook's question");
        await Run(web, "fixture.stuckChoice = false; document.querySelector('.question').remove()");
        await WaitForIdle("after a stuck choice");
        await OpenMenu(other);
        await ChooseAction("收回");
        await WaitForQuestion();
        await Run(web, "document.querySelector('.question h2').textContent = '要刪除整個對話嗎？'");
        await Run(ui, "document.querySelector('#ask-foot .solid').click()");
        await WaitFor(ui, "!flow && !$('ask').open && panel && panel.kind === 'dialog'", "a changed question");
        await Run(web, "document.querySelector('.question').remove()");
        await WaitForIdle("after a changed question");
        await OpenMenu(other);
        await ChooseAction("收回");
        await WaitForQuestion();
        await Run(web, "document.getElementById('title').textContent = '別人'");
        await Run(ui, "document.querySelector('#ask-foot .solid').click()");
        await WaitFor(ui, "!flow && !$('ask').open", "recipient changed behind a question");
        await Run(web, "document.getElementById('title').textContent = '家裡群組'; document.querySelector('.question').remove()");
        await WaitForIdle("after the recipient changed");
        await Expect("fixture.sent.length === 0 && localStorage.getItem('sent') === '0'", "nothing was unsent by uncertain questions");

        // The same row now holds another message, before or while the menu is open.
        string item = await Value(ui, "snap.messages.find(m => m.text === '要收回的訊息').id"), want = await Value(ui, "signatureOf(snap.messages.find(m => m.text === '要收回的訊息'))");
        await Run(ui, "window.answers = []; host.addEventListener('message', e => { if (e.data.type === 'menu' || e.data.type === 'menuResult') answers.push(e.data.code); })");
        await Run(web, "fixture.swapRows('要收回的訊息', '另一則訊息'); fixture.menus = 0");
        await OpenMessageMenu(7001, Chat, Person, item, want);
        await WaitFor(ui, "answers.join() === 'messageChanged'", "row reused before opening");
        await Expect("fixture.menus === 0", "no menu for a reused row");
        await Run(web, "fixture.swapRows('要收回的訊息', '另一則訊息')");
        await Task.Delay(600);
        await OpenMenu(take);
        await Run(web, "fixture.swapRows('要收回的訊息', '另一則訊息')");
        await ChooseAction("收回");
        await WaitFor(ui, "!flow && !$('toast').hidden && $('toast').textContent.includes(pick(ACTION_ERRORS.messageChanged))", "row reused while open");
        await Run(web, "fixture.swapRows('要收回的訊息', '另一則訊息')");
        await Run(ui, "$('toast').hidden = true");
        await WaitForIdle("after a reused row");
        await Task.Delay(600);
        await OpenMenu(take);
        await Run(web, "document.getElementById('title').textContent = '別人'");
        await ChooseAction("收回");
        await WaitFor(ui, "!flow && !$('toast').hidden && $('toast').textContent.includes(pick(ACTION_ERRORS.stopped))", "recipient changed while open");
        await Run(web, "document.getElementById('title').textContent = '家裡群組'");
        await Run(ui, "$('toast').hidden = true; answers.length = 0; post({ cmd: 'menuPick', id: 99999, text: '收回' }); post({ cmd: 'dialogAnswer', id: 99999, signature: 'x', choice: 0, button: 1 }); post({ cmd: 'react', id: 99999, emoji: '❤' })");
        await WaitFor(ui, "answers.join() === 'failed,failed,failed'", "requests without an open menu");
        await WaitForIdle("after refused requests");
        await Expect("fixture.sent.length === 0 && localStorage.getItem('sent') === '0' && !document.querySelector('.question')", "refused requests did nothing");

        // Confirmed for "only you", exactly once, and shown as removed.
        await OpenMenu(take);
        await ChooseAction("收回");
        await WaitForQuestion();
        await Run(ui, "document.querySelectorAll('.choice input')[1].click(); document.querySelector('#ask-foot .solid').click(); document.querySelector('#ask-foot .solid').click()");
        await WaitForIdle("message unsent");
        await Expect("fixture.sent.length === 1 && fixture.sent[0].kind === 'unsend' && fixture.sent[0].who === 'me' && fixture.sent[0].about === '要收回的訊息' && fixture.sent[0].key === 't/1008'", "unsent the right message for the right people");
        await WaitFor(ui, "snap.messages.some(m => m.removed && m.text === '你收回了訊息') && document.querySelectorAll('.bubble.removed').length === 3", "unsent message shown as removed");
        await OpenMenu(theirs);
        await WaitFor(ui, "[...document.querySelectorAll('#actions .item')].map(x => x.textContent).join() === '複製,回覆,移除,釘選,檢舉,轉寄'", "menu of a received message");
        await ChooseAction("移除");
        await WaitForQuestion();
        await WaitFor(ui, "!document.querySelector('.choice') && $('ask-body').textContent.includes('只有你看不到這則訊息')", "question without choices");
        await Run(ui, "document.querySelector('#ask-foot .solid').click()");
        await WaitForIdle("received message removed");
        await Expect("fixture.sent.length === 2 && fixture.sent[1].kind === 'remove' && fixture.sent[1].about === '對方的訊息'", "removed the right message");

        // Reactions, including a chat that offers other ones.
        await OpenMenu(other);
        await Run(ui, "document.querySelectorAll('.reactions button')[2].click()");
        await WaitForIdle("reaction");
        await Expect("fixture.sent.length === 3 && fixture.sent[2].kind === 'react' && fixture.sent[2].emoji === '😮' && fixture.sent[2].about === '另一則訊息'", "reaction sent");
        await WaitFor(ui, "snap.messages.find(m => m.text === '另一則訊息').reaction === '😮'", "reaction shown");
        await Run(web, "fixture.reactSet = ['🔥', '🎉', '💯']");
        await OpenMenu(other);
        await Run(ui, "document.querySelectorAll('.reactions button')[0].click()");
        await WaitFor(ui, "!flow && reactions.join() === '🔥,🎉,💯' && $('toast').textContent.includes(t('newReactions'))", "other reactions");
        await WaitForIdle("other reactions read");
        await Expect("fixture.sent.length === 3", "no other reaction was chosen instead");
        await OpenMenu(other);
        await Run(ui, "document.querySelectorAll('.reactions button')[0].click()");
        await WaitForIdle("another reaction");
        await Expect("fixture.sent.length === 4 && fixture.sent[3].emoji === '🔥'", "reaction from the new list");
        await Run(web, "fixture.reactSet = null");
        await Run(ui, "reactions = ['❤️', '😆', '😮', '😢', '😠', '👍']; $('toast').hidden = true");

        // Pinning, pictures, and a reply written in our message box.
        await OpenMenu("document.querySelector('.picture').closest('.msg')");
        await WaitFor(ui, "[...document.querySelectorAll('#actions .item')].map(x => x.textContent).join() === '回覆,收回,釘選,檢舉,轉寄'", "menu of a picture");
        await ChooseAction("釘選");
        await WaitForIdle("picture pinned");
        await Expect("fixture.sent.length === 5 && fixture.sent[4].kind === 'pin' && fixture.sent[4].shape.join() === '1280,800'", "pinned the picture");
        await OpenMenu(other);
        await ChooseAction("回覆");
        await WaitFor(ui, "!flow && snap.reply && !$('replying').hidden && $('reply-title').textContent === '正在回覆 家裡群組' && document.activeElement === $('input')", "reply from our menu");
        await Expect("fixture.reply === true", "reply started on the page");
        await Run(ui, "$('reply-cancel').click()");
        await WaitFor(ui, "!snap.reply && $('replying').hidden", "reply cancelled");
        await WaitForIdle("after the reply");

        // Editing keeps the draft, cannot be sent as a new message, and saves in place.
        await Run(ui, "$('input').value = '原本的草稿'; $('input').dispatchEvent(new Event('input')); saveDraft()");
        await OpenMenu(edit);
        await ChooseAction("編輯");
        await WaitFor(ui, "!flow && editHere && $('input').value === '要編輯的訊息' && !$('replying').hidden && $('reply-title').textContent === t('editTitle') && $('reply-text').textContent === '要編輯的訊息' && $('like').hidden && $('attach').disabled && $('sticker').disabled && drafts.get('t/1008') === '原本的草稿'", "editing in our message box");
        if (await SendText(Chat, Person, "不可變成新訊息") != "draft") throw new Exception("sending while editing");
        await Run(ui, "$('input').value = '改好的訊息 ✓\\n第二行'; $('input').dispatchEvent(new Event('input'))");
        await CaptureUi("ui-edit.png");
        await Run(ui, "$('composer').requestSubmit()");
        await WaitFor(ui, "!sending && !editHere && snap.edit === null && $('input').value === '原本的草稿' && $('replying').hidden && snap.messages.some(m => m.text === '改好的訊息 ✓\\n第二行')", "edit saved and draft restored");
        await Expect("fixture.sent.length === 6 && (x => x.kind === 'edit' && x.about === '要編輯的訊息' && x.text === '改好的訊息 ✓\\n第二行')(fixture.sent[5]) && !document.querySelector('[role=textbox]').innerText.trim()", "edited in place");

        // Cancelling an edit, even if Facebook leaves its text behind.
        string edited = "[...document.querySelectorAll('.msg')].find(x => x.textContent.includes('改好的訊息'))";
        foreach (string keep in new[] { "false", "true" }) {
            await Run(web, "fixture.keepText = " + keep);
            await OpenMenu(edited);
            await ChooseAction("編輯");
            await WaitFor(ui, "!flow && editHere && $('input').value.includes('改好的訊息')", "editing again");
            await Run(ui, "$('input').value = '不要儲存'; $('input').dispatchEvent(new Event('input')); $('reply-cancel').click()");
            await WaitFor(ui, "!editHere && snap.edit === null && $('input').value === '原本的草稿' && $('replying').hidden", "edit cancelled");
            await Expect("!fixture.editing && !document.querySelector('[role=textbox]').innerText.trim() && fixture.sent.length === 6", "cancelled on the page, text left " + keep);
        }
        await Run(web, "fixture.keepText = false");

        // Facebook quietly stops editing but keeps the text: Enter would send a new message, so never press it.
        await OpenMenu(edited);
        await ChooseAction("編輯");
        await WaitFor(ui, "!flow && editHere && $('input').value.includes('改好的訊息')", "editing once more");
        await Run(ui, "$('input').value = '不可變成新訊息'; $('input').dispatchEvent(new Event('input'))");
        await Run(web, "fixture.dropEdit()");
        string dropped = await SaveEdit(Chat, Person, "不可變成新訊息");
        if (dropped != "editGone") throw new Exception("saving after editing ended: " + dropped);
        await WaitFor(ui, "!editHere && $('input').value === '原本的草稿' && !$('toast').hidden && $('toast').textContent.includes(t('editLost')) && $('toast').textContent.includes(t('copy'))", "changes can be copied");
        await Expect("fixture.sent.length === 6", "nothing was sent after editing ended");
        await Run(web, "document.querySelector('[role=textbox]').textContent = ''");
        await Run(ui, "$('toast').hidden = true; $('input').value = ''; $('input').dispatchEvent(new Event('input')); saveDraft()");

        // Facebook's longer steps still use its own window.
        foreach (string name in new[] { "檢舉", "轉寄" }) {
            await OpenMenu(other);
            await ChooseAction(name);
            await WaitForPanel("dialog");
            await Run(web, "document.querySelector('.question').remove()");
            await WaitForIdle(name + " closed");
        }

        // Without labels, then without any buttons.
        await Run(web, "fixture.noLabels = true; fixture.redraw()");
        await Task.Delay(2800);
        await OpenMenu(other);
        await WaitFor(ui, "flow.items.join() === '回覆,編輯,收回,釘選,檢舉' && flow.extras.join() === 'react'", "menu without labels");
        await Run(ui, "$('scrim').click()");
        await WaitForIdle("menu without labels closed");
        await Run(web, "fixture.noLabels = false; fixture.noHover = true; fixture.redraw()");
        await Task.Delay(2800);
        await WaitFor(ui, "canSend() && !!" + other, "no buttons");
        await Run(ui, "[..." + other + ".querySelectorAll('.acts button')].pop().click()");
        await WaitFor(ui, "flow && flow.stage === 'error' && flow.code === 'menuMissing' && $('actions').textContent.includes(t('otherMenu')) && $('actions').textContent.includes(t('copy'))", "options could not be read");
        await ChooseAction("改用 Facebook 的選單");
        await WaitForPanel("message");
        await Run(ui, "$('scrim').click()");
        await WaitForNoPanel("Facebook's menu closed");
        await Run(web, "fixture.noHover = false; fixture.redraw(); localStorage.setItem('sent', 0)");
        await Task.Delay(2800);

        // Hiding the window while a question is open answers nothing.
        await OpenMenu(other);
        await ChooseAction("收回");
        await WaitForQuestion();
        await HideToTray();
        if (ready || menuActive) throw new Exception("menu active in a hidden window");
        await RestoreWindow();
        await WaitFor(ui, "!flow && !$('ask').open && snap && !snap.cached && snap.verified && snap.active === 't/1008'", "after hiding during a question");
        await Expect("localStorage.getItem('sent') === '0' && fixture.sent.length === 0", "hiding answered nothing");
        await Run(ui, "openThread('t/1001')");
        await WaitFor(ui, "snap.active === 't/1001' && canSend()", "after message actions");
    }
    // Real mouse input on our own interface.
    private async Task Pointer(string type, Point at, bool down)
    {
        var mouse = new Dictionary<string, object> { { "type", type }, { "x", at.X }, { "y", at.Y }, { "buttons", down ? 1 : 0 } };
        if (type != "mouseMoved" || down) mouse["button"] = "left";
        if (type != "mouseMoved") mouse["clickCount"] = 1;
        await ui.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", json.Serialize(mouse));
    }
    private async Task<Point> StartHold()
    {
        await WaitFor(ui, "!press && !sending && !panel && canSend() && !$('like').hidden && !$('like').disabled && $('grown').hidden", "ready to hold");
        Point like;
        if (!ReadPoint(await Value(ui, "(r => Math.round(r.left + r.width / 2) + ',' + Math.round(r.top + r.height / 2))($('like').getBoundingClientRect())"), out like)) throw new Exception("emoji button position");
        await Pointer("mouseMoved", like, false);
        await Pointer("mousePressed", like, true);
        return like;
    }
    private async Task HoldUntilBig()
    {
        await WaitFor(web, "fixture.pressed === true", "official button held");
        await WaitFor(ui, "press && press.big && press.follow && !$('grown').hidden && parseFloat($('grown').style.fontSize) > 60", "emoji grows with the official one");
    }
    private async Task WaitForRelease(string what)
    {
        await WaitFor(ui, "!press && $('grown').hidden && !$('like').classList.contains('held') && snap && !snap.cached && canSend() && !$('input').readOnly && $('input').placeholder !== t('holdHint')", what);
        if (holdDown) throw new Exception("official button still held: " + what);
    }
    // Pictures line up with the text bubbles on their side, keep their shape, and have no empty space around them.
    private async Task TestPictures()
    {
        await Run(ui, "openThread('t/1007')");
        await WaitFor(ui, "snap.active === 't/1007' && snap.verified && document.querySelectorAll('.picture').length === 6 && [...document.querySelectorAll('.picture')].every(x => x.complete && x.naturalWidth > 0)", "pictures loaded");
        // Pictures finish loading after the chat is drawn. It must still open at the newest message without asking for older ones.
        await WaitFor(ui, "atBottom() && wantBottom && olderAt === 0", "picture chat opens at the bottom");
        await Task.Delay(400);
        string measure = "(() => { const box = x => x.getBoundingClientRect(), text = side => box(document.querySelector('.msg.' + side + ' .bubble'));" +
            "return [...document.querySelectorAll('.picture')].map(p => { const r = box(p), side = p.closest('.msg').classList.contains('out') ? 'out' : 'in', s = box(p.closest('.stack')), react = p.closest('.stack').querySelector('.reaction');" +
            "return { side, width: Math.round(r.width), height: Math.round(r.height), gap: Math.round(Math.abs(side === 'out' ? r.right - text('out').right : r.left - text('in').left))," +
            "empty: Math.round(s.width - r.width), shape: Math.abs(r.width / r.height - p.naturalWidth / p.naturalHeight) < 0.03, reaction: !react || (box(react).right <= r.right + 2 && box(react).left >= r.left) }; }); })()";
        string result = await Value(ui, "JSON.stringify(" + measure + ")");
        string wrong = await Run(ui, measure + ".filter(x => x.gap > 1 || x.empty > 1 || !x.shape || !x.reaction || x.width > 361 || x.height > 361).length");
        await CaptureUi("ui-pictures.png");
        if (wrong != "0") throw new Exception(wrong + " pictures are not lined up: " + result);
        if (await Run(ui, measure + ".map(x => x.width + 'x' + x.height).join() === '360x225,180x360,120x90,360x225,180x360,120x90'") != "true") throw new Exception("picture sizes: " + result);

        // A narrow window shrinks them without changing their shape or cutting them off.
        WindowState = FormWindowState.Normal;
        Rectangle bounds = Bounds;
        Size = new Size((int)(620 * DeviceDpi / 96F), bounds.Height);
        await Run(ui, "document.body.classList.add('reading')");
        await WaitFor(ui, "innerWidth < 820 && document.querySelector('.picture').getBoundingClientRect().width > 50", "pictures in a narrow window");
        await Task.Delay(400);
        wrong = await Run(ui, measure + ".filter(x => x.gap > 1 || x.empty > 1 || !x.shape || !x.reaction).length + [...document.querySelectorAll('.picture')].filter(x => x.getBoundingClientRect().left < document.getElementById('messages').getBoundingClientRect().left).length");
        result = await Value(ui, "JSON.stringify(" + measure + ")");
        await CaptureUi("ui-pictures-narrow.png");
        Bounds = bounds;
        if (wrong != "0") throw new Exception("pictures in a narrow window: " + result);
        // Stickers are shown as Facebook shows them, not as messages to open elsewhere.
        await Run(ui, "toBottom()");
        await WaitFor(ui, "snap.active === 't/1007' && snap.messages.filter(m => m.kind === 'sticker').length === 4 && !snap.messages.some(m => m.kind === 'other') && snap.messages.some(m => m.frames === 6) && document.querySelectorAll('.sticker img').length === 4 && [...document.querySelectorAll('.sticker img')].every(x => x.complete && x.naturalWidth > 0)", "stickers");
        string stickers = await Value(ui, "JSON.stringify(snap.messages.filter(m => m.kind === 'sticker').map(m => [m.side, m.width, m.height, m.cols || 1, m.rows || 1, m.frames || 1, !!(m.picture && m.picture.ref)]))");
        if (stickers != "[[\"in\",120,120,4,2,6,true],[\"out\",120,120,1,1,1,true],[\"in\",120,120,1,1,1,true],[\"out\",120,120,1,1,1,true]]") throw new Exception("stickers: " + stickers);
        string speed = await Value(ui, "String(snap.messages.find(m => m.frames === 6).interval)");
        if (Math.Abs(int.Parse(speed) - 80) > 25) throw new Exception("sticker speed: " + speed);
        await WaitFor(ui, "[...document.querySelectorAll('.sticker')].every(x => Math.round(x.getBoundingClientRect().width) === 120 && Math.round(x.getBoundingClientRect().height) === 120) && document.querySelector('.sticker:not(.single) img').getAnimations().length === (matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : 1) && !$('messages').textContent.includes('已附加一張貼圖') && !document.querySelector('#messages .chip')", "stickers drawn");
        await CaptureUi("ui-stickers.png");
        await Run(ui, "openThread('t/1001')");
        await WaitFor(ui, "snap.active === 't/1001' && snap.verified", "after pictures");
        // A voice message draws on a canvas too, but it is not a sticker.
        await WaitFor(ui, "snap.messages.filter(m => m.kind === 'other').length === 1 && !snap.messages.some(m => m.kind === 'sticker')", "voice message is not a sticker");
    }
    private async Task TestHold()
    {
        const string Chat = "t/1001", Person = "王小明";
        await WaitForNoPanel("before holding");
        await WaitFor(ui, "snap.active === 't/1001' && snap.grow === true && $('like').textContent === '🎉' && $('like').title === t('likeHold').replace('{0}', '🎉')", "button can grow");
        await Run(web, "fixture.sent.length = 0; fixture.presses = 0; localStorage.setItem('sent', 0)");

        // A short press is unchanged and never touches the official button.
        Point like = await StartHold();
        await Task.Delay(90);
        await Pointer("mouseReleased", like, false);
        await WaitFor(web, "fixture.sent.length === 1", "short press");
        await WaitForRelease("after a short press");
        await Expect("fixture.sent.length === 1 && fixture.sent[0].text === '🎉' && !fixture.sent[0].kind && fixture.presses === 0", "short press sends the normal size once");

        // The longer it is held, the bigger Facebook sends it.
        like = await StartHold();
        await HoldUntilBig();
        await WaitFor(ui, "$('like').classList.contains('held') && $('input').readOnly && $('input').placeholder === t('holdHint')", "hint while holding");
        await Task.Delay(1000);
        await CaptureUi("ui-hold.png");
        await Pointer("mouseReleased", like, false);
        await WaitForRelease("after the biggest size");
        await Expect("fixture.sent.length === 2 && fixture.presses === 1 && !fixture.pressed && (x => x.kind === 'official-quick' && x.size === 128 && x.trusted && x.key === 't/1001' && x.title === '王小明' && !x.reply)(fixture.sent[1])", "biggest size sent once");
        await WaitFor(ui, "(m => m.kind === 'text' && m.side === 'out' && m.text === '🎉' && m.size === 128)(snap.messages[snap.messages.length - 1]) && [...document.querySelectorAll('.bubble.big')].pop().style.fontSize === '128px' && $('toast').hidden", "biggest size shown");
        like = await StartHold();
        await WaitFor(web, "fixture.pressed === true", "second press");
        await Task.Delay(620);
        await Pointer("mouseReleased", like, false);
        await WaitForRelease("after the middle size");
        await Expect("fixture.sent.length === 3 && fixture.sent[2].size === 64", "middle size");
        await CaptureUi("ui-big-emoji.png");

        // Moving away, Esc or a changed recipient cancels. Nothing is sent, not even the normal size.
        like = await StartHold();
        await HoldUntilBig();
        await Pointer("mouseMoved", new Point(like.X - 300, like.Y - 200), true);
        await WaitForRelease("moved away");
        await Pointer("mouseReleased", new Point(like.X - 300, like.Y - 200), false);
        like = await StartHold();
        await Task.Delay(100);
        await Pointer("mouseMoved", new Point(like.X - 300, like.Y - 200), true);
        await Pointer("mouseReleased", new Point(like.X - 300, like.Y - 200), false);
        like = await StartHold();
        await HoldUntilBig();
        foreach (string type in new[] { "keyDown", "keyUp" })
            await ui.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", "{\"type\":\"" + type + "\",\"key\":\"Escape\",\"code\":\"Escape\",\"windowsVirtualKeyCode\":27}");
        await WaitForRelease("Esc");
        await Pointer("mouseReleased", like, false);
        like = await StartHold();
        await HoldUntilBig();
        await Run(web, "document.getElementById('title').textContent = '別人'");
        await Pointer("mouseReleased", like, false);
        await WaitFor(ui, "!press && $('grown').hidden && !$('toast').hidden && $('toast').textContent.includes(pick(ERRORS.recipient))", "recipient changed while holding");
        await Run(web, "document.getElementById('title').textContent = '王小明'");
        await Run(ui, "$('toast').hidden = true");
        await WaitForRelease("recipient back");
        await Task.Delay(500);
        await Expect("fixture.sent.length === 3 && !fixture.pressed && localStorage.getItem('sent') === '3' && fixture.presses === 5", "cancelled holds sent nothing");

        // Clicks on the page work normally again after a cancelled hold.
        await Run(ui, "$('sticker').click()");
        await WaitForPanel("picker");
        await Run(ui, "$('scrim').click()");
        await WaitForNoPanel("picker after a cancelled hold");
        await Task.Delay(400);

        // A page that ignores leaving and sends on any later release: reload it, so no later click can send.
        await Run(web, "fixture.anywhere = true; window.oldPage = true");
        like = await StartHold();
        await HoldUntilBig();
        await Pointer("mouseMoved", new Point(like.X - 300, like.Y - 200), true);
        await Pointer("mouseReleased", new Point(like.X - 300, like.Y - 200), false);
        await WaitFor(web, "!window.oldPage && window.fixture && fixture.release", "page reloaded after an uncertain cancel");
        await WaitForRelease("after reloading");
        await WaitForNoPanel("before clicking after a reload");
        await Run(ui, "$('sticker').click()");
        await WaitForPanel("picker");
        await Run(ui, "$('scrim').click()");
        await WaitForNoPanel("picker after a reload");
        await Expect("localStorage.getItem('sent') === '3' && fixture.sent.length === 0 && fixture.presses === 0", "nothing sent by a later click");

        // Refused without pressing anything.
        var never = new TaskCompletionSource<bool>();
        if (await HoldEmoji(901, Chat, "別人", false, never.Task) != "recipient" || await HoldEmoji(902, "t/1003", "林美玲", false, never.Task) != "thread" ||
            await HoldEmoji(903, "../x", Person, false, never.Task) != "failed" || await HoldEmoji(904, Chat, Person, true, never.Task) != "replyGone") throw new Exception("hold for the wrong chat");
        await Run(web, "document.querySelector('[role=textbox]').textContent = '官方草稿'");
        string draft = await HoldEmoji(905, Chat, Person, false, never.Task);
        await Run(web, "document.querySelector('[role=textbox]').textContent = ''");
        NoteUpload(new string[0]);
        string uploading = await HoldEmoji(906, Chat, Person, false, never.Task);
        uploadUntil = uploadLimit = DateTime.MinValue;
        var cancelled = new TaskCompletionSource<bool>();
        cancelled.SetResult(false);
        if (draft != "draft" || uploading != "holdBusy" || await HoldEmoji(907, Chat, Person, false, cancelled.Task) != "cancelled") throw new Exception("refused holds: " + draft + " " + uploading);
        await Expect("fixture.presses === 0 && localStorage.getItem('sent') === '3'", "refused holds pressed nothing");

        // A reply can be a big emoji too.
        await WaitForNoPanel("before a big reply");
        await Run(ui, FacebookMenu);
        await WaitForPanel("message");
        await Run(web, "fixture.startReply()");
        await WaitFor(ui, "!panel && snap.reply && !$('replying').hidden", "reply before holding");
        like = await StartHold();
        await HoldUntilBig();
        await Pointer("mouseReleased", like, false);
        await WaitForRelease("big reply");
        await Expect("fixture.sent.length === 1 && fixture.sent[0].kind === 'official-quick' && fixture.sent[0].reply === true", "big reply");
        await WaitFor(ui, "!snap.reply && $('replying').hidden", "reply finished");

        // The thumbs-up is a drawing without an emoji picture.
        await Run(ui, "openThread('t/1003')");
        await WaitFor(ui, "snap.active === 't/1003' && canSend() && snap.grow && $('like').textContent === '👍'", "thumbs-up button");
        like = await StartHold();
        await HoldUntilBig();
        await Task.Delay(1000);
        await Pointer("mouseReleased", like, false);
        await WaitForRelease("big thumbs-up");
        await Expect("fixture.sent.length === 2 && fixture.sent[1].key === 't/1003' && fixture.sent[1].size === 128", "big thumbs-up");
        await WaitFor(ui, "(m => m.kind === 'text' && m.side === 'out' && m.text === '👍' && m.size >= 120)(snap.messages[snap.messages.length - 1])", "big thumbs-up shown");

        // Without the official button, holding is the same as a normal press.
        await Run(ui, "openThread('t/1001')");
        await WaitFor(ui, "snap.active === 't/1001' && canSend()", "back to the first chat");
        await Run(web, "fixture.noQuick = true; fixture.redraw(); fixture.sent.length = 0; fixture.presses = 0");
        await Task.Delay(2800);
        await WaitFor(ui, "canSend() && snap.grow === false && $('like').textContent === '👍' && $('like').title === t('like').replace('{0}', '👍')", "no button to hold");
        like = await StartHold();
        await Task.Delay(800);
        await Pointer("mouseReleased", like, false);
        await WaitFor(web, "fixture.sent.length === 1", "normal press");
        await WaitForRelease("normal press");
        await Expect("fixture.sent.length === 1 && fixture.sent[0].text === '👍' && fixture.presses === 0", "normal press without the official button");
        await Run(web, "fixture.noQuick = false; fixture.redraw()");
        await Task.Delay(2800);

        // Hiding the window while holding.
        await Run(web, "localStorage.setItem('sent', 0)");
        like = await StartHold();
        await HoldUntilBig();
        await HideToTray();
        if (ready || holdDown || holdEnd != null && !holdEnd.Task.IsCompleted) throw new Exception("still holding in a hidden window");
        await RestoreWindow();
        await WaitFor(ui, "!press && $('grown').hidden && snap && !snap.cached && snap.verified && snap.active === 't/1001'", "after hiding while holding");
        await Expect("localStorage.getItem('sent') === '0' && fixture.sent.length === 0", "hiding sent nothing");
    }

    private async Task TestQuickOpen()
    {
        string saved = Path.GetFullPath(Path.Combine(dataRoot, "saved.bin"));
        foreach (string key in new[] { "e2ee/t/2002", "t/1001" }) {
            await Run(ui, "openThread('" + key + "')");
            await WaitFor(ui, "snap.active === '" + key + "' && snap.verified", "visit " + key);
        }
        await WaitFor(ui, "document.querySelector('.picture') && document.querySelector('.picture').naturalWidth > 100", "picture before saving");

        // Switching back to a chat seen before shows it at once, never another chat's messages.
        await Run(ui, "window.leaks = 0; new MutationObserver(() => { if (activeKey() === 'e2ee/t/2002' && $('messages').textContent.includes('討論一下簡報')) window.leaks++; }).observe(document.body, { childList: true, subtree: true }); openThread('e2ee/t/2002')");
        if (await Run(ui, "!!pending && shownKey === 'e2ee/t/2002' && $('messages').textContent.includes('記得帶雨衣') && $('send').disabled && !$('check').classList.contains('ok') && !document.querySelector('.older')") != "true")
            throw new Exception("seen chat is not shown at once: " + await Run(ui, "$('messages').textContent"));
        await WaitFor(ui, "!pending && snap.active === 'e2ee/t/2002' && snap.verified && !!document.querySelector('.older')", "seen chat becomes live");
        await Run(ui, "openThread('t/1001')");
        await WaitFor(ui, "snap.active === 't/1001' && snap.verified", "back to the first chat");
        if (await Run(ui, "window.leaks") != "0") throw new Exception("messages shown under the wrong chat");

        // The copy on disk must not be readable.
        await HideToTray();
        if (!File.Exists(saved) || store.HasContent) throw new Exception("saved copy after hiding");
        byte[] raw = File.ReadAllBytes(saved);
        string asUtf8 = Encoding.UTF8.GetString(raw), asUtf16 = Encoding.Unicode.GetString(raw);
        if (asUtf8.Contains("王小明") || asUtf16.Contains("王小明") || asUtf8.Contains("threads") || (raw[0] == 0x1f && raw[1] == 0x8b)) throw new Exception("saved copy is not encrypted");
        DateTime written = File.GetLastWriteTimeUtc(saved);

        // A page that takes four seconds: the saved chats show first and nothing can be sent from them.
        fixtureDelay = 4000;
        lastChatUrl = Home;   // As after restarting the app: the chat comes from the copy.
        drafts.Clear();
        Task restoring = RestoreWindow();
        await restoring;
        await WaitFor(ui, "snap && snap.cached && snap.active === 't/1001' && document.querySelectorAll('.thread').length === 8 && document.querySelectorAll('.msg').length > 8", "saved chats shown");
        for (int i = 0; i < 20 && shownAfter == 0; i++) await Task.Delay(50);
        if (liveAfter != 0 || shownAfter == 0 || shownAfter > 1500) throw new Exception("saved chats were not first: " + shownAfter + " / " + liveAfter);
        await WaitFor(ui, "document.querySelector('.picture').naturalWidth > 100 && document.querySelector('.thread .avatar img').naturalWidth > 0 && $('check').textContent === t('saved') && !$('input').readOnly", "saved pictures and status");
        await Run(ui, "$('input').value = '更新前先打的字'; $('input').dispatchEvent(new Event('input')); $('composer').requestSubmit(); openTool('sticker'); openTool('voice'); submit('👍'); document.querySelector('.msg .acts button:last-of-type').click()");
        if (await Run(ui, "!sending && !panel && $('send').disabled && $('scrim').hidden && $('input').value === '更新前先打的字'") != "true") throw new Exception("saved chats must be display-only");
        if (await SendText("t/1001", "王小明", "不可從保存內容送出") == "ok") throw new Exception("sent before the page was ready");
        await Run(ui, "$('toast').hidden = true");
        await CaptureUi("ui-saved.png");
        await WaitFor(ui, "snap && !snap.cached && snap.active === 't/1001' && snap.verified && !$('send').disabled && $('input').value === '更新前先打的字'", "live chat takes over and keeps the text");
        if (web.CoreWebView2.Source != Home + "t/1001/") throw new Exception("did not reopen the last chat: " + web.CoreWebView2.Source);
        if (await Run(web, "fixture.sent.length") != "0") throw new Exception("something was sent by itself");
        quickResult = shownAfter + " ms, live after " + liveAfter + " ms with a 4000 ms page delay";
        await Run(ui, "$('input').value = ''; $('input').dispatchEvent(new Event('input')); saveDraft()");

        // Choosing another saved chat while the page is still loading opens that one.
        await HideToTray();
        await RestoreWindow();
        await WaitFor(ui, "snap && snap.cached && !!threadOf('e2ee/t/2002')", "saved chats again");
        await Run(ui, "openThread('e2ee/t/2002')");
        if (await Run(ui, "shownKey === 'e2ee/t/2002' && $('chat-name').textContent === '週末爬山團' && $('messages').textContent.includes('記得帶雨衣') && $('send').disabled") != "true") throw new Exception("saved chat choice");
        await WaitFor(ui, "snap && !snap.cached && !pending && snap.active === 'e2ee/t/2002' && snap.verified && !$('messages').textContent.includes('討論一下簡報')", "chosen chat becomes live");
        fixtureDelay = 0;

        // A damaged copy is ignored and replaced.
        await HideToTray();
        File.WriteAllBytes(saved, new byte[] { 1, 2, 3, 4, 5 });
        if (store.Read() != null) throw new Exception("damaged copy was read");
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "start with a damaged copy");
        await SaveStore();
        if (store.Read() == null || File.GetLastWriteTimeUtc(saved) < written) throw new Exception("damaged copy was not replaced");

        // A copy from an older version is ignored.
        string current = store.Serialize();
        store.Write(current.Replace("\"version\":" + ChatStore.Version, "\"version\":" + (ChatStore.Version - 1)), store.Generation);
        if (store.Read() != null) throw new Exception("copy from an older version was read");
        store.Write(current, store.Generation);
        if (store.Read() == null) throw new Exception("current copy was not read");

        // Limits, and nothing is written after the copy was deleted.
        var large = new ChatStore(saved + ".test");
        for (int chat = 0; chat < ChatStore.MaxChats + 5; chat++) {
            var messages = new object[100];
            for (int i = 0; i < messages.Length; i++) messages[i] = new Dictionary<string, object> { { "id", i + ".0" }, { "kind", "text" }, { "text", "m" + i } };
            large.Keep(new Dictionary<string, object> { { "page", "messages" }, { "active", "t/" + chat }, { "name", "n" }, { "verified", chat != 3 }, { "loading", false },
                { "threads", new object[] { new Dictionary<string, object> { { "key", "t/" + chat }, { "name", "n" } } } }, { "messages", messages } });
        }
        var kept = json.DeserializeObject(large.Serialize()) as IDictionary<string, object>;
        var keptChats = (object[])kept["chats"];
        var newest = (IDictionary<string, object>)keptChats[0];
        var newestMessages = (object[])newest["messages"];
        if (keptChats.Length != ChatStore.MaxChats || (string)newest["key"] != "t/16" || newestMessages.Length != ChatStore.MaxMessages ||
            (string)((IDictionary<string, object>)newestMessages[39])["text"] != "m99" || (string)((IDictionary<string, object>)newestMessages[0])["id"] != "c60.0") throw new Exception("saved copy limits");
        int before = large.Generation;
        string late = large.Serialize();
        large.Delete();
        large.Write(late, before);
        if (File.Exists(saved + ".test")) throw new Exception("copy written after it was deleted");

        // Turning it off deletes the copy at once and stops saving.
        await Run(ui, "post({ cmd: 'quick' })");
        await WaitFor(ui, "state.quick === false && !known.size", "quick open off");
        if (File.Exists(saved)) throw new Exception("copy left after turning quick open off");
        await HideToTray();
        if (File.Exists(saved)) throw new Exception("saved while quick open is off");
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified && state.quick === false", "normal start");
        await Run(ui, "post({ cmd: 'quick' })");
        await WaitFor(ui, "state.quick === true", "quick open on");
        for (int i = 0; i < 100 && !File.Exists(saved); i++) await Task.Delay(100);
        if (!File.Exists(saved)) throw new Exception("not saved after turning quick open back on");

        // Signing out deletes it too.
        web.CoreWebView2.Navigate("https://www.facebook.com/login/");
        for (int i = 0; i < 60 && !official; i++) await Task.Delay(100);
        await WaitFor(ui, "snap.page === 'login' && !known.size && !document.querySelector('.thread') && !document.querySelector('.msg')", "saved chats removed at sign-out");
        if (File.Exists(saved) || store.HasContent) throw new Exception("copy left after signing out");
        web.CoreWebView2.Navigate(Home + "t/1001/");
        for (int i = 0; i < 60 && official; i++) await Task.Delay(100);
        await WaitFor(ui, "snap.page === 'messages' && snap.active === 't/1001' && snap.verified && state.kind === 'ok'", "chats after signing in again");
    }

    // Times the first start, reopening after the page was freed, and opening a paused page. One line per start.
    private async Task<string> TestStartup()
    {
        var report = new StringBuilder(AllPhases() + "\n");
        await WaitFor(ui, "snap && snap.verified", "chats");
        if (splash.Visible) throw new Exception("drawn layout still covers the interface");
        await CheckLayout();
        int keep = warmMinutes;
        for (int round = 0; round < 5; round++) {
            warmMinutes = round < 3 ? 0 : 30;
            await HideToTray();
            var clock = Stopwatch.StartNew();
            await RestoreWindow();
            long restored = clock.ElapsedMilliseconds;
            await WaitFor(ui, "snap && !snap.cached && snap.verified", "live after reopening");
            report.Append(Phases() + " · restore call " + restored + " · ready to send " + clock.ElapsedMilliseconds + "\n");
            if (splash.Visible) throw new Exception("drawn layout left after reopening");
        }
        warmMinutes = keep;
        report.Append("visible: " + MeasureMemory());
        // The drawn layout next to the interface's own first paint, to compare by eye.
        using (var bitmap = new Bitmap(content.ClientSize.Width, content.ClientSize.Height)) {
            using (var g = Graphics.FromImage(bitmap)) splash.Render(g, bitmap.Size);
            bitmap.Save(Path.Combine(dataRoot, "..", "splash.png"), ImageFormat.Png);
        }
        await Run(ui, "snap = null; latest = null; known.clear(); savedThreads = []; state.kind = 'busy'; render()");
        await CaptureUi("ui-skeleton.png");
        await Run(ui, "post({ cmd: 'ready' })");
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "chats after the skeleton");
        return report.ToString();
    }
    // The drawn layout must line up with the interface, or the switch would jump.
    private async Task CheckLayout()
    {
        string raw = await Value(ui, "(() => { const r = e => e.getBoundingClientRect(), list = r(document.querySelector('.list')), chat = r(document.querySelector('.chat')), rail = r($('tab-chat')), search = r(document.querySelector('.search')), filter = r($('f-all')), threads = r($('threads'));" +
            " return [rail.left, rail.top, list.left, list.top, list.width, list.height, chat.left, chat.width, search.left, search.top, search.width, filter.left, filter.top, filter.width, filter.height, threads.top + 2, innerWidth, innerHeight].map(n => Math.round(n * 100) / 100).join(','); })()");
        string[] parts = raw.Split(',');
        var real = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++) real[i] = Single.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
        float[] drawn = Splash.Positions(real[16], real[17], english);
        for (int i = 0; i < drawn.Length; i++)
            if (Math.Abs(drawn[i] - real[i]) > 1.5f)
                throw new Exception("drawn layout differs at " + i + ": interface " + raw + " / drawn " + String.Join(",", Array.ConvertAll(drawn, n => n.ToString(System.Globalization.CultureInfo.InvariantCulture))));
    }

    // Hiding pauses the page for a while instead of unloading it, so opening again is instant.
    private async Task<string> TestWarm()
    {
        // The menu goes through 30 minutes, until exit and not at all, and remembers the choice.
        string file = Path.Combine(dataRoot, "warm.txt");
        warmMinutes = 0;
        foreach (string want in new[] { "30", "always", "off", "30" }) {
            string expect = want == "30" ? "30" : want == "always" ? "-1" : "0";
            await Run(ui, "openMenu(); [...$('menu').querySelectorAll('button')].find(b => b.querySelector('use').getAttribute('href') === '#i-clock').click()");
            await WaitFor(ui, "state.warm === " + expect + " && !$('toast').hidden && $('menu').hidden", "after hiding: " + want);
            if (File.ReadAllText(file).Trim() != want || LoadWarm() != Int32.Parse(expect) || warmMinutes != Int32.Parse(expect)) throw new Exception("after-hiding choice not saved: " + want);
        }
        await Run(ui, "openMenu()");
        if (await Run(ui, "$('menu').textContent.includes(t('warmSome'))") != "true") throw new Exception("menu does not show the choice");
        await Run(ui, "closeMenu(); $('toast').hidden = true");

        // A send that has started finishes before the page is paused.
        await WaitFor(ui, "snap && snap.verified && snap.active === 't/1001'", "chat before pausing");
        await Run(ui, "$('input').value = '暫停前的草稿'; $('input').dispatchEvent(new Event('input')); saveDraft()");
        for (int i = 0; i < 30 && !drafts.ContainsValue("暫停前的草稿"); i++) await Task.Delay(100);
        string visible = MeasureMemory();
        uint browser = web.CoreWebView2.BrowserProcessId;
        Task<string> sending = SendText("t/1001", "王小明", "暫停時送出");
        Task hiding = HideToTray();
        await Task.WhenAll(sending, hiding);
        if (sending.Result != "ok" || !ready || !warm || !web.CoreWebView2.IsSuspended || environment == null)
            throw new Exception("hiding did not pause the page after sending: " + sending.Result + ", ready " + ready + ", kept " + warm + ", " + pauseResult + ", suspended " + web.CoreWebView2.IsSuspended);
        if (!warmTimer.Enabled || warmTimer.Interval < 29 * 60000) throw new Exception("no time limit while paused");
        // Nothing wakes the paused page while the window is hidden.
        await Task.Delay(6000);
        if (!web.CoreWebView2.IsSuspended || !ready) throw new Exception("paused page woke up while hidden");
        string paused = MeasureMemory();

        // Opening again shows the same page at once: no reload, the same browser, typing kept.
        ulong loads = navigation;
        var clock = Stopwatch.StartNew();
        await RestoreWindow();
        long restored = clock.ElapsedMilliseconds;
        await WaitFor(ui, "snap && !snap.cached && snap.verified && snap.active === 't/1001' && $('input').value === '暫停前的草稿' && $('messages').textContent.includes('暫停時送出')", "live at once after resuming");
        long live = clock.ElapsedMilliseconds;
        if (web.CoreWebView2.IsSuspended || web.CoreWebView2.BrowserProcessId != browser || navigation != loads || warm || warmTimer.Enabled)
            throw new Exception("resuming reloaded the page or left it paused");
        if (live > 1500) throw new Exception("resuming took " + live + " ms");
        if (await Run(web, "fixture.sent.length") != "1") throw new Exception("something else was sent around pausing");
        if (!Text.EndsWith("Messenger Window") || Text.StartsWith("已暫停")) throw new Exception("title after resuming: " + Text);
        await Run(ui, "$('input').value = ''; $('input').dispatchEvent(new Event('input')); saveDraft()");

        // When the time runs out the page is unloaded, as before.
        await HideToTray();
        if (!warm) throw new Exception("not paused the second time");
        warmTimer.Stop(); warmTimer.Interval = 300; warmTimer.Start();
        for (int i = 0; i < 60 && (ready || environment != null); i++) await Task.Delay(100);
        if (ready || environment != null || warm || Visible) throw new Exception("page kept after the time ran out");
        await Task.Delay(1000);
        string freed = MeasureMemory();
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "reloaded after the time ran out");

        // Until exit: paused with no time limit.
        warmMinutes = -1;
        await HideToTray();
        if (!warm || warmTimer.Enabled || !web.CoreWebView2.IsSuspended) throw new Exception("kept until exit");
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "open after keeping");

        // Opened again while it was being paused: shown and running.
        warmMinutes = 30;
        Task hide = HideToTray(), show = RestoreWindow();
        await Task.WhenAll(hide, show);
        await Task.Delay(500);
        if (!Visible || !ready || warm || web.CoreWebView2.IsSuspended || warmTimer.Enabled) throw new Exception("opened while pausing: visible " + Visible + ", paused " + warm);
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "running after opening while pausing");

        // Not at all: freed at once, as before.
        warmMinutes = 0;
        await HideToTray();
        if (ready || warm || environment != null) throw new Exception("not freed at once");
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "after freeing at once");
        return "opened in " + live + " ms (restore call " + restored + " ms); visible " + visible + "; paused " + paused + "; freed " + freed;
    }

    private string BootValue()
    {
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(BootKey)) return key == null ? null : key.GetValue(BootName) as string;
    }
    private async Task ClickBoot(string want, string note)
    {
        await Run(ui, "$('toast').hidden = true; openMenu(); [...$('menu').querySelectorAll('button')].find(b => b.querySelector('use').getAttribute('href') === '#i-sunrise').click()");
        await WaitFor(ui, "state.boot === " + want + " && !$('toast').hidden && $('toast').textContent.includes(t('" + note + "')) && $('menu').hidden", "startup option " + want);
    }
    private async Task<string> TestBoot()
    {
        // The menu writes and removes one value, here in a test key. Task Manager's "off" counts as off.
        using (var software = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software", true)) software.DeleteSubKeyTree("MessengerWindowTest", false);
        if (BootKey.IndexOf("MessengerWindowTest", StringComparison.Ordinal) < 0) throw new Exception("test uses the real startup list");
        bootOn = BootEnabled(); PushState();
        if (bootOn) throw new Exception("startup option on without a value");
        await ClickBoot("true", "bootOnNote");
        if (BootValue() != BootCommand || !BootCommand.EndsWith("MessengerWindow.exe\" --background", StringComparison.Ordinal)) throw new Exception("startup value: " + BootValue());
        await Run(ui, "openMenu()");
        if (await Run(ui, "$('menu').textContent.includes(t('bootOn'))") != "true") throw new Exception("menu does not show the startup option as on");
        await Run(ui, "closeMenu()");
        using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(BootApprovedKey)) key.SetValue(BootName, new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, Microsoft.Win32.RegistryValueKind.Binary);
        if (BootEnabled()) throw new Exception("Task Manager's off mark ignored");
        bootOn = BootEnabled(); PushState();
        await ClickBoot("true", "bootOnNote");
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(BootApprovedKey)) if (key.GetValue(BootName) != null) throw new Exception("off mark kept after turning on");
        // Another copy of the program in the value is off here; turning it on points at this copy.
        using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(BootKey)) key.SetValue(BootName, "\"C:\\Elsewhere\\MessengerWindow.exe\" --background");
        if (BootEnabled()) throw new Exception("another copy counted as on");
        bootOn = BootEnabled(); PushState();
        await ClickBoot("true", "bootOnNote");
        if (BootValue() != BootCommand) throw new Exception("not pointed at this copy");
        await ClickBoot("false", "bootOffNote");
        if (BootValue() != null || BootEnabled()) throw new Exception("value kept after turning off");
        await Run(ui, "$('toast').hidden = true");

        // Prepared while hidden: paused and kept until the first open, although the choice after hiding frees at once.
        warmMinutes = 0;
        await HideToTray();
        if (ready || environment != null) throw new Exception("not freed before preparing");
        await PrepareInBackground(0, 20000);
        if (Visible || !ready || !warm || !web.CoreWebView2.IsSuspended || warmUntil != DateTime.MaxValue || warmTimer.Enabled || bootResult != "paused")
            throw new Exception("not prepared and paused: " + bootResult + ", ready " + ready + ", paused " + warm + ", " + pauseResult);
        uint browser = web.CoreWebView2.BrowserProcessId; ulong loads = navigation;
        var clock = Stopwatch.StartNew();
        await RestoreWindow();
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "live after a prepared open");
        long live = clock.ElapsedMilliseconds;
        if (warm || web.CoreWebView2.IsSuspended || web.CoreWebView2.BrowserProcessId != browser || navigation != loads) throw new Exception("prepared page reloaded or stayed paused");
        if (live > 1500) throw new Exception("prepared open took " + live + " ms");

        // Not readable in time (slow or signed out): freed, as if hidden.
        await HideToTray();
        fixtureDelay = 3000;
        await PrepareInBackground(0, 1000);
        fixtureDelay = 0;
        await Task.Delay(3500);   // The slow answer arrives for a page that is gone.
        if (ready || environment != null || warm || !bootResult.StartsWith("not ready", StringComparison.Ordinal)) throw new Exception("kept a page that was not ready: " + bootResult);
        // Opened while preparing, and before it started: shown and running, loaded once.
        Task prep = PrepareInBackground(0, 20000);
        await Task.Delay(150);
        await RestoreWindow();
        await prep;
        if (!Visible || !ready || warm || bootResult != "opened while preparing") throw new Exception("opened while preparing: " + bootResult);
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "live after opening while preparing");
        loads = navigation;
        await HideToTray();
        prep = PrepareInBackground(1500, 20000);
        await RestoreWindow();
        await prep;
        await WaitFor(ui, "snap && !snap.cached && snap.verified", "live after opening before preparing");
        if (!Visible || warm || bootResult != "opened first") throw new Exception("opened before preparing: " + bootResult);
        using (var software = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Software", true)) software.DeleteSubKeyTree("MessengerWindowTest", false);
        return "menu writes and removes the value, Task Manager's off, another copy, prepared while hidden and opened in " + live + " ms, freed when not ready, opened while or before preparing";
    }
    // Run with --smoke-test --background: the real start at sign-in, never shown until opened.
    private async Task TestHiddenStart()
    {
        try {
            if (everShown || Visible) throw new Exception("window shown at sign-in");
            if (bootResult != "paused" || !ready || !warm || !web.CoreWebView2.IsSuspended || warmUntil != DateTime.MaxValue || warmTimer.Enabled || !tray.Visible)
                throw new Exception("not prepared and paused: " + bootResult + ", ready " + ready + ", paused " + warm + ", " + pauseResult);
            string paused = MeasureMemory();
            // A second start at sign-in leaves this one alone.
            using (var second = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--smoke-test --background") { UseShellExecute = false })) {
                if (!second.WaitForExit(15000)) { second.Kill(); throw new Exception("second start at sign-in kept running"); }
            }
            await Task.Delay(800);
            if (Visible || !warm || !web.CoreWebView2.IsSuspended) throw new Exception("second start at sign-in woke the window");
            // Opened from the tray or a shortcut: the same page at once.
            uint browser = web.CoreWebView2.BrowserProcessId; ulong loads = navigation;
            var clock = Stopwatch.StartNew();
            showSignal.Set();
            await WaitFor(ui, "snap && !snap.cached && snap.verified && snap.active === 't/1001'", "live after the first open");
            long live = clock.ElapsedMilliseconds;
            if (!Visible || warm || web.CoreWebView2.IsSuspended || web.CoreWebView2.BrowserProcessId != browser || navigation != loads) throw new Exception("first open reloaded or stayed paused");
            if (live > 1500) throw new Exception("first open took " + live + " ms");
            for (int i = 0; i < 50 && !placementReady; i++) await Task.Delay(50);
            await Task.Delay(1600);
            if (!everShown || !placementReady || splash.Visible) throw new Exception("window not placed or start drawing left on");
            await CaptureUi("ui-after-boot.png");
            // After the first open, hiding follows the usual choice again.
            await HideToTray();
            if (ready || warm || environment != null) throw new Exception("kept after the first open although the choice frees at once");
            FinishTest("PARTIAL: start at sign-in only\nhidden start: prepared and paused without showing, second start ignored, first open " + live + " ms with the same page, then the usual choice; paused " + paused + "\n" + AllPhases());
        }
        catch (Exception error) { FinishTest("FAIL: " + error.ToString()); }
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
            web.CoreWebView2.Navigate(Home);
            if (!await complete.Task) throw new Exception("local page navigation");
            string value = await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#message').value === '測試訊息'");
            if (value != "true") throw new Exception("web rendering / JavaScript");
            double browserScale = Double.Parse(await web.CoreWebView2.ExecuteScriptAsync("devicePixelRatio"), System.Globalization.CultureInfo.InvariantCulture);
            double textScale = Convert.ToDouble(Microsoft.Win32.Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Accessibility", "TextScaleFactor", 100)) / 100.0;
            if (Math.Abs(browserScale - windowDpi / 96.0 * textScale * web.ZoomFactor) > 0.03)
                throw new Exception("browser / window DPI scale mismatch: dpi=" + windowDpi + ", ratio=" + browserScale + ", zoom=" + web.ZoomFactor + ", controlDpi=" + web.DeviceDpi);
            await WaitFor(ui, "$('threads')", "interface loaded");
            if (english) ToggleLanguage();
            if (dark) await SetDark(false);
            // MW_TEST runs a single part while working on it. Only a full run can pass.
            string only = Environment.GetEnvironmentVariable("MW_TEST") ?? "";
            if (only == "pictures") { await WaitFor(ui, "snap && snap.verified", "chats"); await TestPictures(); FinishTest("PARTIAL: pictures only"); return; }
            if (only == "startup") { FinishTest("PARTIAL: startup only\n" + await TestStartup()); return; }
            if (only == "boot") { await WaitFor(ui, "snap && snap.verified", "chats"); FinishTest("PARTIAL: start at sign-in only\n" + await TestBoot()); return; }
            if (only == "warm") { await WaitFor(ui, "snap && snap.verified", "chats"); FinishTest("PARTIAL: pausing only\n" + await TestWarm()); return; }
            if (only == "") {
                await TestInterface();
                await TestPictures();
                await TestExtras();
                await TestComposer();
                await TestHold();
            } else await WaitFor(ui, "snap && snap.verified", "chats");
            await TestActions();
            if (only != "") { FinishTest("PARTIAL: message actions only"); return; }
            await TestQuickOpen();
            string warmResult = await TestWarm();
            string startResult = await TestStartup();
            string bootTest = await TestBoot();
            uint originalBrowser = web.CoreWebView2.BrowserProcessId;
            SetStatus("語言測試", "Language test");
            await ui.CoreWebView2.ExecuteScriptAsync("$('language').click()");
            await WaitFor(ui, "state.english && $('status').textContent === 'Language test' && document.querySelector('h1').textContent === 'Chats'", "English interface");
            if (!english || !UiLanguage.Load(dataRoot) || tray.ContextMenuStrip.Items[0].Text != "Open chat & sync messages")
                throw new Exception("English UI / language persistence");
            if (web.CoreWebView2.BrowserProcessId != originalBrowser ||
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#message').value === '測試訊息'") != "true")
                throw new Exception("language switch recreated browser or lost draft");
            await ui.CoreWebView2.ExecuteScriptAsync("$('language').click()");
            await WaitFor(ui, "!state.english && $('status').textContent === '語言測試' && document.querySelector('h1').textContent === '聊天'", "Chinese interface");
            if (english || UiLanguage.Load(dataRoot)) throw new Exception("Chinese UI restore");
            await ui.CoreWebView2.ExecuteScriptAsync("$('theme').click()");
            await WaitFor(ui, "state.dark && document.documentElement.dataset.theme === 'dark'", "dark interface");
            await ApplyWebTheme();
            if (themeError != null || !LoadTheme() || BackColor != Palette.Canvas(true) ||
                await web.CoreWebView2.ExecuteScriptAsync("matchMedia('(prefers-color-scheme: dark)').matches && document.querySelector('#message').value === '測試訊息'") != "true")
                throw new Exception("dark theme / persistence / draft preservation: " + themeError);
            await CaptureUi("ui-dark.png");
            await ui.CoreWebView2.ExecuteScriptAsync("openMenu()");
            await CaptureUi("ui-menu.png");
            await ui.CoreWebView2.ExecuteScriptAsync("closeMenu(); showHelp()");
            await CaptureUi("ui-help-dark.png");
            await ui.CoreWebView2.ExecuteScriptAsync("$('dialog').close()");
            await SetDark(false);
            if (LoadTheme() || await web.CoreWebView2.ExecuteScriptAsync("matchMedia('(prefers-color-scheme: light)').matches") != "true")
                throw new Exception("light theme restore");
            ToggleLanguage();
            await ui.CoreWebView2.ExecuteScriptAsync("showHelp()");
            await CaptureUi("ui-help-en.png");
            await ui.CoreWebView2.ExecuteScriptAsync("$('dialog').close()");
            WindowState = FormWindowState.Normal;
            Size = new Size((int)(620 * DeviceDpi / 96F), (int)(620 * DeviceDpi / 96F));
            await WaitFor(ui, "innerWidth < 820 && snap.threads.length === 8 && snap.verified", "narrow window keeps reading both panes");
            await ui.CoreWebView2.ExecuteScriptAsync("$('back').click()");
            await WaitFor(ui, "$('threads').getBoundingClientRect().width > 100 && !$('messages').getBoundingClientRect().width", "narrow list");
            await CheckLayout();
            await CaptureUi("ui-narrow-list.png");
            await ui.CoreWebView2.ExecuteScriptAsync("document.querySelector('.thread').click()");
            await WaitFor(ui, "$('messages').getBoundingClientRect().width > 100 && !$('threads').getBoundingClientRect().width", "narrow chat");
            await WaitFor(ui, "$('input').getBoundingClientRect().height >= 36 && $('input').scrollHeight <= $('input').clientHeight + 1", "message box height in a narrow window");
            await CaptureUi("ui-narrow-chat.png");
            WindowState = FormWindowState.Maximized;
            await SetDark(true);
            await web.CoreWebView2.ExecuteScriptAsync("window.testImage=new Image();testImage.src='data:image/svg+xml,%3Csvg xmlns=%22http://www.w3.org/2000/svg%22 width=%222%22 height=%222%22%3E%3C/svg%3E';document.body.append(testImage)");
            await Task.Delay(300);
            if (await web.CoreWebView2.ExecuteScriptAsync("testImage.naturalWidth === 2") != "true") throw new Exception("image rendering");
            if (!web.CoreWebView2.IsMuted) throw new Exception("default mute");
            SetMuted(false); if (web.CoreWebView2.IsMuted) throw new Exception("unmute"); SetMuted(true);
            SetPinned(true); if (!TopMost) throw new Exception("always on top"); SetPinned(false);
            await ui.CoreWebView2.ExecuteScriptAsync("$('input').value = '隱藏前的草稿'; saveDraft()");
            for (int i = 0; i < 30 && !drafts.ContainsValue("隱藏前的草稿"); i++) await Task.Delay(100);
            await WaitFor(ui, "snap.active === 't/1001' && snap.verified", "ready to send before hiding");
            Task<string> sendingWhileHiding = SendText("t/1001", "王小明", "隱藏時送出");
            Task hidingWhileSending = HideToTray();
            await Task.WhenAll(sendingWhileHiding, hidingWhileSending);
            if (sendingWhileHiding.Result != "ok" || ready) throw new Exception("hide while sending: " + sendingWhileHiding.Result);
            await RestoreWindow();
            await WaitFor(ui, "snap && snap.verified && $('input').value === '隱藏前的草稿'", "draft shown after restoring");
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
            if (!english || !UiLanguage.Load(dataRoot)) throw new Exception("language after recreation");
            await WaitFor(ui, "state.english && state.dark && drafts.get('t/1001') === '隱藏前的草稿'", "language, theme and draft after recreation");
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
            await SetDark(false);
            if (english) ToggleLanguage();
            FinishTest("PASS: saved/restored window bounds, normal/maximized tray restore, offscreen clamping; native window PerMonitorV2; window DPI=" + windowDpi + ", system text scale=" + textScale + ", WebView devicePixelRatio=" + browserScale +
                "; message actions: our own menu, reactions, replies, editing, questions and confirmation, real clicks, scroll kept, pictures, buttons without labels; refused when the message, recipient, choice or question changes, when rows are reused, or when editing has ended; removed messages outlined but not typed copies; presence under the name; pictures line up with text on both sides in wide and narrow windows; stickers drawn and played as on the page, voice messages left to open; hold to grow: real presses, sizes decided by the page and shown in the chat, thumbs-up, replies, cancelled by moving away / Esc / hiding / wrong recipient, nothing sent later even if the page sends on any release, refused during uploads, chats without the button; messages: hidden labels never shown, sender / time / side from labels, forged labels in quotes, real text in label format, unknown languages, label-only messages, replies with quotes; message box: real clicks, sticker and GIF pickers with and without roles, buttons with and without labels, unknown popups, wrong recipient, quick emoji, replies, recording that cannot be hidden, microphone off after reload and hiding; quick open: encrypted copy, shown before a slow page, no sending until live, typing kept, instant chat switching, live takeover, damaged copy, limits, turned off, deleted on sign-out (saved chats shown after " + quickResult + "); attachments by field and by paste with exact contents, pasted pictures, limits, rejected files, recipient change after attaching, forged attachment numbers, inline tools / picker / reply / header / list / dialog panels, emoji, viewer, download, extra windows and uploads delaying unload; custom chat list, messages, sides, pictures, reactions, links, no stale messages while switching, sending with line breaks, all refusal cases, text-only rendering, drafts per chat and after hiding, content-free diagnostics, official view, sign-in switch, narrow layout; Chinese/English interface, menu, status, saved preference, language after recreation, no page reload/draft loss; dark/light switch, theme persistence, full page/image rendering, mute, pin, hide/minimize/close automatic browser exit, show automatic reload, cookie persistence, rapid restore/hide; after hiding: paused instead of unloaded, a send finishes first, stays paused while hidden, opens at once with the same page and typing, unloaded when the time runs out, kept until exit, opened while pausing, freed at once, choice cycles and is saved (" + warmResult + "); drawn start layout lines up with the interface in wide and narrow windows and goes once it has painted; start at sign-in: " + bootTest + ".\nBefore hide: " + before + "\nHidden: " + after + "\nStarts:\n" + startResult);
        }
        catch (Exception error) { FinishTest("FAIL: " + error.ToString()); }
    }

    private async Task HideToTray()
    {
        SavePlacement();
        EndHold(false);
        wantedVisible = false; Hide();
        await ClosePanel(false, true);   // Never leave the microphone on in a hidden window.
        warmUntil = warmMinutes == 0 ? DateTime.MinValue : warmMinutes < 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(warmMinutes);
        await SyncBrowser();
    }
    private async Task RestoreWindow()
    {
        wantedVisible = true;
        bootOn = BootEnabled();
        warmUntil = DateTime.MinValue;
        // Normalize before Show so restoring a minimized form does not fire another hide.
        changingPlacement = true;
        try {
            WindowState = FormWindowState.Normal;
            if (!lastNormalBounds.IsEmpty) Bounds = FitWindow(lastNormalBounds, Screen.FromRectangle(lastNormalBounds).WorkingArea);
            Show();
            if (lastMaximized) WindowState = FormWindowState.Maximized;
            Activate();
        } finally { changingPlacement = false; }
        if (warm) {
            // The page was only paused: no reload. Read it again so the window shows what it shows now.
            BeginPhases("resume");
            ResumePage();
            SetLowMemory(false);
            await SetPageFocus(Form.ActiveForm == this);
            await Bridge("resync");
        }
        if (!ready) { BeginPhases("reopen"); SetStatus("busy", "正在重新載入並同步訊息…", "Reloading and syncing messages…"); }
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
            await SetDark(true); await Task.Delay(500);
            if (themeError != null) throw new Exception(themeError);
            if (!official) throw new Exception("sign-in page did not switch to the official view: " + pageKind);
            using (var capture = File.Create(Path.Combine(dataRoot, "..", "dark-login.png")))
                await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, capture);
            await SetDark(false); await Task.Delay(500);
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
    private void ExitApp()
    {
        EndHold(false);
        quitting = true;
        foreach (PageWindow page in pages.ToArray()) page.Close();
        Close();
    }
    private void FinishTest(string result)
    {
        watchdog.Stop();
        File.WriteAllText(Path.Combine(dataRoot, "..", probe ? "probe-result.txt" : "smoke-result.txt"), result, Encoding.UTF8);
        ExitApp();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { warmTimer.Dispose(); releaseTimer.Dispose(); meter.Dispose(); watchdog.Dispose(); tray.Visible = false; tray.Dispose(); web.Dispose(); ui.Dispose(); DeleteTemporaryFiles(); }
        base.Dispose(disposing);
    }
}

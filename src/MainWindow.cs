using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Threading;
using Timer = System.Windows.Forms.Timer;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Minibar
{
    partial class MainWindow : Form
    {
        public const int ExpandedNavPx = 168;
        public const int CollapsedNavPx = 52;

        readonly Settings st;
        readonly List<AppInfo> apps = Catalog.All.Select(d => new AppInfo(d)).ToList();
        readonly float s;
        readonly string[] pages = { "Apps", "Updates", "Displays", "Memory", "Settings" };
        readonly List<Panel> pagePanels = new List<Panel>();
        readonly Font fBody, fSmall, fTitle, fNav, fNavSemi, fH2, fNavIcon;
        readonly string[] navGlyphs = { Theme.GApps, "\uE895", "\uE7F4", "\uE950", Theme.GSettings };
        const int DisplaysPage = 2, MemoryPage = 3;
        MemoryService msvc;
        MemoryList mlist;
        Label memSub;
        Timer memTimer;
        bool testNoMemory;
        DisplayService dsvc;
        DisplayList dlist;
        Label dispSub;
        int dispGen;
        bool dispStale = true;
        Timer dispDebounce;
        Toggle nightToggle, syncToggle, smoothUiToggle;
        NightScheduleCard nightCard;
        FlatBtn dispDimBtn;
        readonly DisplayStateStore dispState = new DisplayStateStore();
        readonly Stopwatch brightClock = Stopwatch.StartNew();
        readonly NightSession nightSession = new NightSession();
        Timer nightTimer, dimStepTimer;
        WmiBrightnessWatcher wmiWatcher;
        InternalBrightnessPoller ipoll;
        IntPtr powerNotify;
        Tuple<string, int> pendingExternal;

        static readonly Guid VideoBrightnessGuid = new Guid("aded5e82-b909-4619-9949-f5d71dac0bcb");
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterPowerSettingNotification(IntPtr handle);
        bool pendingDimNow, pendingScheduleEval, windowClosing;
        WhatsNewOverlay whatsNew;
        readonly ToolTip tips = new ToolTip();
        readonly AppInfo self = new AppInfo(Catalog.Minibar);
        UpdateList ulist;
        Label updSub;
        FlatBtn checkBtn;
        NotifyIcon tray;
        ToolStripItem trayCheck, traySep;
        BrightnessFlyout flyout;
        bool inTray;
        bool startHidden;
        bool checking;
        IEnumerable<AppInfo> AllRows => apps.Concat(new[] { self });
        readonly Timer timer;
        int page, hoverNav = -1;
        bool sidebarCollapsed, hoverLogo, downLogo;
        string lastNavTip = "";
        readonly SpringFloat navWidthSpring = new SpringFloat(28f, 0.35f);
        readonly SpringFloat navSelY = new SpringFloat(30f, 0.25f);
        readonly TweenFloat[] navHoverAnims = new TweenFloat[5];
        readonly TweenFloat pageTrans = new TweenFloat(160f);
        int pageSlideDir = 1;
        readonly Dictionary<string, SpringFloat> devBars = new Dictionary<string, SpringFloat>();

        AppList list;
        Label appsSub;
        FlatBtn forget, appsUpdateAllBtn;
        Label backupNote, applyThemeNote, debugNote;
        Font fLogoText;
        SideLayout side = new SideLayout { DevicesTop = -1, RefillTop = -1, DividerY = -1 };
        List<Device> devices = new List<Device>(), shownDevices = new List<Device>();
        RefillStatus refill;
        bool refillBusy, selfAfterAll;
        readonly Queue<AppInfo> updateQueue = new Queue<AppInfo>();
        FlatBtn undoBtn, pauseBtn, updateAllBtn;
        string sideSig;
        Font fSideHead, fSideName, fSideDev, fSideSmall, fSideIcon, fSideBolt, fLowPill;
        int workers;
        bool closeWhenDone;

        int S(float v) => (int)Math.Round(v * s);
        int ExpandedNavW => S(ExpandedNavPx);
        int CollapsedNavW => S(CollapsedNavPx);
        int NavW => (int)Math.Round(navWidthSpring.Value);
        float ExpandFrac => ExpandedNavW == CollapsedNavW
            ? 1f
            : Math.Max(0f, Math.Min(1f, (NavW - CollapsedNavW) / (float)(ExpandedNavW - CollapsedNavW)));
        int PillPad => (int)Math.Round(S(8) + S(2) * ExpandFrac);
        int W => S(880);
        int H => S(680);

        Rectangle ContentBoundsFor(int navPx, int cw, int ch) =>
            new Rectangle(navPx + S(28), S(22), Math.Max(S(200), cw - navPx - S(52)), Math.Max(S(160), ch - S(44)));

        Rectangle Content => ContentBoundsFor(NavW, ClientSize.Width, ClientSize.Height);

        public MainWindow(Settings settings, bool hidden = false)
        {
            st = settings;
            Motion.SmoothUi = st.SmoothUi;
            sidebarCollapsed = st.SidebarCollapsed;
            startHidden = hidden;
            Text = "Minibar";
            Icon = Theme.AppIcon;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            using (var g = CreateGraphics()) s = g.DpiX / 96f;

            navWidthSpring.Snap(sidebarCollapsed ? CollapsedNavW : ExpandedNavW);
            navSelY.Snap(S(70));
            pageTrans.Snap(1f);
            for (int i = 0; i < navHoverAnims.Length; i++) navHoverAnims[i] = new TweenFloat(120f);
            pageTrans.OnStep = v => LayoutPages(onlyActive: true);
            pageTrans.OnDone = () => LayoutPages(onlyActive: false);

            ClientSize = new Size(W, H);
            fBody = Theme.Ui(10f);
            fSmall = Theme.Ui(9f);
            fTitle = Theme.UiTitle(15f);
            fH2 = Theme.UiSemi(10.5f);
            fNav = Theme.Ui(10.25f);
            fNavSemi = Theme.UiSemi(10.25f);
            fNavIcon = new Font(Theme.IconFont, 11f);
            fLogoText = Theme.UiTitle(13f);

            self.Exe = Application.ExecutablePath;
            self.Version = Apps.VersionText(self.Exe) ?? Application.ProductVersion;
            BuildApps();
            BuildUpdates();
            BuildDisplays();
            BuildMemory();
            BuildSettings();
            BuildSide();
            whatsNew = new WhatsNewOverlay(s) { Dock = DockStyle.Fill, Visible = false };
            whatsNew.Closed += () => Invalidate();
            Controls.Add(whatsNew);
            TextInputHelper.AttachAll(this);
            ShowPage(0, animate: false);

            foreach (var a in apps) Apps.Locate(a, st, null);
            Rescan();
            foreach (var a in apps) Apps.ReadStartup(a, st, false);
            QueryTasks();
            foreach (var a in AllRows) if (st.Releases.TryGetValue(a.Def.Name, out var packed)) a.Rel = Release.Unpack(packed);
            RefreshBackups();
            timer = new Timer { Interval = 1500 };
            timer.Tick += (o, e) => { if (Visible && WindowState != FormWindowState.Minimized) Rescan(); else { RunQueue(true); MaybeSelfLast(); } };
            timer.Start();
            if (st.BrightnessTray) { UpdateTray(); TrayPromote.Start(); }
            if (st.NightDim) StartNightSchedule();
            if (st.SyncBrightness) RefreshDisplaysQuick();
            else if (hidden && st.BrightnessTray)
            {
                var warmup = new Timer { Interval = 1500 };
                warmup.Tick += (o, e) =>
                {
                    warmup.Stop();
                    warmup.Dispose();
                    if (!IsDisposed && dispState.Displays.Count == 0) RefreshDisplaysQuick();
                };
                warmup.Start();
            }
            UpdateWmiWatcher();
            ShowFailReasons();
            SyncKeep();
            StartModes();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && startHidden)
            {
                startHidden = false;
                if (!IsHandleCreated) CreateHandle();
                inTray = true;
                trayMax = st.Window.Width < 0;
                UpdateTray();
                value = false;
                Ui(ShowNote);
            }
            base.SetVisibleCore(value);
        }

        // ------------------------------------------------------------ window chrome
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyTitleBar(Handle);
            try
            {
                if (powerNotify != IntPtr.Zero) UnregisterPowerSettingNotification(powerNotify);
                var g = VideoBrightnessGuid;
                powerNotify = RegisterPowerSettingNotification(Handle, ref g, 0);
            }
            catch { powerNotify = IntPtr.Zero; }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Bg);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0218 /* WM_POWERBROADCAST */ && m.WParam.ToInt64() == 0x8013 /* PBT_POWERSETTINGCHANGE */ && m.LParam != IntPtr.Zero)
            {
                try
                {
                    var g = (Guid)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Guid));
                    if (g == VideoBrightnessGuid) ipoll?.Poke();
                }
                catch { }
            }
            if (m.Msg == 0x0218 /* WM_POWERBROADCAST */ && m.WParam.ToInt64() == 0x12 /* PBT_APMRESUMEAUTOMATIC */) { wokeAt = DateTime.UtcNow; Ui(RunModes); }
            if (m.Msg == 0x001E /* WM_TIMECHANGE: clock or time zone */) { TimeZoneInfo.ClearCachedData(); Ui(RunModes); }
            if (m.Msg == 0x007E /* WM_DISPLAYCHANGE */) Ui(RunModes);
            if (m.Msg == 0x007E /* WM_DISPLAYCHANGE */ || m.Msg == 0x001A /* WM_SETTINGCHANGE */ || m.Msg == 0x02E0 /* WM_DPICHANGED */) DisplaysChanged();
            if (m.Msg == 0x0112 /* WM_SYSCOMMAND */ && ((long)m.WParam & 0xFFF0) == 0xF060 /* SC_CLOSE */ && TrayRules.CloseHides(st.BrightnessTray, StaysInTray))
            {
                HideToTray();
                return;
            }
            if (m.Msg == Native.WM_EXITMINIBAR && Native.WM_EXITMINIBAR != 0)
            {
                Close();
                return;
            }
            if (m.Msg == Native.WM_SHOWMINIBAR && Native.WM_SHOWMINIBAR != 0)
            {
                closeWhenDone = false;
                if (!Visible || WindowState == FormWindowState.Minimized) RestoreFromTray();
                else
                {
                    Activate();
                    try { Native.SetForegroundWindow(Handle); } catch { }
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateWmiWatcher();
            if (st.CheckUpdates && DateTime.UtcNow - st.LastCheck > TimeSpan.FromHours(1)) CheckForUpdates(false);
            UpdateCheckedText();
            ShowNoteOnOpen();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            UpdateWmiWatcher();
            Ui(() =>
            {
                var fizz = apps.FirstOrDefault(a => a.Def.Name == "Fizz");
                if (fizz != null && fizz.Found)
                    Task.Run(() => { try { Apps.CheckFizz(fizz); } catch { } Ui(() => list.Invalidate()); });
                Rescan();
                MemoryTimer();
                if (page == DisplaysPage) RefreshDisplays(false);
            });
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && whatsNew != null && whatsNew.Visible) { whatsNew.CloseCard(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Escape) { if (TrayRules.CloseHides(st.BrightnessTray, StaysInTray)) HideToTray(); else Close(); e.Handled = true; }
            else if (e.KeyCode == Keys.F5) { LookAgain(); e.Handled = true; }
            else if (e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D5) { ShowPage(e.KeyCode - Keys.D1); e.Handled = true; }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            MinimumSize = SizeFromClientSize(new Size(S(780), S(600)));
            var r = st.Window;
            if (r.IsEmpty) return;
            bool max = r.Width < 0;
            r = new Rectangle(r.X, r.Y, Math.Abs(r.Width), Math.Abs(r.Height));
            if (Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(new Rectangle(r.X, r.Y, Math.Min(r.Width, 200), 60))))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
            if (max) WindowState = FormWindowState.Maximized;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            if (Volatile.Read(ref workers) > 0 && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                closeWhenDone = true;
                if (tray != null) tray.Visible = false;
                Motion.StopForWindow(this);
                Hide();
                return;
            }
            windowClosing = true;
            Motion.FlushAll();
            timer?.Stop();
            bgTimer?.Stop(); bgTimer?.Dispose();
            modeTimer?.Stop(); modeTimer?.Dispose();
            modes?.Shutdown();
            dispDebounce?.Stop();
            nightTimer?.Stop(); nightTimer?.Dispose();
            dimStepTimer?.Stop(); dimStepTimer?.Dispose();
            nightDragTimer?.Stop(); nightDragTimer?.Dispose();
            wmiWatcher?.Dispose(); wmiWatcher = null;
            ipoll?.Dispose(); ipoll = null;
            if (powerNotify != IntPtr.Zero) { try { UnregisterPowerSettingNotification(powerNotify); } catch { } powerNotify = IntPtr.Zero; }
            PopupMenu.CloseCurrent();
            whatsNew?.CloseCard();
            dsvc?.Dispose();
            memTimer?.Stop();
            msvc?.Dispose();
            tips.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (flyout != null) { flyout.Dispose(); flyout = null; }
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (!TrayRules.Parked(b)) st.Window = WindowState == FormWindowState.Maximized ? new Rectangle(b.Location, new Size(-b.Width, -b.Height)) : b;
            st.Save();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized)
            {
                Motion.StopForWindow(this);
                if (st.MinimizeToTray && Visible) HideToTray();
            }
            LayoutPages(onlyActive: false);
            RefreshSide(true);
            if (whatsNew != null && whatsNew.Visible && WindowState != FormWindowState.Minimized)
                whatsNew.RefreshBackdrop(CaptureClientBackdrop());
            Invalidate();
            MemoryTimer();
            UpdateWmiWatcher();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) Motion.StopForWindow(this);
            MemoryTimer();
            UpdateWmiWatcher();
        }

        // ------------------------------------------------------------ tray icon & flyout
        bool trayMax;

        void EnsureTray()
        {
            if (tray != null) return;
            var menu = Menus.Make(s);
            menu.Items.Add("Open Minibar", null, (o, e) => RestoreFromTray());
            trayCheck = menu.Items.Add("Check for updates", null, (o, e) => { RestoreFromTray(); ShowPage(1); CheckForUpdates(true); });
            traySep = new ToolStripSeparator();
            menu.Items.Add(traySep);
            menu.Items.Add("Exit", null, (o, e) => Close());
            menu.Opening += (o, e) => { trayCheck.Visible = !st.BrightnessTray; traySep.Visible = !st.BrightnessTray; };
            tray = new NotifyIcon { Text = "Minibar", ContextMenuStrip = menu };
            try { tray.Icon = new Icon(Theme.AppIcon, SystemInformation.SmallIconSize); } catch { tray.Icon = Theme.AppIcon; }
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) TrayClick(); };
            tray.BalloonTipClicked += (o, e) => { RestoreFromTray(); ShowPage(1); };
        }

        void UpdateTray()
        {
            try
            {
                bool show = TrayRules.IconShown(st.BrightnessTray, inTray);
                if (show) EnsureTray();
                if (tray != null) tray.Visible = show;
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void EnsureFlyout()
        {
            if (flyout != null) return;
            flyout = new BrightnessFlyout(s, dispState, quick =>
            {
                if (dsvc != null) dispGen = dsvc.Refresh(false, false);
            });
            flyout.CustomPosition = st.TrayPos;
            flyout.PositionChanged += pos => { st.TrayPos = pos; st.Save(); };
            flyout.UserBrightnessPreview += (d, v) => OnBrightnessPreview(d, v);
            flyout.UserBrightnessChanged += (d, v) => OnUserBrightnessCommit(d, v);
            flyout.DimNowClicked += () => ToggleDimNow();
            flyout.VisibleChanged += (o, e) => UpdateWmiWatcher();
        }

        void TrayClick()
        {
            try
            {
                if (!st.BrightnessTray) { RestoreFromTray(); return; }
                EnsureFlyout();
                if (flyout.Visible) { flyout.CloseFlyout(); return; }
                if (flyout.JustClosed) return;
                flyout.Open(Cursor.Position, nightSession.DimNowActive);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void SetBrightnessTray(bool on)
        {
            TrayRules.Apply(st, on);
            if (!on && flyout != null) flyout.CloseFlyout();
            UpdateTray();
            if (on) TrayPromote.Start();
        }

        void HideToTray()
        {
            try
            {
                PopupMenu.CloseCurrent();
                whatsNew?.CloseCard();
                Motion.StopForWindow(this);
                if (WindowState != FormWindowState.Minimized) trayMax = WindowState == FormWindowState.Maximized;
                else trayMax = st.Window.Width < 0;
                inTray = true;
                Hide();
                UpdateTray();
                UpdateWmiWatcher();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void RestoreFromTray()
        {
            bool max = inTray ? trayMax : st.Window.Width < 0;
            inTray = false;
            if (!IsHandleCreated) CreateHandle();
            Theme.ApplyTitleBar(Handle);
            if (Native.IsIconic(Handle))
            {
                Native.ShowWindow(Handle, Native.SW_RESTORE);
                max = WindowState == FormWindowState.Maximized;
            }
            WindowState = max ? FormWindowState.Maximized : FormWindowState.Normal;
            Show();
            LayoutPages(onlyActive: false);
            Invalidate(true);
            Update();
            Activate();
            try { Native.SetForegroundWindow(Handle); } catch { }
            UpdateTray();
            UpdateWmiWatcher();
            Ui(() =>
            {
                Rescan();
                if (st.CheckUpdates && DateTime.UtcNow - st.LastCheck > TimeSpan.FromHours(6)) CheckForUpdates(false);
                ShowNoteOnOpen();
            });
        }

        // ------------------------------------------------------------ pages & smooth scrolling Settings container
        sealed class PagePanel : Panel
        {
            public Label TitleLabel, SubLabel;
            public PagePanel()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(BackColor);
        }

        sealed class SettingsBody : MbControl
        {
            public readonly Panel Inner;
            readonly SmoothScroller sc;
            int contentHeight;

            public SettingsBody(float scale) : base(scale)
            {
                Inner = new PagePanel { Location = Point.Empty, BackColor = Theme.Bg };
                Controls.Add(Inner);
                sc = new SmoothScroller(this, () => contentHeight - Height) { S = v => S(v) };
                sc.Scrolled += () =>
                {
                    if (Inner.Top != -sc.Value) Inner.Top = -sc.Value;
                    Invalidate(new Rectangle(Math.Max(0, Width - S(14)), 0, S(14), Height));
                };
            }

            public int InnerWidth => Math.Max(S(240), Width - S(16));

            public void SetContentHeight(int h)
            {
                contentHeight = h;
                Inner.Size = new Size(InnerWidth, Math.Max(Height, contentHeight));
                WireWheelRecursive(Inner);
                sc.Fit();
            }

            readonly HashSet<int> wheelWired = new HashSet<int>();
            void WireWheelRecursive(Control c)
            {
                int id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c);
                if (wheelWired.Add(id))
                    c.MouseWheel += (o, e) => sc.Wheel(e.Delta, S(84));
                foreach (Control k in c.Controls) WireWheelRecursive(k);
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                Inner.Width = InnerWidth;
                Inner.Height = Math.Max(Height, contentHeight);
                sc.Fit();
                Inner.Top = -sc.Value;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.Clear(BackColor);
                sc.DrawBar(e.Graphics);
            }

            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); sc.MouseDown(e); }
            protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); sc.MouseMove(e); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); sc.MouseUp(e); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.Leave(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); sc.CaptureLost(); }
            protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, S(84)); }
            protected override void Dispose(bool disposing) { if (disposing) sc.Dispose(); base.Dispose(disposing); }
        }

        Panel NewPage(string title, string subtitle, out Label sub)
        {
            var c = Content;
            var p = new PagePanel { Location = c.Location, Size = c.Size, BackColor = Theme.Bg, Visible = false };
            var tl = new Label { Text = title, Font = fTitle, ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 0), BackColor = Theme.Bg };
            p.TitleLabel = tl;
            p.Controls.Add(tl);
            sub = new Label { Text = subtitle ?? "", Font = fSmall, ForeColor = Theme.Sub, AutoSize = false, Size = new Size(c.Width, S(28)), Location = new Point(0, S(39)), AutoEllipsis = true, BackColor = Theme.Bg, UseMnemonic = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            p.SubLabel = sub;
            p.Controls.Add(sub);
            Controls.Add(p);
            pagePanels.Add(p);
            return p;
        }

        void LayoutPages(bool onlyActive)
        {
            if (pagePanels.Count == 0) return;
            var c = Content;
            int slideOffset = pageTrans.IsAnimating ? (int)Math.Round((1f - pageTrans.Value) * S(7) * pageSlideDir) : 0;

            for (int i = 0; i < pagePanels.Count; i++)
            {
                if (onlyActive && i != page) continue;
                var p = pagePanels[i];
                var targetBounds = i == page
                    ? new Rectangle(c.X, c.Y + slideOffset, c.Width, c.Height)
                    : c;
                if (p.Bounds != targetBounds)
                    p.Bounds = targetBounds;

                if (p is PagePanel pp && pp.TitleLabel != null)
                {
                    if (i == page && pageTrans.IsAnimating)
                    {
                        float fade = Motion.Clamp01(0.25f + 0.75f * pageTrans.Value);
                        pp.TitleLabel.ForeColor = Theme.Mix(Theme.Bg, Theme.Text, fade);
                        if (pp.SubLabel != null) pp.SubLabel.ForeColor = Theme.Mix(Theme.Bg, Theme.Sub, fade);
                    }
                    else
                    {
                        pp.TitleLabel.ForeColor = Theme.Text;
                        if (pp.SubLabel != null) pp.SubLabel.ForeColor = Theme.Sub;
                    }
                }
            }
        }

        Label Lbl(Control p, string text, int x, int y, int w, int h, Color? color = null, Font f = null)
        {
            var l = new Label { Text = text, Font = f ?? fBody, ForeColor = color ?? Theme.Text, BackColor = Theme.Bg, AutoSize = false, Location = new Point(x, y), Size = new Size(w, h), UseMnemonic = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(l);
            return l;
        }

        void BuildApps()
        {
            var p = NewPage("Apps", "Looking for your apps…", out appsSub);
            list = new AppList(s) { Location = new Point(0, S(70)), Size = new Size(p.Width, p.Height - S(70)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            list.SetApps(apps);
            list.Act += OnAct;
            p.Controls.Add(list);
            var again = new FlatBtn("Refresh", s) { Location = new Point(p.Width - S(112) - S(12), S(6)), Width = S(112), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            again.Click += (o, e) => LookAgain();
            p.Controls.Add(again);
            appsUpdateAllBtn = new FlatBtn("Update all", s, true) { Location = new Point(again.Left - S(8) - S(136), S(6)), Width = S(136), Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            appsUpdateAllBtn.Click += (o, e) => UpdateAll();
            p.Controls.Add(appsUpdateAllBtn);
        }

        void UpdateAppsHeader()
        {
            if (appsUpdateAllBtn == null) return;
            int readyApps = apps.Count(a => a.Found && Updater.State(a) == UpdState.Available);
            int readyAll = ReadyCount();
            bool show = (readyApps >= 2 || (readyApps >= 1 && readyAll >= 2)) && !UpdatesBusy && !checking;
            appsUpdateAllBtn.Visible = show;
            if (show) appsUpdateAllBtn.Text = "Update all (" + readyAll + ")";
        }

        // ------------------------------------------------------------ Displays
        void BuildDisplays()
        {
            var p = NewPage("Displays", "", out dispSub);
            var again = new FlatBtn("Refresh", s) { Location = new Point(p.Width - S(98) - S(12), S(6)), Width = S(98), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            again.Click += (o, e) => RefreshDisplays(true);
            p.Controls.Add(again);
            var winSet = new FlatBtn("Display settings", s) { Location = new Point(again.Left - S(8) - S(136), S(6)), Width = S(136), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            winSet.Click += (o, e) =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) { Log.Crash(ex); }
            };
            p.Controls.Add(winSet);
            dispDimBtn = new FlatBtn("Dim now", s) { Location = new Point(winSet.Left - S(8) - S(100), S(6)), Width = S(100), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            dispDimBtn.Click += (o, e) => ToggleDimNow();
            tips.SetToolTip(dispDimBtn, "Drop screens to night level; click again to restore");
            p.Controls.Add(dispDimBtn);

            nightToggle = new Toggle("Night schedule", s) { Location = new Point(0, S(74)), Width = S(268), Height = S(46), Hint = "Slowly dims screens on a timer", On = st.NightDim, Anchor = AnchorStyles.Top | AnchorStyles.Left };
            nightToggle.Changed += () =>
            {
                st.NightDim = nightToggle.On;
                st.Save();
                if (st.NightDim) { nightSession.JoinMidFade(); StartNightSchedule(); } else StopNightSchedule();
                RelayoutDisplays();
            };
            p.Controls.Add(nightToggle);

            syncToggle = new Toggle("Sync brightness", s) { Location = new Point(S(284), S(74)), Width = Math.Max(S(220), p.Width - S(284)), Height = S(46), Hint = "Move any slider to adjust all screens", On = st.SyncBrightness, Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            syncToggle.Changed += () =>
            {
                st.SyncBrightness = syncToggle.On;
                st.Save();
                UpdateWmiWatcher();
                RelayoutDisplays();
            };
            p.Controls.Add(syncToggle);

            nightCard = new NightScheduleCard(st, s) { Location = new Point(0, S(132)), Width = p.Width, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            nightCard.UpdateHeight();
            nightCard.SettingsChanged += () => OnNightSettingsChanged(nightCard.IsDragging);
            nightDragTimer = new Timer { Interval = NightDragMs };
            nightDragTimer.Tick += (o, e) =>
            {
                if (nightDragPending) { nightDragPending = false; ApplyNightNow(false); }
                else nightDragTimer.Stop();
            };
            nightCard.ResumeClicked += () =>
            {
                nightSession.ResumeManualPause();
                EvaluateNightSchedule(forceReapply: true);
            };
            nightCard.LayoutChanged += RelayoutDisplays;
            p.Controls.Add(nightCard);

            dlist = new DisplayList(s) { Location = new Point(0, S(132)), Size = new Size(p.Width, p.Height - S(132)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(dlist);
            p.Resize += (o, e) => RelayoutDisplays();

            dsvc = new DisplayService(Ui);
            dsvc.Scanned += (g, list) =>
            {
                if (g != dispGen) return;
                dispState.MergeScanned(list, DateTime.UtcNow);
                var snap = dispState.Snapshot();
                dlist.SetDisplays(snap);
                flyout?.SyncScanned();
                nightCard.SetDisplays(dlist.Displays);
                RelayoutDisplays();
                DisplaysSub();
                if (list.Count == 0) { pendingDimNow = false; pendingScheduleEval = false; }
            };
            dsvc.BrightnessRead += (g, key, pct, why) =>
            {
                if (g != dispGen) return;
                int eff = dispState.MergeBrightnessRead(key, pct, why, brightClock.ElapsedMilliseconds);
                dlist.SetBrightness(key, eff, why);
                flyout?.SyncBrightness(key, eff, why);
                RelayoutDisplays();
                DisplaysSub();
                if (!dispState.Displays.Any(x => x.State == BrightState.Reading))
                {
                    if (pendingDimNow) { pendingDimNow = false; ApplyDimNowToggle(); }
                    if (pendingScheduleEval) { pendingScheduleEval = false; EvaluateNightSchedule(); }
                    if (pendingExternal != null) { var pe = pendingExternal; pendingExternal = null; OnExternalWmiBrightness(pe.Item1, pe.Item2); }
                }
            };
            dsvc.InputsRead += (g, key, opts, cur) =>
            {
                if (g != dispGen) return;
                dispState.SetInputs(key, opts, cur);
                dlist.SetInputs(key, opts, cur);
            };
            dsvc.InputWritten += (key, code, ok) =>
            {
                if (ok)
                {
                    var d = dlist.Displays.FirstOrDefault(x => x.Key == key);
                    if (d != null) { d.CurrentInput = code; dlist.Invalidate(); }
                    var sd = dispState.Displays.FirstOrDefault(x => x.Key == key);
                    if (sd != null) sd.CurrentInput = code;
                }
                else
                {
                    var d = dlist.Displays.FirstOrDefault(x => x.Key == key);
                    if (d != null && dispSub != null) dispSub.Text = "Couldn't switch input on " + d.Name;
                }
            };
            dsvc.WriteDone += (key, pct) => dispState.MarkApplied(key, pct, brightClock.ElapsedMilliseconds);
            dsvc.WriteFailed += key =>
            {
                dispState.MarkFailed(key);
                dlist.MarkFailed(key);
                flyout?.SyncBrightness(key, -1, null);
                flyout?.SyncFailed(key);
                DisplaysSub();
            };
            dlist.PreviewChanged += (d, pct) => OnBrightnessPreview(d, pct);
            dlist.Changed += (d, pct) => OnUserBrightnessCommit(d, pct);
            dlist.RateSelected += (d, hz) =>
            {
                string key = d.Key;
                string name = d.Name;
                Task.Run(() =>
                {
                    bool ok = DisplayNative.SetRefreshRate(key, hz);
                    Ui(() =>
                    {
                        if (ok) { dispState.SetRate(key, hz); dlist.SetRate(key, hz); RefreshDisplays(false); }
                        else if (dispSub != null) dispSub.Text = name + " didn't accept " + hz + " Hz";
                    });
                });
            };
            dlist.InputSelected += (d, code) => dsvc.SetInput(d.Key, code);

            dsvc.ExtrasCapsRead += (g, key, caps) =>
            {
                if (g != dispGen) return;
                dispState.SetExtrasCaps(key, caps);
                dlist.SetExtrasCaps(key, caps);
            };
            dsvc.ExtrasRead += (key, v) => dlist.SetExtraValues(key, v);
            dsvc.VcpWritten += (key, code, ok) =>
            {
                if (ok)
                {
                    if (code == DdcCapabilities.VcpColorPreset) dsvc.ReadExtras(key);
                    return;
                }
                var d = dlist.Displays.FirstOrDefault(x => x.Key == key);
                string what = code == DdcCapabilities.VcpContrast ? "contrast" : code == DdcCapabilities.VcpSharpness ? "sharpness" : "the color preset";
                if (d != null && dispSub != null) dispSub.Text = "Couldn't change " + what + " on " + d.Name;
            };
            dlist.ExtrasOpened += d => dsvc.ReadExtras(d.Key);
            dlist.VcpChanged += (d, code, raw) => dsvc.SetVcp(d.Key, code, raw);

            dispDebounce = new Timer { Interval = 450 };
            dispDebounce.Tick += (o, e) =>
            {
                dispDebounce.Stop();
                if (page == DisplaysPage && Visible && WindowState != FormWindowState.Minimized) RefreshDisplays(true); else dispStale = true;
            };
            RelayoutDisplays();
        }

        void UpdateWmiWatcher()
        {
            try
            {
                if (windowClosing) { wmiWatcher?.Stop(); if (ipoll != null) ipoll.Enabled = false; return; }
                bool open = Visible && WindowState != FormWindowState.Minimized;
                bool flyoutOpen = flyout != null && flyout.Visible;
                if (!LiveBrightnessSources)
                {
                    if (ipoll != null) ipoll.Enabled = BrightnessPollRules.ShouldPoll(st.SyncBrightness, open && page == DisplaysPage, flyoutOpen);
                    return;
                }
                if (st.SyncBrightness || open || flyoutOpen)
                {
                    if (wmiWatcher == null)
                    {
                        wmiWatcher = new WmiBrightnessWatcher(Ui);
                        wmiWatcher.BrightnessChanged += (inst, pct) => OnExternalWmiBrightness(inst, pct);
                    }
                    wmiWatcher.Start();
                }
                else wmiWatcher?.Stop();

                bool poll = BrightnessPollRules.ShouldPoll(st.SyncBrightness, open && page == DisplaysPage, flyoutOpen);
                if (poll && ipoll == null)
                {
                    ipoll = new InternalBrightnessPoller(Ui);
                    ipoll.BrightnessRead += (inst, pct) => OnExternalWmiBrightness(inst, pct);
                }
                if (ipoll != null) ipoll.Enabled = poll;
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        public static bool LiveBrightnessSources = true;

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (powerNotify != IntPtr.Zero) { try { UnregisterPowerSettingNotification(powerNotify); } catch { } powerNotify = IntPtr.Zero; }
            if (!RecreatingHandle)
            {
                wmiWatcher?.Dispose(); wmiWatcher = null;
                ipoll?.Dispose(); ipoll = null;
            }
            base.OnHandleDestroyed(e);
        }

        void OnExternalWmiBrightness(string inst, int pct)
        {
            try
            {
                if (dispState.Displays.Count == 0 || dispState.Displays.Any(d => d.Internal && d.State == BrightState.Reading))
                {
                    pendingExternal = Tuple.Create(inst, pct);
                    if (dispState.Displays.Count == 0) RefreshDisplaysQuick();
                    return;
                }
                long nowMs = brightClock.ElapsedMilliseconds;
                if (!dispState.ProcessExternalWmiBrightness(inst, pct, nowMs, st.SyncBrightness, out var target, out var syncTargets))
                    return;

                dlist?.ApplyBrightnessDisplay(target.Key, target.Brightness);
                flyout?.SyncBrightness(target.Key, target.Brightness, null);
                if (st.SyncBrightness)
                    foreach (var kv in syncTargets)
                    {
                        dsvc?.Set(kv.Key, kv.Value);
                        dlist?.ApplyBrightnessDisplay(kv.Key, kv.Value);
                        flyout?.SyncBrightness(kv.Key, kv.Value, null);
                    }
                OnUserBrightnessChange(target, pct);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void OnBrightnessPreview(DisplayInfo source, int pct)
        {
            if (source == null) return;
            long nowMs = brightClock.ElapsedMilliseconds;
            if (st.SyncBrightness)
            {
                foreach (var kv in SyncMath.SyncTargets(dispState.Displays, pct))
                {
                    dispState.RecordWrite(kv.Key, kv.Value, nowMs);
                    dlist?.ApplyBrightnessDisplay(kv.Key, kv.Value);
                    flyout?.SyncBrightness(kv.Key, kv.Value, null);
                }
            }
            else
            {
                dispState.RecordWrite(source.Key, pct, nowMs);
                dlist?.ApplyBrightnessDisplay(source.Key, pct);
                flyout?.SyncBrightness(source.Key, pct, null);
            }
        }

        void OnUserBrightnessCommit(DisplayInfo source, int pct)
        {
            if (source == null) return;
            long nowMs = brightClock.ElapsedMilliseconds;
            if (st.SyncBrightness)
            {
                foreach (var kv in SyncMath.SyncTargets(dispState.Displays, pct))
                {
                    dispState.RecordWrite(kv.Key, kv.Value, nowMs);
                    dsvc?.Set(kv.Key, kv.Value);
                    dlist?.ApplyBrightnessDisplay(kv.Key, kv.Value);
                    flyout?.SyncBrightness(kv.Key, kv.Value, null);
                }
            }
            else
            {
                dispState.RecordWrite(source.Key, pct, nowMs);
                dsvc?.Set(source.Key, pct);
                dlist?.ApplyBrightnessDisplay(source.Key, pct);
                flyout?.SyncBrightness(source.Key, pct, null);
            }
            OnUserBrightnessChange(source, pct);
        }

        void ApplyDisplayBrightness(string key, int pct)
        {
            dispState.RecordWrite(key, pct, brightClock.ElapsedMilliseconds);
            dsvc?.Set(key, pct);
            dlist?.ApplyBrightnessDisplay(key, pct);
            flyout?.SyncBrightness(key, pct, null);
        }

        void RelayoutDisplays()
        {
            if (dlist == null || nightToggle == null) return;
            var p = pagePanels[DisplaysPage];
            int y = S(132);
            bool twoPlus = dlist.Displays.Count >= 2;
            syncToggle.Visible = twoPlus;
            // always there now (dark mode and night light live in it); taller than the space allows, it scrolls
            nightCard.Location = new Point(0, y);
            nightCard.Width = p.Width;
            nightCard.MaxHeight = Math.Max(S(190), p.Height - y - S(150));
            nightCard.UpdateHeight();
            y += nightCard.Height + S(14);
            dlist.Location = new Point(0, y);
            dlist.Size = new Size(p.Width, Math.Max(S(80), p.Height - y));
        }

        void StartNightSchedule()
        {
            if (nightTimer == null)
            {
                nightTimer = new Timer { Interval = 30000 };
                nightTimer.Tick += (o, e) => EvaluateNightSchedule();
            }
            nightTimer.Interval = 30000;
            nightTimer.Start();
            if (dispState.Displays.Count == 0 || dispState.Displays.Any(d => d.State == BrightState.Reading))
            {
                pendingScheduleEval = true;
                RefreshDisplaysQuick();
            }
            else EvaluateNightSchedule();
        }

        void StopNightSchedule()
        {
            nightTimer?.Stop();
            pendingScheduleEval = false;
            nightSession.ResetSchedule();
            nightCard?.SetStatus(null, false);
        }

        public const int NightDragMs = 100;
        Timer nightDragTimer;
        bool nightDragPending;

        void OnNightSettingsChanged(bool dragging)
        {
            if (dragging)
            {
                if (nightDragTimer != null && nightDragTimer.Enabled) { nightDragPending = true; return; }
                ApplyNightNow(false);
                nightDragTimer?.Start();
                return;
            }
            nightDragTimer?.Stop();
            nightDragPending = false;
            st.Save();
            ApplyNightNow(true);
        }

        void ApplyNightNow(bool final)
        {
            if (!st.NightDim) return;
            nightSession.JoinMidFade();
            EvaluateNightSchedule(forceReapply: true, forceWrite: final);
        }

        void EvaluateNightSchedule(bool forceReapply = false, bool forceWrite = false)
        {
            try
            {
                if (!st.NightDim) return;
                if (forceReapply) nightSession.ResumeManualPause();
                var current = dispState.Displays.Count > 0 ? dispState.Displays : dlist.Displays;
                if (current.Count == 0) { pendingScheduleEval = true; RefreshDisplaysQuick(); return; }
                bool full = st.NightFullscreen && FullscreenProbe.IsFullscreenActive();
                var act = nightSession.EvaluateSchedule(DateTime.Now, st, full, current, forceWrite);
                nightCard?.SetStatus(act.Status, act.CanResume);
                foreach (var kv in act.Writes) ApplyDisplayBrightness(kv.Key, kv.Value);
                if (nightTimer != null) nightTimer.Interval = act.CatchingUp ? 2500 : 30000;
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void OnUserBrightnessChange(DisplayInfo d, int pct)
        {
            if (nightSession.DimNowActive)
            {
                nightSession.ClearDimNow();
                UpdateDimButtons();
            }
            if (st.NightDim)
            {
                nightSession.NotifyManualChange(DateTime.Now, st);
                nightCard?.SetStatus(nightSession.IsManualPaused ? "Paused until next cycle" : null, nightSession.IsManualPaused);
            }
        }

        void ToggleDimNow()
        {
            try
            {
                var current = dispState.Displays.Count > 0 ? dispState.Displays : dlist.Displays;
                if (current.Count == 0 || current.Any(d => d.State == BrightState.Reading))
                {
                    pendingDimNow = true;
                    RefreshDisplaysQuick();
                    return;
                }
                ApplyDimNowToggle();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void ApplyDimNowToggle()
        {
            var current = dispState.Displays.Count > 0 ? dispState.Displays : dlist.Displays;
            var targets = nightSession.ToggleDimNow(current, st);
            UpdateDimButtons();
            SmoothApplyBrightness(targets);
        }

        void SmoothApplyBrightness(List<KeyValuePair<string, int>> targets)
        {
            dimStepTimer?.Stop();
            if (targets == null || targets.Count == 0) return;
            var current = dispState.Displays.Count > 0 ? dispState.Displays : dlist.Displays;
            var starts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in targets)
            {
                var d = current.FirstOrDefault(x => x.Key == kv.Key);
                starts[kv.Key] = d != null && d.Brightness >= 0 ? d.Brightness : kv.Value;
            }
            int maxDelta = targets.Max(kv => Math.Abs(kv.Value - starts[kv.Key]));
            if (maxDelta <= 12)
            {
                foreach (var kv in targets) ApplyDisplayBrightness(kv.Key, kv.Value);
                return;
            }
            int step = 0;
            const int totalSteps = 3;
            dimStepTimer?.Dispose();
            dimStepTimer = new Timer { Interval = 160 };
            dimStepTimer.Tick += (o, e) =>
            {
                step++;
                double t = (double)step / totalSteps;
                foreach (var kv in targets)
                {
                    int v = step >= totalSteps ? kv.Value : DisplayMath.Clamp((int)Math.Round(starts[kv.Key] + (kv.Value - starts[kv.Key]) * t));
                    ApplyDisplayBrightness(kv.Key, v);
                }
                if (step >= totalSteps) dimStepTimer.Stop();
            };
            step = 1;
            foreach (var kv in targets)
            {
                int v = DisplayMath.Clamp((int)Math.Round(starts[kv.Key] + (kv.Value - starts[kv.Key]) * (1.0 / totalSteps)));
                ApplyDisplayBrightness(kv.Key, v);
            }
            dimStepTimer.Start();
        }

        void UpdateDimButtons()
        {
            bool active = nightSession.DimNowActive;
            string txt = active ? "Restore" : "Dim now";
            if (dispDimBtn != null) { dispDimBtn.Text = txt; dispDimBtn.Primary = active; dispDimBtn.Invalidate(); }
            flyout?.SetDimNowState(active);
        }

        void RefreshDisplays(bool forceCapabilities = false)
        {
            if (dsvc == null) return;
            dispStale = false;
            dispGen = dsvc.Refresh(true, forceCapabilities);
            DisplaysSub();
        }

        void RefreshDisplaysQuick()
        {
            if (dsvc == null) return;
            dispGen = dsvc.Refresh(false, false);
        }

        void DisplaysChanged()
        {
            if (dispDebounce == null) return;
            dispDebounce.Stop();
            dispDebounce.Start();
        }

        void DisplaysSub()
        {
            if (dispSub == null) return;
            var all = dlist.Displays;
            if (all.Count == 0) { dispSub.Text = dlist.Loading ? "Looking for displays…" : "No displays found"; return; }
            dispSub.Text = all.Count + (all.Count == 1 ? " display" : " displays") + "  ·  brightness changes apply right away";
        }

        // ------------------------------------------------------------ Memory
        void BuildMemory()
        {
            var p = NewPage("Memory", "The apps using the most memory. Updates every few seconds while this page is open.", out memSub);
            mlist = new MemoryList(s) { Location = new Point(0, S(70)), Size = new Size(p.Width, p.Height - S(70)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            p.Controls.Add(mlist);
            msvc = new MemoryService(Ui) { IconSize = S(28) };
            msvc.Sampled += snap => { if (!testNoMemory) mlist.SetSnapshot(snap); };
            mlist.CloseClicked += CloseApp;
            mlist.ForceClicked += ForceCloseApp;
            mlist.CleanClicked += CleanRam;
            memTimer = new Timer { Interval = 2500 };
            memTimer.Tick += (o, e) => msvc.Request();
        }

        void MemoryTimer()
        {
            if (memTimer == null) return;
            bool on = page == MemoryPage && Visible && WindowState != FormWindowState.Minimized && !testNoMemory;
            if (on && !memTimer.Enabled) { memTimer.Start(); msvc.Request(); }
            else if (!on && memTimer.Enabled) memTimer.Stop();
        }

        void CloseApp(MemApp a)
        {
            var now = mlist.StepOf(a);
            if (now == CloseStep.Closing || now == CloseStep.Forcing) return;
            mlist.SetStep(a, CloseStep.Closing);
            Task.Run(() =>
            {
                int left;
                try { left = MemoryService.AskToClose(a); } catch (Exception ex) { Log.Crash(ex); left = -1; }
                Ui(() =>
                {
                    mlist.SetStep(a, left == 0 ? CloseStep.None : left > 0 ? CloseStep.StillRunning : CloseStep.Failed);
                    msvc.Request();
                });
            });
        }

        void CleanRam()
        {
            if (mlist.Cleaning) return;
            mlist.Cleaning = true;
            mlist.CleanNote = null;
            mlist.Invalidate();
            Task.Run(() =>
            {
                string note; bool good = false;
                try
                {
                    var psi = new ProcessStartInfo(Application.ExecutablePath, RamCleaner.Switch) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                    Process p;
                    try { p = Process.Start(psi); }
                    catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { p = null; }
                    if (p == null) note = MemMath.CleanCancelled;
                    else
                    {
                        MemNative.Status(out _, out long before);
                        using (p)
                        {
                            if (!p.WaitForExit(120000)) { note = MemMath.CleanFailed; goto done; }
                            if (p.ExitCode != 0) { note = MemMath.CleanFailed; goto done; }
                        }
                        Thread.Sleep(800);
                        MemNative.Status(out _, out long after);
                        note = MemMath.CleanResult(before, after);
                        good = before - after >= MemMath.LittleFreed;
                    }
                }
                catch (Exception ex) { Log.Crash(ex); note = MemMath.CleanFailed; }
                done:
                string n = note; bool gd = good;
                Ui(() => { mlist.Cleaning = false; mlist.CleanNote = n; mlist.CleanGood = gd; mlist.Invalidate(); msvc.Request(); });
            });
        }

        void ForceCloseApp(MemApp a)
        {
            using (var dlg = new DarkConfirm("Force close " + a.Name + "?", a.Name + " didn't close when asked. Force close ends it right away.\n\nAnything not saved in it will be lost.", "Force close", s))
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
            mlist.SetStep(a, CloseStep.Forcing);
            Task.Run(() =>
            {
                int left;
                try { left = MemoryService.ForceClose(a); } catch (Exception ex) { Log.Crash(ex); left = -1; }
                Ui(() => { mlist.SetStep(a, left == 0 ? CloseStep.None : CloseStep.Failed); msvc.Request(); });
            });
        }

        // ------------------------------------------------------------ Settings
        SwatchRow swatchRow;

        void BuildSettings()
        {
            var pageRoot = NewPage("Settings", "Everything here takes effect right away.", out _);
            var body = new SettingsBody(s)
            {
                Location = new Point(0, S(70)),
                Size = new Size(pageRoot.Width, pageRoot.Height - S(70)),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            pageRoot.Controls.Add(body);
            var p = body.Inner;
            int y = S(4), w = body.InnerWidth;

            var thL = Lbl(p, "Theme", 0, y, S(112), S(36), Theme.Text, fBody);
            thL.TextAlign = ContentAlignment.MiddleLeft;
            thL.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            themePick = new Segmented(s, "Dark", "OLED", "Light") { Location = new Point(S(112), y), Width = S(246), Anchor = AnchorStyles.Top | AnchorStyles.Left };
            themePick.Index = (int)Theme.ParseMode(st.Theme);
            themePick.Picked += i =>
            {
                var m = (ThemeMode)i;
                st.Theme = Theme.ModeName(m);
                st.Save();
                ApplyTheme(m);
                if (st.AutoSyncTheme) ApplyThemeToAllApps(quiet: true);
            };
            p.Controls.Add(themePick);
            themePick.BringToFront();

            var applyThemeBtn = new FlatBtn("Apply to all apps", s) { Location = new Point(themePick.Right + S(12), y + S(1)), Size = new Size(S(156), S(34)), Anchor = AnchorStyles.Top | AnchorStyles.Left };
            applyThemeBtn.Click += (o, e) => ApplyThemeToAllApps(quiet: false);
            tips.SetToolTip(applyThemeBtn, "Copies this theme and colour to your installed apps");
            p.Controls.Add(applyThemeBtn);
            y += S(52);

            var accL = Lbl(p, "Accent colour", 0, y, S(112), S(36), Theme.Text, fBody);
            accL.TextAlign = ContentAlignment.MiddleLeft;
            accL.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            swatchRow = new SwatchRow(s) { Location = new Point(S(112), y), Width = w - S(112), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            Theme.TryHex(st.Accent, out var cur);
            swatchRow.Value = st.Accent.Length == 0 ? Theme.DefaultAccent : cur;
            swatchRow.Picked += c =>
            {
                Theme.SetAccent(c);
                st.Accent = c.ToArgb() == Theme.DefaultAccent.ToArgb() ? "" : Theme.Hex(c);
                st.Save();
                sideSig = null;
                RefreshAll(this);
                if (st.AutoSyncTheme) ApplyThemeToAllApps(quiet: true);
            };
            p.Controls.Add(swatchRow);
            swatchRow.BringToFront();
            y += S(44);

            applyThemeNote = Lbl(p, "", S(112), y, w - S(112), S(18), Theme.Sub, fSmall);
            applyThemeNote.TextAlign = ContentAlignment.MiddleLeft;
            y += S(24);

            smoothUiToggle = new Toggle("Smooth UI", s)
            {
                Location = new Point(0, y),
                Width = w,
                Hint = "Smooth animations and scrolling. Turn off for lower CPU use.",
                Height = S(50),
                On = st.SmoothUi,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            smoothUiToggle.Changed += () =>
            {
                st.SmoothUi = smoothUiToggle.On;
                Motion.SmoothUi = st.SmoothUi;
                st.Save();
            };
            p.Controls.Add(smoothUiToggle);
            y += S(56);

            var autoSyncT = new Toggle("Auto-sync theme to apps", s) { Location = new Point(0, y), Width = w, Hint = "Updates your other apps automatically whenever you change theme or colour here", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            autoSyncT.On = st.AutoSyncTheme;
            autoSyncT.Changed += () => { st.AutoSyncTheme = autoSyncT.On; st.Save(); };
            p.Controls.Add(autoSyncT);
            y += S(56);

            var trayT = new Toggle("Minimize to tray", s) { Location = new Point(0, y), Width = w, Hint = "Minimizing hides Minibar to a tray icon. The icon is only there while it's hidden.", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            trayT.On = st.MinimizeToTray;
            trayT.Changed += () => { st.MinimizeToTray = trayT.On; st.Save(); };
            p.Controls.Add(trayT);
            y += S(56);

            var brT = new Toggle("Brightness slider in tray", s) { Location = new Point(0, y), Width = w, Hint = "A tray icon with a slider per screen. Closing the window keeps Minibar in the tray.", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            brT.On = st.BrightnessTray;
            p.Controls.Add(brT);
            y += S(56);

            bootT = new Toggle("Start Minibar with Windows (hidden in tray)", s) { Location = new Point(0, y), Width = w, Hint = "Nothing opens, Minibar just waits in the tray.", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            bootT.On = TrayStartup.IsOn;
            bootT.Changed += () => SetStartWithWindows(bootT.On);
            brT.Changed += () => SetBrightnessTray(brT.On);
            p.Controls.Add(bootT);
            y += S(56);

            var updT = new Toggle("Check for updates when Minibar opens", s) { Location = new Point(0, y), Width = w, Hint = "At most once an hour. Nothing installs unless you click Update, or use Auto.", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            updT.On = st.CheckUpdates;
            updT.Changed += () => { st.CheckUpdates = updT.On; st.Save(); };
            p.Controls.Add(updT);
            y += S(56);

            keepT = new Toggle("Keep my apps updated", s) { Location = new Point(0, y), Width = w, Hint = "Checks every 6 hours and updates apps when you're not using them.", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            keepT.On = st.KeepUpdated;
            keepT.Changed += () => SetKeepUpdated(keepT.On);
            p.Controls.Add(keepT);
            y += S(56);
            keepLine = new NoteLine(s) { Location = new Point(0, y - S(4)), Size = new Size(w, S(40)), Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            keepLine.Add("Turn it on", 96, false, () => SetStartWithWindows(true));
            p.Controls.Add(keepLine);
            int keepEnd = y;

            var smT = new Toggle("Show the apps in Windows search", s) { Location = new Point(0, y), Width = w, Hint = "Start menu shortcuts, so typing \"Pulp\" in search opens it. Off removes them.", Height = S(50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            smT.On = st.StartMenu;
            smT.Changed += () => { st.StartMenu = smT.On; st.Save(); StartMenu.Reset(); SyncStartMenu(); };
            p.Controls.Add(smT);
            y += S(68);

            Lbl(p, "Finding your apps", 0, y, w, S(24), Theme.Text, fH2);
            Lbl(p, "Minibar uses, in order: a file you picked with Locate, the running app, its start-with-Windows entry, " +
                   "then the newest copy in your Claude Projects folder or Downloads. Backups are skipped.", 0, y + S(26), w, S(58), Theme.Dim, fSmall);
            y += S(92);
            var again = new FlatBtn("Look again", s) { Location = new Point(0, y), Width = S(130) };
            again.Click += (o, e) => LookAgain();
            p.Controls.Add(again);
            forget = new FlatBtn("Forget picked locations", s) { Location = new Point(S(140), y), Width = S(200) };
            forget.Click += (o, e) => { st.Located.Clear(); st.Save(); LookAgain(); UpdateForget(); };
            p.Controls.Add(forget);
            UpdateForget();
            y += S(62);

            Lbl(p, "Back up settings", 0, y, w, S(24), Theme.Text, fH2);
            Lbl(p, "One zip with the settings of every app and Minibar (link rules, device names, volumes, hotkeys...). " +
                   "Pulp's clipboard history isn't included. Restore puts them back and restarts the apps that were open.", 0, y + S(26), w, S(58), Theme.Dim, fSmall);
            y += S(92);
            var bk = new FlatBtn("Back up…", s) { Location = new Point(0, y), Width = S(130) };
            bk.Click += (o, e) => BackupSettings();
            p.Controls.Add(bk);
            var rs = new FlatBtn("Restore…", s) { Location = new Point(S(140), y), Width = S(130) };
            rs.Click += (o, e) => RestoreSettings();
            p.Controls.Add(rs);
            backupNote = Lbl(p, "", S(284), y, w - S(284), S(32), Theme.Sub, fSmall);
            backupNote.TextAlign = ContentAlignment.MiddleLeft;
            y += S(62);

            Lbl(p, "Minibar's own files", 0, y, w, S(24), Theme.Text, fH2);
            Lbl(p, "settings.ini and crash.log in %APPDATA%\\Minibar; old app versions in %LOCALAPPDATA%\\Minibar\\backup. Closing Minibar quits it, so nothing runs in the background (with the brightness slider or Keep my apps updated on, it stays in the tray until Exit).", 0, y + S(26), w, S(58), Theme.Dim, fSmall);
            y += S(92);
            var folder = new FlatBtn("Open data folder", s) { Location = new Point(0, y), Width = S(150) };
            folder.Click += (o, e) => { try { Directory.CreateDirectory(Settings.Dir); Process.Start("explorer.exe", "\"" + Settings.Dir + "\"")?.Dispose(); } catch { } };
            p.Controls.Add(folder);
            var copyDbg = new FlatBtn("Copy debug info", s) { Location = new Point(S(160), y), Width = S(150) };
            copyDbg.Click += (o, e) => CopyDebugInfo();
            p.Controls.Add(copyDbg);
            debugNote = Lbl(p, "", S(322), y, w - S(322), S(32), Theme.AccentText, fSmall);
            debugNote.TextAlign = ContentAlignment.MiddleLeft;
            y += S(38);
            Lbl(p, "Copies app versions and recent errors to paste in Discord", 0, y, w, S(24), Theme.Dim, fSmall);
            y += S(34);

            // the line under "Keep my apps updated" only takes room while that's on
            var below = p.Controls.Cast<Control>().Where(c => c != keepLine && c.Top >= keepEnd).Select(c => Tuple.Create(c, c.Top)).ToList();
            int end = y;
            layoutKeep = () =>
            {
                bool offer = st.KeepUpdated && !TrayStartup.IsOn;
                keepLine.ShowButtons(offer);
                keepLine.Line = offer ? "Closing keeps Minibar in the tray. Start with Windows is off." : "Closing the window keeps Minibar in the tray.";
                keepLine.Visible = st.KeepUpdated;
                int shift = st.KeepUpdated ? S(48) : 0, scrolled = body.Inner.Top;
                foreach (var c in below) c.Item1.Top = c.Item2 + shift;
                body.SetContentHeight(end + shift);
                if (keepOffer != null) LayoutKeepOffer();
            };
            body.SetContentHeight(y);
        }

        void ApplyThemeToAllApps(bool quiet)
        {
            try
            {
                int n = ThemeSync.ApplyToApps(apps, Theme.Mode, Theme.Accent);
                if (applyThemeNote == null) return;
                applyThemeNote.ForeColor = n > 0 ? Theme.AccentText : Theme.Sub;
                applyThemeNote.Text = n > 0
                    ? "Updated " + n + (n == 1 ? " app" : " apps") + ""
                    : quiet ? "" : "No installed app settings found yet";
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void CopyDebugInfo()
        {
            try
            {
                string ver = self.Version ?? Application.ProductVersion;
                var existing = dlist.Displays.Count > 0 ? dlist.Displays.ToList() : null;
                if (existing != null)
                {
                    SetClipboardDebug(DebugInfo.Build(ver, DebugInfo.WindowsVersion(), apps, existing, Log.Path));
                    return;
                }
                if (debugNote != null) { debugNote.ForeColor = Theme.Sub; debugNote.Text = "Collecting…"; }
                Task.Run(() =>
                {
                    List<DisplayInfo> scanned = null;
                    try { scanned = DisplayNative.Scan().Select(f => f.Info).ToList(); } catch { }
                    string text = DebugInfo.Build(ver, DebugInfo.WindowsVersion(), apps, scanned, Log.Path);
                    Ui(() => SetClipboardDebug(text));
                });
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void SetClipboardDebug(string text)
        {
            try
            {
                Clipboard.SetText(text);
                if (debugNote != null)
                {
                    debugNote.ForeColor = Theme.AccentText;
                    debugNote.Text = "Copied to clipboard";
                    var t = new Timer { Interval = 5000 };
                    t.Tick += (o, e) => { t.Stop(); t.Dispose(); if (debugNote != null && debugNote.Text == "Copied to clipboard") debugNote.Text = ""; };
                    t.Start();
                }
            }
            catch (Exception ex)
            {
                Log.Crash(ex);
                if (debugNote != null) { debugNote.ForeColor = Theme.Red; debugNote.Text = "Couldn't copy to clipboard"; }
            }
        }

        void BuildUpdates()
        {
            var p = NewPage("Updates", "", out updSub);
            checkBtn = new FlatBtn("Check now", s) { Location = new Point(p.Width - S(124) - S(12), S(6)), Width = S(124), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            checkBtn.Click += (o, e) => CheckForUpdates(true);
            p.Controls.Add(checkBtn);
            var backups = new FlatBtn("Old versions", s) { Location = new Point(p.Width - S(124) - S(12) - S(132), S(6)), Width = S(124), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            backups.Click += (o, e) => { try { Directory.CreateDirectory(Updater.BackupRoot); Process.Start("explorer.exe", "\"" + Updater.BackupRoot + "\"")?.Dispose(); } catch { } };
            p.Controls.Add(backups);
            ulist = new UpdateList(s) { Location = new Point(0, S(70)), Size = new Size(p.Width, p.Height - S(70)), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            ulist.AutoOn = a => AutoRules.AutoOn(st, a.Def.Name);
            ulist.SetRows(AllRows.ToList());
            ulist.Act += OnUpdateAct;
            p.Controls.Add(ulist);
            // offered once: gone for good after either button
            keepOffer = new NoteLine(s) { Location = new Point(0, S(70)), Size = new Size(p.Width, S(44)), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            keepOffer.Line = "Keep your apps updated by themselves?";
            keepOffer.Add("Turn on", 90, true, () => SetKeepUpdated(true));
            keepOffer.Add("Not now", 90, false, () => { st.KeepOfferDone = true; st.Save(); LayoutKeepOffer(); });
            p.Controls.Add(keepOffer);
            LayoutKeepOffer();
        }

        void LayoutKeepOffer()
        {
            bool show = !st.KeepUpdated && !st.KeepOfferDone;
            var p = ulist.Parent;
            keepOffer.Visible = show;
            int top = S(70) + (show ? S(52) : 0);
            ulist.SetBounds(0, top, p.Width, p.Height - top);
        }

        void UpdateCheckedText()
        {
            RefreshSide(false);
            UpdateAppsHeader();
            if (updSub == null) return;
            if (checking) { updSub.Text = "Checking GitHub…"; return; }
            int n = AllRows.Count(a => a.Found && Updater.State(a) == UpdState.Available);
            string when = st.LastCheck == DateTime.MinValue ? "Not checked yet" : "Checked " + Ago(DateTime.UtcNow - st.LastCheck);
            updSub.Text = when + (n > 0 ? "  ·  " + n + (n == 1 ? " update" : " updates") + " ready" : st.LastCheck == DateTime.MinValue ? "" : "  ·  everything's current")
                + "  ·  your settings are never touched by an update";
        }

        static string Ago(TimeSpan t) =>
            t.TotalMinutes < 1 ? "just now" : t.TotalMinutes < 60 ? (int)t.TotalMinutes + " min ago" : t.TotalHours < 24 ? (int)t.TotalHours + " h ago" : (int)t.TotalDays + " days ago";

        void RefreshBackups()
        {
            foreach (var a in AllRows)
            {
                a.Backup = a.Def.Self ? null : Updater.LatestBackup(a);
                a.BackupLabel = a.Backup == null ? null : Updater.BackupLabel(a.Backup);
            }
        }

        void CheckForUpdates(bool manual)
        {
            if (checking) return;
            checking = true;
            checkBtn.Enabled = false;
            UpdateCheckedText();
            var defs = AllRows.Select(a => a.Def).ToList();
            Task.Run(() =>
            {
                var results = new Dictionary<string, Release>();
                foreach (var d in defs)
                {
                    try { results[d.Name] = Updater.Check(d); }
                    catch (Exception ex) { Log.Crash(ex); }
                }
                Ui(() =>
                {
                    checking = false;
                    checkBtn.Enabled = true;
                    bool anyOk = false;
                    foreach (var a in AllRows)
                    {
                        if (!results.TryGetValue(a.Def.Name, out var r)) continue;
                        if (r.Problem != null && r.Problem != "missing" && a.Rel != null && a.Rel.Problem == null) continue;
                        a.Rel = r;
                        st.Releases[a.Def.Name] = r.Pack();
                        if (r.Problem == null || r.Problem == "missing") anyOk = true;
                    }
                    if (anyOk) { st.LastCheck = DateTime.UtcNow; held.Clear(); }
                    foreach (var a in AllRows)
                        if (st.Skip.TryGetValue(a.Def.Name, out var sk) && a.Rel?.Tag != null && a.Rel.Problem == null && !AutoRules.SameVersion(a.Rel.Tag, sk))
                            st.Skip.Remove(a.Def.Name);
                    st.Save();
                    ShowFailReasons();
                    UpdateCheckedText();
                    list.Invalidate();
                    ulist.Invalidate();
                    var autoList = apps.Where(AutoMay).ToList();
                    foreach (var a in autoList) if (!updateQueue.Contains(a)) updateQueue.Enqueue(a);
                    if (AutoMay(self)) selfAfterAll = true;
                    PumpUpdateAllQueue();
                    MaybeSelfLast();
                });
            });
        }

        // Auto's install-right-after-a-check; with "Keep my apps updated" on, the background rules do it instead
        bool AutoMay(AppInfo a) =>
            !st.KeepUpdated && st.AutoUpdate.Contains(a.Def.Name) && Updater.CanUpdate(a)
            && !AutoRules.Skipped(st, a.Def.Name, a.Rel?.Tag);

        void RunWorker(string name, Action work, Action<Exception> done)
        {
            Interlocked.Increment(ref workers);
            var th = new Thread(() =>
            {
                Exception err = null;
                Mutex m = null;
                try
                {
                    try { m = new Mutex(false, UpdateLock.Name); try { m.WaitOne(); } catch (AbandonedMutexException) { } }
                    catch { m = null; }
                    work();
                }
                catch (Exception ex) { err = ex; }
                finally
                {
                    try { m?.ReleaseMutex(); } catch { }
                    try { m?.Dispose(); } catch { }
                    Interlocked.Decrement(ref workers);
                }
                Ui(() =>
                {
                    try { done(err); }
                    finally { if (closeWhenDone && Volatile.Read(ref workers) == 0) Close(); }
                });
            }) { IsBackground = false, Name = name };
            th.Start();
        }

        bool SelfBusy(AppInfo a)
        {
            if (!self.Updating) return false;
            Fail(a, new InvalidOperationException("Minibar is updating itself. Try again in a moment."));
            return true;
        }

        void InstallNew(AppInfo a)
        {
            if (a.Found || a.Busy != null || a.Updating || SelfBusy(a)) return;
            a.Updating = true;
            a.Busy = "Waiting…";
            a.Error = null;
            list.Invalidate(); ulist.Invalidate();
            string self = null;
            try { self = Application.ExecutablePath; } catch { }
            var rel = a.Rel;
            string exe = null;
            RunWorker("Minibar install " + a.Def.Name,
                () => exe = Updater.InstallNew(a.Def, rel, self, msg => Ui(() => { a.Busy = msg; list.Invalidate(); ulist.Invalidate(); })),
                err =>
                {
                    a.Busy = null;
                    a.Updating = false;
                    if (err != null) { Fail(a, err); list.Invalidate(); return; }
                    st.Located[a.Def.Name] = exe;
                    st.Save();
                    Apps.Locate(a, st, null);
                    a.Icon?.Dispose(); a.Icon = null;
                    if (a.Def.Name != "Fizz")
                    {
                        try { Apps.Start(a, ""); } catch (Exception ex) { Log.Crash(ex); }
                        a.Note = a.Def.Name + " is installed and running.";
                    }
                    else a.Note = "Fizz is installed. Read the note below, then press Start.";
                    a.NoteUntil = DateTime.Now.AddSeconds(10); RepaintLater(10200);
                    Rescan();
                    UpdateForget();
                    ulist.Invalidate();
                });
        }

        void StartInstall(AppInfo a)
        {
            if (a.Updating || a.Busy != null || !Updater.CanUpdate(a) || SelfBusy(a)) return;
            if (Apps.BusyWithWork(a))
            {
                a.Queued = true;
                list.Invalidate(); ulist.Invalidate();
                return;
            }
            a.Queued = false;
            a.Updating = true;
            a.Busy = "Waiting…";
            a.Error = null;
            list.Invalidate(); ulist.Invalidate();
            string target = a.Rel.Label;
            RunWorker("Minibar update " + a.Def.Name,
                () => Updater.Install(a, msg => Ui(() => { a.Busy = msg; list.Invalidate(); ulist.Invalidate(); })),
                err =>
                {
                    a.Busy = null;
                    a.Updating = false;
                    Apps.ReadVersion(a, true);
                    a.Icon?.Dispose(); a.Icon = null;
                    if (err != null)
                    {
                        if (err is UpdateCrashedException) { st.Skip[a.Def.Name] = "v" + target; st.Save(); }
                        Fail(a, err);
                    }
                    else
                    {
                        if (st.Skip.Remove(a.Def.Name) | st.Fails.Remove(a.Def.Name)) st.Save();
                        a.Note = a.Def.Name + " updated to v" + target + ". Your settings were kept."; a.NoteUntil = DateTime.Now.AddSeconds(10); RepaintLater(10200);
                    }
                    RefreshBackups();
                    Rescan();
                    ulist.Invalidate();
                    UpdateCheckedText();
                    PumpUpdateAllQueue();
                    MaybeSelfLast();
                });
        }

        void StartSelfUpdate()
        {
            if (self.Updating || !Updater.CanUpdate(self)) return;
            if (Volatile.Read(ref workers) > 0 || apps.Any(x => x.Updating))
            {
                Fail(self, new InvalidOperationException("Wait for the other update to finish, then update Minibar."));
                ulist.Invalidate();
                return;
            }
            self.Updating = true;
            Updater.SelfArgsExtra = Visible ? "" : " " + TrayRules.HiddenArg;
            self.Busy = "Downloading…";
            ulist.Invalidate();
            RunWorker("Minibar self-update",
                () => Updater.SelfUpdate(self, msg => Ui(() => { self.Busy = msg; ulist.Invalidate(); })),
                err =>
                {
                    self.Updating = false;
                    self.Busy = null;
                    if (err != null) { Fail(self, err); ulist.Invalidate(); return; }
                    closeWhenDone = false;
                    Close();
                });
        }

        void RollBack(AppInfo a)
        {
            if (a.Busy != null || a.Backup == null || SelfBusy(a)) return;
            string label = a.BackupLabel ?? "the previous version";
            string left = Apps.VersionText(a.Exe);   // the version he's going back from
            a.Busy = "Restoring…";
            a.Updating = true;
            list.Invalidate(); ulist.Invalidate();
            RunWorker("Minibar rollback " + a.Def.Name,
                () => Updater.Rollback(a, msg => Ui(() => { a.Busy = msg; list.Invalidate(); ulist.Invalidate(); })),
                err =>
                {
                    a.Busy = null;
                    a.Updating = false;
                    Apps.ReadVersion(a, true);
                    a.Icon?.Dispose(); a.Icon = null;
                    if (err != null) Fail(a, err);
                    else
                    {
                        string skip = a.Rel?.Tag != null && a.Rel.Problem == null ? a.Rel.Tag : left != null ? "v" + left : null;
                        if (skip != null) { st.Skip[a.Def.Name] = skip; st.Save(); }
                        a.Note = a.Def.Name + " is back on " + label + "."; a.NoteUntil = DateTime.Now.AddSeconds(10); RepaintLater(10200);
                    }
                    RefreshBackups();
                    Rescan();
                    ulist.Invalidate();
                    UpdateCheckedText();
                });
        }

        void RepaintLater(int ms)
        {
            var t = new Timer { Interval = ms };
            t.Tick += (o, e) => { t.Stop(); t.Dispose(); list.Invalidate(); ulist?.Invalidate(); };
            t.Start();
        }

        void OnUpdateAct(AppInfo a, string id)
        {
            try
            {
                switch (id)
                {
                    case "update": if (a.Def.Self) StartSelfUpdate(); else if (a.Queued) { a.Queued = false; list.Invalidate(); ulist.Invalidate(); } else StartInstall(a); break;
                    case "auto":
                        AutoRules.FlipAuto(st, a.Def.Name);
                        st.Save();
                        ulist.Invalidate();
                        if (AutoMay(a)) { if (a.Def.Self) StartSelfUpdate(); else StartInstall(a); }
                        break;
                    case "notes":
                        if (a.Rel != null && whatsNew != null)
                            whatsNew.OpenCard(a, CaptureClientBackdrop());
                        break;
                    case "rollback": RollBack(a); break;
                }
            }
            catch (Exception ex) { Fail(a, ex); ulist.Invalidate(); }
        }

        // ------------------------------------------------------------ settings backup
        IEnumerable<AppInfo> BackupRows => apps.Concat(new[] { self });

        void BackupSettings()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            using (var dlg = new SaveFileDialog
            {
                Title = "Save a settings backup",
                Filter = "Zip file (*.zip)|*.zip",
                FileName = "Minibar settings " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip",
                InitialDirectory = docs,
                OverwritePrompt = true
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                st.Save();
                string path = dlg.FileName;
                backupNote.ForeColor = Theme.Sub;
                backupNote.Text = "Saving…";
                Task.Run(() =>
                {
                    string msg; bool ok = true;
                    try { int n = SettingsBackup.Create(BackupRows, path); msg = "Saved " + n + " apps' settings to " + Path.GetFileName(path); }
                    catch (Exception ex) { Log.Crash(ex); msg = "Couldn't save: " + ex.Message; ok = false; }
                    Ui(() => { backupNote.ForeColor = ok ? Theme.AccentText : Theme.Red; backupNote.Text = msg; });
                });
            }
        }

        void RestoreSettings()
        {
            string file;
            using (var dlg = new OpenFileDialog { Title = "Pick a Minibar settings backup", Filter = "Zip file (*.zip)|*.zip", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            SettingsBackup.Contents c;
            try { c = SettingsBackup.Open(file); }
            catch (Exception ex) { backupNote.ForeColor = Theme.Red; backupNote.Text = ex.Message; return; }
            try
            {
                string list = string.Join(", ", c.Apps);
                using (var dlg = new DarkConfirm("Restore settings?", "From the backup made " + (c.Made ?? "earlier") + ": " + list + ".\n\n" +
                    "Their current settings are replaced (a copy is kept in %LOCALAPPDATA%\\Minibar). Apps that are open close for a moment.", "Restore", s))
                    if (dlg.ShowDialog(this) != DialogResult.OK) { SettingsBackup.Discard(c); return; }
                backupNote.ForeColor = Theme.Sub;
                backupNote.Text = "Restoring…";
                bool self = c.Apps.Contains(self_Name);
                Task.Run(() =>
                {
                    string msg; bool ok = true;
                    try
                    {
                        var done = SettingsBackup.Restore(c, apps, m => Ui(() => backupNote.Text = m));
                        if (self)
                        {
                            File.Copy(Path.Combine(c.Dir, self_Name, "settings.ini"), Settings.FilePath, true);
                            done.Add("Minibar");
                        }
                        msg = "Restored: " + string.Join(", ", done);
                    }
                    catch (Exception ex) { Log.Crash(ex); msg = "Couldn't restore: " + ex.Message; ok = false; }
                    finally { SettingsBackup.Discard(c); }
                    Ui(() =>
                    {
                        if (ok && self)
                        {
                            var fresh = Settings.Load();
                            st.CopyFrom(fresh);
                            Motion.SmoothUi = st.SmoothUi;
                            if (smoothUiToggle != null) smoothUiToggle.On = st.SmoothUi;
                            sidebarCollapsed = st.SidebarCollapsed;
                            SyncKeep();
                            navWidthSpring.Snap(sidebarCollapsed ? CollapsedNavW : ExpandedNavW);
                            if (Theme.TryHex(st.Accent, out var col) && st.Accent.Length > 0) Theme.SetAccent(col); else Theme.SetAccent(Theme.DefaultAccent);
                            if (swatchRow != null) swatchRow.Value = Theme.Accent;
                            var tm = Theme.ParseMode(st.Theme);
                            if (themePick != null) themePick.Index = (int)tm;
                            ApplyTheme(tm);
                            LayoutPages(onlyActive: false);
                            RefreshAll(this);
                        }
                        backupNote.ForeColor = ok ? Theme.AccentText : Theme.Red;
                        backupNote.Text = msg;
                        LookAgain();
                    });
                });
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        const string self_Name = "Minibar";

        void UpdateForget() { if (forget != null) forget.Enabled = st.Located.Count > 0; }

        // ------------------------------------------------------------ live state
        void Rescan()
        {
            try
            {
                Apps.Scan(apps, st);
                foreach (var a in apps) if (a.Def.RunName != null) Apps.ReadStartup(a, st, false);
                SyncStartMenu();
                RunQueue(false);
                int found = apps.Count(a => a.Found), running = apps.Count(a => a.Running);
                appsSub.Text = InZip ? "Minibar is running from inside the zip. Extract it to a folder first (or use Minibar-Setup) so it can update itself."
                    : found == 0 ? "None of your apps are on this PC yet. Press Install on a card to get one from GitHub."
                    : running + " of " + found + " running"
                      + (found < apps.Count ? "  ·  " + (apps.Count - found) + " not installed" : "");
                list.Invalidate();
                if (page == 1) { ulist.Invalidate(); UpdateCheckedText(); }
                UpdateAppsHeader();
                MaybeSelfLast();
                RefreshSide(false);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void RunQueue(bool refresh)
        {
            try
            {
                foreach (var a in apps.Where(x => x.Queued && !x.Updating).ToList())
                {
                    if (refresh) { a.Pids = Apps.PidsNow(a); a.Running = a.Pids.Count > 0; }
                    if (Apps.BusyWithWork(a)) continue;
                    if (Updater.CanUpdate(a)) StartInstall(a); else a.Queued = false;
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        static readonly bool InZip = Apps.InTemp(Application.ExecutablePath);

        void LookAgain()
        {
            StartMenu.Reset();
            foreach (var a in apps) Apps.Locate(a, st, null);
            Rescan();
            QueryTasks();
            if (page == DisplaysPage) RefreshDisplays(false); else dispStale = true;
        }

        void QueryTasks()
        {
            foreach (var a in apps.Where(x => x.Def.TaskName != null))
            {
                var app = a;
                Task.Run(() =>
                {
                    try { Apps.ReadStartup(app, st, true); } catch (Exception ex) { Log.Crash(ex); }
                    Ui(() => list.Invalidate());
                });
            }
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { try { a(); } catch (Exception ex) { Log.Crash(ex); } })); }
            catch { }
        }

        void Fail(AppInfo a, Exception ex)
        {
            if (!(ex is OperationCanceledException) && !(ex is InvalidOperationException)) Log.Crash(ex);
            a.Error = ex.Message;
            a.ErrorUntil = DateTime.Now.AddSeconds(7);
            list.Invalidate();
            var t = new Timer { Interval = 7200 };
            t.Tick += (o, e) => { t.Stop(); t.Dispose(); list.Invalidate(); ulist?.Invalidate(); };
            t.Start();
        }

        void Background(AppInfo a, string busy, Action work, Action after = null)
        {
            if (a.Busy != null) return;
            a.Busy = busy;
            a.Error = null;
            list.Invalidate();
            Task.Run(() =>
            {
                Exception err = null;
                try { work(); } catch (Exception ex) { err = ex; }
                Ui(() =>
                {
                    a.Busy = null;
                    if (err != null) Fail(a, err);
                    after?.Invoke();
                    Rescan();
                });
            });
        }

        void OnAct(AppInfo a, string id)
        {
            try
            {
                switch (id)
                {
                    case "start":
                        Background(a, a.Def.Openable ? "Opening…" : "Starting…", () => { Apps.StartAndOpen(a); System.Threading.Thread.Sleep(900); });
                        break;
                    case "open":
                        Background(a, "Opening…", () => { Apps.Open(a); System.Threading.Thread.Sleep(600); });
                        break;
                    case "stop":
                        Background(a, "Stopping…", () => Apps.Stop(a));
                        break;
                    case "startup":
                        {
                            bool on = a.Startup != true;
                            string kept = st.RunCmd.TryGetValue(a.Def.Name, out var k) ? k : null;
                            Tuple<bool, string> remember = null;
                            Background(a, on ? "Turning on…" : "Turning off…",
                                () => { remember = Apps.SetStartup(a, kept, on); Apps.ReadStartup(a, st, true); },
                                () =>
                                {
                                    if (remember == null) return;
                                    if (remember.Item1) st.RunCmd[a.Def.Name] = remember.Item2; else st.RunCmd.Remove(a.Def.Name);
                                    st.Save();
                                });
                            break;
                        }
                    case "folder": Apps.ShowFile(a.Exe); break;
                    case "data": Apps.OpenFolder(a.DataDir); break;
                    case "log": Apps.OpenText(a.LogPath); break;
                    case "locate": PickExe(a); break;
                    case "install": InstallNew(a); break;
                    case "rescan": Apps.Locate(a, st, null); Rescan(); if (a.Def.TaskName != null) QueryTasks(); if (!a.Found) Fail(a, new InvalidOperationException("Still not found. Use Locate to pick " + a.Def.Name + ".exe.")); break;
                    case "update": if (a.Queued) { a.Queued = false; list.Invalidate(); ulist.Invalidate(); } else StartInstall(a); break;
                    case "info": list.ToggleInfo(a); break;
                    case "link:pawnio": Process.Start(new ProcessStartInfo("https://pawnio.eu/") { UseShellExecute = true })?.Dispose(); break;
                    case "link:presentmon": Process.Start(new ProcessStartInfo("https://github.com/GameTechDev/PresentMon/releases") { UseShellExecute = true })?.Dispose(); break;
                    case "pawn":
                        Background(a, "Installing…", () => Apps.InstallPawnIO(a));
                        break;
                }
            }
            catch (Exception ex) { Fail(a, ex); }
        }

        void PickExe(AppInfo a)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Where is " + a.Def.Name + ".exe?",
                Filter = a.Def.Name + "|" + a.Def.Name + "*.exe|Programs (*.exe)|*.exe",
                InitialDirectory = a.Exe != null ? Path.GetDirectoryName(a.Exe) : Directory.Exists(Apps.ProjectsRoot) ? Apps.ProjectsRoot : Apps.Downloads,
                CheckFileExists = true
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!Apps.IsAppExe(dlg.FileName, a.Def))
                {
                    Fail(a, new InvalidOperationException("That isn't " + a.Def.Name + ". Pick " + a.Def.Name + ".exe (it may be called something like \"" + a.Def.Name + " (2).exe\")."));
                    return;
                }
                st.Located[a.Def.Name] = dlg.FileName;
                st.Save();
                UpdateForget();
                Apps.Locate(a, st, null);
                if (a.Def.TaskName == null) Apps.ReadStartup(a, st, false); else QueryTasks();
                Rescan();
            }
        }

        // ------------------------------------------------------------ side menu: Devices, Refill, update card
        int ReadyCount() => AllRows.Count(a => a.Found && Updater.State(a) == UpdState.Available);
        bool UpdatesBusy => self.Updating || selfAfterAll || updateQueue.Count > 0 || apps.Any(a => a.Updating || a.Queued);

        void BuildSide()
        {
            fSideHead = Theme.UiSemi(9f);
            fSideName = Theme.UiSemi(9.25f);
            fSideDev = Theme.UiSemi(8.75f);
            fSideSmall = Theme.Ui(8.5f);
            fLowPill = Theme.UiSemi(8.25f);
            fSideBolt = new Font(Theme.IconFont, 8.5f);
            fSideIcon = new Font(Theme.IconFont, 10f);
            FlatBtn Btn(string text, bool primary, Action click)
            {
                var b = new FlatBtn(text, s, primary) { BackColor = Theme.Nav, Visible = false, Font = Theme.UiSemi(9.25f), TabStop = false };
                b.Click += (o, e) => { try { click(); } catch (Exception ex) { Log.Crash(ex); } };
                Controls.Add(b);
                return b;
            }
            undoBtn = Btn("Undo", false, () => RunRefill("--undo-last"));
            pauseBtn = Btn("Pause", false, () => RunRefill(refill != null && SideMenu.IsPaused(refill, DateTime.UtcNow) ? "--resume" : "--pause 60"));
            updateAllBtn = Btn("Update all", true, UpdateAll);
        }

        void RefreshSide(bool force)
        {
            try
            {
                if (undoBtn == null) return;
                var now = DateTime.UtcNow;

                var juice = apps.FirstOrDefault(a => a.Def.Name == "Juice");
                devices = juice != null && juice.Found && juice.Running ? SideMenu.ParseJuice(SideMenu.ReadSmall(Path.Combine(juice.DataDir, "status.txt"))) : new List<Device>();

                RefillStatus r = null;
                if (SideMenu.RefillRunning())
                {
                    r = SideMenu.ParseRefill(SideMenu.ReadSmall(SideMenu.RefillStatusPath));
                    if (r != null && !File.Exists(r.Exe)) r = null;
                }
                refill = r;

                int ready = ReadyCount();
                bool busy = UpdatesBusy;
                side = SideMenu.Arrange(ClientSize.Height, s, devices.Count, refill != null, ready > 0 && !busy && !checking);
                shownDevices = SideMenu.Pick(devices, side.DevicesShown);

                bool sideExpanded = !sidebarCollapsed && ExpandFrac >= 0.92f;
                int bx = S(14), bw = ExpandedNavW - S(28), half = (bw - S(6)) / 2;
                bool showRefill = sideExpanded && side.RefillTop >= 0;
                if (showRefill)
                {
                    int by = side.RefillTop + S(SideMenu.RefillH) - S(32);
                    undoBtn.Bounds = new Rectangle(bx, by, half, S(32));
                    pauseBtn.Bounds = new Rectangle(bx + half + S(6), by, bw - half - S(6), S(32));
                    bool paused = SideMenu.IsPaused(refill, now);
                    pauseBtn.Text = paused ? (refill.Paused == "off" ? "Turn on" : "Resume") : "Pause";
                    undoBtn.Enabled = !refillBusy && !string.IsNullOrEmpty(refill.LastFile);
                    pauseBtn.Enabled = !refillBusy;
                }
                undoBtn.Visible = pauseBtn.Visible = showRefill;

                bool showCardBtn = sideExpanded && side.CardButton;
                if (showCardBtn)
                {
                    updateAllBtn.Bounds = new Rectangle(S(20), side.CardTop + side.CardHeight - S(12) - S(32), ExpandedNavW - S(40), S(32));
                    updateAllBtn.Enabled = true;
                }
                updateAllBtn.Visible = showCardBtn;

                string sig = string.Join("|", sidebarCollapsed, ExpandFrac.ToString("0.00"), side.DevicesTop, side.DevicesShown, side.RefillTop, side.CardTop, side.CardButton, ready, busy, checking,
                    string.Join(",", shownDevices.Select(d => d.Type + d.Percent + d.Charging + d.Name)),
                    refill == null ? "" : SideMenu.RefillBadge(refill, now) + SideMenu.RefillLine(refill, now) + refillBusy,
                    st.LastCheck == DateTime.MinValue ? "" : SideMenu.Ago(now - st.LastCheck), Theme.Accent.ToArgb());
                if (force || sig != sideSig)
                {
                    sideSig = sig;
                    Invalidate(new Rectangle(0, 0, Math.Max(NavW, ExpandedNavW) + S(2), ClientSize.Height));
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void DrawSide(Graphics g, float ef)
        {
            if (ef < 0.35f) return; // Hidden when sidebar is collapsed (including low-battery pills)
            try
            {
                var stClip = g.Save();
                g.SetClip(new Rectangle(0, S(SideMenu.NavItemsBottom), Math.Max(0, NavW - S(4)), ClientSize.Height - S(SideMenu.NavItemsBottom)));

                var now = DateTime.UtcNow;
                int x = S(14), w = ExpandedNavW - S(28);
                var left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
                var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

                if (side.DevicesTop >= 0)
                {
                    int y = side.DevicesTop;
                    TextRenderer.DrawText(g, "Devices", fSideHead, new Rectangle(x, y, w, S(SideMenu.DevHeader)), Theme.Sub, left);
                    y += S(SideMenu.DevHeader);
                    foreach (var d in shownDevices)
                    {
                        Color c = d.Low ? Theme.Red : Theme.Accent;
                        TextRenderer.DrawText(g, SideMenu.Glyph(d.Type), fSideIcon, new Rectangle(x - S(2), y, S(20), S(22)), d.Low ? Theme.Red : Theme.Sub, Ux.C);
                        string pct = d.Percent + "%";

                        int pw;
                        if (d.Low)
                        {
                            // Crisp low-battery warning pill (<= 20%, hidden when collapsed)
                            pw = TextRenderer.MeasureText(g, pct, fLowPill, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(12);
                            var lowPill = new Rectangle(x + w - pw, y + S(2), pw, S(18));
                            Surface.FillRound(g, lowPill, Color.FromArgb(Theme.IsLight ? 34 : 44, Theme.Red), S(9));
                            Surface.StrokeRound(g, new RectangleF(lowPill.X + 0.5f, lowPill.Y + 0.5f, lowPill.Width - 1f, lowPill.Height - 1f), Color.FromArgb(100, Theme.Red), S(9), Math.Max(1f, s));
                            TextRenderer.DrawText(g, pct, fLowPill, lowPill, Theme.Red, Ux.C);
                        }
                        else
                        {
                            pw = TextRenderer.MeasureText(g, pct, fSideHead, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(2);
                            TextRenderer.DrawText(g, pct, fSideHead, new Rectangle(x + w - pw, y, pw, S(22)), Theme.Sub, right | TextFormatFlags.NoPadding);
                        }

                        int bolt = d.Charging ? S(13) : 0;
                        if (d.Charging) TextRenderer.DrawText(g, "\uE945", fSideBolt, new Rectangle(x + w - pw - bolt, y, bolt, S(22)), Theme.AccentText, Ux.C);
                        TextRenderer.DrawText(g, d.Name, fSideDev, new Rectangle(x + S(22), y, Math.Max(S(24), w - S(22) - pw - bolt - S(3)), S(22)), Theme.Text, left | TextFormatFlags.NoPadding);

                        var track = new RectangleF(x + S(22), y + S(26), w - S(22), S(5));
                        Surface.FillRound(g, track, Theme.Bar, S(2.5f));
                        string devKey = d.Type + ":" + d.Name;
                        if (!devBars.TryGetValue(devKey, out var db)) { db = new SpringFloat(22f, 0.004f); db.Snap(d.Percent / 100f); devBars[devKey] = db; }
                        float frac = db.Update(d.Percent / 100f, this);
                        float fw = Math.Max(S(5), track.Width * frac);
                        Surface.FillRound(g, new RectangleF(track.X, track.Y, Math.Min(track.Width, fw), track.Height), c, S(2.5f));
                        y += S(SideMenu.DevRow);
                    }
                }
                if (side.DividerY >= 0)
                    g.DrawLine(Surface.Pen(Theme.SideLine, Math.Max(1f, s)), x, side.DividerY, x + w, side.DividerY);

                if (side.RefillTop >= 0 && refill != null)
                {
                    int y = side.RefillTop;
                    TextRenderer.DrawText(g, "Refill", fSideHead, new Rectangle(x, y, w / 2, S(22)), Theme.Sub, left);
                    string badge = SideMenu.RefillBadge(refill, now);
                    int bdw = TextRenderer.MeasureText(g, badge, fSideSmall, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + S(12);
                    var bdr = new Rectangle(x + w - bdw, y + S(2), bdw, S(18));
                    Surface.FillRound(g, bdr, Theme.Pill, S(9));
                    TextRenderer.DrawText(g, badge, fSideSmall, bdr, Theme.Sub, Ux.C);
                    TextRenderer.DrawText(g, SideMenu.RefillLine(refill, now), fSideName, new Rectangle(x, y + S(24), w, S(22)), Theme.Text, left);
                }

                // Elevated Update card with Surface.cs sheen & top rim
                var card = new RectangleF(S(10), side.CardTop, ExpandedNavW - S(20), side.CardHeight);
                Surface.DrawCard(g, card, S(9), s, 0f, false, Theme.SideCard, Theme.SideEdge);
                int ready = ReadyCount();
                bool ever = st.LastCheck != DateTime.MinValue;
                string title = SideMenu.UpdateTitle(ready, checking, UpdatesBusy, ever);
                string sub = UpdatesBusy ? (apps.Any(a => a.Queued) ? "Waiting for " + apps.First(a => a.Queued).Def.Name : "Settings are kept")
                    : checking ? "Asking GitHub" : ever ? "Checked " + SideMenu.Ago(now - st.LastCheck) : "Check on the Updates page";
                Theme.Disc(g, new PointF(card.X + S(14), card.Y + S(12) + S(11)), S(3.8f), ready > 0 || ever || checking || UpdatesBusy ? Theme.Accent : Theme.Dim);
                TextRenderer.DrawText(g, title, fSideName, new Rectangle((int)card.X + S(24), (int)card.Y + S(12), (int)card.Width - S(30), S(22)), Theme.Text, left);
                TextRenderer.DrawText(g, sub, fSideSmall, new Rectangle((int)card.X + S(12), (int)card.Y + S(36), (int)card.Width - S(18), S(20)), Theme.Sub, left);

                g.Restore(stClip);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        void DrawBadge(Graphics g, Rectangle navItem, int n, float ef)
        {
            if (n <= 0) return;
            if (ef < 0.45f)
            {
                // Collapsed rail: compact accent indicator dot on the Updates icon
                var dotC = new PointF(navItem.Right - S(7), navItem.Y + S(8));
                Theme.Disc(g, dotC, S(4.5f), Theme.Nav);
                Theme.Disc(g, dotC, S(3.3f), Theme.Accent);
                return;
            }
            string t = n > 9 ? "9+" : n.ToString();
            float d = S(20), wd = n > 9 ? S(26) : d;
            var r = new RectangleF(navItem.Right - S(10) - wd, navItem.Y + (navItem.Height - d) / 2f, wd, d);
            Surface.FillRound(g, r, Theme.Accent, d / 2f);
            TextRenderer.DrawText(g, t, fSideHead, Rectangle.Round(r), Theme.OnAccent, Ux.C);
        }

        void UpdateAll()
        {
            updateQueue.Clear();
            foreach (var a in apps.Where(x => !x.Queued && !x.Updating && Updater.CanUpdate(x)).ToList())
            {
                if (Apps.BusyWithWork(a))
                {
                    a.Queued = true;
                    a.Note = "Skipped " + a.Def.Name + " (busy)";
                    a.NoteUntil = DateTime.Now.AddSeconds(10);
                    RepaintLater(10200);
                }
                else updateQueue.Enqueue(a);
            }
            if (Updater.CanUpdate(self)) selfAfterAll = true;
            PumpUpdateAllQueue();
            MaybeSelfLast();
            UpdateAppsHeader();
            RefreshSide(true);
            list.Invalidate(); ulist.Invalidate();
        }

        void PumpUpdateAllQueue()
        {
            if (self.Updating || apps.Any(x => x.Updating) || Volatile.Read(ref workers) > 0) return;
            while (updateQueue.Count > 0)
            {
                var next = updateQueue.Dequeue();
                if (!Updater.CanUpdate(next) || next.Updating || next.Queued) continue;
                if (Apps.BusyWithWork(next))
                {
                    next.Queued = true;
                    next.Note = "Skipped " + next.Def.Name + " (busy)";
                    next.NoteUntil = DateTime.Now.AddSeconds(10);
                    RepaintLater(10200);
                    continue;
                }
                StartInstall(next);
                return;
            }
        }

        void MaybeSelfLast()
        {
            if (!selfAfterAll) return;
            if (updateQueue.Count > 0 || apps.Any(x => x.Updating || x.Queued) || Volatile.Read(ref workers) > 0) return;
            selfAfterAll = false;
            if (Updater.CanUpdate(self)) StartSelfUpdate();
            RefreshSide(true);
        }

        void RunRefill(string args)
        {
            var r = refill;
            if (r == null || refillBusy) return;
            refillBusy = true;
            RefreshSide(true);
            string exe = r.Exe;
            Task.Run(() =>
            {
                try
                {
                    using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) }))
                        p?.WaitForExit(15000);
                }
                catch (Exception ex) { Log.Crash(ex); }
                Ui(() => { refillBusy = false; RefreshSide(true); });
            });
        }

        public void RefreshSideForTest() => RefreshSide(true);
        public SideLayout SideForTest => side;
        public List<Device> ShownDevicesForTest => shownDevices;
        public IEnumerable<Control> SideButtonsForTest => new Control[] { undoBtn, pauseBtn, updateAllBtn };

        // ------------------------------------------------------------ Tonic 168px -> 52px Collapsible Sidebar & Spring Nav Pill
        Rectangle LogoRect() => new Rectangle(PillPad, S(16), NavW - PillPad * 2, S(38));
        Rectangle NavItem(int i) => new Rectangle(PillPad, S(70) + i * S(40), NavW - PillPad * 2, S(36));

        void ToggleSidebar()
        {
            sidebarCollapsed = !sidebarCollapsed;
            st.SidebarCollapsed = sidebarCollapsed;
            st.Save();
            float targetW = sidebarCollapsed ? CollapsedNavW : ExpandedNavW;
            navWidthSpring.Update(targetW, this);
            LayoutPages(onlyActive: false);
            RefreshSide(true);
            UpdateNavTooltip();
            Invalidate();
        }

        void UpdateNavTooltip()
        {
            string key = hoverLogo ? (sidebarCollapsed ? "logo:1" : "logo:0")
                : (hoverNav >= 0 && sidebarCollapsed) ? "nav:" + hoverNav
                : "";
            if (key == lastNavTip) return;
            lastNavTip = key;
            if (hoverLogo) tips.SetToolTip(this, sidebarCollapsed ? "Expand sidebar" : "Collapse sidebar");
            else if (hoverNav >= 0 && hoverNav < pages.Length && sidebarCollapsed) tips.SetToolTip(this, pages[hoverNav]);
            else tips.SetToolTip(this, null);
        }

        void ShowPage(int i, bool animate = true)
        {
            if (i < 0 || i >= pagePanels.Count) return;
            whatsNew?.CloseCard();
            bool changed = i != page;
            int prev = page;
            page = i;
            for (int k = 0; k < pagePanels.Count; k++) pagePanels[k].Visible = k == i;

            if (changed && animate && Motion.CanAnimateOwner(this))
            {
                pageSlideDir = i > prev ? 1 : -1;
                pageTrans.Start(0f, 1f, 160f, this);
                LayoutPages(onlyActive: true);
            }
            else
            {
                pageTrans.Snap(1f);
                LayoutPages(onlyActive: false);
            }

            UpdateWmiWatcher();
            if (i == 1) { RefreshBackups(); UpdateCheckedText(); }
            if (i == DisplaysPage && dispStale) RefreshDisplays(false);
            MemoryTimer();
            Invalidate();
        }

        Bitmap CaptureClientBackdrop()
        {
            try
            {
                bool wasVisible = whatsNew != null && whatsNew.Visible;
                if (wasVisible) whatsNew.Visible = false;
                using (var all = new Bitmap(Math.Max(1, Width), Math.Max(1, Height)))
                {
                    DrawToBitmap(all, new Rectangle(Point.Empty, all.Size));
                    Point o;
                    try { o = IsHandleCreated ? PointToScreen(Point.Empty) : Point.Empty; } catch { o = Point.Empty; }
                    int cx = Math.Max(0, Math.Min(o.X - Left, all.Width - 1));
                    int cy = Math.Max(0, Math.Min(o.Y - Top, all.Height - 1));
                    int cw = Math.Max(1, Math.Min(ClientSize.Width, all.Width - cx));
                    int ch = Math.Max(1, Math.Min(ClientSize.Height, all.Height - cy));
                    var snap = all.Clone(new Rectangle(cx, cy, cw, ch), all.PixelFormat);
                    if (wasVisible && whatsNew != null) whatsNew.Visible = true;
                    return snap;
                }
            }
            catch { return null; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Advance sidebar width layout smoothly if collapsing/expanding
            float targetNavW = sidebarCollapsed ? CollapsedNavW : ExpandedNavW;
            bool wasAnimNav = navWidthSpring.IsAnimating;
            navWidthSpring.Update(targetNavW, this);
            if (wasAnimNav || navWidthSpring.IsAnimating)
            {
                LayoutPages(onlyActive: navWidthSpring.IsAnimating);
                RefreshSide(false);
            }

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Bg);
            g.FillRectangle(Surface.Brush(Theme.Nav), 0, 0, NavW, ClientSize.Height);

            // OLED / Light: crisp 1px hairline under the title bar + subtle nav edge below row 0
            if (Theme.Hairline != Color.Empty)
            {
                g.SmoothingMode = SmoothingMode.None;
                int hlPx = Math.Max(1, S(1));
                g.FillRectangle(Surface.Brush(Theme.Hairline), 0, 0, ClientSize.Width, hlPx);
                g.FillRectangle(Surface.Brush(Theme.Hairline), NavW - hlPx, hlPx, hlPx, ClientSize.Height - hlPx);
                g.SmoothingMode = SmoothingMode.AntiAlias;
            }

            float ef = ExpandFrac;
            var labelClip = new Rectangle(0, 0, Math.Max(0, NavW - S(8)), ClientSize.Height);
            const TextFormatFlags clipFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            // Collapsible header button: original Minibar logo + chevron toggle
            var lr = LogoRect();
            if (downLogo) Surface.FillRound(g, lr, Theme.CardHover, S(7));
            else if (hoverLogo) Surface.FillRound(g, lr, Theme.NavHover, S(7));

            float logoSz = S(28);
            float logoCollapsedX = lr.X + (lr.Width - logoSz) / 2f;
            float logoExpandedX = lr.X + S(4);
            float logoX = logoCollapsedX + (logoExpandedX - logoCollapsedX) * ef;
            float logoY = lr.Y + (lr.Height - logoSz) / 2f;
            Theme.DrawLogo(g, new RectangleF(logoX, logoY, logoSz, logoSz));

            if (ef > 0.08f)
            {
                var stSave = g.Save();
                g.SetClip(labelClip);
                TextRenderer.DrawText(g, "Minibar", fLogoText, new Rectangle(lr.X + S(38), lr.Y, ExpandedNavW - S(52), lr.Height), Theme.Text, clipFlags);
                if (hoverLogo && ef > 0.7f)
                {
                    // Subtle clean collapse chevron hint on hover (white glyph on Dark/OLED, crisp ink on Light)
                    Color chevCol = Theme.IsLight ? Color.FromArgb(160, Theme.Sub) : Color.FromArgb(180, Color.White);
                    float cx = lr.Right - S(11), cy = lr.Y + lr.Height / 2f, cr = S(3.2f);
                    using (var pen = new Pen(chevCol, Math.Max(1.3f, s * 1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new PointF(cx + cr * 0.5f, cy - cr), new PointF(cx - cr * 0.5f, cy), new PointF(cx + cr * 0.5f, cy + cr) });
                }
                g.Restore(stSave);
            }

            // Inactive hover pills
            for (int i = 0; i < pages.Length; i++)
            {
                var r = NavItem(i);
                float ht = navHoverAnims[i].Update(i == hoverNav && i != page ? 1f : 0f, 120f, this);
                if (ht > 0.02f)
                    Surface.FillRound(g, r, Color.FromArgb((int)(255 * ht), Theme.NavHover), S(7));
            }

            // Spring-gliding active nav pill + 3px left accent bar
            var selTarget = NavItem(page);
            float selY = navSelY.Update(selTarget.Y, this);
            var selRect = new RectangleF(selTarget.X, selY, selTarget.Width, selTarget.Height);
            Surface.DrawCard(g, selRect, S(7), s, 0f, false, Theme.Card, Theme.Hairline != Color.Empty ? Theme.Hairline : Color.FromArgb(24, 255, 255, 255));

            float barStretch = Math.Min(S(5f), Math.Abs(navSelY.Velocity) * 0.006f);
            float barH = selRect.Height - S(18) + barStretch;
            Surface.FillRound(g, new RectangleF(selRect.X + S(1.5f), selRect.Y + (selRect.Height - barH) / 2f, S(3), barH), Theme.Accent, S(1.5f));

            // Nav glyphs, labels, and Updates badge
            for (int i = 0; i < pages.Length; i++)
            {
                var r = NavItem(i);
                bool sel = i == page;
                float iconCollapsedX = r.X + (r.Width - S(22)) / 2f;
                float iconExpandedX = r.X + S(11);
                int iconX = (int)Math.Round(iconCollapsedX + (iconExpandedX - iconCollapsedX) * ef);
                Color iconCol = sel ? (sidebarCollapsed ? Theme.AccentText : Theme.Text) : (i == hoverNav ? Theme.Text : Theme.Sub);
                TextRenderer.DrawText(g, navGlyphs[i], fNavIcon, new Rectangle(iconX, r.Y, S(22), r.Height), iconCol, Ux.C);

                if (ef > 0.08f)
                {
                    var stSave = g.Save();
                    g.SetClip(labelClip);
                    TextRenderer.DrawText(g, pages[i], sel ? fNavSemi : fNav, new Rectangle(r.X + S(39), r.Y, ExpandedNavW - S(56), r.Height), sel ? Theme.Text : (i == hoverNav ? Theme.Text : Theme.Sub), clipFlags);
                    g.Restore(stSave);
                }

                if (i == 1) DrawBadge(g, r, ReadyCount(), ef);
            }

            DrawSide(g, ef);

            if (ef > 0.4f)
            {
                var stSave = g.Save();
                g.SetClip(labelClip);
                TextRenderer.DrawText(g, "Version " + Application.ProductVersion, fSmall, new Rectangle(S(14), side.VersionY, ExpandedNavW - S(20), S(20)), Theme.Dim, clipFlags);
                g.Restore(stSave);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && LogoRect().Contains(e.Location))
            {
                downLogo = true;
                Invalidate(LogoRect());
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hl = LogoRect().Contains(e.Location);
            int h = -1;
            if (!hl)
                for (int i = 0; i < pages.Length; i++) if (NavItem(i).Contains(e.Location)) { h = i; break; }
            if (hl != hoverLogo || h != hoverNav)
            {
                hoverLogo = hl;
                hoverNav = h;
                Cursor = (hl || h >= 0) ? Cursors.Hand : Cursors.Default;
                UpdateNavTooltip();
                Invalidate(new Rectangle(0, 0, NavW + S(2), ClientSize.Height));
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverLogo || downLogo || hoverNav != -1)
            {
                hoverLogo = downLogo = false;
                hoverNav = -1;
                Cursor = Cursors.Default;
                UpdateNavTooltip();
                Invalidate(new Rectangle(0, 0, NavW + S(2), ClientSize.Height));
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasDownLogo = downLogo;
            downLogo = false;
            if (e.Button != MouseButtons.Left) return;
            if (wasDownLogo && LogoRect().Contains(e.Location))
            {
                ToggleSidebar();
                return;
            }
            for (int i = 0; i < pages.Length; i++) if (NavItem(i).Contains(e.Location)) { ShowPage(i); return; }
        }

        static void RefreshAll(Control c) { c.Invalidate(); foreach (Control k in c.Controls) RefreshAll(k); }

        // ------------------------------------------------------------ theme: Dark / OLED / Light, switched live
        Segmented themePick;

        public void ApplyTheme(ThemeMode m)
        {
            try
            {
                var before = Theme.P;
                var accentBefore = Theme.AccentText;
                Theme.SetMode(m);
                if (themePick != null) themePick.Index = (int)m;
                if (before != Theme.P) Recolour(this, before, accentBefore);
                foreach (var b in new Control[] { undoBtn, pauseBtn, updateAllBtn }) if (b != null) b.BackColor = Theme.Nav;
                if (IsHandleCreated) Theme.ApplyTitleBar(Handle);
                flyout?.ApplyLook();
                Ux.Retheme();
                sideSig = null;
                whatsNew?.ApplyLook();
                LayoutPages(onlyActive: false);
                RefreshAll(this);
                Update();
                if (whatsNew != null && whatsNew.Visible)
                {
                    whatsNew.RefreshBackdrop(CaptureClientBackdrop());
                    Update();
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        static void Recolour(Control c, Palette from, Color accentBefore)
        {
            c.BackColor = Theme.Remap(c.BackColor, from, accentBefore);
            c.ForeColor = Theme.Remap(c.ForeColor, from, accentBefore);
            foreach (Control k in c.Controls) Recolour(k, from, accentBefore);
        }

        // ------------------------------------------------------------ test hooks
        public void ShowPageForTest(int i) => ShowPage(i, animate: false);
        public List<AppInfo> AppsForTest => apps;
        void SyncStartMenu()
        {
            if (Settings.Sandbox != null) return;
            string self = null;
            try { self = Application.ExecutablePath; } catch { }
            if (self != null && Path.GetFileName(self).IndexOf(".old", StringComparison.OrdinalIgnoreCase) >= 0) self = null;
            if (InZip) self = null;
            StartMenu.Sync(apps, self, st.StartMenu);
        }

        public AppList ListForTest => list;
        public DisplayList DisplaysForTest => dlist;
        public MemoryList MemoryForTest => mlist;
        public void SetMemoryForTest(MemSnapshot snap) { testNoMemory = true; MemoryTimer(); mlist.SetSnapshot(snap); }
        public void SetDisplaysForTest(List<DisplayInfo> list) { dispGen = -1; dispStale = false; dispState.ReplaceForTest(list); dlist.SetDisplays(dispState.Snapshot()); flyout?.SyncScanned(); nightCard?.SetDisplays(dlist.Displays); RelayoutDisplays(); DisplaysSub(); }
        public NightScheduleCard NightCardForTest => nightCard;
        public FlatBtn DispDimBtnForTest => dispDimBtn;
        public DisplayStateStore DispStateForTest => dispState;
        public BrightnessFlyout FlyoutForTest { get { EnsureFlyout(); return flyout; } }
        public void TriggerFlyoutOpenForTest() { EnsureFlyout(); flyout.Open(new Point(-4000, -4000), nightSession.DimNowActive); }
        public void ToggleNightScheduleForTest(bool on) { nightToggle.On = on; st.NightDim = on; if (on) { nightSession.JoinMidFade(); StartNightSchedule(); } else StopNightSchedule(); RelayoutDisplays(); }
        public void ToggleSyncForTest(bool on) { syncToggle.On = on; st.SyncBrightness = on; UpdateWmiWatcher(); RelayoutDisplays(); }
        public void TriggerExternalWmiForTest(string inst, int pct) => OnExternalWmiBrightness(inst, pct);
        public InternalBrightnessPoller PollerForTest => ipoll;
        public void CommitBrightnessForTest(DisplayInfo d, int pct) => OnUserBrightnessCommit(d, pct);
        public InternalBrightnessPoller UseFakePollerForTest(Func<Tuple<string, int>> read)
        {
            ipoll?.Dispose();
            ipoll = new InternalBrightnessPoller(Ui, read);
            ipoll.BrightnessRead += (inst, pct) => OnExternalWmiBrightness(inst, pct);
            return ipoll;
        }
        public NightSession NightForTest => nightSession;
        public Settings SettingsForTest => st;
        public void EvaluateNightForTest() => EvaluateNightSchedule();
        public AppInfo SelfForTest => self;
        public bool BackgroundOnForTest => bgTimer != null;
        public NoteLine KeepLineForTest => keepLine;
        public NoteLine KeepOfferForTest => keepOffer;
        public Toggle KeepToggleForTest => keepT;
        public void StartWithWindowsForTest(bool on) => SetStartWithWindows(on);
        public UpdateList UpdatesForTest => ulist;
        public FlatBtn AppsUpdateAllBtnForTest => appsUpdateAllBtn;
        public void UpdateAppsHeaderForTest() => UpdateAppsHeader();
        public WhatsNewOverlay WhatsNewForTest => whatsNew;
        public void OpenWhatsNewForTest(AppInfo a) => OnUpdateAct(a, "notes");
        public void ToggleSidebarForTest() { ToggleSidebar(); Motion.FlushAll(); LayoutPages(onlyActive: false); RefreshSide(true); }
        public bool IsSidebarCollapsedForTest => sidebarCollapsed;
    }
}

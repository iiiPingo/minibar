using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Minibar
{
    // The brightness tray (brighttray=1). Pure rules here so the tests can check them.
    static class TrayRules
    {
        public const string HiddenArg = "--tray";   // started with Windows (or by a self-update while hidden): no window, just the icon
        public const string ExitArg = "--exit";     // closes the running Minibar, also while it's hidden in the tray

        // one tray icon for both features: always there with the brightness slider, otherwise only while minimized to it
        public static bool IconShown(bool brightness, bool inTray) => brightness || inTray;
        // the X, Alt+F4 and Esc keep Minibar in the tray while the brightness slider is on (Exit really quits)
        public static bool CloseHides(bool brightness) => brightness;
        // Windows moves a minimized window to -32000,-32000: no real screen is out there
        public static bool Parked(Rectangle window) => window.X <= -30000 || window.Y <= -30000;
        public static bool StartHidden(string[] args, bool brightness) => brightness && args != null && args.Contains(HiddenArg, StringComparer.OrdinalIgnoreCase);
        public static bool WantsExit(string[] args) => args != null && args.Contains(ExitArg, StringComparer.OrdinalIgnoreCase);

        // the Settings toggle: turning it on also starts Minibar with Windows (his ask), turning it off removes that entry
        public static void Apply(Settings st, bool on, string exe)
        {
            st.BrightnessTray = on;
            st.Save();
            try { TrayStartup.Set(on, exe); } catch (Exception ex) { Log.Crash(ex); }
        }
    }

    // Minibar's own start-with-Windows entry: HKCU Run "Minibar" = "<exe>" --tray. Only used with the brightness slider.
    static class TrayStartup
    {
        public const string ValueName = "Minibar";
        // MINIBAR_DATA (tests, trial runs) never touches the real Run key
        public static string KeyPath => Settings.Sandbox != null ? @"Software\Minibar-Sandbox\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static string Command(string exe) => "\"" + exe + "\" " + TrayRules.HiddenArg;

        public static string Value()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(KeyPath)) return k?.GetValue(ValueName) as string; }
            catch { return null; }
        }

        public static bool IsOn => Value() != null;

        public static void Set(bool on, string exe)
        {
            if (on)
                using (var k = Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue(ValueName, Command(exe));
            else
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath, true)) k?.DeleteValue(ValueName, false);
        }

        // at start: an entry left with the slider off goes; one pointing at an exe that's gone (moved) follows this exe
        public static void Sync(bool trayOn, string exe)
        {
            try
            {
                string v = Value();
                if (v == null) return;
                if (!trayOn) { Set(false, exe); return; }
                string path = Apps.ExeFromCommand(v);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) Set(true, exe);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }
    }

    // Windows 11 drops every new tray icon into the ^ overflow. It keeps one registry entry per icon
    // (HKCU\Control Panel\NotifyIconSettings\<id>: ExecutablePath, IsPromoted). Undocumented but stable since 22H2.
    // Minibar turns IsPromoted on for itself only while that value doesn't exist yet: once you've moved
    // the icon yourself, Windows has written your choice and Minibar never touches it again. (Copied from Echoa.)
    static class TrayPromote
    {
        static Timer timer;
        static int attempt;
        static readonly int[] DelaysMs = { 2000, 8000, 30000, 120000 };   // Explorer creates the entry a little after the icon appears

        public static void Start()
        {
            if (timer != null || Settings.Sandbox != null) return;
            attempt = 0;
            timer = new Timer { Interval = DelaysMs[0] };
            timer.Tick += (o, e) =>
            {
                bool done;
                try { done = TryPromote(); } catch (Exception ex) { Log.Crash(ex); done = true; }
                if (done || ++attempt >= DelaysMs.Length) { timer.Stop(); timer.Dispose(); timer = null; return; }
                timer.Interval = DelaysMs[attempt];
            };
            timer.Start();
        }

        // true = nothing more to do (found it, or this isn't Windows 11)
        static bool TryPromote()
        {
            using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
            {
                if (root == null) return true;
                string exe = Application.ExecutablePath;
                foreach (var name in root.GetSubKeyNames())
                {
                    using (var k = root.OpenSubKey(name, true))
                    {
                        if (!(k?.GetValue("ExecutablePath") is string path) || !SameExe(path, exe)) continue;
                        if (k.GetValue("IsPromoted") == null) k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                        return true;
                    }
                }
            }
            return false;
        }

        // paths under known folders are stored as "{FOLDERID}\rest", so compare the tail when needed
        static bool SameExe(string stored, string exe)
        {
            if (string.Equals(stored, exe, StringComparison.OrdinalIgnoreCase)) return true;
            if (!stored.StartsWith("{")) return false;
            int slash = stored.IndexOf('\\');
            return slash > 0 && exe.EndsWith(stored.Substring(slash), StringComparison.OrdinalIgnoreCase);
        }
    }

    static class FlyoutPlacement
    {
        // Tightens workingArea against a taskbar rectangle on monitorBounds (covers auto-hide and stale WorkingArea).
        public static Rectangle SubtractTaskbar(Rectangle workingArea, Rectangle monitorBounds, Rectangle tb)
        {
            if (tb.Width <= 0 || tb.Height <= 0 || !monitorBounds.IntersectsWith(tb)) return workingArea;
            var clipped = Rectangle.Intersect(monitorBounds, tb);
            if (clipped.Width <= 0 || clipped.Height <= 0) return workingArea;

            if (clipped.Width >= monitorBounds.Width / 2 && clipped.Height >= 20 && clipped.Height <= monitorBounds.Height / 2)
            {
                if (clipped.Top >= monitorBounds.Top + monitorBounds.Height / 2)
                {
                    int b = Math.Min(workingArea.Bottom, clipped.Top);
                    if (b > workingArea.Top) workingArea = Rectangle.FromLTRB(workingArea.Left, workingArea.Top, workingArea.Right, b);
                }
                else if (clipped.Bottom <= monitorBounds.Top + monitorBounds.Height / 2)
                {
                    int t = Math.Max(workingArea.Top, clipped.Bottom);
                    if (t < workingArea.Bottom) workingArea = Rectangle.FromLTRB(workingArea.Left, t, workingArea.Right, workingArea.Bottom);
                }
            }
            else if (clipped.Height >= monitorBounds.Height / 2 && clipped.Width >= 20 && clipped.Width <= monitorBounds.Width / 2)
            {
                if (clipped.Right <= monitorBounds.Left + monitorBounds.Width / 2)
                {
                    int l = Math.Max(workingArea.Left, clipped.Right);
                    if (l < workingArea.Right) workingArea = Rectangle.FromLTRB(l, workingArea.Top, workingArea.Right, workingArea.Bottom);
                }
                else if (clipped.Left >= monitorBounds.Left + monitorBounds.Width / 2)
                {
                    int r = Math.Min(workingArea.Right, clipped.Left);
                    if (r > workingArea.Left) workingArea = Rectangle.FromLTRB(workingArea.Left, workingArea.Top, r, workingArea.Bottom);
                }
            }
            return workingArea;
        }

        public static Point ClampPosition(Point pos, Size size, Rectangle workingArea, int gap)
        {
            int minX = workingArea.Left + gap;
            int maxX = workingArea.Right - size.Width - gap;
            int x = maxX < minX
                ? workingArea.Left + Math.Max(0, (workingArea.Width - size.Width) / 2)
                : Math.Max(minX, Math.Min(pos.X, maxX));

            int minY = workingArea.Top + gap;
            int maxY = workingArea.Bottom - size.Height - gap;
            int y = maxY < minY
                ? Math.Max(workingArea.Top, workingArea.Bottom - size.Height)
                : Math.Max(minY, Math.Min(pos.Y, maxY));

            return new Point(x, y);
        }

        // Anchors strictly inside workingArea with `gap` margin; top taskbar opens below it, otherwise above bottom taskbar.
        public static Rectangle ComputeBounds(Point anchor, Size size, Rectangle workingArea, Rectangle monitorBounds, int gap)
        {
            int x = anchor.X - size.Width / 2;
            int y = workingArea.Top > monitorBounds.Top ? workingArea.Top + gap : workingArea.Bottom - size.Height - gap;
            return new Rectangle(ClampPosition(new Point(x, y), size, workingArea, gap), size);
        }
    }

    // The small window above the tray: one brightness slider per screen (the Displays page's list, compact).
    // Uses the shared live display state store for instant opening and fast background-only brightness reads (never DDC/CI 0x60 caps or Hz enum).
    sealed class BrightnessFlyout : Form
    {
        readonly float s;
        readonly DisplayList list;
        readonly FlatBtn dimBtn;
        readonly ToolTip tips = new ToolTip();
        readonly Font fHead, fGlyph;
        readonly Timer fade = new Timer { Interval = 15 };
        readonly Timer debounce = new Timer { Interval = 450 };
        readonly DisplayStateStore store;
        readonly Action<bool> requestRefresh;
        DisplayService fallbackSvc;
        int fallbackGen;
        Point anchor;
        Rectangle lastBounds;
        bool dragging, dragMoved;
        Point dragStartCursor, dragStartLocation;
        public Point? CustomPosition;
        public int ClosedAt = int.MinValue / 2;   // Environment.TickCount when it last closed (a tray click that closed it mustn't reopen it)
        public event Action<DisplayInfo, int> UserBrightnessPreview;
        public event Action<DisplayInfo, int> UserBrightnessChanged;
        public event Action DimNowClicked;
        public event Action<Point?> PositionChanged;

        int S(float v) => (int)Math.Round(v * s);
        int Pad => S(12);
        int HeadH => S(38);

        public BrightnessFlyout(float scale, DisplayStateStore sharedStore = null, Action<bool> onRequestRefresh = null)
        {
            s = scale;
            store = sharedStore;
            requestRefresh = onRequestRefresh;
            Text = "Minibar brightness";   // not "Minibar": the setup closes windows by that title
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            fHead = Theme.UiSemi(10.5f);
            fGlyph = new Font(Theme.IconFont, 12f);

            dimBtn = new FlatBtn("Dim now", s) { Height = S(24), Width = S(82), Font = Theme.UiSemi(8.75f), TabStop = false };
            dimBtn.Click += (o, e) => DimNowClicked?.Invoke();
            tips.SetToolTip(dimBtn, "Drop screens to night level; click again to restore");
            Controls.Add(dimBtn);

            list = new DisplayList(s) { Compact = true, Location = new Point(Pad, Pad + HeadH) };
            list.PreviewChanged += (d, v) => UserBrightnessPreview?.Invoke(d, v);
            list.Changed += (d, v) => { fallbackSvc?.Set(d.Key, v); UserBrightnessChanged?.Invoke(d, v); };
            list.EmptyMouseDown += e => { if (e.Button == MouseButtons.Left) StartDrag(); };
            Controls.Add(list);
            fade.Tick += (o, e) => { double n = Opacity + 0.2; if (n >= 1) { n = 1; fade.Stop(); } Opacity = n; };
            debounce.Tick += (o, e) =>
            {
                debounce.Stop();
                if (!Visible) return;
                if (requestRefresh != null) requestRefresh(false);
                else if (fallbackSvc != null) fallbackGen = fallbackSvc.Refresh(false, false);
            };
            ClientSize = new Size(S(340), Pad + HeadH + list.HeightFor(0) + S(4));
            PositionHeader();
        }

        public DisplayList ListForTest => list;
        public FlatBtn DimBtnForTest => dimBtn;

        void PositionHeader()
        {
            if (dimBtn == null) return;
            dimBtn.Location = new Point(ClientSize.Width - Pad - dimBtn.Width, Pad + (HeadH - S(8) - dimBtn.Height) / 2);
        }

        public void SetDimNowState(bool active)
        {
            if (dimBtn == null) return;
            dimBtn.Text = active ? "Restore" : "Dim now";
            dimBtn.Primary = active;
            dimBtn.Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 /* WS_EX_TOOLWINDOW */; return cp; }
        }

        protected override bool ShowWithoutActivation => false;

        void ApplyLook()
        {
            BackColor = Theme.Bg;
            list.BackColor = Theme.Bg;
            if (dimBtn != null) { dimBtn.BackColor = Theme.Bg; dimBtn.Invalidate(); }
            if (!IsHandleCreated) return;
            try
            {
                int round = 2;   // DWMWA_WINDOW_CORNER_PREFERENCE = round (Windows 11)
                Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int border = Theme.ColorRef(Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.TileEdge);
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { }
        }

        public bool JustClosed => unchecked(Environment.TickCount - ClosedAt) < 400;

        // Opens instantly from shared live state; refreshes brightness quietly in the background only if needed,
        // without blanking sliders or querying DDC/CI 0x60 capabilities or display refresh rates.
        public void Open(Point at, bool dimNowActive = false)
        {
            anchor = at;
            StartPosition = FormStartPosition.Manual;
            ApplyLook();
            SetDimNowState(dimNowActive);
            if (store != null)
            {
                if (store.Displays.Count > 0)
                    list.SetDisplays(store.Snapshot());
                if (store.NeedsRefresh(DateTime.UtcNow))
                    requestRefresh?.Invoke(false);
            }
            else
            {
                if (!IsHandleCreated) CreateHandle();
                if (fallbackSvc == null)
                {
                    fallbackSvc = new DisplayService(a => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { } });
                    fallbackSvc.Scanned += (g, infos) => { if (g == fallbackGen) { list.SetDisplays(infos); Relayout(); } };
                    fallbackSvc.BrightnessRead += (g, key, pct, why) => { if (g == fallbackGen) list.SetBrightness(key, pct, why); };
                    fallbackSvc.WriteFailed += key => list.MarkFailed(key);
                }
                fallbackGen = fallbackSvc.Refresh(false, false);
            }
            Relayout();
            Opacity = 0;
            Show();
            if (Bounds != lastBounds) Bounds = lastBounds;
            ApplyLook();
            Activate();
            try { Native.SetForegroundWindow(Handle); } catch { }
            list.Focus();
            fade.Start();
        }

        public void SyncScanned()
        {
            if (store == null || IsDisposed) return;
            list.SetDisplays(store.Snapshot());
            if (Visible || IsHandleCreated) Relayout();
        }

        public void SyncBrightness(string key, int pct, string why)
        {
            if (IsDisposed) return;
            list.SetBrightness(key, pct, why);
        }

        public void SyncFailed(string key)
        {
            if (!IsDisposed) list.MarkFailed(key);
        }

        public void CloseFlyout()
        {
            dragging = false;
            dragMoved = false;
            if (!Visible) return;
            fade.Stop();
            debounce.Stop();
            Hide();
            ClosedAt = Environment.TickCount;
            if (fallbackSvc != null)
            {
                var old = fallbackSvc;
                fallbackSvc = null;
                old.StopWhenIdle();
            }
        }

        void EffectiveWorkArea(Point pt, out Rectangle wa, out Rectangle sb, bool isTrayClick)
        {
            if (!Native.MonitorWorkArea(pt, out wa, out sb))
            {
                var scr = Screen.FromPoint(pt);
                wa = scr.WorkingArea;
                sb = scr.Bounds;
            }
            foreach (var tb in Native.TaskbarRects())
                wa = FlyoutPlacement.SubtractTaskbar(wa, sb, tb);
            // Auto-hide taskbar fallback: clicking the tray in the bottom/top taskbar band still reserves taskbar height
            if (isTrayClick)
            {
                if (wa.Bottom == sb.Bottom && pt.Y >= sb.Bottom - S(64))
                    wa = Rectangle.FromLTRB(wa.Left, wa.Top, wa.Right, Math.Max(wa.Top + S(120), sb.Bottom - S(48)));
                else if (wa.Top == sb.Top && pt.Y <= sb.Top + S(64))
                    wa = Rectangle.FromLTRB(wa.Left, Math.Min(wa.Bottom - S(120), sb.Top + S(48)), wa.Right, wa.Bottom);
            }
        }

        static bool IsValidCustomPoint(Point pt, Size size) =>
            Native.HasMonitorAt(pt) || Native.HasMonitorAt(new Point(pt.X + size.Width / 2, pt.Y + size.Height / 2));

        void Relayout()
        {
            int n = list.Displays.Count;
            list.Size = new Size(S(340) - 2 * Pad, list.HeightFor(n));
            var size = new Size(S(340), Pad + HeadH + list.Height + S(4));
            if (CustomPosition.HasValue && IsValidCustomPoint(CustomPosition.Value, size))
            {
                var center = new Point(CustomPosition.Value.X + size.Width / 2, CustomPosition.Value.Y + size.Height / 2);
                EffectiveWorkArea(center, out var wa, out _, isTrayClick: false);
                lastBounds = new Rectangle(FlyoutPlacement.ClampPosition(CustomPosition.Value, size, wa, Pad), size);
            }
            else
            {
                EffectiveWorkArea(anchor, out var wa, out var sb, isTrayClick: true);
                lastBounds = FlyoutPlacement.ComputeBounds(anchor, size, wa, sb, Pad);
            }
            Bounds = lastBounds;
            PositionHeader();
            Invalidate();
        }

        void StartDrag()
        {
            dragging = true;
            dragMoved = false;
            dragStartCursor = Cursor.Position;
            dragStartLocation = Location;
            Capture = true;
        }

        public void ResetPosition()
        {
            dragging = false;
            dragMoved = false;
            if (Capture) Capture = false;
            CustomPosition = null;
            PositionChanged?.Invoke(null);
            Relayout();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (e.Clicks >= 2 && e.Y <= Pad + HeadH) { ResetPosition(); return; }
            StartDrag();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            var cur = Cursor.Position;
            int dx = cur.X - dragStartCursor.X, dy = cur.Y - dragStartCursor.Y;
            if (!dragMoved && Math.Abs(dx) < 3 && Math.Abs(dy) < 3) return;
            dragMoved = true;
            var candidate = new Point(dragStartLocation.X + dx, dragStartLocation.Y + dy);
            var center = new Point(candidate.X + Width / 2, candidate.Y + Height / 2);
            EffectiveWorkArea(center, out var wa, out _, isTrayClick: false);
            var clamped = FlyoutPlacement.ClampPosition(candidate, Size, wa, Pad);
            lastBounds = new Rectangle(clamped, Size);
            Location = clamped;
        }

        void EndDrag()
        {
            if (!dragging) return;
            dragging = false;
            if (Capture) Capture = false;
            if (dragMoved)
            {
                CustomPosition = Location;
                PositionChanged?.Invoke(CustomPosition);
            }
            dragMoved = false;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) EndDrag();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragging && !Capture) EndDrag();
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            var p = PointToClient(Cursor.Position);
            if (p.Y >= 0 && p.Y <= Pad + HeadH) ResetPosition();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Bg);
            var gr = new Rectangle(Pad + S(2), Pad, S(26), HeadH - S(8));
            TextRenderer.DrawText(g, "", fGlyph, gr, Theme.AccentText, Ux.C);   // Brightness
            int titleRight = dimBtn != null ? dimBtn.Left - S(8) : ClientSize.Width - Pad;
            TextRenderer.DrawText(g, "Brightness", fHead, Rectangle.FromLTRB(gr.Right + S(8), Pad, Math.Max(gr.Right + S(20), titleRight), Pad + HeadH - S(8)), Theme.Text, Ux.L);
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); CloseFlyout(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { CloseFlyout(); e.Handled = true; }
        }

        protected override void WndProc(ref Message m)
        {
            // a screen plugged in or out while it's open: read them again (bursts come together)
            if (m.Msg == 0x007E /* WM_DISPLAYCHANGE */ && Visible) { debounce.Stop(); debounce.Start(); }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // only Minibar itself disposes it; anything else (Alt+F4) just hides it
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; CloseFlyout(); return; }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { fade.Dispose(); debounce.Dispose(); tips.Dispose(); fallbackSvc?.Dispose(); fallbackSvc = null; }
            base.Dispose(disposing);
        }

        // for the tests (pictures): show these screens without reading anything
        public void ShowForTest(List<DisplayInfo> displays, bool dimNowActive = false)
        {
            ApplyLook();
            SetDimNowState(dimNowActive);
            list.SetDisplays(displays);
            int n = displays.Count;
            list.Size = new Size(S(340) - 2 * Pad, list.HeightFor(n));
            ClientSize = new Size(S(340), Pad + HeadH + list.Height + S(4));
            PositionHeader();
        }
    }
}

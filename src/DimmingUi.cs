using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Minibar
{
    sealed class PopupItem
    {
        public string Text;
        public bool Selected;
        public Action Click;
    }

    // Modern rounded popup dropdown replacing boxy ContextMenuStrip: matches Dark/OLED/Light themes,
    // embedded Lexend font, pill hover rows, hand-drawn accent checkmark, SmoothScroller, keyboard + 100ms fade.
    sealed class PopupMenu : Form
    {
        static PopupMenu current;
        static Control lastClosedOwner;
        static string lastClosedTrigger;
        static long lastClosedMs = long.MinValue / 2;
        static readonly Stopwatch popupClock = Stopwatch.StartNew();

        readonly float s;
        readonly List<PopupItem> items;
        readonly Font fItem, fSel;
        readonly SmoothScroller sc;
        readonly Timer fade = new Timer { Interval = 15 };
        Control ownerCtrl;
        string triggerId;
        int hover = -1, keyIdx = -1;
        bool closing, allowDeactivateClose = true;

        int S(float v) => (int)Math.Round(v * s);
        int Pad => S(6);
        int RowH => S(32);
        int ContentH => Pad * 2 + items.Count * RowH;
        bool Scrollable => ContentH > Height;

        public PopupMenu(float scale, IEnumerable<PopupItem> entries, int maxVisibleRows = 9, int minWidthPx = 0)
        {
            s = scale;
            items = entries != null ? new List<PopupItem>(entries) : new List<PopupItem>();
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            fItem = Theme.Ui(9.5f);
            fSel = Theme.UiSemi(9.5f);

            int maxTw = S(64);
            using (var g = CreateGraphics())
            {
                foreach (var it in items)
                {
                    int w = TextRenderer.MeasureText(g, it.Text ?? "", it.Selected ? fSel : fItem,
                        new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
                    if (w > maxTw) maxTw = w;
                }
            }

            int shownRows = Math.Max(1, Math.Min(items.Count, maxVisibleRows));
            int h = Pad * 2 + shownRows * RowH;
            bool needScroll = items.Count > maxVisibleRows;
            int wPx = Math.Max(minWidthPx, maxTw + S(52) + (needScroll ? S(10) : 0));
            ClientSize = new Size(wPx, h);

            sc = new SmoothScroller(this, () => ContentH - Height) { S = v => S(v) };
            fade.Tick += (o, e) =>
            {
                double next = Opacity + 0.16;   // ~100 ms fade-in
                if (next >= 1.0) { next = 1.0; fade.Stop(); }
                Opacity = next;
            };

            keyIdx = items.FindIndex(x => x.Selected);
            if (keyIdx >= 0 && needScroll)
            {
                int targetScroll = keyIdx * RowH - (h - RowH) / 2 + Pad;
                sc.JumpTo(targetScroll);
            }
            BackColor = Theme.Bg;
        }

        public static void CloseCurrent()
        {
            if (current != null && !current.IsDisposed) current.CloseMenu();
        }

        public static bool ShouldSwallowTrigger(Control owner, string trigger, long? nowMs = null, int windowMs = 280)
        {
            if (string.IsNullOrEmpty(trigger)) return false;
            if (current != null && !current.closing && !current.IsDisposed && current.ownerCtrl == owner &&
                string.Equals(current.triggerId, trigger, StringComparison.Ordinal))
            {
                current.CloseMenu();
                lastClosedOwner = null;
                lastClosedTrigger = null;
                return true;
            }
            long now = nowMs ?? popupClock.ElapsedMilliseconds;
            if (lastClosedOwner == owner && string.Equals(lastClosedTrigger, trigger, StringComparison.Ordinal) &&
                now - lastClosedMs >= 0 && now - lastClosedMs < windowMs)
            {
                lastClosedOwner = null;
                lastClosedTrigger = null;
                return true;
            }
            return false;
        }

        public static void RecordClosedForTest(Control owner, string trigger, long closedAtMs)
        {
            lastClosedOwner = owner;
            lastClosedTrigger = trigger;
            lastClosedMs = closedAtMs;
        }

        public IReadOnlyList<PopupItem> ItemsForTest => items;
        public int HoverIndexForTest { get => hover; set { hover = value; Invalidate(); } }
        public int KeyIndexForTest => keyIdx;
        public int ScrollValueForTest => sc.Value;

        public void DisableAutoCloseForTest() { allowDeactivateClose = false; }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
                cp.ClassStyle |= 0x20000;  // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int round = 2;   // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
                Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int border = Theme.ColorRef(Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.Border);
                Native.DwmSetWindowAttribute(Handle, 34, ref border, 4);
            }
            catch { }
            if (Environment.OSVersion.Version.Build < 22000)
            {
                try
                {
                    using (var p = Theme.Round(new RectangleF(0, 0, Width, Height), S(10)))
                        Region = new Region(p);
                }
                catch { }
            }
        }

        public void OpenAt(Control owner, Rectangle anchorClient, string trigger = null)
        {
            CloseCurrent();
            current = this;
            ownerCtrl = owner;
            triggerId = trigger;
            lastClosedOwner = null;
            lastClosedTrigger = null;
            var screenAnchor = owner != null ? owner.RectangleToScreen(anchorClient) : anchorClient;
            var wa = Screen.FromRectangle(screenAnchor).WorkingArea;
            int gap = S(5);
            int x = Math.Max(wa.Left + gap, Math.Min(screenAnchor.Left, wa.Right - Width - gap));
            int y = screenAnchor.Bottom + gap;
            if (y + Height > wa.Bottom - gap && screenAnchor.Top - gap - Height >= wa.Top + gap)
                y = screenAnchor.Top - gap - Height;
            else if (y + Height > wa.Bottom - gap)
                y = Math.Max(wa.Top + gap, wa.Bottom - Height - gap);

            Location = new Point(x, y);
            Opacity = 0;
            Show();
            Activate();
            Focus();
            fade.Start();
        }

        public void ShowForTest(int hoverIndex = -1)
        {
            allowDeactivateClose = false;
            hover = hoverIndex;
            fade.Stop();
            Opacity = 1;
            Show();
        }

        public void CloseMenu()
        {
            if (closing || IsDisposed) return;
            closing = true;
            if (current == this) current = null;
            if (ownerCtrl != null && !string.IsNullOrEmpty(triggerId))
            {
                lastClosedOwner = ownerCtrl;
                lastClosedTrigger = triggerId;
                lastClosedMs = popupClock.ElapsedMilliseconds;
            }
            fade.Stop();
            Close();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (allowDeactivateClose && !closing && IsHandleCreated)
                BeginInvoke((Action)(() => CloseMenu()));
        }

        int ItemAt(Point p)
        {
            if (Scrollable && p.X >= Width - S(12)) return -1;
            if (p.X < Pad || p.X >= Width - Pad) return -1;
            int idx = (p.Y + sc.Value - Pad) / RowH;
            return idx >= 0 && idx < items.Count ? idx : -1;
        }

        void EnsureVisible(int idx)
        {
            if (idx < 0 || idx >= items.Count) return;
            int top = Pad + idx * RowH, bot = top + RowH;
            if (top - sc.Value < Pad) sc.JumpTo(top - Pad);
            else if (bot - sc.Value > Height - Pad) sc.JumpTo(bot - (Height - Pad));
        }

        void ActivateItem(int idx)
        {
            if (idx < 0 || idx >= items.Count) return;
            var act = items[idx].Click;
            CloseMenu();
            act?.Invoke();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Bg);

            float rad = S(10);
            var surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Theme.Fill(g, surface, Theme.MenuBack, rad);

            int rowW = Width - Pad * 2 - (Scrollable ? S(8) : 0);
            int active = hover >= 0 ? hover : keyIdx;
            int y = Pad - sc.Value;
            for (int i = 0; i < items.Count; i++)
            {
                var rr = new Rectangle(Pad, y, rowW, RowH);
                if (rr.Bottom >= 0 && rr.Top <= Height)
                {
                    var it = items[i];
                    if (i == active)
                        Theme.Fill(g, rr, Theme.MenuHi, S(6));
                    else if (it.Selected)
                        Theme.Fill(g, rr, Color.FromArgb(20, Theme.Accent), S(6));

                    if (it.Selected)
                    {
                        float cx = rr.X + S(13), cy = rr.Y + rr.Height / 2f;
                        using (var pen = new Pen(Theme.AccentText, Math.Max(1.6f, s * 1.6f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                            g.DrawLines(pen, new[] { new PointF(cx - S(4.2f), cy + S(0.4f)), new PointF(cx - S(1.2f), cy + S(3.3f)), new PointF(cx + S(4.4f), cy - S(3.0f)) });
                    }

                    var tr = Rectangle.FromLTRB(rr.X + S(27), rr.Y, rr.Right - S(10), rr.Bottom);
                    TextRenderer.DrawText(g, it.Text ?? "", it.Selected ? fSel : fItem, tr, it.Selected ? Theme.AccentText : Theme.Text, Ux.L);
                }
                y += RowH;
            }

            if (Scrollable)
            {
                g.SetClip(new Rectangle(0, Pad, Width, Height - Pad * 2));
                sc.DrawBar(g);
                g.ResetClip();
            }

            Color border = Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.Border;
            Theme.Stroke(g, surface, border, rad, Math.Max(1, s));
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); sc.MouseDown(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sc.MouseMove(e)) { if (hover != -1) { hover = -1; Invalidate(); } Cursor = Cursors.Default; return; }
            int h = ItemAt(e.Location);
            if (h != hover)
            {
                hover = h;
                if (h >= 0) keyIdx = h;
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (sc.MouseUp(e)) return;
            if (e.Button != MouseButtons.Left) return;
            int idx = ItemAt(e.Location);
            if (idx >= 0) ActivateItem(idx);
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); sc.CaptureLost(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.Leave(); if (hover != -1) { hover = -1; Cursor = Cursors.Default; Invalidate(); } }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, S(64)); }

        protected override bool IsInputKey(Keys k) =>
            k == Keys.Up || k == Keys.Down || k == Keys.Home || k == Keys.End || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { CloseMenu(); e.Handled = true; return; }
            if (items.Count == 0) return;
            if (e.KeyCode == Keys.Down) { hover = -1; keyIdx = keyIdx < 0 ? 0 : Math.Min(items.Count - 1, keyIdx + 1); EnsureVisible(keyIdx); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { hover = -1; keyIdx = keyIdx <= 0 ? 0 : keyIdx - 1; EnsureVisible(keyIdx); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { hover = -1; keyIdx = 0; EnsureVisible(keyIdx); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.End) { hover = -1; keyIdx = items.Count - 1; EnsureVisible(keyIdx); Invalidate(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                int idx = hover >= 0 ? hover : keyIdx;
                if (idx >= 0) ActivateItem(idx);
                e.Handled = true;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (current == this) current = null;
                fade.Dispose();
                sc.Dispose();
                fItem.Dispose();
                fSel.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Expanded card when Night schedule is turned on: times, fade pills, night brightness (with optional per-screen),
    // pause-in-fullscreen switch, and manual-override pause / Resume state.
    class NightScheduleCard : MbControl
    {
        public event Action SettingsChanged;
        public bool IsDragging => dragSlider != null;   // a Night brightness slider is being dragged (rate-limit, don't save yet)
        public void DragSliderForTest(string key, int pct, bool release)
        {
            dragSlider = release ? null : key;
            if (key == "") st.NightLevel = DisplayMath.Clamp(pct); else st.NightLevels[key] = DisplayMath.Clamp(pct);
            SettingsChanged?.Invoke();
        }
        public event Action ResumeClicked;
        public event Action LayoutChanged;

        readonly Settings st;
        readonly Font fBody, fSemi, fSmall, fPill;
        readonly List<Tuple<Rectangle, string>> hits = new List<Tuple<Rectangle, string>>();
        readonly List<Tuple<Rectangle, string>> sliders = new List<Tuple<Rectangle, string>>(); // "", or display Key
        List<DisplayInfo> displays = new List<DisplayInfo>();
        string statusText;
        bool canResume;
        string hoverId, dragSlider;

        public NightScheduleCard(Settings settings, float scale) : base(scale)
        {
            st = settings;
            fBody = Theme.Ui(9.5f);
            fSemi = Theme.UiSemi(9.5f);
            fSmall = Theme.Ui(8.5f);
            fPill = Theme.Ui(9f);
            SetStyle(ControlStyles.Selectable, true);
        }

        public void SetDisplays(IReadOnlyList<DisplayInfo> list)
        {
            displays = list == null ? new List<DisplayInfo>() : list.ToList();
            UpdateHeight();
            Invalidate();
        }

        public void SetStatus(string status, bool resumable)
        {
            if (statusText == status && canResume == resumable) return;
            statusText = status;
            canResume = resumable;
            UpdateHeight();
            Invalidate();
        }

        bool ShowPerScreenToggle => displays.Count(d => d.State == BrightState.Ok) >= 2 || displays.Count >= 2;
        bool ShowPerScreenRows => st.NightPerScreen && ShowPerScreenToggle;
        bool WrapFade => CardW - S(40) < S(548);
        bool WrapFullscreenStatus => CardW - S(40) < S(520);

        public int PreferredHeight
        {
            get
            {
                int row1H = WrapFade ? S(30) + S(12) + S(28) : S(30);
                int perRows = ShowPerScreenRows ? S(10) + displays.Count * S(32) : 0;
                int fullH = WrapFullscreenStatus ? S(38) + S(10) + S(26) : S(38);
                // top pad 16 + row1 + gap 16 + night level row 30 + per-screen + gap 14 + divider 1 + gap 14 + fullscreen + bottom pad 16
                return S(16) + row1H + S(16) + S(30) + perRows + S(14) + 1 + S(14) + fullH + S(16);
            }
        }

        public void UpdateHeight()
        {
            int h = PreferredHeight;
            if (Height != h) { Height = h; LayoutChanged?.Invoke(); }
        }

        int CardW => Math.Max(S(240), Width - S(12));

        static int TextW(Graphics g, string t, Font f) =>
            TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            hits.Clear();
            sliders.Clear();

            int cw = CardW;
            var rf = new RectangleF(0.5f, 0.5f, cw - 1, Height - 1);
            Theme.Fill(g, rf, Theme.Tile, S(12));
            Theme.Stroke(g, rf, Theme.TileEdge, S(12), Math.Max(1, s));

            int x0 = S(20), right = cw - S(20), y = S(16);

            // Row 1: From [ - ] 22:00 [ + ]  to  [ - ] 07:00 [ + ]   |   Fade  [Instant] [15 min] [30 min]
            int cx = x0;
            TextRenderer.DrawText(g, "From", fBody, new Rectangle(cx, y, S(38), S(28)), Theme.Sub, Ux.L);
            cx += S(40);
            cx += DrawTimeStepper(g, cx, y, "start", st.NightStart) + S(10);
            TextRenderer.DrawText(g, "to", fBody, new Rectangle(cx, y, S(18), S(28)), Theme.Sub, Ux.C);
            cx += S(24);
            DrawTimeStepper(g, cx, y, "end", st.NightEnd);

            var fades = new[] { Tuple.Create(0, "Instant"), Tuple.Create(15, "15 min"), Tuple.Create(30, "30 min") };
            if (WrapFade)
            {
                y += S(30) + S(12);
                int fx = x0;
                TextRenderer.DrawText(g, "Fade", fBody, new Rectangle(fx, y, S(38), S(28)), Theme.Sub, Ux.L);
                fx += S(44);
                foreach (var fd in fades)
                {
                    int pw = TextW(g, fd.Item2, fPill) + S(20);
                    DrawFadePill(g, new Rectangle(fx, y + S(1), pw, S(26)), fd.Item1, fd.Item2);
                    fx += pw + S(8);
                }
                y += S(28);
            }
            else
            {
                int rx = right;
                for (int i = fades.Length - 1; i >= 0; i--)
                {
                    int pw = TextW(g, fades[i].Item2, fPill) + S(20);
                    DrawFadePill(g, new Rectangle(rx - pw, y + S(1), pw, S(26)), fades[i].Item1, fades[i].Item2);
                    rx -= pw + S(6);
                }
                TextRenderer.DrawText(g, "Fade", fBody, new Rectangle(rx - S(42), y, S(38), S(28)), Theme.Sub, Ux.R);
                y += S(30);
            }

            y += S(16);

            // Row 2: Night brightness slider + % + Set per screen toggle
            int perW = ShowPerScreenToggle ? TextW(g, st.NightPerScreen ? "One level for all" : "Set per screen", fSmall) + S(20) : 0;
            if (ShowPerScreenToggle)
            {
                string pl = st.NightPerScreen ? "One level for all" : "Set per screen";
                var pr = new Rectangle(right - perW, y + S(2), perW, S(26));
                bool hov = hoverId == "perscreen";
                Theme.Fill(g, pr, st.NightPerScreen ? Color.FromArgb(40, Theme.Accent) : hov ? Theme.Hover : Theme.Chip, S(6));
                if (!st.NightPerScreen && Theme.Hairline != Color.Empty)
                    Theme.Stroke(g, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1, pr.Height - 1), Theme.Hairline, S(6), Math.Max(1, s));
                TextRenderer.DrawText(g, pl, fSmall, pr, st.NightPerScreen ? Theme.AccentText : Theme.Sub, Ux.C);
                hits.Add(Tuple.Create(pr, "perscreen"));
            }

            TextRenderer.DrawText(g, "Night brightness", fBody, new Rectangle(x0, y, S(118), S(28)), Theme.Text, Ux.L);
            int sliderLeft = x0 + S(124);
            int pctRight = right - (perW > 0 ? perW + S(14) : 0);
            int pctW = S(44);
            var track = new Rectangle(sliderLeft, y + S(12), Math.Max(S(60), pctRight - pctW - sliderLeft - S(10)), S(4));
            DrawSlider(g, track, st.NightLevel, "", pctRight - pctW, y, pctW);
            y += S(30);

            // Optional per-screen rows
            if (ShowPerScreenRows)
            {
                y += S(10);
                foreach (var d in displays)
                {
                    int nl = DimSchedule.NightTargetFor(st, d.Key);
                    TextRenderer.DrawText(g, d.Name, fSmall, new Rectangle(x0 + S(12), y + S(2), S(142), S(24)), Theme.Sub, Ux.L);
                    var dt = new Rectangle(x0 + S(162), y + S(12), Math.Max(S(60), right - S(52) - (x0 + S(162))), S(4));
                    DrawSlider(g, dt, nl, d.Key, right - S(44), y, S(44));
                    y += S(32);
                }
            }

            y += S(14);
            using (var pen = new Pen(Theme.Divider, Math.Max(1, s))) g.DrawLine(pen, x0, y, right, y);
            y += 1 + S(14);

            // Row 3: Pause in fullscreen toggle + status / Resume on right (or cleanly below when narrow)
            var swRect = new RectangleF(x0, y + S(3), S(38), S(20));
            bool swOn = st.NightFullscreen, swHov = hoverId == "fullscreen";
            if (swOn) Theme.Fill(g, swRect, swHov ? Theme.AccentHover : Theme.Accent, swRect.Height / 2);
            else { if (swHov) Theme.Fill(g, swRect, Theme.Hover, swRect.Height / 2); Theme.Stroke(g, swRect, swHov ? Theme.Text : Theme.Sub, swRect.Height / 2, Math.Max(1, s)); }
            float kd = swOn ? S(13) : S(11);
            float kx = swOn ? swRect.Right - S(3.5f) - kd : swRect.X + S(4.5f);
            Theme.Disc(g, new PointF(kx + kd / 2, swRect.Y + swRect.Height / 2), kd / 2, swOn ? Theme.Ink : Theme.Sub);
            TextRenderer.DrawText(g, "Pause in fullscreen", fBody, new Rectangle(x0 + S(48), y, S(160), S(20)), Theme.Text, Ux.L);
            TextRenderer.DrawText(g, "Waits while gaming or watching videos", fSmall, new Rectangle(x0 + S(48), y + S(20), S(260), S(18)), Theme.Dim, Ux.L);
            hits.Add(Tuple.Create(new Rectangle(x0, y, S(240), S(38)), "fullscreen"));

            if (WrapFullscreenStatus)
            {
                int sy = y + S(38) + S(10);
                DrawStatusRight(g, x0, sy, right, Ux.L);
            }
            else
            {
                DrawStatusRight(g, x0 + S(296), y + S(7), right, Ux.R);
            }
        }

        void DrawStatusRight(Graphics g, int left, int y, int right, TextFormatFlags align)
        {
            if (canResume)
            {
                string rTxt = "Resume";
                int rw = TextW(g, rTxt, fSemi) + S(18);
                var rr = new Rectangle(right - rw, y - S(1), rw, S(26));
                bool rh = hoverId == "resume";
                Theme.Fill(g, rr, Color.FromArgb(rh ? 60 : 34, Theme.Accent), S(6));
                TextRenderer.DrawText(g, rTxt, fSemi, rr, Theme.AccentText, Ux.C);
                hits.Add(Tuple.Create(rr, "resume"));
                TextRenderer.DrawText(g, "Paused until next cycle", fSmall, new Rectangle(left, y + S(2), Math.Max(S(40), rr.Left - S(10) - left), S(20)), Theme.AccentText, align);
            }
            else
            {
                string note = !string.IsNullOrEmpty(statusText) ? statusText : "Runs while Minibar is open in the tray";
                Color nc = !string.IsNullOrEmpty(statusText) ? Theme.Sub : Theme.Dim;
                TextRenderer.DrawText(g, note, fSmall, new Rectangle(left, y + S(2), Math.Max(S(40), right - left), S(20)), nc, align);
            }
        }

        void DrawFadePill(Graphics g, Rectangle pr, int fm, string label)
        {
            string id = "fade:" + fm;
            bool sel = st.NightFadeMin == fm, hov = hoverId == id;
            Theme.Fill(g, pr, sel ? Theme.Accent : hov ? Theme.BtnHover : Theme.Btn, S(6));
            if (!sel && Theme.Hairline != Color.Empty)
                Theme.Stroke(g, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1, pr.Height - 1), Theme.Hairline, S(6), Math.Max(1, s));
            TextRenderer.DrawText(g, label, sel ? fSemi : fPill, pr, sel ? Theme.Ink : Theme.Text, Ux.C);
            hits.Add(Tuple.Create(pr, id));
        }

        int DrawTimeStepper(Graphics g, int x, int y, string which, string text)
        {
            int btnW = S(22), valW = S(50), h = S(26), cy = y + S(1);
            var dec = new Rectangle(x, cy, btnW, h);
            var val = new Rectangle(dec.Right + S(2), cy, valW, h);
            var inc = new Rectangle(val.Right + S(2), cy, btnW, h);

            void Btn(Rectangle r, string sym, string id)
            {
                bool hov = hoverId == id;
                Theme.Fill(g, r, hov ? Theme.BtnHover : Theme.Btn, S(5));
                if (Theme.Hairline != Color.Empty) Theme.Stroke(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Theme.Hairline, S(5), Math.Max(1, s));
                TextRenderer.DrawText(g, sym, fSemi, r, Theme.Sub, Ux.C);
                hits.Add(Tuple.Create(r, id));
            }
            Btn(dec, "-", which + ":dec");
            bool vh = hoverId == which + ":pick";
            Theme.Fill(g, val, vh ? Theme.BtnHover : Theme.Field, S(5));
            Theme.Stroke(g, new RectangleF(val.X + 0.5f, val.Y + 0.5f, val.Width - 1, val.Height - 1), Theme.Border, S(5), Math.Max(1, s));
            TextRenderer.DrawText(g, text, fSemi, val, Theme.Text, Ux.C);
            hits.Add(Tuple.Create(val, which + ":pick"));
            Btn(inc, "+", which + ":inc");

            return inc.Right - x;
        }

        void DrawSlider(Graphics g, Rectangle t, int val, string key, int pctX, int pctY, int pctW)
        {
            val = DisplayMath.Clamp(val);
            Theme.Fill(g, t, Theme.Track, t.Height / 2f);
            float fx = t.X + t.Width * val / 100f;
            Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(t.Height, fx - t.X), t.Height), Theme.Accent, t.Height / 2f);
            bool hot = dragSlider == key || hoverId == "slider:" + key;
            var c = new PointF(fx, t.Y + t.Height / 2f);
            Theme.Disc(g, c, S(8), Theme.Knob);
            if (Theme.Hairline != Color.Empty) using (var kp = new Pen(Theme.Hairline, Math.Max(1, s))) g.DrawEllipse(kp, c.X - S(8), c.Y - S(8), S(16), S(16));
            Theme.Disc(g, c, hot ? S(5.5f) : S(4.5f), Theme.Accent);
            TextRenderer.DrawText(g, val + "%", fSemi, new Rectangle(pctX, pctY, pctW, S(28)), Theme.Text, Ux.R);
            sliders.Add(Tuple.Create(new Rectangle(t.X - S(8), t.Y - S(10), t.Width + S(16), t.Height + S(20)), key));
        }

        string HitAt(Point p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Item1.Contains(p)) return hits[i].Item2;
            return null;
        }

        Tuple<Rectangle, string> SliderAt(Point p)
        {
            foreach (var sl in sliders) if (sl.Item1.Contains(p)) return sl;
            return null;
        }

        void SetSliderPct(string key, int x)
        {
            var sl = sliders.FirstOrDefault(s => s.Item2 == key);
            if (sl == null) return;
            int tLeft = sl.Item1.X + S(8), tWidth = Math.Max(1, sl.Item1.Width - S(16));
            int pct = DisplayMath.Clamp((int)Math.Round((x - tLeft) * 100.0 / tWidth));
            if (key == "") st.NightLevel = pct;
            else st.NightLevels[key] = pct;
            Invalidate();
            SettingsChanged?.Invoke();
        }

        void OpenTimeMenu(string which, Rectangle anchor)
        {
            string cur = which == "start" ? st.NightStart : st.NightEnd;
            var entries = new List<PopupItem>();
            for (int min = 0; min < 1440; min += 30)
            {
                string label = DimSchedule.FormatTime(min);
                entries.Add(new PopupItem
                {
                    Text = label,
                    Selected = label == cur,
                    Click = () =>
                    {
                        if (which == "start") st.NightStart = label; else st.NightEnd = label;
                        Invalidate();
                        SettingsChanged?.Invoke();
                    }
                });
            }
            var m = new PopupMenu(s, entries, maxVisibleRows: 9, minWidthPx: Math.Max(anchor.Width + S(44), S(112)));
            m.FormClosed += (o, e) => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => m.Dispose())); } catch { } };
            m.OpenAt(this, anchor, which + ":pick");
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left) return;
            var sl = SliderAt(e.Location);
            if (sl != null)
            {
                dragSlider = sl.Item2;
                Capture = true;
                SetSliderPct(dragSlider, e.X);
                return;
            }
            string id = HitAt(e.Location);
            if (id == null) return;
            if (id == "start:dec" || id == "start:inc")
            {
                DimSchedule.TryParseTime(st.NightStart, out int m);
                st.NightStart = DimSchedule.FormatTime(DimSchedule.StepTime(m, id.EndsWith("inc") ? 15 : -15));
                Invalidate(); SettingsChanged?.Invoke();
            }
            else if (id == "end:dec" || id == "end:inc")
            {
                DimSchedule.TryParseTime(st.NightEnd, out int m);
                st.NightEnd = DimSchedule.FormatTime(DimSchedule.StepTime(m, id.EndsWith("inc") ? 15 : -15));
                Invalidate(); SettingsChanged?.Invoke();
            }
            else if (id == "start:pick" || id == "end:pick")
            {
                if (PopupMenu.ShouldSwallowTrigger(this, id)) return;
                var r = hits.First(h => h.Item2 == id).Item1;
                OpenTimeMenu(id.StartsWith("start") ? "start" : "end", r);
            }
            else if (id.StartsWith("fade:"))
            {
                if (int.TryParse(id.Substring(5), out int fm)) { st.NightFadeMin = fm; Invalidate(); SettingsChanged?.Invoke(); }
            }
            else if (id == "perscreen")
            {
                st.NightPerScreen = !st.NightPerScreen;
                UpdateHeight();
                Invalidate();
                SettingsChanged?.Invoke();
            }
            else if (id == "fullscreen")
            {
                st.NightFullscreen = !st.NightFullscreen;
                Invalidate();
                SettingsChanged?.Invoke();
            }
            else if (id == "resume")
            {
                ResumeClicked?.Invoke();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragSlider != null) { SetSliderPct(dragSlider, e.X); return; }
            var sl = SliderAt(e.Location);
            string h = sl != null ? "slider:" + sl.Item2 : HitAt(e.Location);
            if (h != hoverId) { hoverId = h; Cursor = h != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            // drag over first, then the last value: SettingsChanged sees IsDragging = false and commits it exactly
            if (dragSlider != null) { var k = dragSlider; dragSlider = null; Capture = false; SetSliderPct(k, e.X); }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragSlider != null && !Capture) { dragSlider = null; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverId != null && dragSlider == null) { hoverId = null; Cursor = Cursors.Default; Invalidate(); }
        }
    }
}

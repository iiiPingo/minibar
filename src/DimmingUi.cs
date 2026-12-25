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

    // Modern rounded popup dropdown with elevated materiality, quintic entrance, and a single spring-gliding hover pill.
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
        readonly TweenFloat openAnim = new TweenFloat(175f);
        readonly SpringFloat pillY = new SpringFloat(34f, 0.25f);
        readonly TweenFloat pillAlpha = new TweenFloat(110f);
        bool pillInit;
        int targetScreenY, startScreenY;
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
            openAnim.OnStep = v =>
            {
                if (closing || IsDisposed) return;
                Opacity = Math.Max(0.01, Math.Min(1.0, v));
                int ny = (int)Math.Round(startScreenY + (targetScreenY - startScreenY) * v);
                if (Top != ny) Top = ny;
            };

            keyIdx = items.FindIndex(x => x.Selected);
            if (keyIdx >= 0 && needScroll)
            {
                int targetScroll = keyIdx * RowH - (h - RowH) / 2 + Pad;
                sc.JumpTo(targetScroll);
            }
            BackColor = Theme.MenuBack;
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
            Theme.ApplyPopupChrome(Handle);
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
            bool openedAbove = false;
            int y = screenAnchor.Bottom + gap;
            if (y + Height > wa.Bottom - gap && screenAnchor.Top - gap - Height >= wa.Top + gap)
            {
                y = screenAnchor.Top - gap - Height;
                openedAbove = true;
            }
            else if (y + Height > wa.Bottom - gap)
                y = Math.Max(wa.Top + gap, wa.Bottom - Height - gap);

            targetScreenY = y;
            startScreenY = Motion.EffectiveEnabled ? (y + (openedAbove ? S(6) : -S(6))) : y;
            Location = new Point(x, startScreenY);
            Opacity = Motion.EffectiveEnabled ? 0.01 : 1.0;
            Show();
            Activate();
            Focus();
            if (Motion.EffectiveEnabled)
                openAnim.Start(0f, 1f, 175f, this);
            else
                openAnim.Snap(1f);
        }

        public void ShowForTest(int hoverIndex = -1)
        {
            allowDeactivateClose = false;
            hover = hoverIndex;
            openAnim.Snap(1f);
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
            Motion.StopForWindow(this);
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
            g.Clear(Theme.MenuBack);

            float rad = S(10);
            var surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Surface.DrawCard(g, surface, rad, s, 0f, false, Theme.MenuBack, Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.Border);

            int rowW = Width - Pad * 2 - (Scrollable ? S(8) : 0);
            int active = hover >= 0 ? hover : keyIdx;

            // Single spring-gliding rounded hover highlight pill (with subtle top rim)
            if (active >= 0 && active < items.Count)
            {
                float targetPy = Pad - sc.Value + active * RowH;
                if (!pillInit)
                {
                    pillInit = true;
                    pillY.Snap(targetPy);
                }
                float py = pillY.Update(targetPy, this);
                float pa = pillAlpha.Update(1f, 110f, this);
                var pr = new RectangleF(Pad, py + S(1), rowW, RowH - S(2));
                Surface.FillRound(g, pr, Color.FromArgb((int)(255 * pa), Theme.MenuHi), S(6));
                Color rim = Theme.IsLight
                    ? Color.FromArgb((int)(195 * pa), Theme.TopHighlight)
                    : Color.FromArgb((int)(28 * pa), 255, 255, 255);
                Surface.DrawTopRim(g, pr, S(6), rim, s);
            }
            else if (pillInit)
            {
                float pa = pillAlpha.Update(0f, 95f, this);
                if (pa > 0.02f)
                {
                    var pr = new RectangleF(Pad, pillY.Value + S(1), rowW, RowH - S(2));
                    Surface.FillRound(g, pr, Color.FromArgb((int)(255 * pa), Theme.MenuHi), S(6));
                }
                else pillInit = false;
            }

            int y = Pad - sc.Value;
            for (int i = 0; i < items.Count; i++)
            {
                var rr = new Rectangle(Pad, y, rowW, RowH);
                if (rr.Bottom >= 0 && rr.Top <= Height)
                {
                    var it = items[i];
                    if (it.Selected && i != active)
                        Surface.FillRound(g, new RectangleF(rr.X, rr.Y + S(1), rr.Width, rr.Height - S(2)), Color.FromArgb(Theme.IsLight ? 28 : 22, Theme.Accent), S(6));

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
            Surface.StrokeRound(g, surface, border, rad, Math.Max(1f, s));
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
                Motion.StopForWindow(this);
                sc.Dispose();
                fItem.Dispose();
                fSel.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Expanded card when Night schedule is turned on
    class NightScheduleCard : MbControl
    {
        public event Action SettingsChanged;
        public event Action ModesChanged;        // dark mode / night light switches and their options
        public event Action WarmthDragged;       // while the warmth slider is held
        public event Action NightLightSettingsClicked;
        string[] lightNotes = new string[0];
        bool offerWindowsButton;
        string trayNote;
        readonly SpringFloat darkSwitch = new SpringFloat(30f, 0.003f), lightSwitch = new SpringFloat(30f, 0.003f);
        SmoothScroller scroller;
        int contentH;
        public bool IsDragging => dragSlider != null;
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
        readonly List<Tuple<Rectangle, string>> sliders = new List<Tuple<Rectangle, string>>();
        readonly SpringFloat fsSwitch = new SpringFloat(30f, 0.003f);
        readonly Dictionary<string, SpringFloat> sliderInflate = new Dictionary<string, SpringFloat>();
        readonly Dictionary<string, TweenFloat> sliderDragAnim = new Dictionary<string, TweenFloat>();
        List<DisplayInfo> displays = new List<DisplayInfo>();
        string statusText;
        bool canResume;
        string hoverId, downId, dragSlider;

        public NightScheduleCard(Settings settings, float scale) : base(scale)
        {
            st = settings;
            fBody = Theme.Ui(9.5f);
            fSemi = Theme.UiSemi(9.5f);
            fSmall = Theme.Ui(8.5f);
            fPill = Theme.Ui(9f);
            SetStyle(ControlStyles.Selectable, true);
            fsSwitch.Snap(st.NightFullscreen ? 1f : 0f);
            darkSwitch.Snap(st.DarkMode ? 1f : 0f);
            lightSwitch.Snap(st.NightLight ? 1f : 0f);
            scroller = new SmoothScroller(this, () => contentH - Height) { S = v => S(v) };
            scroller.Scrolled += Invalidate;
        }

        // lines under the Night light choice, and the line about the tray
        public void SetModeNotes(string[] light, bool windowsButton, string tray)
        {
            light = light ?? new string[0];
            if (light.SequenceEqual(lightNotes) && windowsButton == offerWindowsButton && tray == trayNote) return;
            lightNotes = light; offerWindowsButton = windowsButton; trayNote = tray;
            UpdateHeight();
            LayoutChanged?.Invoke();
            Invalidate();
        }

        bool Scheduling => st.NightDim || st.DarkMode || st.NightLight;   // times, fade and pause only matter then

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
                int h = S(16);
                if (Scheduling)
                {
                    h += WrapFade ? S(30) + S(12) + S(28) : S(30);
                    if (st.NightDim) h += S(16) + S(30) + (ShowPerScreenRows ? S(10) + displays.Count * S(32) : 0);
                    h += S(14) + 1 + S(14) + (WrapFullscreenStatus ? S(38) + S(10) + S(26) : S(38)) + S(14) + 1 + S(14);
                }
                h += S(38) + (st.DarkMode && st.DarkOwn ? S(36) : 0) + S(12) + S(38);
                if (st.NightLight)
                    h += (st.LightOwn ? S(36) : 0) + S(36) + (st.NightLightWindows ? 0 : S(34)) + lightNotes.Length * S(22) + (offerWindowsButton ? S(34) : 0);
                if (trayNote != null) h += S(30);
                return h + S(16);
            }
        }

        // the card never takes the whole page: past this it scrolls
        public int MaxHeight = int.MaxValue;

        public void UpdateHeight()
        {
            contentH = PreferredHeight + S(2);
            int h = Math.Min(PreferredHeight, MaxHeight);
            if (Height != h) { Height = h; scroller.Fit(); LayoutChanged?.Invoke(); }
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
            var rf = new RectangleF(0.5f, 0.5f, cw - 1, Height - S(2));
            Surface.DrawCard(g, rf, S(12), s);
            g.SetClip(new Rectangle(0, 1, cw, Math.Max(1, Height - S(3))));

            int x0 = S(20), right = cw - S(20), y = S(16) - scroller.Value;
            if (Scheduling)
            {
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

            if (st.NightDim)
            {
            y += S(16);

            int perW = ShowPerScreenToggle ? TextW(g, st.NightPerScreen ? "One level for all" : "Set per screen", fSmall) + S(20) : 0;
            if (ShowPerScreenToggle)
            {
                string pl = st.NightPerScreen ? "One level for all" : "Set per screen";
                var pr = new Rectangle(right - perW, y + S(2), perW, S(26));
                bool hov = hoverId == "perscreen";
                if (st.NightPerScreen)
                {
                    Surface.FillRound(g, pr, Color.FromArgb(40, Theme.Accent), S(6));
                    Surface.StrokeRound(g, pr, Color.FromArgb(90, Theme.AccentText), S(6), Math.Max(1f, s));
                }
                else
                {
                    Surface.DrawSecondaryButton(g, pr, S(6), s, hov ? 1f : 0f, downId == "perscreen" ? 1f : 0f, false, Theme.Chip, Theme.Hover);
                }
                TextRenderer.DrawText(g, pl, fSmall, pr, st.NightPerScreen ? Theme.AccentText : Theme.Sub, Ux.C);
                hits.Add(Tuple.Create(pr, "perscreen"));
            }

            TextRenderer.DrawText(g, "Night brightness", fBody, new Rectangle(x0, y, S(118), S(28)), Theme.Text, Ux.L);
            int sliderLeft = x0 + S(124);
            int pctRight = right - (perW > 0 ? perW + S(14) : 0);
            int pctW = S(48);
            var track = new Rectangle(sliderLeft, y + S(12), Math.Max(S(60), pctRight - pctW - sliderLeft - S(10)), S(4));
            DrawSlider(g, track, st.NightLevel, "", pctRight - pctW, y, pctW);
            y += S(30);

            if (ShowPerScreenRows)
            {
                y += S(10);
                foreach (var d in displays)
                {
                    int nl = DimSchedule.NightTargetFor(st, d.Key);
                    TextRenderer.DrawText(g, d.Name, fSmall, new Rectangle(x0 + S(12), y + S(2), S(142), S(24)), Theme.Sub, Ux.L);
                    var dt = new Rectangle(x0 + S(162), y + S(12), Math.Max(S(60), right - S(56) - (x0 + S(162))), S(4));
                    DrawSlider(g, dt, nl, d.Key, right - S(48), y, S(48));
                    y += S(32);
                }
            }
            }

            y += S(14);
            g.DrawLine(Surface.Pen(Theme.Divider, Math.Max(1f, s)), x0, y, right, y);
            y += 1 + S(14);

            var swRect = new RectangleF(x0, y + S(3), S(38), S(20));
            float fsPos = fsSwitch.Update(st.NightFullscreen ? 1f : 0f, this);
            Surface.DrawSwitch(g, swRect, fsPos, hoverId == "fullscreen" ? 1f : 0f, downId == "fullscreen" ? 1f : 0f, true, false, s);
            TextRenderer.DrawText(g, "Pause in fullscreen", fBody, new Rectangle(x0 + S(48), y, S(160), S(20)), Theme.Text, Ux.L);
            TextRenderer.DrawText(g, "Waits while gaming or watching videos", fSmall, new Rectangle(x0 + S(48), y + S(20), S(260), S(18)), Theme.Dim, Ux.L);
            hits.Add(Tuple.Create(new Rectangle(x0, y, S(240), S(38)), "fullscreen"));

            if (WrapFullscreenStatus)
                DrawStatusRight(g, x0, y + S(38) + S(10), right, Ux.L);
            else
                DrawStatusRight(g, x0 + S(296), y + S(7), right, Ux.R);
            y += WrapFullscreenStatus ? S(38) + S(10) + S(26) : S(38);
            y += S(14);
            g.DrawLine(Surface.Pen(Theme.Divider, Math.Max(1f, s)), x0, y, right, y);
            y += 1 + S(14);
            }

            // ---- dark mode
            SwitchRow(g, x0, y, right, "dark", darkSwitch, st.DarkMode, "Dark mode", "Windows and your apps go dark at night", st.DarkOwn);
            y += S(38);
            if (st.DarkMode && st.DarkOwn) { OwnTimes(g, x0 + S(48), y + S(8), "dstart", st.DarkStart, "dend", st.DarkEnd); y += S(36); }
            y += S(12);

            // ---- night light
            SwitchRow(g, x0, y, right, "light", lightSwitch, st.NightLight, "Night light", "Warmer colours at night", st.LightOwn);
            y += S(38);
            if (st.NightLight)
            {
                int ix = x0 + S(48);
                if (st.LightOwn) { OwnTimes(g, ix, y + S(8), "lstart", st.LightStart, "lend", st.LightEnd); y += S(36); }
                int px = ix;
                px += Pill(g, px, y + S(8), "type:custom", "Custom night light", !st.NightLightWindows) + S(8);
                Pill(g, px, y + S(8), "type:windows", "Windows Night light", st.NightLightWindows);
                y += S(36);
                if (!st.NightLightWindows)
                {
                    TextRenderer.DrawText(g, "Warmth", fBody, new Rectangle(ix, y + S(4), S(70), S(28)), Theme.Text, Ux.L);
                    var wt = new Rectangle(ix + S(76), y + S(16), Math.Max(S(60), right - S(56) - (ix + S(76))), S(4));
                    DrawSlider(g, wt, st.NightWarmth, "warmth", right - S(48), y + S(4), S(48));
                    y += S(34);
                }
                foreach (var line in lightNotes)
                {
                    TextRenderer.DrawText(g, line, fSmall, new Rectangle(ix, y + S(2), Math.Max(S(40), right - ix), S(20)), Theme.Sub, Ux.L | TextFormatFlags.EndEllipsis);
                    y += S(22);
                }
                if (offerWindowsButton) { Pill(g, ix, y + S(4), "nlopen", "Open Windows settings", false); y += S(34); }
            }
            if (trayNote != null)
                TextRenderer.DrawText(g, trayNote, fSmall, new Rectangle(x0, y + S(8), right - x0, S(20)), Theme.Dim, Ux.C | TextFormatFlags.EndEllipsis);
            g.ResetClip();
            scroller.DrawBar(g);
        }

        void SwitchRow(Graphics g, int x, int y, int right, string id, SpringFloat spring, bool on, string title, string hint, bool own)
        {
            var sw = new RectangleF(x, y + S(3), S(38), S(20));
            Surface.DrawSwitch(g, sw, spring.Update(on ? 1f : 0f, this), hoverId == id ? 1f : 0f, downId == id ? 1f : 0f, true, false, s);
            TextRenderer.DrawText(g, title, fBody, new Rectangle(x + S(48), y, S(200), S(20)), Theme.Text, Ux.L);
            TextRenderer.DrawText(g, hint, fSmall, new Rectangle(x + S(48), y + S(20), S(270), S(18)), Theme.Dim, Ux.L);
            hits.Add(Tuple.Create(new Rectangle(x, y, S(240), S(38)), id));
            if (!on) return;
            int w = TextW(g, "Own times", fPill) + S(20);
            Pill(g, right - w, y + S(4), id + "own", "Own times", own);
        }

        int Pill(Graphics g, int x, int y, string id, string label, bool sel)
        {
            var r = new Rectangle(x, y, TextW(g, label, sel ? fSemi : fPill) + S(20), S(26));
            bool hov = hoverId == id, prs = downId == id;
            float bounce = prs ? Math.Max(1f, s * 0.8f) : 0f;
            var rf = new RectangleF(r.X, r.Y + bounce, r.Width, r.Height - bounce);
            if (sel) Surface.DrawAccentFill(g, rf, S(6), s, hov ? 1f : 0f, prs ? 1f : 0f);
            else Surface.DrawSecondaryButton(g, rf, S(6), s, hov ? 1f : 0f, prs ? 1f : 0f);
            TextRenderer.DrawText(g, label, sel ? fSemi : fPill, Rectangle.Round(rf), sel ? Theme.OnAccent : Theme.Text, Ux.C);
            hits.Add(Tuple.Create(r, id));
            return r.Width;
        }

        void OwnTimes(Graphics g, int x, int y, string a, string from, string b, string to)
        {
            TextRenderer.DrawText(g, "From", fBody, new Rectangle(x, y, S(38), S(28)), Theme.Sub, Ux.L);
            x += S(40);
            x += DrawTimeStepper(g, x, y, a, from) + S(10);
            TextRenderer.DrawText(g, "to", fBody, new Rectangle(x, y, S(18), S(28)), Theme.Sub, Ux.C);
            DrawTimeStepper(g, x + S(24), y, b, to);
        }

        string Time(string which) => which == "start" ? st.NightStart : which == "end" ? st.NightEnd
            : which == "dstart" ? st.DarkStart : which == "dend" ? st.DarkEnd : which == "lstart" ? st.LightStart : st.LightEnd;

        void SetTime(string which, string v)
        {
            if (which == "start") st.NightStart = v; else if (which == "end") st.NightEnd = v;
            else if (which == "dstart") st.DarkStart = v; else if (which == "dend") st.DarkEnd = v;
            else if (which == "lstart") st.LightStart = v; else st.LightEnd = v;
            // new times: work out what should be on now
            st.DarkDone = 0; st.LightDone = 0;
            Invalidate();
            if (which == "start" || which == "end") SettingsChanged?.Invoke();
            ModesChanged?.Invoke();
        }

        void Refit() { UpdateHeight(); LayoutChanged?.Invoke(); Invalidate(); ModesChanged?.Invoke(); }

        // test hook: what a click on a switch or pill does
        public void ClickForTest(string id) => Press(id);

        bool Press(string id)
        {
            if (id == "dark") { st.DarkMode = !st.DarkMode; st.DarkDone = 0; }
            else if (id == "light") { st.NightLight = !st.NightLight; st.LightDone = 0; }
            else if (id == "darkown") { st.DarkOwn = !st.DarkOwn; st.DarkDone = 0; }
            else if (id == "lightown") { st.LightOwn = !st.LightOwn; st.LightDone = 0; }
            else if (id == "type:custom" || id == "type:windows") st.NightLightWindows = id == "type:windows";
            else if (id == "nlopen") { NightLightSettingsClicked?.Invoke(); return true; }
            else return false;
            st.Save();
            Refit();
            return true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scroller.Wheel(e.Delta, S(64));
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); scroller?.Fit(); }

        void DrawStatusRight(Graphics g, int left, int y, int right, TextFormatFlags align)
        {
            if (canResume)
            {
                string rTxt = "Resume";
                int rw = TextW(g, rTxt, fSemi) + S(18);
                var rr = new Rectangle(right - rw, y - S(1), rw, S(26));
                bool rh = hoverId == "resume";
                Surface.FillRound(g, rr, Color.FromArgb(rh ? 58 : 34, Theme.Accent), S(6));
                Surface.StrokeRound(g, rr, Color.FromArgb(85, Theme.AccentText), S(6), Math.Max(1f, s));
                TextRenderer.DrawText(g, rTxt, fSemi, rr, Theme.AccentText, Ux.C);
                hits.Add(Tuple.Create(rr, "resume"));
                TextRenderer.DrawText(g, "Paused until next cycle", fSmall, new Rectangle(left, y + S(2), Math.Max(S(40), rr.Left - S(10) - left), S(20)), Theme.AccentText, align);
            }
            else
            {
                string note = !string.IsNullOrEmpty(statusText) ? statusText : trayNote != null ? "" : "Runs while Minibar is open in the tray";
                Color nc = !string.IsNullOrEmpty(statusText) ? Theme.Sub : Theme.Dim;
                TextRenderer.DrawText(g, note, fSmall, new Rectangle(left, y + S(2), Math.Max(S(40), right - left), S(20)), nc, align);
            }
        }

        void DrawFadePill(Graphics g, Rectangle pr, int fm, string label)
        {
            string id = "fade:" + fm;
            bool sel = st.NightFadeMin == fm, hov = hoverId == id, prs = downId == id;
            float bounce = prs ? Math.Max(1f, s * 0.8f) : 0f;
            var rf = new RectangleF(pr.X, pr.Y + bounce, pr.Width, pr.Height - bounce);
            if (sel)
                Surface.DrawAccentFill(g, rf, S(6), s, hov ? 1f : 0f, prs ? 1f : 0f);
            else
                Surface.DrawSecondaryButton(g, rf, S(6), s, hov ? 1f : 0f, prs ? 1f : 0f);
            TextRenderer.DrawText(g, label, sel ? fSemi : fPill, Rectangle.Round(rf), sel ? Theme.OnAccent : Theme.Text, Ux.C);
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
                bool hov = hoverId == id, prs = downId == id;
                float b = prs ? Math.Max(1f, s * 0.8f) : 0f;
                var rf = new RectangleF(r.X, r.Y + b, r.Width, r.Height - b);
                Surface.DrawSecondaryButton(g, rf, S(5), s, hov ? 1f : 0f, prs ? 1f : 0f);
                TextRenderer.DrawText(g, sym, fSemi, Rectangle.Round(rf), hov ? Theme.Text : Theme.Sub, Ux.C);
                hits.Add(Tuple.Create(r, id));
            }
            Btn(dec, "-", which + ":dec");
            bool vh = hoverId == which + ":pick";
            Surface.FillRound(g, val, vh ? Theme.BtnHover : Theme.Field, S(5));
            Surface.StrokeRound(g, new RectangleF(val.X + 0.5f, val.Y + 0.5f, val.Width - 1, val.Height - 1), vh ? Theme.FocusEdge : Theme.Border, S(5), Math.Max(1f, s));
            TextRenderer.DrawText(g, text, fSemi, val, Theme.Text, Ux.C);
            hits.Add(Tuple.Create(val, which + ":pick"));
            Btn(inc, "+", which + ":inc");

            return inc.Right - x;
        }

        void DrawSlider(Graphics g, Rectangle t, int val, string key, int pctX, int pctY, int pctW)
        {
            val = DisplayMath.Clamp(val);
            if (!sliderInflate.TryGetValue(key, out var inf)) { inf = new SpringFloat(30f, 0.005f); inf.Snap(0f); sliderInflate[key] = inf; }
            if (!sliderDragAnim.TryGetValue(key, out var drg)) { drg = new TweenFloat(110f); drg.Snap(0f); sliderDragAnim[key] = drg; }

            bool isDragging = dragSlider == key;
            bool isHot = isDragging || hoverId == "slider:" + key;
            float infV = inf.Update(isHot ? 1f : 0f, this);
            float drgV = drg.Update(isDragging ? 1f : 0f, 110f, this);

            Surface.DrawSlider(g, t, val, infV, drgV, fSemi, new Rectangle(pctX, pctY, pctW, S(28)), s);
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
            if (key == "warmth")
            {
                st.NightWarmth = pct;
                Invalidate();
                if (dragSlider != null) WarmthDragged?.Invoke(); else { st.Save(); ModesChanged?.Invoke(); }
                return;
            }
            if (key == "") st.NightLevel = pct;
            else st.NightLevels[key] = pct;
            Invalidate();
            SettingsChanged?.Invoke();
        }

        void OpenTimeMenu(string which, Rectangle anchor)
        {
            string cur = Time(which);
            var entries = new List<PopupItem>();
            for (int min = 0; min < 1440; min += 30)
            {
                string label = DimSchedule.FormatTime(min);
                entries.Add(new PopupItem
                {
                    Text = label,
                    Selected = label == cur,
                    Click = () => SetTime(which, label)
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
            if (scroller.MouseDown(e)) return;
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
            downId = id;
            if (id == null) return;
            if (id.EndsWith(":dec") || id.EndsWith(":inc"))
            {
                string which = id.Substring(0, id.Length - 4);
                DimSchedule.TryParseTime(Time(which), out int m);
                SetTime(which, DimSchedule.FormatTime(DimSchedule.StepTime(m, id.EndsWith("inc") ? 15 : -15)));
            }
            else if (id.EndsWith(":pick"))
            {
                downId = null;
                if (PopupMenu.ShouldSwallowTrigger(this, id)) return;
                var r = hits.First(h => h.Item2 == id).Item1;
                OpenTimeMenu(id.Substring(0, id.Length - 5), r);
            }
            else if (Press(id)) { }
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
            if (scroller.MouseMove(e)) return;
            if (dragSlider != null) { SetSliderPct(dragSlider, e.X); return; }
            var sl = SliderAt(e.Location);
            string h = sl != null ? "slider:" + sl.Item2 : HitAt(e.Location);
            if (h != hoverId) { hoverId = h; Cursor = h != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (downId != null) { downId = null; Invalidate(); }
            if (scroller.MouseUp(e)) return;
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
            downId = null;
            if (hoverId != null && dragSlider == null) { hoverId = null; Cursor = Cursors.Default; Invalidate(); }
        }
    }
}

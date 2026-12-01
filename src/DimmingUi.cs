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
    // Master brightness slider shown when Sync brightness is on and 2+ displays are present.
    class SyncSliderCard : MbControl
    {
        public event Action<int> Changed;
        readonly Font fLabel, fPct, fSun;
        readonly Coalescer co = new Coalescer();
        readonly Timer tick = new Timer { Interval = 25 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        int pct = 50;
        bool drag, hover;

        public SyncSliderCard(float scale) : base(scale)
        {
            SetStyle(ControlStyles.Selectable, true);
            fLabel = Theme.UiSemi(10f);
            fPct = Theme.UiSemi(10f);
            fSun = new Font(Theme.IconFont, 12f);
            Height = S(48);
            tick.Tick += (o, e) => Pump(false);
        }

        public int Value
        {
            get => pct;
            set { pct = DisplayMath.Clamp(value); co.Reset(); Invalidate(); }
        }

        int CardW => Math.Max(S(100), Width - S(12));
        Rectangle Track => new Rectangle(S(18 + 30 + 92), Height / 2 - S(2), Math.Max(S(60), CardW - S(18 + 30 + 92 + 18 + 50)), S(4));
        Rectangle HitRect { get { var t = Track; return new Rectangle(t.X - S(10), t.Y - S(14), t.Width + S(20), t.Height + S(28)); } }

        void SetVal(int v)
        {
            v = DisplayMath.Clamp(v);
            if (pct == v) return;
            pct = v;
            Invalidate();
            var pushed = co.Push(v, clock.ElapsedMilliseconds);
            if (pushed != null) Changed?.Invoke(pushed.Value);
            if (!tick.Enabled) tick.Start();
        }

        void Pump(bool final)
        {
            if (!co.HasPending) { if (!drag) tick.Stop(); return; }
            var v = final ? co.Flush(clock.ElapsedMilliseconds) : co.Tick(clock.ElapsedMilliseconds);
            if (v != null) Changed?.Invoke(v.Value);
            if (!co.HasPending && !drag) tick.Stop();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            var rf = new RectangleF(0.5f, 0.5f, CardW - 1, Height - 1);
            Theme.Fill(g, rf, Theme.Tile, S(10));
            Theme.Stroke(g, rf, Focused ? Theme.FocusEdge : Theme.TileEdge, S(10), Math.Max(1, s));

            TextRenderer.DrawText(g, "\uE706", fSun, new Rectangle(S(14), (Height - S(24)) / 2, S(24), S(24)), Theme.AccentText, Ux.C);
            TextRenderer.DrawText(g, "All displays", fLabel, new Rectangle(S(44), 0, S(90), Height), Theme.Text, Ux.L);

            var t = Track;
            Theme.Fill(g, t, Theme.Track, t.Height / 2f);
            float fx = t.X + t.Width * pct / 100f;
            Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(t.Height, fx - t.X), t.Height), Theme.Accent, t.Height / 2f);
            var c = new PointF(fx, t.Y + t.Height / 2f);
            Theme.Disc(g, c, S(9), Theme.Knob);
            if (Theme.Hairline != Color.Empty) using (var kp = new Pen(Theme.Hairline, Math.Max(1, s))) g.DrawEllipse(kp, c.X - S(9), c.Y - S(9), S(18), S(18));
            Theme.Disc(g, c, drag || hover ? S(6) : S(5), Theme.Accent);
            TextRenderer.DrawText(g, pct + "%", fPct, new Rectangle(CardW - S(16) - S(46), 0, S(46), Height), Theme.Text, Ux.R);
        }

        int PctAt(int x) { var t = Track; return DisplayMath.Clamp((int)Math.Round((x - t.X) * 100.0 / Math.Max(1, t.Width))); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button != MouseButtons.Left || !HitRect.Contains(e.Location)) return;
            drag = true; Capture = true;
            SetVal(PctAt(e.X));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (drag) { SetVal(PctAt(e.X)); return; }
            bool h = HitRect.Contains(e.Location);
            if (h != hover) { hover = h; Cursor = h ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!drag) return;
            SetVal(PctAt(e.X));
            drag = false; Capture = false;
            Pump(true);
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (drag && !Capture) { drag = false; Pump(true); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover && !drag) { hover = false; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!HitRect.Contains(e.Location)) return;
            int step = (int)Math.Round(e.Delta / 120.0 * 5);
            if (step == 0) step = Math.Sign(e.Delta);
            SetVal(pct + step);
            Pump(true);
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) { SetVal(pct - 1); Pump(true); e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { SetVal(pct + 1); Pump(true); e.Handled = true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tick.Dispose();
            base.Dispose(disposing);
        }
    }

    // Expanded card when Night schedule is turned on: times, fade pills, night brightness (with optional per-screen),
    // pause-in-fullscreen switch, and manual-override pause / Resume state.
    class NightScheduleCard : MbControl
    {
        public event Action SettingsChanged;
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
            Invalidate();
        }

        bool ShowPerScreenToggle => displays.Count(d => d.State == BrightState.Ok) >= 2 || displays.Count >= 2;
        bool ShowPerScreenRows => st.NightPerScreen && ShowPerScreenToggle;

        public int PreferredHeight
        {
            get
            {
                int perRows = ShowPerScreenRows ? displays.Count * S(28) + S(4) : 0;
                return S(12) + S(30) + S(8) + S(30) + perRows + S(8) + S(38) + S(10);
            }
        }

        public void UpdateHeight()
        {
            int h = PreferredHeight;
            if (Height != h) { Height = h; LayoutChanged?.Invoke(); }
        }

        int CardW => Math.Max(S(200), Width - S(12));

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

            int x0 = S(16), right = cw - S(16), y = S(12);

            // Row 1: From [ - ] 22:00 [ + ]  to  [ - ] 07:00 [ + ]        Fade  [Instant] [15 min] [30 min]
            int cx = x0;
            TextRenderer.DrawText(g, "From", fBody, new Rectangle(cx, y, S(36), S(28)), Theme.Sub, Ux.L);
            cx += S(38);
            cx += DrawTimeStepper(g, cx, y, "start", st.NightStart) + S(8);
            TextRenderer.DrawText(g, "to", fBody, new Rectangle(cx, y, S(18), S(28)), Theme.Sub, Ux.C);
            cx += S(22);
            DrawTimeStepper(g, cx, y, "end", st.NightEnd);

            // Fade pills from the right edge
            var fades = new[] { Tuple.Create(0, "Instant"), Tuple.Create(15, "15 min"), Tuple.Create(30, "30 min") };
            int rx = right;
            for (int i = fades.Length - 1; i >= 0; i--)
            {
                int fm = fades[i].Item1;
                string label = fades[i].Item2;
                int pw = TextW(g, label, fPill) + S(18);
                var pr = new Rectangle(rx - pw, y + S(1), pw, S(26));
                string id = "fade:" + fm;
                bool sel = st.NightFadeMin == fm, hov = hoverId == id;
                Theme.Fill(g, pr, sel ? Theme.Accent : hov ? Theme.BtnHover : Theme.Btn, S(6));
                if (!sel && Theme.Hairline != Color.Empty)
                    Theme.Stroke(g, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1, pr.Height - 1), Theme.Hairline, S(6), Math.Max(1, s));
                TextRenderer.DrawText(g, label, sel ? fSemi : fPill, pr, sel ? Theme.Ink : Theme.Text, Ux.C);
                hits.Add(Tuple.Create(pr, id));
                rx = pr.X - S(6);
            }
            TextRenderer.DrawText(g, "Fade", fBody, new Rectangle(rx - S(36), y, S(34), S(28)), Theme.Sub, Ux.R);

            y += S(38);

            // Row 2: Night brightness slider + % + Set per screen toggle
            int perW = ShowPerScreenToggle ? TextW(g, st.NightPerScreen ? "One level for all" : "Set per screen", fSmall) + S(18) : 0;
            if (ShowPerScreenToggle)
            {
                string pl = st.NightPerScreen ? "One level for all" : "Set per screen";
                var pr = new Rectangle(right - perW, y + S(2), perW, S(24));
                bool hov = hoverId == "perscreen";
                Theme.Fill(g, pr, st.NightPerScreen ? Color.FromArgb(40, Theme.Accent) : hov ? Theme.Hover : Theme.Chip, S(6));
                TextRenderer.DrawText(g, pl, fSmall, pr, st.NightPerScreen ? Theme.AccentText : Theme.Sub, Ux.C);
                hits.Add(Tuple.Create(pr, "perscreen"));
            }

            TextRenderer.DrawText(g, "Night brightness", fBody, new Rectangle(x0, y, S(112), S(28)), Theme.Text, Ux.L);
            int sliderLeft = x0 + S(118);
            int pctRight = right - (perW > 0 ? perW + S(10) : 0);
            int pctW = S(42);
            var track = new Rectangle(sliderLeft, y + S(12), Math.Max(S(60), pctRight - pctW - sliderLeft - S(8)), S(4));
            DrawSlider(g, track, st.NightLevel, "", pctRight - pctW, y, pctW);
            y += S(30);

            // Optional per-screen rows
            if (ShowPerScreenRows)
            {
                y += S(4);
                foreach (var d in displays)
                {
                    int nl = DimSchedule.NightTargetFor(st, d.Key);
                    TextRenderer.DrawText(g, d.Name, fSmall, new Rectangle(x0 + S(12), y, S(130), S(24)), Theme.Sub, Ux.L);
                    var dt = new Rectangle(x0 + S(148), y + S(10), Math.Max(S(60), right - S(48) - (x0 + S(148))), S(4));
                    DrawSlider(g, dt, nl, d.Key, right - S(42), y - S(2), S(42));
                    y += S(28);
                }
            }

            y += S(8);

            // Row 4: Pause in fullscreen toggle + right status/hint
            var swRect = new RectangleF(x0, y + S(2), S(36), S(18));
            bool swOn = st.NightFullscreen, swHov = hoverId == "fullscreen";
            if (swOn) Theme.Fill(g, swRect, swHov ? Theme.AccentHover : Theme.Accent, swRect.Height / 2);
            else { if (swHov) Theme.Fill(g, swRect, Theme.Hover, swRect.Height / 2); Theme.Stroke(g, swRect, swHov ? Theme.Text : Theme.Sub, swRect.Height / 2, Math.Max(1, s)); }
            float kd = swOn ? S(12) : S(10);
            float kx = swOn ? swRect.Right - S(3) - kd : swRect.X + S(4);
            Theme.Disc(g, new PointF(kx + kd / 2, swRect.Y + swRect.Height / 2), kd / 2, swOn ? Theme.Ink : Theme.Sub);
            TextRenderer.DrawText(g, "Pause in fullscreen", fBody, new Rectangle(x0 + S(44), y, S(140), S(20)), Theme.Text, Ux.L);
            TextRenderer.DrawText(g, "Waits while gaming or watching videos", fSmall, new Rectangle(x0 + S(44), y + S(19), S(245), S(16)), Theme.Dim, Ux.L);
            hits.Add(Tuple.Create(new Rectangle(x0, y, S(220), S(36)), "fullscreen"));

            // Status / Resume / subtle tray note on the right
            if (canResume)
            {
                string rTxt = "Resume";
                int rw = TextW(g, rTxt, fSemi) + S(16);
                var rr = new Rectangle(right - rw, y + S(5), rw, S(24));
                bool rh = hoverId == "resume";
                Theme.Fill(g, rr, Color.FromArgb(rh ? 60 : 34, Theme.Accent), S(6));
                TextRenderer.DrawText(g, rTxt, fSemi, rr, Theme.AccentText, Ux.C);
                hits.Add(Tuple.Create(rr, "resume"));
                TextRenderer.DrawText(g, "Paused until next cycle", fSmall, new Rectangle(x0 + S(270), y + S(7), rr.Left - S(8) - (x0 + S(270)), S(20)), Theme.AccentText, Ux.R);
            }
            else
            {
                string note = !string.IsNullOrEmpty(statusText) ? statusText : "Runs while Minibar is open in the tray";
                Color nc = !string.IsNullOrEmpty(statusText) ? Theme.Sub : Theme.Dim;
                TextRenderer.DrawText(g, note, fSmall, new Rectangle(x0 + S(270), y + S(7), right - (x0 + S(270)), S(20)), nc, Ux.R);
            }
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
            var m = new ContextMenuStrip { Renderer = new DarkRenderer(), Font = Theme.Ui(9.5f), ShowImageMargin = true };
            string cur = which == "start" ? st.NightStart : st.NightEnd;
            for (int min = 0; min < 1440; min += 30)
            {
                string label = DimSchedule.FormatTime(min);
                var it = new ToolStripMenuItem(label, null, (o, e) =>
                {
                    if (which == "start") st.NightStart = label; else st.NightEnd = label;
                    Invalidate();
                    SettingsChanged?.Invoke();
                }) { Checked = label == cur, ForeColor = Theme.Text };
                m.Items.Add(it);
            }
            m.Closed += (o, e) => BeginInvoke((Action)(() => m.Dispose()));
            m.Show(this, new Point(anchor.Left, anchor.Bottom + S(4)));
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
            if (dragSlider != null) { SetSliderPct(dragSlider, e.X); dragSlider = null; Capture = false; Invalidate(); }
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

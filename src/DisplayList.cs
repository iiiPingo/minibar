using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Minibar
{
    // The Displays page's cards: name, resolution, scale, refresh rate and a brightness slider each.
    // Owner-drawn like AppList. Slider drags are rate-limited (Coalescer) and the final value always goes on mouse-up.
    class DisplayList : MbControl
    {
        List<DisplayInfo> shown = new List<DisplayInfo>();
        public bool Loading = true;
        public bool Compact;                               // the tray flyout: name, slider and percentage only
        public event Action<DisplayInfo, int> Changed;     // brightness to apply (already rate-limited)
        public event Action<DisplayInfo, int> PreviewChanged; // immediate UI sync while dragging
        public event Action<MouseEventArgs> EmptyMouseDown;   // non-interactive background click (for dragging tray flyout)
        public event Action<DisplayInfo, int> RateSelected;
        public event Action<DisplayInfo, int> InputSelected;
        public event Action<DisplayInfo> ExtrasOpened;                // the drawer opened without values: read them
        public event Action<DisplayInfo, byte, uint> VcpChanged;     // Contrast / Sharpness (raw, rate-limited) or Color preset code

        // the "More display controls" drawer: which cards are open, and its sliders (Contrast 0x12, Sharpness 0x87)
        sealed class XSlider { public Rectangle Hit, Track; public DisplayInfo D; public byte Code; }
        readonly HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<XSlider> xsliders = new List<XSlider>();
        readonly Dictionary<Tuple<string, byte>, Coalescer> xco = new Dictionary<Tuple<string, byte>, Coalescer>();
        public const int ExtrasDragMs = 90;
        XSlider xdrag, xhover;
        readonly ToolTip tip = new ToolTip { ShowAlways = true };
        string tipFor;

        readonly Font fName, fSub, fLabel, fValue, fPct, fIcon, fSun, fPill, fEmpty, fRow, fDrop;
        readonly SmoothScroller sc;
        int contentH;
        readonly List<Tuple<Rectangle, DisplayInfo>> sliders = new List<Tuple<Rectangle, DisplayInfo>>();
        readonly List<Tuple<Rectangle, string, DisplayInfo>> pills = new List<Tuple<Rectangle, string, DisplayInfo>>();
        readonly Dictionary<string, Coalescer> co = new Dictionary<string, Coalescer>();
        readonly Timer tick = new Timer { Interval = 25 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        DisplayInfo drag, hoverSlider, focus;
        string hoverPill;
        bool wheelPending;
        int lastWheelMs;

        static Color CardBg => Theme.Tile;
        static Color CardEdge => Theme.TileEdge;
        const int CardH = 164;
        int CardPx => S(Compact ? 64 : CardH);
        int GapPx => S(Compact ? 8 : 12);
        int ListW => Width - (Compact ? 0 : S(12));
        const int DrawerRowH = 40;

        public bool IsExpanded(DisplayInfo d) => !Compact && d != null && d.HasExtras && expanded.Contains(d.Key);

        int DrawerRows(DisplayInfo d) => (d.Extras.Contrast ? 1 : 0) + (d.Extras.Sharpness ? 1 : 0) + (d.Extras.HasPresets ? 1 : 0);
        int CardHeight(DisplayInfo d) => IsExpanded(d) ? CardPx + S(6 + DrawerRowH * DrawerRows(d) + 10) : CardPx;

        Rectangle CardRect(DisplayInfo d)
        {
            int y = -sc.Value;
            foreach (var x in shown)
            {
                if (x == d) return new Rectangle(0, y, ListW, CardHeight(x));
                y += CardHeight(x) + GapPx;
            }
            return new Rectangle(0, y, ListW, CardPx);
        }

        void Measure()
        {
            int h = 0;
            foreach (var d in shown) h += CardHeight(d) + GapPx;
            contentH = h;
        }
        // the height n cards need (the flyout sizes itself to fit, no scrolling)
        public int HeightFor(int n) => n == 0 ? S(40) : n * (CardPx + GapPx);

        public DisplayList(float scale) : base(scale)
        {
            sc = new SmoothScroller(this, () => contentH - Height);
            sc.S = v => S(v);
            SetStyle(ControlStyles.Selectable, true);
            fName = Theme.UiTitle(12.5f);
            fSub = Theme.Ui(9f);
            fLabel = Theme.Ui(9f);
            fValue = Theme.UiSemi(11f);
            fPct = Theme.UiSemi(10f);
            fIcon = new Font(Theme.IconFont, 17f);
            fSun = new Font(Theme.IconFont, 12f);
            fPill = Theme.Ui(8.75f);
            fEmpty = Theme.Ui(10f);
            fRow = Theme.Ui(10f);
            fDrop = Theme.UiSemi(9.5f);
            tick.Tick += (o, e) => Pump(false);
        }

        public IReadOnlyList<DisplayInfo> Displays => shown;

        public void SetDisplays(List<DisplayInfo> list)
        {
            // a refresh while dragging or already known: keep the live brightness value and Ok state on screen
            foreach (var d in list)
            {
                var was = shown.Find(x => x.Key == d.Key);
                if (was != null && was.Brightness >= 0 && d.Brightness < 0)
                {
                    d.Brightness = was.Brightness;
                    if (was.State == BrightState.Ok && d.State == BrightState.Reading) d.State = BrightState.Ok;
                }
                if (was != null && d.RefreshRates.Count == 0 && was.RefreshRates.Count > 0)
                    d.RefreshRates = new List<int>(was.RefreshRates);
                if (was != null && !d.Internal && d.Inputs.Count == 0 && was.Inputs.Count > 0)
                {
                    d.Inputs = was.Inputs;
                    d.CurrentInput = was.CurrentInput;
                }
                if (was != null && !d.Internal && d.Extras == null && was.Extras != null) d.Extras = was.Extras;
                // a refresh clears the drawer's values; an open drawer keeps showing the old ones until the re-read lands
                if (was != null && IsExpanded(d)) d.ExtraValues = was.ExtraValues;
            }
            var reread = new List<DisplayInfo>();
            foreach (var d in list) if (IsExpanded(d)) reread.Add(d);
            shown = list ?? new List<DisplayInfo>();
            expanded.RemoveWhere(k => !shown.Exists(x => string.Equals(x.Key, k, StringComparison.OrdinalIgnoreCase)));
            if (drag != null) drag = shown.Find(x => x.Key == drag.Key);
            if (focus != null) focus = shown.Find(x => x.Key == focus.Key);
            if (xdrag != null) { var nd = shown.Find(x => x.Key == xdrag.D.Key); if (nd == null) xdrag = null; else xdrag.D = nd; }
            hoverSlider = null;
            hoverPill = null;
            xhover = null;
            Loading = false;
            Measure();
            sc.Fit();
            Invalidate();
            foreach (var d in reread) ExtrasOpened?.Invoke(d);
        }

        public void SetExtrasCaps(string key, DisplayExtrasCaps caps)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null || d.Internal) return;
            d.Extras = caps;
            Measure();
            sc.Fit();
            Invalidate();
        }

        // the values read when the drawer opened. A slider he's moving keeps his value.
        public void SetExtraValues(string key, DisplayExtrasValues v)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null || v == null) return;
            var old = d.ExtraValues;
            if (old != null)
            {
                if (Busy(d, DdcCapabilities.VcpContrast)) { v.Contrast = old.Contrast; if (v.ContrastMax == 0) v.ContrastMax = old.ContrastMax; }
                if (Busy(d, DdcCapabilities.VcpSharpness)) { v.Sharpness = old.Sharpness; if (v.SharpnessMax == 0) v.SharpnessMax = old.SharpnessMax; }
            }
            d.ExtraValues = v;
            Invalidate();
        }

        bool Busy(DisplayInfo d, byte code) => (xdrag != null && xdrag.D.Key == d.Key && xdrag.Code == code) || XCo(d.Key, code).HasPending;

        public void ToggleExtras(DisplayInfo d)
        {
            if (d == null || !d.HasExtras || Compact) return;
            if (!expanded.Remove(d.Key))
            {
                expanded.Add(d.Key);
                if (d.ExtraValues == null) ExtrasOpened?.Invoke(d);
            }
            Measure();
            sc.Fit();
            Invalidate();
        }

        Coalescer XCo(string key, byte code)
        {
            var k = Tuple.Create(key, code);
            if (!xco.TryGetValue(k, out var c)) xco[k] = c = new Coalescer { IntervalMs = ExtrasDragMs };
            return c;
        }

        void SetExtra(DisplayInfo d, byte code, int pct)
        {
            var v = d.ExtraValues;
            if (v == null) return;
            pct = DisplayMath.Clamp(pct);
            uint max = code == DdcCapabilities.VcpContrast ? v.ContrastMax : v.SharpnessMax;
            int cur = code == DdcCapabilities.VcpContrast ? v.Contrast : v.Sharpness;
            if (max == 0 || cur < 0 || cur == pct) return;
            if (code == DdcCapabilities.VcpContrast) v.Contrast = pct; else v.Sharpness = pct;
            Invalidate();
            var sent = XCo(d.Key, code).Push(pct, Now);
            if (sent != null) VcpChanged?.Invoke(d, code, DisplayExtrasValues.ToRaw(sent.Value, max));
            if (!tick.Enabled) tick.Start();
        }

        void SendExtra(string key, byte code, int pct)
        {
            var d = shown.Find(x => x.Key == key);
            var v = d?.ExtraValues;
            if (v == null) return;
            uint max = code == DdcCapabilities.VcpContrast ? v.ContrastMax : v.SharpnessMax;
            if (max > 0) VcpChanged?.Invoke(d, code, DisplayExtrasValues.ToRaw(pct, max));
        }

        void PickPreset(DisplayInfo d, int code)
        {
            if (d.ExtraValues == null) return;
            d.ExtraValues.ColorPreset = code;
            Invalidate();
            VcpChanged?.Invoke(d, DdcCapabilities.VcpColorPreset, (uint)code);
        }

        public void SetInputs(string key, List<InputOption> inputs, int current)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null) return;
            d.Inputs = inputs ?? new List<InputOption>();
            d.CurrentInput = current;
            Invalidate();
        }

        public void SetRate(string key, int hz)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null) return;
            d.Hz = hz;
            Invalidate();
        }

        // Programmatic brightness update (Dim now / Night schedule / Sync): updates UI without firing Changed
        public void ApplyBrightnessDisplay(string key, int pct)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null || drag == d) return;
            d.State = BrightState.Ok;
            d.Why = null;
            d.Brightness = DisplayMath.Clamp(pct);
            Co(d).Reset();
            Invalidate();
        }

        // read back from the monitor: show it, unless he's moving that slider right now
        public void SetBrightness(string key, int pct, string why)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null) return;
            if (pct < 0) { d.State = BrightState.Unavailable; d.Why = why; }
            else
            {
                d.State = BrightState.Ok;
                if (drag != d && !(Co(d).HasPending)) { d.Brightness = pct; Co(d).Reset(); }
            }
            Invalidate();
        }

        public void MarkFailed(string key)
        {
            var d = shown.Find(x => x.Key == key);
            if (d == null || d == drag) return;
            d.State = BrightState.Unavailable;
            d.Why = d.Internal ? "WMI" : "DDC/CI";
            Invalidate();
        }

        Coalescer Co(DisplayInfo d)
        {
            if (!co.TryGetValue(d.Key, out var c)) co[d.Key] = c = new Coalescer();
            return c;
        }

        long Now => clock.ElapsedMilliseconds;

        void SetPct(DisplayInfo d, int pct)
        {
            pct = DisplayMath.Clamp(pct);
            if (d.Brightness == pct) return;
            d.Brightness = pct;
            Invalidate();
            PreviewChanged?.Invoke(d, pct);
            var v = Co(d).Push(pct, Now);
            if (v != null) Changed?.Invoke(d, v.Value);
            if (!tick.Enabled) tick.Start();
        }

        // while moving: the trailing value once the interval allows; after: the final value at once
        void Pump(bool final)
        {
            bool any = false;
            foreach (var d in shown)
            {
                var c = Co(d);
                if (!c.HasPending) continue;
                bool fin = final || (d != drag && !wheelPending);
                var v = fin ? c.Flush(Now) : c.Tick(Now);
                if (v != null) Changed?.Invoke(d, v.Value);
                if (c.HasPending) any = true;
            }
            foreach (var kv in xco)
            {
                var c = kv.Value;
                if (!c.HasPending) continue;
                bool dragging = xdrag != null && xdrag.D.Key == kv.Key.Item1 && xdrag.Code == kv.Key.Item2;
                bool fin = final || (!dragging && !wheelPending);
                var v = fin ? c.Flush(Now) : c.Tick(Now);
                if (v != null) SendExtra(kv.Key.Item1, kv.Key.Item2, v.Value);
                if (c.HasPending) any = true;
            }
            if (wheelPending && Now - lastWheelMs > 120) wheelPending = false;
            if (!any && drag == null && xdrag == null && !wheelPending) tick.Stop();
        }

        // ------------------------------------------------------------ drawing
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            sliders.Clear();
            pills.Clear();
            xsliders.Clear();
            int w = ListW;
            if (shown.Count == 0)
            {
                TextRenderer.DrawText(g, Loading ? "Looking for displays…" : Compact ? "No displays found." : "No displays found. Press Refresh after plugging one in.", fEmpty,
                    new Rectangle(0, S(8), w, S(30)), Theme.Sub, Ux.L);
                contentH = 0;
                return;
            }
            int y = -sc.Value;
            foreach (var d in shown)
            {
                var r = new Rectangle(0, y, w, CardHeight(d));
                if (r.Bottom >= 0 && r.Y <= Height) DrawCard(g, d, r);
                else sliders.Add(Tuple.Create(SliderHit(r), d));
                y += r.Height + GapPx;
            }
            contentH = y + sc.Value;
            sc.DrawBar(g);
        }

        Rectangle Track(Rectangle card)
        {
            if (Compact) return new Rectangle(card.X + S(22), card.Y + S(44), Math.Max(S(40), card.Width - S(22) - S(66)), S(4));
            int x0 = card.X + S(18) + S(34);
            int right = card.Right - S(18) - S(56);
            return new Rectangle(x0 + S(8), card.Y + S(140) - S(2), Math.Max(S(40), right - x0 - S(16)), S(4));
        }

        Rectangle SliderHit(Rectangle card)
        {
            var t = Track(card);
            return new Rectangle(t.X - S(10), t.Y - S(12), t.Width + S(20), t.Height + S(24));
        }

        int TextW(Graphics g, string t, Font f) => TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;

        void DrawCard(Graphics g, DisplayInfo d, Rectangle r)
        {
            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            Theme.Fill(g, rf, CardBg, S(12));
            Theme.Stroke(g, rf, Focused && focus == d ? Theme.FocusEdge : CardEdge, S(12), Math.Max(1, s));
            if (Compact) { DrawRow(g, d, r); return; }
            int x0 = r.X + S(18), top = r.Y;

            // icon tile: laptop for the built-in panel, monitor otherwise
            var ir = new Rectangle(x0, top + S(16), S(44), S(44));
            Theme.Fill(g, ir, Theme.Field, S(11));
            TextRenderer.DrawText(g, d.Internal ? "" : "", fIcon, ir, d.Primary ? Theme.AccentText : Theme.Sub, Ux.C);

            // optional external input dropdown on the top-right (hidden on internal panels or unsupported monitors)
            int inputRightReserve = 0;
            int pillsRight = r.Right - S(18);
            if (d.HasExtras)
            {
                // "More display controls": a small chevron button, right beside the input pill
                var mr = new Rectangle(pillsRight - S(28), top + S(16), S(28), S(28));
                string mid = d.Key + "#more";
                bool open = IsExpanded(d);
                Theme.Fill(g, mr, hoverPill == mid ? Theme.BtnHover : Theme.Btn, S(7));
                Theme.Stroke(g, new RectangleF(mr.X + 0.5f, mr.Y + 0.5f, mr.Width - 1, mr.Height - 1), Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.BtnEdge, S(7), Math.Max(1, s));
                float cy = mr.Y + mr.Height / 2f;
                if (open) DrawChevronUp(g, mr.X + mr.Width / 2f, cy, S(3.5f), Theme.Text);
                else DrawChevron(g, mr.X + mr.Width / 2f, cy, S(3.5f), Theme.Sub);
                pills.Add(Tuple.Create(mr, mid, d));
                pillsRight = mr.X - S(6);
                inputRightReserve = r.Right - S(18) - pillsRight + S(6);
            }
            if (!d.Internal && d.Inputs != null && d.Inputs.Count > 1)
            {
                var curOpt = d.Inputs.Find(o => o.Code == d.CurrentInput);
                string inText = curOpt != null ? curOpt.Name : "Input";
                int iw = Math.Min(S(155), TextW(g, inText, fDrop) + S(32));
                var inpR = new Rectangle(pillsRight - iw, top + S(16), iw, S(28));
                string pid = d.Key + "#input";
                bool hov = hoverPill == pid;
                Theme.Fill(g, inpR, hov ? Theme.BtnHover : Theme.Btn, S(7));
                if (Theme.Hairline != Color.Empty) Theme.Stroke(g, new RectangleF(inpR.X + 0.5f, inpR.Y + 0.5f, inpR.Width - 1, inpR.Height - 1), Theme.Hairline, S(7), Math.Max(1, s));
                else Theme.Stroke(g, new RectangleF(inpR.X + 0.5f, inpR.Y + 0.5f, inpR.Width - 1, inpR.Height - 1), Theme.BtnEdge, S(7), Math.Max(1, s));
                TextRenderer.DrawText(g, inText, fDrop, new Rectangle(inpR.X + S(10), inpR.Y, inpR.Width - S(24), inpR.Height), Theme.Text, Ux.L);
                DrawChevron(g, inpR.Right - S(15), inpR.Y + inpR.Height / 2f, S(3.5f), Theme.Sub);
                pills.Add(Tuple.Create(inpR, pid, d));
                inputRightReserve = r.Right - S(18) - inpR.X + S(12);
            }

            // name + Primary pill, then what kind of display it is
            int nx = ir.Right + S(16);
            int pillW = d.Primary ? TextW(g, "Primary", fPill) + S(22) : 0;
            int maxName = Math.Max(S(60), r.Right - S(18) - inputRightReserve - nx - (pillW > 0 ? pillW + S(12) : 0));
            int nw = Math.Min(maxName, TextW(g, d.Name, fName) + S(2));
            TextRenderer.DrawText(g, d.Name, fName, new Rectangle(nx, top + S(14), nw, S(26)), Theme.Text, Ux.L | TextFormatFlags.EndEllipsis);
            if (d.Primary)
            {
                var pill = new Rectangle(nx + nw + S(12), top + S(16), pillW, S(22));
                Theme.Fill(g, pill, Color.FromArgb(34, Theme.Accent), pill.Height / 2f);
                TextRenderer.DrawText(g, "Primary", fPill, pill, Theme.Text, Ux.C);
            }
            string kind = (d.Internal ? "Built-in" : "External") + (d.Connection != null && d.Connection != "Built-in" ? "  ·  " + d.Connection : "");
            TextRenderer.DrawText(g, kind, fSub, new Rectangle(nx, top + S(40), Math.Max(S(40), r.Right - S(18) - inputRightReserve - nx), S(20)), Theme.Sub, Ux.L);

            // the three numbers
            int cx = x0, cw = Math.Max(S(120), Math.Min(S(170), (r.Width - S(36)) / 3));
            void Stat(string label, string value)
            {
                TextRenderer.DrawText(g, label, fLabel, new Rectangle(cx, top + S(74), cw, S(18)), Theme.Dim, Ux.L);
                TextRenderer.DrawText(g, value, fValue, new Rectangle(cx, top + S(92), cw, S(24)), Theme.Text, Ux.L);
                cx += cw;
            }
            Stat("Resolution", DisplayMath.Resolution(d));
            Stat("Scale", DisplayMath.ScaleText(d));
            if (d.RefreshRates != null && d.RefreshRates.Count > 1)
            {
                TextRenderer.DrawText(g, "Refresh rate", fLabel, new Rectangle(cx, top + S(74), cw, S(18)), Theme.Dim, Ux.L);
                string rt = DisplayMath.Rate(d);
                int rw = Math.Min(cw - S(4), TextW(g, rt, fDrop) + S(28));
                var rr = new Rectangle(cx, top + S(91), rw, S(26));
                string pid = d.Key + "#rate";
                bool hov = hoverPill == pid;
                Theme.Fill(g, rr, hov ? Theme.BtnHover : Theme.Btn, S(7));
                Theme.Stroke(g, new RectangleF(rr.X + 0.5f, rr.Y + 0.5f, rr.Width - 1, rr.Height - 1), Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.BtnEdge, S(7), Math.Max(1, s));
                TextRenderer.DrawText(g, rt, fDrop, new Rectangle(rr.X + S(9), rr.Y, rr.Width - S(22), rr.Height), Theme.Text, Ux.L);
                DrawChevron(g, rr.Right - S(13), rr.Y + rr.Height / 2f, S(3.2f), Theme.Sub);
                pills.Add(Tuple.Create(rr, pid, d));
            }
            else
            {
                Stat("Refresh rate", DisplayMath.Rate(d));
            }

            // brightness
            var sunR = new Rectangle(x0, top + S(140) - S(14), S(28), S(28));
            var t = Track(r);
            if (d.State == BrightState.Ok)
            {
                TextRenderer.DrawText(g, "", fSun, sunR, Theme.Sub, Ux.C);
                Theme.Fill(g, t, Theme.Track, t.Height / 2f);
                int pct = Math.Max(0, d.Brightness);
                float fx = t.X + t.Width * pct / 100f;
                Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(t.Height, fx - t.X), t.Height), Theme.Accent, t.Height / 2f);
                bool hot = drag == d || hoverSlider == d;
                var c = new PointF(fx, t.Y + t.Height / 2f);
                Theme.Disc(g, c, S(9), Theme.Knob);
                if (Theme.Hairline != Color.Empty) using (var kp = new Pen(Theme.Hairline, Math.Max(1, s))) g.DrawEllipse(kp, c.X - S(9), c.Y - S(9), S(18), S(18));
                Theme.Disc(g, c, hot ? S(6) : S(5), Theme.Accent);
                TextRenderer.DrawText(g, pct + "%", fPct, new Rectangle(r.Right - S(18) - S(52), t.Y - S(10), S(52), S(24)), Theme.Text, Ux.R);
                sliders.Add(Tuple.Create(SliderHit(r), d));
            }
            else
            {
                TextRenderer.DrawText(g, "", fSun, sunR, Theme.Dim, Ux.C);
                string why = d.Why ?? (d.Internal ? "WMI" : "DDC/CI");
                string msg = d.State == BrightState.Reading ? "Reading brightness…"
                    : "Brightness unavailable (" + why + ")" + (why == "DDC/CI" ? "  ·  turn on DDC/CI in the monitor's menu" : "");
                TextRenderer.DrawText(g, msg, fSub, new Rectangle(t.X - S(8), t.Y - S(10), r.Right - S(18) - t.X, S(24)), Theme.Dim, Ux.L);
            }

            if (IsExpanded(d)) DrawDrawer(g, d, r);
        }

        // Contrast and Sharpness sliders and the Color preset dropdown, under the brightness slider
        void DrawDrawer(Graphics g, DisplayInfo d, Rectangle r)
        {
            int x0 = r.X + S(18), right = r.Right - S(18);
            int top = r.Y + CardPx;
            using (var p = new Pen(CardEdge.IsEmpty ? Theme.Track : CardEdge, Math.Max(1, s)))
                g.DrawLine(p, x0, top, right, top);
            var v = d.ExtraValues;
            int y = top + S(6);
            int labelW = S(110);
            int ctrlX = x0 + labelW;

            void Row(string label, Action<Rectangle> body)
            {
                var row = new Rectangle(x0, y, right - x0, S(DrawerRowH));
                TextRenderer.DrawText(g, label, fLabel, new Rectangle(x0, row.Y, labelW - S(8), row.Height), Theme.Sub, Ux.L);
                body(new Rectangle(ctrlX, row.Y, right - ctrlX, row.Height));
                y += row.Height;
            }
            void Note(Rectangle c, string text) => TextRenderer.DrawText(g, text, fSub, c, Theme.Dim, Ux.L);

            void Slider(Rectangle c, byte code, int pct)
            {
                if (v == null) { Note(c, "Reading…"); return; }
                if (pct < 0) { Note(c, "Not available"); return; }
                var t = new Rectangle(c.X + S(8), c.Y + c.Height / 2 - S(2), Math.Max(S(40), c.Width - S(8) - S(64)), S(4));
                Theme.Fill(g, t, Theme.Track, t.Height / 2f);
                float fx = t.X + t.Width * pct / 100f;
                Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(t.Height, fx - t.X), t.Height), Theme.Accent, t.Height / 2f);
                bool hot = (xdrag != null && xdrag.D == d && xdrag.Code == code) || (xhover != null && xhover.D == d && xhover.Code == code);
                var kc = new PointF(fx, t.Y + t.Height / 2f);
                Theme.Disc(g, kc, S(9), Theme.Knob);
                if (Theme.Hairline != Color.Empty) using (var kp = new Pen(Theme.Hairline, Math.Max(1, s))) g.DrawEllipse(kp, kc.X - S(9), kc.Y - S(9), S(18), S(18));
                Theme.Disc(g, kc, hot ? S(6) : S(5), Theme.Accent);
                TextRenderer.DrawText(g, pct + "%", fPct, new Rectangle(c.Right - S(52), t.Y - S(10), S(52), S(24)), Theme.Text, Ux.R);
                xsliders.Add(new XSlider { Hit = new Rectangle(t.X - S(10), t.Y - S(12), t.Width + S(20), t.Height + S(24)), Track = t, D = d, Code = code });
            }

            if (d.Extras.Contrast) Row("Contrast", c => Slider(c, DdcCapabilities.VcpContrast, v?.Contrast ?? -1));
            if (d.Extras.Sharpness) Row("Sharpness", c => Slider(c, DdcCapabilities.VcpSharpness, v?.Sharpness ?? -1));
            if (d.Extras.HasPresets) Row("Color preset", c =>
            {
                if (v == null) { Note(c, "Reading…"); return; }
                if (v.ColorPreset < 0) { Note(c, "Not available"); return; }
                var cur = DdcCapabilities.PresetOptions(d.Extras.ColorPresets, v.ColorPreset).Find(o => o.Code == v.ColorPreset);
                string text = cur?.Name ?? "Custom";
                int pw = Math.Min(c.Width, Math.Max(S(96), TextW(g, text, fDrop) + S(32)));
                var pr = new Rectangle(c.X, c.Y + (c.Height - S(26)) / 2, pw, S(26));
                string pid = d.Key + "#preset";
                Theme.Fill(g, pr, hoverPill == pid ? Theme.BtnHover : Theme.Btn, S(7));
                Theme.Stroke(g, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1, pr.Height - 1), Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.BtnEdge, S(7), Math.Max(1, s));
                TextRenderer.DrawText(g, text, fDrop, new Rectangle(pr.X + S(9), pr.Y, pr.Width - S(22), pr.Height), Theme.Text, Ux.L);
                DrawChevron(g, pr.Right - S(13), pr.Y + pr.Height / 2f, S(3.2f), Theme.Sub);
                pills.Add(Tuple.Create(pr, pid, d));
            });
        }

        // the tray flyout's row: name (and an external screen's connection tag), then the slider and its percentage (or why there's none)
        void DrawRow(Graphics g, DisplayInfo d, Rectangle r)
        {
            int x0 = r.X + S(16);
            int nameRight = r.Right - S(16);
            string tag = DisplayMath.TrayTag(d, shown);
            if (tag != null)
            {
                int tw = TextW(g, tag, fPill) + S(16);
                var tr = new Rectangle(nameRight - tw, r.Y + S(9), tw, S(20));
                Theme.Fill(g, tr, Theme.Pill, S(6));
                if (Theme.Hairline != Color.Empty) Theme.Stroke(g, new RectangleF(tr.X + 0.5f, tr.Y + 0.5f, tr.Width - 1, tr.Height - 1), Theme.Hairline, S(6), Math.Max(1, s));
                TextRenderer.DrawText(g, tag, fPill, tr, Theme.Sub, Ux.C);
                nameRight = tr.X - S(8);   // a long name ends in "…" before the tag
            }
            TextRenderer.DrawText(g, d.Name, fRow, new Rectangle(x0, r.Y + S(8), nameRight - x0, S(22)), Theme.Text, Ux.L);
            var t = Track(r);
            if (d.State == BrightState.Ok)
            {
                Theme.Fill(g, t, Theme.Track, t.Height / 2f);
                int pct = Math.Max(0, d.Brightness);
                float fx = t.X + t.Width * pct / 100f;
                Theme.Fill(g, new RectangleF(t.X, t.Y, Math.Max(t.Height, fx - t.X), t.Height), Theme.Accent, t.Height / 2f);
                bool hot = drag == d || hoverSlider == d;
                var c = new PointF(fx, t.Y + t.Height / 2f);
                Theme.Disc(g, c, S(9), Theme.Knob);
                if (Theme.Hairline != Color.Empty) using (var kp = new Pen(Theme.Hairline, Math.Max(1, s))) g.DrawEllipse(kp, c.X - S(9), c.Y - S(9), S(18), S(18));
                Theme.Disc(g, c, hot ? S(6) : S(5), Theme.Accent);
                TextRenderer.DrawText(g, pct + "%", fPct, new Rectangle(r.Right - S(16) - S(44), t.Y - S(10), S(44), S(24)), Theme.Text, Ux.R);
                sliders.Add(Tuple.Create(SliderHit(r), d));
            }
            else
            {
                string why = d.Why ?? (d.Internal ? "WMI" : "DDC/CI");
                string msg = d.State == BrightState.Reading ? "Reading brightness…"
                    : why == "DDC/CI" ? "Brightness unavailable (turn on DDC/CI)" : "Brightness unavailable (" + why + ")";
                TextRenderer.DrawText(g, msg, fSub, new Rectangle(x0, t.Y - S(10), r.Right - S(16) - x0, S(24)), Theme.Dim, Ux.L);
            }
        }

        // ------------------------------------------------------------ mouse and keys
        void DrawChevron(Graphics g, float cx, float cy, float r, Color c)
        {
            using (var p = new Pen(c, Math.Max(1.3f, s * 1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(cx - r, cy - r * 0.4f), new PointF(cx, cy + r * 0.5f), new PointF(cx + r, cy - r * 0.4f) });
        }

        void DrawChevronUp(Graphics g, float cx, float cy, float r, Color c)
        {
            using (var p = new Pen(c, Math.Max(1.3f, s * 1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(cx - r, cy + r * 0.4f), new PointF(cx, cy - r * 0.5f), new PointF(cx + r, cy + r * 0.4f) });
        }

        void OpenPresetMenu(DisplayInfo d, Rectangle anchor, string trigger)
        {
            if (d.ExtraValues == null || d.Extras == null) return;
            var entries = new List<PopupItem>();
            foreach (var opt in DdcCapabilities.PresetOptions(d.Extras.ColorPresets, d.ExtraValues.ColorPreset))
            {
                var cur = opt;
                entries.Add(new PopupItem { Text = cur.Name, Selected = cur.Code == d.ExtraValues.ColorPreset, Click = () => PickPreset(d, cur.Code) });
            }
            var m = new PopupMenu(s, entries, maxVisibleRows: 8, minWidthPx: Math.Max(anchor.Width, S(120)));
            m.FormClosed += (o, e) => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => m.Dispose())); } catch { } };
            m.OpenAt(this, anchor, trigger);
        }

        XSlider XSliderAt(Point p)
        {
            foreach (var h in xsliders) if (h.Hit.Contains(p)) return h;
            return null;
        }

        static int XPct(XSlider x, int px) => DisplayMath.Clamp((int)Math.Round((px - x.Track.X) * 100.0 / Math.Max(1, x.Track.Width)));

        void ShowTip(string pid, Rectangle at)
        {
            if (pid == tipFor) return;
            tipFor = pid;
            try
            {
                if (pid != null && pid.EndsWith("#more", StringComparison.Ordinal))
                    tip.Show(IsExpandedKey(pid) ? "Fewer display controls" : "More display controls", this, at.X, at.Bottom + S(4), 2500);
                else tip.Hide(this);
            }
            catch { }
        }

        bool IsExpandedKey(string pid) => expanded.Contains(pid.Substring(0, pid.Length - "#more".Length));

        Tuple<Rectangle, string, DisplayInfo> PillAt(Point p)
        {
            foreach (var h in pills) if (h.Item1.Contains(p)) return h;
            return null;
        }

        void OpenRateMenu(DisplayInfo d, Rectangle anchor, string trigger)
        {
            var entries = new List<PopupItem>();
            foreach (int hz in d.RefreshRates)
            {
                int r = hz;
                entries.Add(new PopupItem { Text = r + " Hz", Selected = r == d.Hz, Click = () => RateSelected?.Invoke(d, r) });
            }
            var m = new PopupMenu(s, entries, maxVisibleRows: 8, minWidthPx: Math.Max(anchor.Width, S(104)));
            m.FormClosed += (o, e) => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => m.Dispose())); } catch { } };
            m.OpenAt(this, anchor, trigger);
        }

        void OpenInputMenu(DisplayInfo d, Rectangle anchor, string trigger)
        {
            var entries = new List<PopupItem>();
            foreach (var opt in d.Inputs)
            {
                var cur = opt;
                entries.Add(new PopupItem { Text = cur.Name, Selected = cur.Code == d.CurrentInput, Click = () => InputSelected?.Invoke(d, cur.Code) });
            }
            var m = new PopupMenu(s, entries, maxVisibleRows: 8, minWidthPx: Math.Max(anchor.Width, S(132)));
            m.FormClosed += (o, e) => { try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => m.Dispose())); } catch { } };
            m.OpenAt(this, anchor, trigger);
        }

        DisplayInfo SliderAt(Point p)
        {
            foreach (var h in sliders) if (h.Item1.Contains(p) && h.Item2.State == BrightState.Ok) return h.Item2;
            return null;
        }

        int PctAt(DisplayInfo d, int x)
        {
            var t = Track(CardRect(d));
            return DisplayMath.Clamp((int)Math.Round((x - t.X) * 100.0 / Math.Max(1, t.Width)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (sc.MouseDown(e)) return;
            if (e.Button != MouseButtons.Left) return;
            var pill = PillAt(e.Location);
            if (pill != null)
            {
                if (PopupMenu.ShouldSwallowTrigger(this, pill.Item2)) return;
                if (pill.Item2.EndsWith("#rate", StringComparison.Ordinal)) OpenRateMenu(pill.Item3, pill.Item1, pill.Item2);
                else if (pill.Item2.EndsWith("#input", StringComparison.Ordinal)) OpenInputMenu(pill.Item3, pill.Item1, pill.Item2);
                else if (pill.Item2.EndsWith("#preset", StringComparison.Ordinal)) OpenPresetMenu(pill.Item3, pill.Item1, pill.Item2);
                else if (pill.Item2.EndsWith("#more", StringComparison.Ordinal)) { tipFor = null; ShowTip(null, Rectangle.Empty); ToggleExtras(pill.Item3); }
                return;
            }
            var x = XSliderAt(e.Location);
            if (x != null)
            {
                xdrag = x;
                Capture = true;
                SetExtra(x.D, x.Code, XPct(x, e.X));
                Invalidate();
                return;
            }
            var d = SliderAt(e.Location);
            if (d == null) { EmptyMouseDown?.Invoke(e); return; }
            drag = focus = d;
            Capture = true;
            SetPct(d, PctAt(d, e.X));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sc.MouseMove(e)) return;
            if (drag != null) { SetPct(drag, PctAt(drag, e.X)); return; }
            if (xdrag != null) { SetExtra(xdrag.D, xdrag.Code, XPct(xdrag, e.X)); return; }
            var ph = PillAt(e.Location);
            var p = ph?.Item2;
            var h = p == null ? SliderAt(e.Location) : null;
            var xh = p == null && h == null ? XSliderAt(e.Location) : null;
            bool xChanged = (xh?.D) != (xhover?.D) || (xh?.Code ?? 0) != (xhover?.Code ?? 0);
            if (p != hoverPill || h != hoverSlider || xChanged)
            {
                hoverPill = p;
                hoverSlider = h;
                xhover = xh;
                Cursor = (p != null || h != null || xh != null) ? Cursors.Hand : Cursors.Default;
                ShowTip(p, ph?.Item1 ?? Rectangle.Empty);
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (sc.MouseUp(e)) return;
            if (xdrag != null)
            {
                SetExtra(xdrag.D, xdrag.Code, XPct(xdrag, e.X));
                xdrag = null;
                Capture = false;
                Pump(true);   // the exact final value, always
                Invalidate();
                return;
            }
            if (drag == null) return;
            SetPct(drag, PctAt(drag, e.X));
            drag = null;
            Capture = false;
            Pump(true);   // the final value, always
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            sc.CaptureLost();
            if (drag != null && !Capture) { drag = null; Pump(true); Invalidate(); }
            if (xdrag != null && !Capture) { xdrag = null; Pump(true); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            sc.Leave();
            ShowTip(null, Rectangle.Empty);
            if ((hoverSlider != null || hoverPill != null || xhover != null) && drag == null && xdrag == null)
            {
                hoverSlider = null;
                hoverPill = null;
                xhover = null;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var d = SliderAt(e.Location);
            if (d != null)
            {
                // over a slider: the wheel changes brightness, 5% a notch (touchpads: finer)
                focus = d;
                wheelPending = true;
                lastWheelMs = (int)Now;
                int step = (int)Math.Round(e.Delta / 120.0 * 5);
                if (step == 0) step = Math.Sign(e.Delta);
                SetPct(d, Math.Max(0, d.Brightness) + step);
                return;
            }
            var x = XSliderAt(e.Location);
            if (x != null && x.D.ExtraValues != null)
            {
                wheelPending = true;
                lastWheelMs = (int)Now;
                int step = (int)Math.Round(e.Delta / 120.0 * 5);
                if (step == 0) step = Math.Sign(e.Delta);
                int cur = x.Code == DdcCapabilities.VcpContrast ? x.D.ExtraValues.Contrast : x.D.ExtraValues.Sharpness;
                SetExtra(x.D, x.Code, Math.Max(0, cur) + step);
                return;
            }
            sc.Wheel(e.Delta, S(60));
        }

        protected override bool IsInputKey(Keys k) =>
            k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var ok = shown.FindAll(x => x.State == BrightState.Ok);
            if (ok.Count == 0) return;
            if (focus == null || !ok.Contains(focus)) focus = ok[0];
            int i = ok.IndexOf(focus);
            int v = Math.Max(0, focus.Brightness);
            switch (e.KeyCode)
            {
                case Keys.Left: SetPct(focus, v - 1); break;
                case Keys.Right: SetPct(focus, v + 1); break;
                case Keys.PageDown: SetPct(focus, v - 10); break;
                case Keys.PageUp: SetPct(focus, v + 10); break;
                case Keys.Home: SetPct(focus, 0); break;
                case Keys.End: SetPct(focus, 100); break;
                case Keys.Up: focus = ok[Math.Max(0, i - 1)]; Invalidate(); break;
                case Keys.Down: focus = ok[Math.Min(ok.Count - 1, i + 1)]; Invalidate(); break;
                default: return;
            }
            e.Handled = true;
            if (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down) { wheelPending = true; lastWheelMs = (int)Now; }
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Pump(true); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); sc.Fit(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tick.Dispose(); sc.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }

        // for the tests
        public void DragForTest(DisplayInfo d, int pct, bool up) { drag = d; SetPct(d, pct); if (up) { drag = null; Pump(true); } }
        public void DragExtraForTest(DisplayInfo d, byte code, int pct, bool up)
        {
            xdrag = new XSlider { D = d, Code = code };
            SetExtra(d, code, pct);
            if (up) { xdrag = null; Pump(true); }
        }
        public void PumpForTest() => Pump(false);
        public void PickPresetForTest(DisplayInfo d, int code) => PickPreset(d, code);
    }
}

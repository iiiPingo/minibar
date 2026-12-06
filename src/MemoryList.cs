using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Minibar
{
    enum CloseStep { None, Closing, StillRunning, Forcing, Failed }

    // Memory page: elevated summary card + process rows with spring-smoothed RAM proportion bars and tactile press feedback.
    class MemoryList : MbControl
    {
        MemSnapshot snap;
        List<MemApp> shown = new List<MemApp>(), latest = new List<MemApp>();
        readonly Dictionary<string, CloseStep> steps = new Dictionary<string, CloseStep>();
        readonly Dictionary<string, SpringFloat> rowBars = new Dictionary<string, SpringFloat>();
        readonly SpringFloat totalBar = new SpringFloat(22f, 0.002f);
        readonly List<Tuple<Rectangle, string, MemApp>> hits = new List<Tuple<Rectangle, string, MemApp>>();
        readonly Font fLabel, fBig, fPct, fH2, fName, fSub, fSize, fBtn, fEmpty, fLetter;
        readonly SmoothScroller sc;
        int contentH;
        string hover, hoverRow, downId;
        bool mouseIn;

        public event Action<MemApp> CloseClicked, ForceClicked;
        public event Action CleanClicked;
        public bool Cleaning;
        public string CleanNote;
        public bool CleanGood;
        static readonly MemApp CleanKey = new MemApp { Key = "#clean" };

        const int CardH = 126, RowH = 62;

        public MemoryList(float scale) : base(scale)
        {
            sc = new SmoothScroller(this, () => contentH - Height);
            sc.S = v => S(v);
            fLabel = Theme.Ui(9f);
            fBig = Theme.UiTitle(15f);
            fPct = Theme.UiSemi(11f);
            fH2 = Theme.UiSemi(10.5f);
            fName = Theme.UiSemi(10.5f);
            fSub = Theme.Ui(8.5f);
            fSize = Theme.UiSemi(10f);
            fBtn = Theme.UiSemi(9.25f);
            fEmpty = Theme.Ui(10f);
            fLetter = Theme.UiTitle(11f);
        }

        public MemSnapshot Snapshot => snap;
        public IReadOnlyList<MemApp> Rows => shown;
        public bool Holding => mouseIn;

        public void SetSnapshot(MemSnapshot s)
        {
            if (s == null) return;
            snap = s;
            latest = s.Top;
            shown = MemMath.Merge(shown, latest, mouseIn);
            var keys = new HashSet<string>();
            foreach (var a in shown) if (!a.Gone) keys.Add(a.Key);
            foreach (var k in new List<string>(steps.Keys)) if (!keys.Contains(k) && steps[k] != CloseStep.Closing && steps[k] != CloseStep.Forcing) steps.Remove(k);
            sc.Fit();
            Invalidate();
        }

        public CloseStep StepOf(MemApp a) => a != null && steps.TryGetValue(a.Key, out var st) ? st : CloseStep.None;
        public void SetStep(MemApp a, CloseStep st) { if (st == CloseStep.None) steps.Remove(a.Key); else steps[a.Key] = st; Invalidate(); }

        void Release()
        {
            if (!mouseIn) return;
            mouseIn = false;
            shown = latest;
            sc.Fit();
            Invalidate();
        }

        int TextW(Graphics g, string t, Font f) => TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            hits.Clear();
            int w = Width - S(12);
            if (snap == null)
            {
                TextRenderer.DrawText(g, "Reading memory…", fEmpty, new Rectangle(0, S(8), w, S(30)), Theme.Sub, Ux.L);
                contentH = 0;
                return;
            }
            int y = S(2) - sc.Value;
            DrawCard(g, new Rectangle(0, y, w, S(CardH)));
            y += S(CardH) + S(22);
            TextRenderer.DrawText(g, "Using the most RAM", fH2, new Rectangle(0, y, w, S(24)), Theme.Text, Ux.L);
            y += S(32);
            if (shown.Count == 0)
            {
                TextRenderer.DrawText(g, "No apps to show.", fEmpty, new Rectangle(0, y, w, S(30)), Theme.Sub, Ux.L);
                y += S(30);
            }
            else
            {
                long maxRowBytes = 0;
                foreach (var a in shown) if (!a.Gone && a.Bytes > maxRowBytes) maxRowBytes = a.Bytes;

                var tile = new Rectangle(0, y, w, shown.Count * S(RowH));
                var tf = new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f);
                Surface.DrawCard(g, tf, S(12), s);
                for (int i = 0; i < shown.Count; i++)
                {
                    var r = new Rectangle(0, y + i * S(RowH), w, S(RowH));
                    if (i > 0) g.FillRectangle(Surface.Brush(Theme.Divider), r.X + S(16), r.Y, r.Width - S(32), Math.Max(1, S(1)));
                    if (r.Bottom >= 0 && r.Y <= Height) DrawRow(g, shown[i], r, maxRowBytes);
                }
                y += tile.Height;
            }
            contentH = y + S(8) + sc.Value;
            sc.DrawBar(g);
        }

        void DrawCard(Graphics g, Rectangle r)
        {
            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
            Surface.DrawCard(g, rf, S(12), s);
            int x0 = r.X + S(20), right = r.Right - S(20);
            int pct = MemMath.Percent(snap.Used, snap.Total);
            TextRenderer.DrawText(g, "RAM in use", fLabel, new Rectangle(x0, r.Y + S(16), S(200), S(18)), Theme.Dim, Ux.L);
            string big = snap.Total > 0 ? MemMath.Usage(snap.Used, snap.Total) : "Unknown";

            // Clean RAM button with luminous accent fill + press bounce
            string ct = Cleaning ? "Cleaning…" : "Clean RAM";
            int cw = Math.Max(S(120), TextW(g, ct, fBtn) + S(34));
            var cr = new Rectangle(right - cw, r.Y + S(22), cw, S(34));
            bool ch = !Cleaning && hover == CleanKey.Key + "#btn";
            bool cp = !Cleaning && downId == CleanKey.Key + "#btn";
            float bounce = cp ? Math.Max(1f, s) : 0f;
            var crf = new RectangleF(cr.X, cr.Y + bounce, cr.Width, cr.Height - bounce);
            if (Cleaning)
                Surface.FillRound(g, crf, Theme.BtnOff, S(7));
            else
                Surface.DrawAccentFill(g, crf, S(7), s, ch ? 1f : 0f, cp ? 1f : 0f);
            TextRenderer.DrawText(g, ct, fBtn, Rectangle.Round(crf), Cleaning ? Theme.Sub : Theme.OnAccent, Ux.C);
            if (!Cleaning) hits.Add(Tuple.Create(cr, "clean", CleanKey));

            int bw = Math.Min(TextW(g, big, fBig) + S(4), cr.X - S(16) - S(60) - x0);
            TextRenderer.DrawText(g, big, fBig, new Rectangle(x0, r.Y + S(36), bw, S(32)), Theme.Text, Ux.L | TextFormatFlags.EndEllipsis);
            if (snap.Total > 0)
            {
                string p = pct + "%";
                int pw = TextW(g, p, fPct) + S(4);
                TextRenderer.DrawText(g, p, fPct, new Rectangle(x0 + bw + S(10), r.Y + S(42), pw, S(24)), pct >= 85 ? Theme.Red : Theme.AccentText, Ux.L);
            }
            var bar = new Rectangle(x0, r.Y + S(80), right - x0, S(8));
            Surface.FillRound(g, bar, Theme.Track, bar.Height / 2f);
            float animPct = totalBar.Update(pct / 100f, this);
            if (animPct > 0.005f)
            {
                Color fillCol = pct >= 88 ? Theme.Red : Theme.Accent;
                Surface.FillRound(g, new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * animPct), bar.Height), fillCol, bar.Height / 2f);
            }
            string free = CleanNote ?? (snap.Total > 0 ? MemMath.Size(snap.Total - snap.Used) + " available" : "");
            TextRenderer.DrawText(g, free, fSub, new Rectangle(x0, r.Y + S(96), right - x0, S(18)), CleanNote != null && CleanGood ? Theme.AccentText : Theme.Sub, Ux.L | TextFormatFlags.EndEllipsis);
        }

        void DrawRow(Graphics g, MemApp a, Rectangle r, long maxRowBytes)
        {
            if (hoverRow == a.Key)
                Surface.FillRound(g, new RectangleF(r.X + S(6), r.Y + S(3), r.Width - S(12), r.Height - S(6)), Color.FromArgb(Theme.IsLight ? 160 : 95, Theme.Hover), S(8));

            int x = r.X + S(16), cy = r.Y + r.Height / 2;
            var ir = new Rectangle(x, cy - S(15), S(30), S(30));
            if (a.Icon != null) Theme.DrawIcon(g, a.Icon, ir, a.Gone ? 0.45f : 1f);
            else
            {
                Surface.FillRound(g, ir, Theme.Field, S(7.5f));
                TextRenderer.DrawText(g, a.Name.Length > 0 ? a.Name.Substring(0, 1).ToUpperInvariant() : "?", fLetter, ir, Theme.Sub, Ux.C);
            }
            var st = StepOf(a);
            int right = r.Right - S(16);
            if (!a.Gone)
            {
                string bt = st == CloseStep.Closing || st == CloseStep.Forcing ? "Closing…" : st == CloseStep.StillRunning ? "Force close" : "Close";
                bool disabled = st == CloseStep.Closing || st == CloseStep.Forcing;
                bool danger = st == CloseStep.StillRunning;
                int bw = Math.Max(S(88), TextW(g, bt, fBtn) + S(28));
                var br = new Rectangle(right - bw, cy - S(15), bw, S(30));
                bool hv = !disabled && hover == a.Key + "#btn";
                bool prs = !disabled && downId == a.Key + "#btn";
                float bounce = prs ? Math.Max(1f, s) : 0f;
                var brf = new RectangleF(br.X, br.Y + bounce, br.Width, br.Height - bounce);

                if (disabled)
                {
                    Surface.FillRound(g, brf, Theme.BtnOff, S(7));
                }
                else if (danger)
                {
                    Color dbg = hv ? Theme.Mix(Theme.Red, Color.White, 0.14f) : Theme.Red;
                    if (prs) dbg = Theme.Mix(dbg, Color.Black, 0.10f);
                    Surface.FillRound(g, brf, dbg, S(7));
                }
                else
                {
                    Surface.DrawSecondaryButton(g, brf, S(7), s, hv ? 1f : 0f, prs ? 1f : 0f);
                }

                Color fg = disabled ? Theme.Sub : danger ? Theme.InkFor(Theme.Red) : Theme.Text;
                TextRenderer.DrawText(g, bt, fBtn, Rectangle.Round(brf), fg, Ux.C);
                if (!disabled) hits.Add(Tuple.Create(br, danger ? "force" : "close", a));
                right = br.X - S(14);
            }

            bool heavy = !a.Gone && MemMath.IsHeavy(a.Bytes, snap?.Total ?? 0);
            string size = a.Gone ? "Closed" : MemMath.Size(a.Bytes);
            int sw = TextW(g, size, fSize) + S(4);
            TextRenderer.DrawText(g, size, fSize, new Rectangle(right - sw, r.Y + S(8), sw, S(22)),
                a.Gone ? Theme.Dim : (heavy ? Theme.Red : Theme.Text), Ux.R);

            int nx = ir.Right + S(14);
            int nameRight = right - sw - S(12);
            int nw = Math.Max(S(40), nameRight - nx);
            TextRenderer.DrawText(g, a.Name, fName, new Rectangle(nx, r.Y + S(8), nw, S(22)), a.Gone ? Theme.Dim : Theme.Text, Ux.L | TextFormatFlags.EndEllipsis);

            string sub; Color sc2 = Theme.Dim;
            if (a.Gone) sub = "No longer running";
            else if (st == CloseStep.StillRunning) { sub = "Still running. Force close ends it without saving."; sc2 = Theme.Sub; }
            else if (st == CloseStep.Failed) { sub = "Couldn't close it. It may be running as administrator."; sc2 = Theme.Red; }
            else sub = a.Pids.Count == 1 ? "1 process" : a.Pids.Count + " processes";

            // Subtitle on the left, sleek spring-smoothed RAM usage proportion bar extending to `right`
            int subW = Math.Min(nw, TextW(g, sub, fSub) + S(6));
            TextRenderer.DrawText(g, sub, fSub, new Rectangle(nx, r.Y + S(31), Math.Max(S(40), right - nx), S(18)), sc2, Ux.L | TextFormatFlags.EndEllipsis);

            float targetProp = a.Gone ? 0f : MemMath.BarProportion(a.Bytes, maxRowBytes, snap?.Total ?? 0);
            if (!rowBars.TryGetValue(a.Key, out var barAnim))
            {
                barAnim = new SpringFloat(22f, 0.003f);
                barAnim.Snap(targetProp);
                rowBars[a.Key] = barAnim;
            }
            float prop = barAnim.Update(targetProp, this);

            int barLeft = nx + subW + S(10);
            int barWidth = right - barLeft;
            if (!a.Gone && st == CloseStep.None && barWidth >= S(48))
            {
                float bh = Math.Max(3f, S(4.5f));
                float by = r.Y + S(38) - bh / 2f;
                var bTrack = new RectangleF(barLeft, by, barWidth, bh);
                Surface.FillRound(g, bTrack, Theme.Bar, bh / 2f);
                if (prop > 0.005f)
                {
                    Color tint = heavy ? Color.FromArgb(Theme.IsLight ? 210 : 225, Theme.Red) : Color.FromArgb(Theme.IsLight ? 215 : 220, Theme.Accent);
                    float fw = Math.Max(bh, bTrack.Width * prop);
                    Surface.FillRound(g, new RectangleF(bTrack.X, bTrack.Y, Math.Min(bTrack.Width, fw), bh), tint, bh / 2f);
                }
            }
        }

        Tuple<Rectangle, string, MemApp> HitAt(Point p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Item1.Contains(p)) return hits[i];
            return null;
        }

        string RowKeyAt(Point p)
        {
            if (snap == null || shown.Count == 0) return null;
            int top = S(2) - sc.Value + S(CardH) + S(22) + S(32);
            if (p.Y < top || p.X < 0 || p.X > Width - S(12)) return null;
            int idx = (p.Y - top) / Math.Max(1, S(RowH));
            return idx >= 0 && idx < shown.Count ? shown[idx].Key : null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouseIn = true;
            if (sc.MouseMove(e)) { if (hover != null || hoverRow != null) { hover = null; hoverRow = null; Invalidate(); } Cursor = Cursors.Default; return; }
            var h = HitAt(e.Location);
            string id = h == null ? null : h.Item3.Key + "#btn";
            string rk = RowKeyAt(e.Location);
            if (id != hover || rk != hoverRow) { hover = id; hoverRow = rk; Cursor = id != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); mouseIn = true; }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            sc.Leave();
            downId = null;
            hoverRow = null;
            if (hover != null) { hover = null; Cursor = Cursors.Default; }
            Release();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (sc.MouseDown(e)) return;
            if (e.Button == MouseButtons.Left)
            {
                var h = HitAt(e.Location);
                if (h != null) { downId = h.Item3.Key + "#btn"; Invalidate(); }
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); sc.CaptureLost(); downId = null; }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (downId != null) { downId = null; Invalidate(); }
            if (sc.MouseUp(e) || e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            if (h == null) return;
            if (h.Item2 == "close") CloseClicked?.Invoke(h.Item3);
            else if (h.Item2 == "force") ForceClicked?.Invoke(h.Item3);
            else if (h.Item2 == "clean") CleanClicked?.Invoke();
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, S(60)); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); sc.Fit(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) sc.Dispose();
            base.Dispose(disposing);
        }

        public void HoldForTest(bool on) { if (on) mouseIn = true; else Release(); }
    }
}

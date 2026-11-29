using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Minibar
{
    enum CloseStep { None, Closing, StillRunning, Forcing, Failed }

    // The Memory page: RAM in use on top, then the apps using the most, each with a Close button.
    // Owner-drawn like AppList. While the mouse is over it, rows keep their places (MemMath.Merge).
    class MemoryList : MbControl
    {
        MemSnapshot snap;
        List<MemApp> shown = new List<MemApp>(), latest = new List<MemApp>();
        readonly Dictionary<string, CloseStep> steps = new Dictionary<string, CloseStep>();
        readonly List<Tuple<Rectangle, string, MemApp>> hits = new List<Tuple<Rectangle, string, MemApp>>();
        readonly Font fLabel, fBig, fPct, fH2, fName, fSub, fSize, fBtn, fEmpty, fLetter;
        readonly SmoothScroller sc;
        int contentH;
        string hover;
        bool mouseIn;

        public event Action<MemApp> CloseClicked, ForceClicked;
        public event Action CleanClicked;
        public bool Cleaning;
        public string CleanNote;          // the last Clean RAM result (null = none yet)
        public bool CleanGood;            // the note in the accent colour (something was freed)
        static readonly MemApp CleanKey = new MemApp { Key = "#clean" };

        const int CardH = 124, RowH = 56;

        public MemoryList(float scale) : base(scale)
        {
            sc = new SmoothScroller(this, () => contentH - Height);
            sc.S = v => S(v);
            fLabel = Theme.Ui(9f);
            fBig = Theme.UiTitle(15f);
            fPct = Theme.UiSemi(11f);
            fH2 = Theme.UiSemi(10.5f);
            fName = Theme.UiSemi(10.5f);
            fSub = Theme.Ui(8.75f);
            fSize = Theme.UiSemi(10f);
            fBtn = Theme.Ui(9.5f);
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
            // a row's close state goes once that app is gone from the list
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

        // ------------------------------------------------------------ drawing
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
            int y = -sc.Value;
            DrawCard(g, new Rectangle(0, y, w, S(CardH)));
            y += S(CardH) + S(22);
            TextRenderer.DrawText(g, "Using the most RAM", fH2, new Rectangle(0, y, w, S(24)), Theme.Text, Ux.L);
            y += S(34);
            if (shown.Count == 0)
            {
                TextRenderer.DrawText(g, "No apps to show.", fEmpty, new Rectangle(0, y, w, S(30)), Theme.Sub, Ux.L);
                y += S(30);
            }
            else
            {
                var tile = new Rectangle(0, y, w, shown.Count * S(RowH));
                var tf = new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1, tile.Height - 1);
                Theme.Fill(g, tf, Theme.Tile, S(12));
                Theme.Stroke(g, tf, Theme.TileEdge, S(12), Math.Max(1, s));
                for (int i = 0; i < shown.Count; i++)
                {
                    var r = new Rectangle(0, y + i * S(RowH), w, S(RowH));
                    if (i > 0) using (var b = new SolidBrush(Theme.Divider)) g.FillRectangle(b, r.X + S(16), r.Y, r.Width - S(32), Math.Max(1, S(1)));
                    if (r.Bottom >= 0 && r.Y <= Height) DrawRow(g, shown[i], r);
                }
                y += tile.Height;
            }
            contentH = y + S(8) + sc.Value;
            sc.DrawBar(g);
        }

        void DrawCard(Graphics g, Rectangle r)
        {
            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
            Theme.Fill(g, rf, Theme.Tile, S(12));
            Theme.Stroke(g, rf, Theme.TileEdge, S(12), Math.Max(1, s));
            int x0 = r.X + S(20), right = r.Right - S(20);
            int pct = MemMath.Percent(snap.Used, snap.Total);
            TextRenderer.DrawText(g, "RAM in use", fLabel, new Rectangle(x0, r.Y + S(16), S(200), S(18)), Theme.Dim, Ux.L);
            string big = snap.Total > 0 ? MemMath.Usage(snap.Used, snap.Total) : "Unknown";
            // Clean RAM (manual only)
            string ct = Cleaning ? "Cleaning…" : "Clean RAM";
            int cw = Math.Max(S(120), TextW(g, ct, fBtn) + S(34));
            var cr = new Rectangle(right - cw, r.Y + S(24), cw, S(34));
            bool ch = !Cleaning && hover == CleanKey.Key + "#btn";
            Theme.Fill(g, cr, Cleaning ? Theme.BtnOff : ch ? Theme.AccentHover : Theme.Accent, S(7));
            TextRenderer.DrawText(g, ct, fBtn, cr, Cleaning ? Theme.Sub : Theme.Ink, Ux.C);
            if (!Cleaning) hits.Add(Tuple.Create(cr, "clean", CleanKey));
            int bw = Math.Min(TextW(g, big, fBig) + S(4), cr.X - S(16) - S(60) - x0);
            TextRenderer.DrawText(g, big, fBig, new Rectangle(x0, r.Y + S(36), bw, S(32)), Theme.Text, Ux.L | TextFormatFlags.EndEllipsis);
            if (snap.Total > 0)
            {
                string p = pct + "%";
                int pw = TextW(g, p, fPct) + S(4);
                TextRenderer.DrawText(g, p, fPct, new Rectangle(x0 + bw + S(10), r.Y + S(42), pw, S(24)), Theme.AccentText, Ux.L);
            }
            var bar = new Rectangle(x0, r.Y + S(80), right - x0, S(8));
            Theme.Fill(g, bar, Theme.Track, bar.Height / 2f);
            if (pct > 0) Theme.Fill(g, new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * pct / 100f), bar.Height), Theme.Accent, bar.Height / 2f);
            string free = CleanNote ?? (snap.Total > 0 ? MemMath.Size(snap.Total - snap.Used) + " available" : "");
            TextRenderer.DrawText(g, free, fSub, new Rectangle(x0, r.Y + S(96), right - x0, S(18)), CleanNote != null && CleanGood ? Theme.AccentText : Theme.Sub, Ux.L | TextFormatFlags.EndEllipsis);
        }

        void DrawRow(Graphics g, MemApp a, Rectangle r)
        {
            int x = r.X + S(16), cy = r.Y + r.Height / 2;
            var ir = new Rectangle(x, cy - S(14), S(28), S(28));
            if (a.Icon != null) Theme.DrawIcon(g, a.Icon, ir, a.Gone ? 0.45f : 1f);
            else
            {
                Theme.Fill(g, ir, Theme.Field, S(7));
                TextRenderer.DrawText(g, a.Name.Length > 0 ? a.Name.Substring(0, 1).ToUpperInvariant() : "?", fLetter, ir, Theme.Sub, Ux.C);
            }
            var st = StepOf(a);
            // right side: button, then the size left of it
            int right = r.Right - S(16);
            if (!a.Gone)
            {
                string bt = st == CloseStep.Closing || st == CloseStep.Forcing ? "Closing…" : st == CloseStep.StillRunning ? "Force close" : "Close";
                bool disabled = st == CloseStep.Closing || st == CloseStep.Forcing;
                bool danger = st == CloseStep.StillRunning;
                int bw = Math.Max(S(92), TextW(g, bt, fBtn) + S(30));
                var br = new Rectangle(right - bw, cy - S(15), bw, S(30));
                bool hv = !disabled && hover == a.Key + "#btn";
                Color bg = disabled ? Theme.BtnOff : danger ? (hv ? Theme.Mix(Theme.Red, Theme.Text, 0.15f) : Theme.Red) : (hv ? Theme.BtnHover : Theme.Btn);
                Color fg = disabled ? Theme.Sub : danger ? Theme.Ink : Theme.Text;
                Theme.Fill(g, br, bg, S(7));
                if (!disabled && !danger) Theme.Stroke(g, new RectangleF(br.X + 0.5f, br.Y + 0.5f, br.Width - 1, br.Height - 1), Theme.BtnEdge, S(7), Math.Max(1, s));
                TextRenderer.DrawText(g, bt, fBtn, br, fg, Ux.C);
                if (!disabled) hits.Add(Tuple.Create(br, danger ? "force" : "close", a));
                right = br.X - S(14);
            }
            string size = a.Gone ? "Closed" : MemMath.Size(a.Bytes);
            int sw = TextW(g, size, fSize) + S(4);
            TextRenderer.DrawText(g, size, fSize, new Rectangle(right - sw, r.Y, sw, r.Height), a.Gone ? Theme.Dim : Theme.Text, Ux.R);
            right -= sw + S(12);

            int nx = ir.Right + S(14);
            int nw = Math.Max(S(40), right - nx);
            TextRenderer.DrawText(g, a.Name, fName, new Rectangle(nx, r.Y + S(9), nw, S(22)), a.Gone ? Theme.Dim : Theme.Text, Ux.L | TextFormatFlags.EndEllipsis);
            string sub; Color sc2 = Theme.Dim;
            if (a.Gone) sub = "No longer running";
            else if (st == CloseStep.StillRunning) { sub = "Still running. Force close ends it without saving."; sc2 = Theme.Sub; }
            else if (st == CloseStep.Failed) { sub = "Couldn't close it. It may be running as administrator."; sc2 = Theme.Red; }
            else sub = a.Pids.Count == 1 ? "1 process" : a.Pids.Count + " processes";
            TextRenderer.DrawText(g, sub, fSub, new Rectangle(nx, r.Y + S(30), nw, S(18)), sc2, Ux.L | TextFormatFlags.EndEllipsis);
        }

        // ------------------------------------------------------------ mouse
        Tuple<Rectangle, string, MemApp> HitAt(Point p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Item1.Contains(p)) return hits[i];
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            mouseIn = true;
            if (sc.MouseMove(e)) { if (hover != null) { hover = null; Invalidate(); } Cursor = Cursors.Default; return; }
            var h = HitAt(e.Location);
            string id = h == null ? null : h.Item3.Key + "#btn";
            if (id != hover) { hover = id; Cursor = id != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); mouseIn = true; }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            sc.Leave();
            if (hover != null) { hover = null; Cursor = Cursors.Default; }
            Release();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); sc.MouseDown(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); sc.CaptureLost(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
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

        // for the tests
        public void HoldForTest(bool on) { if (on) mouseIn = true; else Release(); }
    }
}

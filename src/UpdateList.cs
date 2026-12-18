using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Minibar
{
    // Updates page: elevated rows, crisp status pills, Apple/iOS Auto switch, animated update bar, and quintic What's new overlay.
    class UpdateList : MbControl
    {
        List<AppInfo> rows = new List<AppInfo>();
        public event Action<AppInfo, string> Act;
        readonly Font fName, fSmall, fPill, fBtn, fChip, fLetter, fTag;
        readonly List<Tuple<Rectangle, string, AppInfo>> hits = new List<Tuple<Rectangle, string, AppInfo>>();
        readonly Dictionary<string, TweenFloat> rowHover = new Dictionary<string, TweenFloat>();
        readonly Dictionary<string, SpringFloat> autoSwitch = new Dictionary<string, SpringFloat>();
        readonly Dictionary<string, SpringFloat> busyBar = new Dictionary<string, SpringFloat>();
        string hover, hoverRow, downId;
        int contentH;
        readonly SmoothScroller sc;
        int scroll => sc.Value;
        public Func<AppInfo, bool> AutoOn;
        readonly HashSet<string> notesOpen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public UpdateList(float scale) : base(scale)
        {
            sc = new SmoothScroller(this, () => contentH - Height);
            sc.S = v => S(v);
            fName = Theme.UiTitle(11.5f);
            fSmall = Theme.Ui(9f);
            fPill = Theme.Ui(8.75f);
            fBtn = Theme.UiSemi(9.5f);
            fChip = Theme.Ui(9f);
            fLetter = Theme.UiTitle(13f);
            fTag = Theme.UiSemi(7.5f);
        }

        public void SetRows(List<AppInfo> list) { rows = list; Invalidate(); }

        const TextFormatFlags Measure = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int TextW(Graphics g, string t, Font f) => TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), Measure).Width;
        int BaseRowH => S(84);

        string NotesText(AppInfo a, out bool expanded, out bool truncated)
        {
            expanded = notesOpen.Contains(a.Def.Name);
            truncated = false;
            var st = a.Found ? Updater.State(a) : UpdState.Unknown;
            if (st != UpdState.Available && !expanded) return "";
            string clean = Updater.CleanNotes(a.Rel?.Body);
            if (string.IsNullOrWhiteSpace(clean)) return "";
            if (expanded) { truncated = clean.Contains("\n") || clean.Length > 140; return clean; }
            return Updater.PreviewNotes(clean, 2, 160, out truncated);
        }

        int NotesH(Graphics g, AppInfo a, int width)
        {
            string txt = NotesText(a, out bool expanded, out bool truncated);
            if (string.IsNullOrEmpty(txt)) return 0;
            int textW = Math.Max(S(120), width - S(70 + 18 + (truncated || expanded ? 78 : 0)));
            var sz = TextRenderer.MeasureText(g, txt, fSmall, new Size(textW, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int maxCollapsed = S(36);
            int th = expanded ? sz.Height : Math.Min(sz.Height, maxCollapsed);
            return Math.Max(S(20), th) + S(12);
        }

        int RowH(Graphics g, AppInfo a, int width) => BaseRowH + NotesH(g, a, width);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            hits.Clear();
            int y = S(2) - scroll, w = Width - S(12);
            foreach (var a in rows)
            {
                int rh = RowH(g, a, w);
                var r = new Rectangle(0, y, w, rh);
                hits.Add(Tuple.Create(r, a.Def.Name + "#row", a));
                if (r.Bottom >= -S(4) && r.Top <= Height + S(4)) DrawRow(g, a, r);
                y += rh + S(8);
            }
            contentH = y + scroll;
            sc.DrawBar(g);
        }

        void Hit(Rectangle r, string id, AppInfo a) => hits.Add(Tuple.Create(r, a.Def.Name + "#" + id, a));
        bool Hov(AppInfo a, string id) => hover == a.Def.Name + "#" + id;
        bool Prs(AppInfo a, string id) => downId == a.Def.Name + "#" + id;

        void DrawRow(Graphics g, AppInfo a, Rectangle r)
        {
            if (!rowHover.TryGetValue(a.Def.Name, out var rhAnim)) { rhAnim = new TweenFloat(130f); rowHover[a.Def.Name] = rhAnim; }
            float ht = rhAnim.Update(hoverRow == a.Def.Name ? 1f : 0f, 130f, this);
            float liftY = ht * Math.Max(0.7f, s);

            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f - liftY, r.Width - 1f, r.Height - 1f);
            Surface.DrawCard(g, rf, S(12), s, ht);

            int top = r.Y - (int)Math.Round(liftY);
            var ir = new Rectangle(r.X + S(18), top + S(24), S(36), S(36));
            if (a.Def.Self) Theme.DrawLogo(g, ir);
            else if (Apps.EnsureCardIcon(a, ir.Width)) Theme.DrawIcon(g, a.Icon, ir, a.Found ? 1f : 0.6f);
            else { Surface.FillRound(g, ir, Theme.Field, S(9)); TextRenderer.DrawText(g, a.Def.Name.Substring(0, 1), fLetter, ir, Theme.Sub, Ux.C); }

            int x = ir.Right + S(16);
            int nw = TextW(g, a.Def.Name, fName) + S(2);
            TextRenderer.DrawText(g, a.Def.Name, fName, new Rectangle(x, top + S(16), nw, S(26)), Theme.Text, Ux.L);

            var st = a.Found ? Updater.State(a) : UpdState.Unknown;
            string pill; bool accent = false;
            switch (st)
            {
                case UpdState.UpToDate: pill = "Up to date"; break;
                case UpdState.Available: pill = "Update available"; accent = true; break;
                case UpdState.Ahead: pill = "Newer than GitHub"; break;
                case UpdState.NoVersion: pill = "No version number"; break;
                case UpdState.NotOnGitHub: pill = "Not on GitHub yet"; break;
                case UpdState.Problem: pill = "Couldn't check"; break;
                default: pill = a.Found ? "Not checked yet" : "Not installed"; break;
            }
            int pw = TextW(g, pill, fPill) + S(22);
            int nameEnd = a.Def.Beta ? AppList.BetaTag(g, fTag, s, x + nw + S(6), top + S(20)) : x + nw;
            var pr = new Rectangle(nameEnd + S(10), top + S(18), pw, S(22));
            Surface.FillRound(g, pr, accent ? Color.FromArgb(Theme.IsLight ? 42 : 36, Theme.Accent) : Theme.Pill, pr.Height / 2f);
            Color pillRim = accent ? Color.FromArgb(85, Theme.AccentText) : (Theme.Hairline != Color.Empty ? Theme.Hairline : Color.FromArgb(20, 255, 255, 255));
            Surface.StrokeRound(g, new RectangleF(pr.X + 0.5f, pr.Y + 0.5f, pr.Width - 1f, pr.Height - 1f), pillRim, pr.Height / 2f, Math.Max(1f, s));
            TextRenderer.DrawText(g, pill, fPill, pr, accent ? Theme.AccentText : Theme.Sub, Ux.C);

            int right = r.Right - S(16), cy = top + S(26), hitCy = r.Y + S(26);
            {
                bool on = AutoOn?.Invoke(a) ?? false;
                string tl = "Auto";
                int tw = S(40) + S(8) + TextW(g, tl, fChip);
                var tr = new Rectangle(right - tw, hitCy, tw, S(32));
                var sw = new RectangleF(tr.X, cy + S(6), S(40), S(20));
                if (!autoSwitch.TryGetValue(a.Def.Name, out var swAnim)) { swAnim = new SpringFloat(30f, 0.003f); swAnim.Snap(on ? 1f : 0f); autoSwitch[a.Def.Name] = swAnim; }
                float swPos = swAnim.Update(on ? 1f : 0f, this);
                Surface.DrawSwitch(g, sw, swPos, Hov(a, "auto") ? 1f : 0f, Prs(a, "auto") ? 1f : 0f, true, false, s);
                TextRenderer.DrawText(g, tl, fChip, new Rectangle(tr.X + S(48), cy, tw - S(48), S(32)), Theme.Sub, Ux.L);
                Hit(tr, "auto", a);
                right = tr.X - S(16);
            }
            if (a.Busy != null)
            {
                int bw = Math.Max(S(120), TextW(g, a.Busy, fBtn) + S(30));
                var br = new Rectangle(right - bw, cy, bw, S(32));
                Surface.FillRound(g, br, Theme.BtnOff, S(7));
                TextRenderer.DrawText(g, a.Busy, fBtn, br, Theme.Sub, Ux.C);
                right = br.X - S(8);
            }
            else if (st == UpdState.Available && !a.Updating)
            {
                bool h = Hov(a, "update"), p = Prs(a, "update");
                float bounce = p ? Math.Max(1f, s) : 0f;
                string waiting = "After " + a.Def.WaitFor;
                string t = a.Queued ? (h ? "Cancel update" : waiting) : "Update to v" + a.Rel.Label;
                int bw = TextW(g, a.Queued ? waiting : t, fBtn) + S(32);
                var brf = new RectangleF(right - bw, cy + bounce, bw, S(32) - bounce);
                if (a.Queued)
                {
                    Surface.FillRound(g, brf, Color.FromArgb(h ? 58 : 34, Theme.Accent), S(7));
                    Surface.StrokeRound(g, brf, Color.FromArgb(85, Theme.AccentText), S(7), Math.Max(1f, s));
                }
                else
                {
                    Surface.DrawAccentFill(g, brf, S(7), s, h ? 1f : 0f, p ? 1f : 0f);
                }
                TextRenderer.DrawText(g, t, fBtn, Rectangle.Round(brf), a.Queued ? Theme.AccentText : Theme.OnAccent, Ux.C);
                Hit(new Rectangle(right - bw, hitCy, bw, S(32)), "update", a);
                right = (right - bw) - S(8);
            }

            bool Fits(string text) => right - (TextW(g, text, fChip) + S(24)) >= pr.Right + S(12);
            if (a.Rel?.Repo != null && a.Rel.Problem != "missing" && Fits("What's new"))
                right -= Chip(g, a, "notes", "What's new", right, cy, hitCy) + S(6);
            string restore = "Restore " + (a.BackupLabel ?? "previous");
            if (a.Backup != null && a.Busy == null && Fits(restore))
                right -= Chip(g, a, "rollback", restore, right, cy, hitCy) + S(6);

            string have = !a.Found ? "Not installed on this PC" : a.Version != null ? "You have v" + a.Version : "Your copy has no version number";
            if (a.Def.Name == "Juice" && a.Found && a.Version == null && a.Rel?.Tag != null) have = "No version number yet, so Minibar can't compare";
            string gh;
            if (a.Error != null && DateTime.Now < a.ErrorUntil) gh = null;
            else if (a.Rel == null) gh = "Not checked yet";
            else if (a.Rel.Problem == "missing") gh = "No releases at github.com/iiiPingo/" + (a.Def.Repos?.FirstOrDefault() ?? a.Def.Name.ToLowerInvariant());
            else if (a.Rel.Problem != null) gh = a.Rel.Problem;
            else gh = "GitHub has v" + a.Rel.Label + (a.Rel.Published != null ? " (" + Updater.Nice(a.Rel.Published) + ")" : "");
            var l2 = Rectangle.FromLTRB(x, top + S(44), Math.Max(x + S(40), right - S(8)), top + S(66));
            var lf = Ux.L | TextFormatFlags.EndEllipsis;
            if (gh == null) TextRenderer.DrawText(g, a.Error, fSmall, l2, Theme.Red, lf);
            else if (a.Note != null && DateTime.Now < a.NoteUntil) TextRenderer.DrawText(g, a.Note, fSmall, l2, Theme.AccentText, lf);
            else TextRenderer.DrawText(g, have + "   ·   " + gh, fSmall, l2, Theme.Dim, lf);

            string notes = NotesText(a, out bool expanded, out bool truncated);
            if (!string.IsNullOrEmpty(notes))
            {
                int ny = top + S(74);
                int linkW = (truncated || expanded) ? TextW(g, expanded ? "Show less" : "Read more", fSmall) + S(10) : 0;
                int nw2 = Math.Max(S(120), r.Right - S(18) - x - (linkW > 0 ? linkW + S(8) : 0));
                var nr = new Rectangle(x, ny, nw2, Math.Max(S(18), top + r.Height - S(10) - ny));
                TextRenderer.DrawText(g, notes, fSmall, nr, Theme.Sub, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                if (linkW > 0)
                {
                    string lbl = expanded ? "Show less" : "Read more";
                    var lr = new Rectangle(r.Right - S(18) - linkW, ny - S(1), linkW, S(20));
                    bool lh = Hov(a, "more");
                    TextRenderer.DrawText(g, lbl, fSmall, lr, lh ? Theme.Text : Theme.AccentText, Ux.R);
                    Hit(new Rectangle(r.Right - S(18) - linkW, r.Y + S(73), linkW, S(20)), "more", a);
                }
            }

            // Sleek rounded animated update progress bar along bottom inner edge
            if (a.Updating || a.Busy != null)
            {
                if (!busyBar.TryGetValue(a.Def.Name, out var bb)) { bb = new SpringFloat(18f, 0.003f); bb.Snap(0.08f); busyBar[a.Def.Name] = bb; }
                float prog = bb.Update(AppList.BusyProgressTarget(a.Busy, a.Updating), this);
                float barH = Math.Max(2f, S(3f));
                var pTrack = new RectangleF(r.X + S(18), rf.Bottom - S(5), r.Width - S(36), barH);
                Surface.FillRound(g, pTrack, Theme.Bar, barH / 2f);
                Surface.FillRound(g, new RectangleF(pTrack.X, pTrack.Y, Math.Max(barH * 2f, pTrack.Width * prog), barH), Theme.Accent, barH / 2f);
            }
            else if (busyBar.TryGetValue(a.Def.Name, out var bbOld))
            {
                bbOld.Snap(0.08f);
            }
        }

        int Chip(Graphics g, AppInfo a, string id, string text, int right, int y, int hitY)
        {
            int w = TextW(g, text, fChip) + S(24);
            bool hv = Hov(a, id), prs = Prs(a, id);
            float b = prs ? Math.Max(1f, s * 0.8f) : 0f;
            var r = new Rectangle(right - w, y + (int)Math.Round(b), w, S(32) - (int)Math.Round(b));
            if (hv) Surface.FillRound(g, r, Theme.Hover, S(7));
            Surface.StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Theme.ChipEdge, S(7), Math.Max(1f, s));
            TextRenderer.DrawText(g, text, fChip, r, hv ? Theme.Text : Theme.Sub, Ux.C);
            Hit(new Rectangle(right - w, hitY, w, S(32)), id, a);
            return w;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); sc.Fit(); }

        Tuple<Rectangle, string, AppInfo> HitAt(Point p)
        {
            for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].Item1.Contains(p)) return hits[i];
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sc.MouseMove(e))
            {
                if (hover != null) { hover = null; Invalidate(); }
                Cursor = Cursors.Default;
                return;
            }
            var h = HitAt(e.Location);
            string id = h?.Item2;
            string row = id == null ? null : id.Substring(0, id.IndexOf('#'));
            if (id != null && id.EndsWith("#row")) id = null;
            if (id != hover || row != hoverRow) { hover = id; hoverRow = row; Cursor = id != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (sc.MouseDown(e)) return;
            if (e.Button == MouseButtons.Left)
            {
                var h = HitAt(e.Location);
                if (h != null && !h.Item2.EndsWith("#row")) { downId = h.Item2; Invalidate(); }
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); sc.CaptureLost(); downId = null; }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.Leave(); downId = null; if (hover != null || hoverRow != null) { hover = null; hoverRow = null; Invalidate(); } }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (downId != null) { downId = null; Invalidate(); }
            if (sc.MouseUp(e)) return;
            if (e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            if (h == null || h.Item2.EndsWith("#row")) return;
            string id = h.Item2.Substring(h.Item2.IndexOf('#') + 1);
            if (id == "more") { Act?.Invoke(h.Item3, "notes"); return; }
            Act?.Invoke(h.Item3, id);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            sc.Wheel(e.Delta, S(92));
        }
    }

    // Elevated in-app release notes card ("What's new") with quintic slide/fade entrance and overlay scrollbar.
    sealed class WhatsNewOverlay : MbControl
    {
        AppInfo app;
        Bitmap backdrop;
        readonly NotesBody bodyView;
        readonly CloseIconBtn closeX;
        readonly FlatBtn closeBtn;
        readonly LinkLbl githubLink;
        readonly Font fTitle, fSub;
        readonly TweenFloat openAnim = new TweenFloat(180f);
        public event Action Closed;

        public WhatsNewOverlay(float scale) : base(scale)
        {
            Visible = false;
            SetStyle(ControlStyles.Selectable, true);
            fTitle = Theme.UiTitle(13f);
            fSub = Theme.Ui(9f);

            bodyView = new NotesBody(s, "");
            closeX = new CloseIconBtn(s);
            closeX.Click += (o, e) => CloseCard();
            closeBtn = new FlatBtn("Close", s, false) { Size = new Size(S(92), S(32)) };
            closeBtn.Click += (o, e) => CloseCard();
            githubLink = new LinkLbl("View on GitHub", s) { Size = new Size(S(140), S(28)) };
            githubLink.Click += (o, e) =>
            {
                if (app?.Rel?.Repo == null) return;
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(app.Rel.PageUrl) { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) { Log.Crash(ex); }
            };

            openAnim.OnStep = v =>
            {
                LayoutCard();
                Invalidate();
            };

            Controls.AddRange(new Control[] { bodyView, closeX, closeBtn, githubLink });
            ApplyLook();
        }

        public AppInfo CurrentApp => app;
        public Rectangle CardRectForTest => CardRect();

        int SlideOffsetPx => (int)Math.Round((1f - openAnim.Value) * S(10));

        Rectangle BaseCardRect()
        {
            int cw = Math.Min(S(500), Math.Max(S(320), Width - S(80)));
            int ch = Math.Min(S(410), Math.Max(S(260), Height - S(64)));
            return new Rectangle((Width - cw) / 2, (Height - ch) / 2, cw, ch);
        }

        Rectangle CardRect()
        {
            var r = BaseCardRect();
            return new Rectangle(r.X, r.Y + SlideOffsetPx, r.Width, r.Height);
        }

        public void ApplyLook()
        {
            Color surface = Theme.Tile;
            BackColor = Theme.Bg;
            bodyView.BackColor = surface;
            closeX.BackColor = surface;
            closeBtn.BackColor = surface;
            githubLink.BackColor = surface;
            Invalidate(true);
        }

        public void OpenCard(AppInfo target, Bitmap backdropSnapshot)
        {
            app = target;
            backdrop?.Dispose();
            backdrop = backdropSnapshot;
            ApplyLook();
            bodyView.SetNotes(Updater.CleanNotes(app?.Rel?.Body));
            githubLink.Visible = app?.Rel?.Repo != null && app.Rel.Problem != "missing";
            Visible = true;
            BringToFront();
            Focus();

            if (Motion.CanAnimateOwner(this))
                openAnim.Start(0f, 1f, 180f, this);
            else
                openAnim.Snap(1f);

            LayoutCard();
            Invalidate(true);
        }

        public void CloseCard()
        {
            if (!Visible && app == null) return;
            Motion.StopForWindow(this);
            openAnim.Snap(1f);
            Visible = false;
            app = null;
            backdrop?.Dispose();
            backdrop = null;
            Closed?.Invoke();
        }

        public void RefreshBackdrop(Bitmap snapshot)
        {
            backdrop?.Dispose();
            backdrop = snapshot;
            LayoutCard();
            Invalidate(true);
        }

        void LayoutCard()
        {
            var c = CardRect();
            int pad = S(22), headerH = S(78), footH = S(54);
            closeX.Bounds = new Rectangle(c.Right - pad - S(28), c.Y + S(18), S(28), S(28));
            bodyView.Bounds = new Rectangle(c.X + pad, c.Y + headerH, Math.Max(S(120), c.Width - pad * 2), Math.Max(S(80), c.Height - headerH - footH));
            closeBtn.Bounds = new Rectangle(c.Right - pad - S(92), c.Bottom - S(11) - S(32), S(92), S(32));
            githubLink.Bounds = new Rectangle(c.X + pad, c.Bottom - S(13) - S(28), S(140), S(28));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Visible) LayoutCard();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) { CloseCard(); e.Handled = true; }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left && !CardRect().Contains(e.Location))
                CloseCard();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            if (backdrop != null) g.DrawImageUnscaled(backdrop, 0, 0);
            else g.Clear(Theme.Bg);

            float t = openAnim.Value;
            int maxDim = Theme.IsLight ? 90 : 155;
            g.FillRectangle(Surface.Brush(Color.FromArgb((int)Math.Round(maxDim * t), 0, 0, 0)), ClientRectangle);

            var c = CardRect();
            for (int i = 4; i >= 1; i--)
                Surface.FillRound(g, new RectangleF(c.X - i * 1.4f, c.Y + S(2) + i * 1.6f, c.Width + i * 2.8f, c.Height + i * 2.2f),
                    Color.FromArgb((int)Math.Round((Theme.IsLight ? 14 : 30) * t), 0, 0, 0), S(12) + i);

            var cf = new RectangleF(c.X + 0.5f, c.Y + 0.5f, c.Width - 1f, c.Height - 1f);
            Surface.DrawCard(g, cf, S(12), s, 0f, false, Theme.Tile, Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.TileEdge);

            int pad = S(22);
            var ir = new Rectangle(c.X + pad, c.Y + S(20), S(36), S(36));
            if (app?.Def?.Self == true) Theme.DrawLogo(g, ir);
            else if (app != null && Apps.EnsureCardIcon(app, ir.Width)) Theme.DrawIcon(g, app.Icon, ir, 1f);
            else if (app?.Def != null) { Surface.FillRound(g, ir, Theme.Field, S(9)); TextRenderer.DrawText(g, app.Def.Name.Substring(0, 1), Theme.UiTitle(13f), ir, Theme.Sub, Ux.C); }

            int tx = ir.Right + S(14), maxW = Math.Max(S(60), c.Right - pad - S(36) - tx);
            string ver = app?.Rel?.Label != null ? " v" + app.Rel.Label : "";
            string name = (app?.Def?.Name ?? "Minibar") + ver;
            TextRenderer.DrawText(g, name, fTitle, new Rectangle(tx, c.Y + S(18), maxW, S(24)), Theme.Text, Ux.L);

            string sub = "What's new";
            if (!string.IsNullOrEmpty(app?.Rel?.Published)) sub += "  \u00b7  " + Updater.Nice(app.Rel.Published);
            TextRenderer.DrawText(g, sub, fSub, new Rectangle(tx, c.Y + S(43), maxW, S(18)), Theme.Sub, Ux.L);

            var divPen = Surface.Pen(Theme.Divider, Math.Max(1f, s));
            g.DrawLine(divPen, c.X + pad, c.Y + S(70), c.Right - pad, c.Y + S(70));
            g.DrawLine(divPen, c.X + pad, c.Bottom - S(54), c.Right - pad, c.Bottom - S(54));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Motion.StopForWindow(this);
                backdrop?.Dispose();
                backdrop = null;
                fTitle.Dispose();
                fSub.Dispose();
            }
            base.Dispose(disposing);
        }

        sealed class CloseIconBtn : MbControl
        {
            bool hov, down;
            readonly Font fX;
            public CloseIconBtn(float scale) : base(scale) { Cursor = Cursors.Hand; fX = Theme.Ui(10.5f); }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hov = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hov = down = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(BackColor);
                if (hov) Surface.FillRound(g, new RectangleF(0, down ? 1 : 0, Width - 1, Height - 1), Theme.Hover, S(6));
                TextRenderer.DrawText(g, "\u2715", fX, new Rectangle(0, down ? 1 : 0, Width, Height), hov ? Theme.Text : Theme.Sub, Ux.C);
            }
            protected override void Dispose(bool disposing) { if (disposing) fX.Dispose(); base.Dispose(disposing); }
        }

        sealed class LinkLbl : MbControl
        {
            bool hov;
            readonly Font f;
            public LinkLbl(string text, float scale) : base(scale) { Text = text; Cursor = Cursors.Hand; f = Theme.Ui(8.75f); }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hov = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hov = false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(BackColor);
                TextRenderer.DrawText(g, Text, f, new Rectangle(0, 0, Width, Height), hov ? Theme.AccentText : Theme.Sub, Ux.L);
            }
            protected override void Dispose(bool disposing) { if (disposing) f.Dispose(); base.Dispose(disposing); }
        }

        sealed class NotesBody : MbControl
        {
            string[] lines;
            readonly Font fBody, fBullet;
            readonly SmoothScroller sc;
            int contentH;

            public NotesBody(float scale, string cleanNotes) : base(scale)
            {
                fBody = Theme.Ui(9.5f);
                fBullet = Theme.UiSemi(9.5f);
                sc = new SmoothScroller(this, () => contentH - Height) { S = v => S(v) };
                SetNotes(cleanNotes);
            }

            public void SetNotes(string cleanNotes)
            {
                lines = string.IsNullOrWhiteSpace(cleanNotes)
                    ? new[] { "No release notes were included with this version." }
                    : cleanNotes.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                sc.JumpTo(0);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(BackColor);

                int w = Width - S(14);
                int y = -sc.Value + S(2);
                bool emptyMsg = lines.Length == 1 && lines[0].StartsWith("No release notes");
                foreach (var raw in lines)
                {
                    if (raw.Length == 0) { y += S(8); continue; }
                    bool bullet = raw.StartsWith("\u2022 ");
                    int indent = bullet ? S(16) : 0;
                    string txt = bullet ? raw.Substring(2) : raw;
                    int tw = Math.Max(S(80), w - indent);
                    var sz = TextRenderer.MeasureText(g, txt, fBody, new Size(tw, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    int lh = Math.Max(S(20), sz.Height + S(4));
                    if (y + lh >= 0 && y <= Height)
                    {
                        if (bullet) Theme.Disc(g, new PointF(S(6), y + S(9)), S(2.4f), Theme.Accent);
                        TextRenderer.DrawText(g, txt, bullet ? fBody : fBullet, new Rectangle(indent, y, tw, lh + S(2)),
                            emptyMsg ? Theme.Dim : (bullet ? Theme.Sub : Theme.Text),
                            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    }
                    y += lh + S(4);
                }
                contentH = y + sc.Value + S(4);
                sc.DrawBar(g);
            }

            protected override void OnResize(EventArgs e) { base.OnResize(e); sc.Fit(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); sc.MouseDown(e); }
            protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); sc.MouseMove(e); }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); sc.MouseUp(e); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.Leave(); }
            protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); sc.Wheel(e.Delta, S(64)); }
            protected override void Dispose(bool disposing) { if (disposing) { sc.Dispose(); fBody.Dispose(); fBullet.Dispose(); } base.Dispose(disposing); }
        }
    }
}

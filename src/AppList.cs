using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Minibar
{
    // The app cards: elevated materiality, subtle hover lift, crisp status pills, spring switches, and animated install/update bar.
    class AppList : MbControl
    {
        List<AppInfo> apps = new List<AppInfo>();
        public event Action<AppInfo, string> Act;
        readonly Font fName, fBody, fSmall, fChip, fBtn, fLetter, fPill, fBtnIcon, fChipIcon, fNoticeIcon, fH, fPillSemi, fPillIcon, fTag;
        readonly List<Tuple<Rectangle, string, AppInfo>> hits = new List<Tuple<Rectangle, string, AppInfo>>();
        readonly Dictionary<string, TweenFloat> cardHover = new Dictionary<string, TweenFloat>();
        readonly Dictionary<string, SpringFloat> startupSwitch = new Dictionary<string, SpringFloat>();
        readonly Dictionary<string, SpringFloat> busyBar = new Dictionary<string, SpringFloat>();
        string hover, downId;
        int contentH;
        readonly SmoothScroller sc;
        int scroll => sc.Value;

        public AppList(float scale) : base(scale)
        {
            sc = new SmoothScroller(this, () => contentH - Height);
            sc.S = v => S(v);
            fName = Theme.UiTitle(12.5f);
            fBody = Theme.Ui(10f);
            fSmall = Theme.Ui(9f);
            fChip = Theme.Ui(9f);
            fBtn = Theme.UiSemi(9.5f);
            fLetter = Theme.UiTitle(15f);
            fPill = Theme.Ui(8.75f);
            fBtnIcon = new Font(Theme.IconFont, 9f);
            fChipIcon = new Font(Theme.IconFont, 10f);
            fNoticeIcon = new Font(Theme.IconFont, 13f);
            fH = Theme.UiSemi(10f);
            fPillSemi = Theme.UiSemi(9f);
            fPillIcon = new Font(Theme.IconFont, 8.5f);
            fTag = Theme.UiSemi(7.5f);
        }

        public static int BetaTag(Graphics g, Font f, float s, int x, int y)
        {
            int S(float v) => (int)Math.Round(v * s);
            const string text = "BETA";
            int w = TextRenderer.MeasureText(g, text, f, new Size(int.MaxValue, int.MaxValue), Measure).Width + S(12);
            var r = new Rectangle(x, y, w, S(18));
            Surface.FillRound(g, r, Color.FromArgb(Theme.IsLight ? 30 : 22, Theme.Accent), S(5));
            Surface.StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), Color.FromArgb(120, Theme.AccentText), S(5), Math.Max(1, s));
            TextRenderer.DrawText(g, text, f, r, Theme.AccentText, Ux.C);
            return r.Right;
        }

        public static float BusyProgressTarget(string busy, bool updating)
        {
            if (string.IsNullOrEmpty(busy) && !updating) return 0f;
            if (!string.IsNullOrEmpty(busy))
            {
                int pctIdx = busy.IndexOf('%');
                if (pctIdx > 0)
                {
                    int start = pctIdx - 1;
                    while (start > 0 && char.IsDigit(busy[start - 1])) start--;
                    if (int.TryParse(busy.Substring(start, pctIdx - start), out int p))
                        return Math.Max(0.08f, Math.Min(0.98f, p / 100f));
                }
                if (busy.StartsWith("Wait", StringComparison.OrdinalIgnoreCase) || busy.StartsWith("Clos", StringComparison.OrdinalIgnoreCase))
                    return 0.22f;
                if (busy.StartsWith("Down", StringComparison.OrdinalIgnoreCase))
                    return 0.56f;
                if (busy.StartsWith("Unpack", StringComparison.OrdinalIgnoreCase) || busy.StartsWith("Install", StringComparison.OrdinalIgnoreCase) || busy.StartsWith("Restor", StringComparison.OrdinalIgnoreCase))
                    return 0.86f;
                if (busy.StartsWith("Start", StringComparison.OrdinalIgnoreCase) || busy.StartsWith("Open", StringComparison.OrdinalIgnoreCase) || busy.StartsWith("Stop", StringComparison.OrdinalIgnoreCase))
                    return 0.65f;
            }
            return 0.45f;
        }

        public void SetApps(List<AppInfo> list) { apps = list; Invalidate(); }

        const TextFormatFlags Measure = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        int TextW(Graphics g, string t, Font f) => TextRenderer.MeasureText(g, t, f, new Size(int.MaxValue, int.MaxValue), Measure).Width;

        bool ShowFizzNotice(AppInfo a) => a.Def.Name == "Fizz" && a.Found && !a.Running;

        string NoticeTitle(AppInfo a) => a.PawnIO == false ? "Install PawnIO before you start Fizz" : "Before you start Fizz";
        string NoticeText(AppInfo a) => a.PawnIO == false
            ? "Needed for temperatures. FACEIT may block it, so close Fizz before FACEIT matches."
            : "FACEIT may block Fizz's PawnIO driver, so close Fizz before FACEIT matches.";

        int NoticeTextW(int width) => width - S(16 + 32 + 18);

        int NoticeH(Graphics g, AppInfo a, int width)
        {
            var sz = TextRenderer.MeasureText(g, NoticeText(a), fSmall, new Size(NoticeTextW(width), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return S(14) + S(22) + sz.Height + S(10) + S(44);
        }

        const int Base = 134;
        int FizzExtra(Graphics g, AppInfo a, int width) => ShowFizzNotice(a) ? NoticeH(g, a, width - S(36)) + S(18) : 0;
        int CardH(Graphics g, AppInfo a, int width) => S(Base) + FizzExtra(g, a, width) + (InfoOpen(a) ? InfoH(g, a, width - S(36)) + S(18) : 0);

        readonly HashSet<string> infoOpen = new HashSet<string>();
        bool InfoOpen(AppInfo a) => a.Def.Info != null && infoOpen.Contains(a.Def.Name);
        public void ToggleInfo(AppInfo a) { if (!infoOpen.Remove(a.Def.Name)) infoOpen.Add(a.Def.Name); Invalidate(); }
        int InfoTextW(int width) => width - S(16 + 16);
        int InfoH(Graphics g, AppInfo a, int width)
        {
            var sz = TextRenderer.MeasureText(g, a.Def.Info, fSmall, new Size(InfoTextW(width), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return S(14) + S(24) + sz.Height + S(14);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);
            hits.Clear();
            int y = S(2) - scroll, w = Width - S(12);
            foreach (var a in apps)
            {
                int h = CardH(g, a, w);
                var r = new Rectangle(0, y, w, h);
                hits.Add(Tuple.Create(r, a.Def.Name + "#card", a));
                if (y + h >= -S(4) && y <= Height + S(4)) DrawCard(g, a, r);
                y += h + S(12);
            }
            contentH = y + scroll;
            sc.DrawBar(g);
        }

        void Hit(Rectangle r, string id, AppInfo a) => hits.Add(Tuple.Create(r, a.Def.Name + "#" + id, a));
        bool uhq(AppInfo a) => Hov(a, "update");
        bool Hov(AppInfo a, string id) => hover == a.Def.Name + "#" + id;
        bool Prs(AppInfo a, string id) => downId == a.Def.Name + "#" + id;
        string hoverCard;

        void DrawCard(Graphics g, AppInfo a, Rectangle r)
        {
            if (!cardHover.TryGetValue(a.Def.Name, out var chAnim)) { chAnim = new TweenFloat(130f); cardHover[a.Def.Name] = chAnim; }
            float hcT = chAnim.Update(hoverCard == a.Def.Name ? 1f : 0f, 130f, this);
            float liftY = hcT * Math.Max(0.8f, s * 1.1f);

            var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f - liftY, r.Width - 1f, r.Height - 1f);
            Surface.DrawCard(g, rf, S(12), s, hcT);

            int x0 = r.X + S(18), top = r.Y - (int)Math.Round(liftY);

            // Icon with soft shadow
            var ir = new Rectangle(x0, top + S(18), S(44), S(44));
            for (int i = 3; i >= 1; i--)
                Surface.FillRound(g, new RectangleF(ir.X - i * 0.5f, ir.Y + S(2) + i * 0.6f, ir.Width + i, ir.Height + i * 0.4f), Theme.Shadow, S(11) + i);
            string iconKey = a.Exe ?? "builtin";
            if (a.Icon == null || a.IconFor != ir.Width || a.IconPath != iconKey)
            {
                a.Icon?.Dispose();
                a.Icon = (a.Found ? Native.ExeIcon(a.Exe, ir.Width) : null) ?? Native.BuiltInIcon(a.Def.Name, ir.Width);
                a.IconFor = ir.Width;
                a.IconPath = iconKey;
            }
            if (a.Icon != null) Theme.DrawIcon(g, a.Icon, ir, a.Found ? 1f : 0.6f);
            else
            {
                Surface.FillRound(g, ir, Theme.Field, S(11));
                TextRenderer.DrawText(g, a.Def.Name.Substring(0, 1), fLetter, ir, Theme.Sub, Ux.C);
            }

            // Name + crisp rounded status pill + version
            int nx = ir.Right + S(16);
            int nw = TextW(g, a.Def.Name, fName) + S(2);
            TextRenderer.DrawText(g, a.Def.Name, fName, new Rectangle(nx, top + S(16), nw, S(26)), Theme.Text, Ux.L);

            string state; Color pillBg, pillRim, dot, stc; bool hollow = false;
            if (!a.Found)
            {
                state = "Not installed";
                pillBg = Theme.Pill;
                pillRim = Theme.Hairline != Color.Empty ? Theme.Hairline : Color.FromArgb(24, 255, 255, 255);
                dot = Theme.Dim; stc = Theme.Sub; hollow = true;
            }
            else if (a.Running)
            {
                state = "Running" + (a.Since != null ? "  ·  " + Uptime(DateTime.Now - a.Since.Value) : "");
                pillBg = Color.FromArgb(Theme.IsLight ? 36 : 30, Theme.Accent);
                pillRim = Color.FromArgb(Theme.IsLight ? 85 : 65, Theme.AccentText);
                dot = Theme.Accent; stc = Theme.Text;
            }
            else
            {
                state = "Not running";
                pillBg = Theme.Pill;
                pillRim = Theme.Hairline != Color.Empty ? Theme.Hairline : Color.FromArgb(24, 255, 255, 255);
                dot = Theme.Sub; stc = Theme.Sub; hollow = true;
            }

            int pw = TextW(g, state, fPill) + S(30);
            int nameEnd = a.Def.Beta ? BetaTag(g, fTag, s, nx + nw + S(6), top + S(20)) : nx + nw;
            var pill = new Rectangle(nameEnd + S(12), top + S(18), pw, S(22));
            Surface.FillRound(g, pill, pillBg, pill.Height / 2f);
            Surface.StrokeRound(g, new RectangleF(pill.X + 0.5f, pill.Y + 0.5f, pill.Width - 1f, pill.Height - 1f), pillRim, pill.Height / 2f, Math.Max(1f, s));
            var dc = new PointF(pill.X + S(11), pill.Y + pill.Height / 2f);
            Theme.Disc(g, dc, S(3.5f), dot);
            if (hollow) Theme.Disc(g, dc, S(2f), pillBg);
            TextRenderer.DrawText(g, state, fPill, new Rectangle(pill.X + S(20), pill.Y, pill.Width - S(24), pill.Height), stc, Ux.L);

            if (a.Def.Info != null)
            {
                var ir2 = new Rectangle(pill.Right + S(6), pill.Y - S(1), S(24), S(24));
                bool open = InfoOpen(a), ih = Hov(a, "info");
                if (open || ih) Surface.FillRound(g, ir2, open ? Color.FromArgb(40, Theme.Accent) : Theme.Hover, ir2.Height / 2f);
                Color ic = open ? Theme.AccentText : ih ? Theme.Text : Theme.Sub;
                float cxi = ir2.X + ir2.Width / 2f, cyi = ir2.Y + ir2.Height / 2f, rr = S(7.5f);
                g.DrawEllipse(Surface.Pen(ic, Math.Max(1f, s * 1.3f)), cxi - rr, cyi - rr, rr * 2, rr * 2);
                Theme.Disc(g, new PointF(cxi, cyi - rr * 0.45f), Math.Max(0.9f, s * 1.05f), ic);
                using (var pen = new Pen(ic, Math.Max(1f, s * 1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, cxi, cyi - rr * 0.08f, cxi, cyi + rr * 0.5f);
                Hit(ir2, "info", a);
            }

            string ver = !a.Found ? "" : a.Version != null ? "v" + a.Version : "version unknown";
            int vw = ver.Length > 0 ? TextW(g, ver, fSmall) : 0;
            if (ver.Length > 0)
                TextRenderer.DrawText(g, ver, fSmall, new Rectangle(r.Right - S(18) - vw - S(2), top + S(17), vw + S(2), S(24)), Theme.Dim, Ux.R);

            if (Updater.CanUpdate(a) && a.Busy == null)
            {
                string waiting = "Updates after " + a.Def.WaitFor;
                string ut = a.Queued ? (uhq(a) ? "Cancel update" : waiting) : "Update to v" + a.Rel.Label;
                int uw = TextW(g, a.Queued ? waiting : ut, fPillSemi) + S(36);
                var ur = new Rectangle(r.Right - S(18) - vw - S(12) - uw, top + S(16), uw, S(26));
                bool uh = Hov(a, "update"), up = Prs(a, "update");
                float bounce = up ? Math.Max(1f, s * 0.8f) : 0f;
                var urf = new RectangleF(ur.X, ur.Y + bounce, ur.Width, ur.Height - bounce);
                Color ink = a.Queued ? Theme.AccentText : Theme.OnAccent;
                if (a.Queued)
                {
                    Surface.FillRound(g, urf, Color.FromArgb(uh ? 58 : 34, Theme.Accent), ur.Height / 2f);
                    Surface.StrokeRound(g, urf, Color.FromArgb(85, Theme.AccentText), ur.Height / 2f, Math.Max(1f, s));
                }
                else
                {
                    Surface.DrawAccentFill(g, urf, ur.Height / 2f, s, uh ? 1f : 0f, up ? 1f : 0f);
                }
                int byOff = (int)Math.Round(bounce);
                TextRenderer.DrawText(g, a.Queued ? "\uE823" : "\uE896", fPillIcon, new Rectangle(ur.X + S(10), ur.Y + byOff, S(14), ur.Height - byOff), ink, Ux.C);
                TextRenderer.DrawText(g, ut, fPillSemi, new Rectangle(ur.X + S(28), ur.Y + byOff, uw - S(32), ur.Height - byOff), ink, Ux.L);
                Hit(new Rectangle(ur.X, r.Y + S(16), ur.Width, ur.Height), "update", a);
            }

            // Second line
            var l2 = new Rectangle(nx, top + S(44), r.Right - S(18) - nx, S(20));
            if (a.Error != null && DateTime.Now < a.ErrorUntil)
                TextRenderer.DrawText(g, a.Error, fSmall, l2, Theme.Red, Ux.L);
            else if (a.Note != null && DateTime.Now < a.NoteUntil)
                TextRenderer.DrawText(g, a.Note, fSmall, l2, Theme.AccentText, Ux.L);
            else
            {
                string more = !a.Found ? "Not on this PC yet. Install gets it, or Locate finds your copy."
                    : a.OtherCopy != null ? "Running from another copy: " + a.OtherCopy
                    : a.Def.Highlights ?? "";
                int bw = TextW(g, a.Def.Blurb, fSmall);
                TextRenderer.DrawText(g, a.Def.Blurb, fSmall, new Rectangle(l2.X, l2.Y, bw + S(2), l2.Height), Theme.Sub, Ux.L);
                if (a.Found && a.OtherCopy == null && more.Contains("\u00b7"))
                {
                    var parts = more.Split(new[] { "\u00b7" }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
                    int room = l2.Right - (l2.X + bw + S(18));
                    while (parts.Count > 1 && TextW(g, string.Join("  \u00b7  ", parts), fSmall) > room) parts.RemoveAt(parts.Count - 1);
                    more = string.Join("  \u00b7  ", parts);
                }
                if (more.Length > 0)
                {
                    Theme.Disc(g, new PointF(l2.X + bw + S(9), l2.Y + l2.Height / 2f), S(1.5f), Theme.Dim);
                    TextRenderer.DrawText(g, more, fSmall, Rectangle.FromLTRB(l2.X + bw + S(18), l2.Y, l2.Right, l2.Bottom), Theme.Dim, Ux.L);
                }
            }

            // Divider + action row
            g.DrawLine(Surface.Pen(Theme.Divider, Math.Max(1f, s)), r.X + S(18), top + S(80), r.Right - S(18), top + S(80));
            int by = top + S(92);
            int hitBy = r.Y + S(92);
            int bx = x0;
            if (!a.Found)
            {
                if (a.Busy != null) { bx += Button(g, a, "busy", null, a.Busy, bx, by, hitBy, false, disabled: true) + S(8); }
                else
                {
                    bx += Button(g, a, "install", "\uE896", "Install", bx, by, hitBy, true) + S(8);
                    bx += Chip(g, a, "locate", Theme.GSearch, "Locate…", bx, by, hitBy) + S(4);
                    Chip(g, a, "rescan", Theme.GRefresh, "Look again", bx, by, hitBy);
                }
            }
            else
            {
                if (a.Busy != null) bx += Button(g, a, "busy", null, a.Busy, bx, by, hitBy, false, disabled: true) + S(18);
                else if (a.Running)
                {
                    bx += Button(g, a, "stop", Theme.GStop, "Stop", bx, by, hitBy, false) + S(8);
                    if (a.Def.Openable) bx += Button(g, a, "open", "\uE8A7", "Open", bx, by, hitBy, false) + S(8);
                    bx += S(10);
                }
                else bx += Button(g, a, "start", Theme.GPlay, "Start", bx, by, hitBy, true) + S(18);

                var tr = new Rectangle(bx, hitBy, 0, S(32));
                if (a.Def.HasStartup)
                {
                    bool can = a.Startup.HasValue && a.Busy == null;
                    string tl = a.Startup.HasValue ? "Start with Windows" : "Start with Windows: set in Fizz";
                    int tw = S(40) + S(10) + TextW(g, tl, fBody) + S(4);
                    tr.Width = tw;
                    var sw = new RectangleF(bx, by + S(6), S(40), S(20));
                    bool on = a.Startup == true;
                    if (!startupSwitch.TryGetValue(a.Def.Name, out var swAnim)) { swAnim = new SpringFloat(30f, 0.003f); swAnim.Snap(on ? 1f : 0f); startupSwitch[a.Def.Name] = swAnim; }
                    float swPos = swAnim.Update(on ? 1f : 0f, this);
                    bool th = Hov(a, "startup") && can;
                    bool tp = Prs(a, "startup") && can;
                    Surface.DrawSwitch(g, sw, swPos, th ? 1f : 0f, tp ? 1f : 0f, can, false, s);
                    TextRenderer.DrawText(g, tl, fBody, new Rectangle(bx + S(50), by, tw - S(50), S(32)), can ? Theme.Text : Theme.Dim, Ux.L);
                    if (can) Hit(tr, "startup", a);
                }

                var chips = new List<Tuple<string, string, string>>
                {
                    Tuple.Create("folder", Theme.GFolder, "Folder"), Tuple.Create("data", Theme.GData, "Data"),
                    Tuple.Create("log", Theme.GLog, "Log"), Tuple.Create("locate", Theme.GSearch, "Locate"),
                };
                string[] dropOrder = { "locate", "data", "log", "folder" };
                int ChipsW() => chips.Sum(c => ChipW(g, c.Item3)) + S(4) * Math.Max(0, chips.Count - 1);
                foreach (var dropId in dropOrder)
                {
                    if (chips.Count == 0 || r.Right - S(14) - ChipsW() >= tr.Right + S(10)) break;
                    chips.RemoveAll(c => c.Item1 == dropId);
                }
                int cx = r.Right - S(14) - ChipsW();
                foreach (var c in chips)
                {
                    int cw = Chip(g, a, c.Item1, c.Item2, c.Item3, cx, by, hitBy);
                    if (c.Item1 == "log" && a.RecentCrash)
                    {
                        Theme.Disc(g, new PointF(cx + cw - S(7), by + S(8)), S(4.5f), hcT > 0.5f ? Theme.TileHover : Theme.Tile);
                        Theme.Disc(g, new PointF(cx + cw - S(7), by + S(8)), S(3.2f), Theme.Red);
                    }
                    cx += cw + S(4);
                }
            }

            // Sleek rounded animated install / update progress bar along the bottom inner width of the card
            if (a.Updating || a.Busy != null)
            {
                if (!busyBar.TryGetValue(a.Def.Name, out var bb)) { bb = new SpringFloat(18f, 0.003f); bb.Snap(0.06f); busyBar[a.Def.Name] = bb; }
                float prog = bb.Update(BusyProgressTarget(a.Busy, a.Updating), this);
                float barH = Math.Max(2f, S(3f));
                var pTrack = new RectangleF(r.X + S(18), rf.Bottom - S(6), r.Width - S(36), barH);
                Surface.FillRound(g, pTrack, Theme.Bar, barH / 2f);
                Surface.FillRound(g, new RectangleF(pTrack.X, pTrack.Y, Math.Max(barH * 2f, pTrack.Width * prog), barH), Theme.Accent, barH / 2f);
            }
            else if (busyBar.TryGetValue(a.Def.Name, out var bbOld))
            {
                bbOld.Snap(0.06f);
            }

            // (i) note
            if (InfoOpen(a))
            {
                int ih2 = InfoH(g, a, r.Width - S(36));
                var nr = new Rectangle(r.X + S(18), top + S(Base) + FizzExtra(g, a, r.Width), r.Width - S(36), ih2);
                Surface.FillRound(g, nr, Theme.Note, S(10));
                Surface.StrokeRound(g, new RectangleF(nr.X + 0.5f, nr.Y + 0.5f, nr.Width - 1, nr.Height - 1), Theme.NoteEdge, S(10), Math.Max(1f, s));
                TextRenderer.DrawText(g, a.Def.InfoTitle ?? "Good to know", fH, new Rectangle(nr.X + S(16), nr.Y + S(14), nr.Width - S(32), S(22)), Theme.Text, Ux.L);
                TextRenderer.DrawText(g, a.Def.Info, fSmall, new Rectangle(nr.X + S(16), nr.Y + S(40), InfoTextW(nr.Width), ih2 - S(40)), Theme.Sub,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }

            // Fizz notice
            if (ShowFizzNotice(a))
            {
                int nh = NoticeH(g, a, r.Width - S(36));
                var nr = new Rectangle(r.X + S(18), top + S(Base), r.Width - S(36), nh);
                int hitBy2 = r.Y + S(Base) + nh - S(44);
                Surface.FillRound(g, nr, Color.FromArgb(Theme.IsLight ? 28 : 24, Theme.Accent), S(10));
                Surface.StrokeRound(g, new RectangleF(nr.X + 0.5f, nr.Y + 0.5f, nr.Width - 1, nr.Height - 1), Color.FromArgb(75, Theme.AccentText), S(10), Math.Max(1f, s));
                bool warn = a.PawnIO == false;
                TextRenderer.DrawText(g, warn ? Theme.GWarn : Theme.GInfo, fNoticeIcon, new Rectangle(nr.X + S(14), nr.Y + S(14), S(22), S(22)), Theme.AccentText, Ux.C);
                int tx = nr.X + S(48), tw2 = NoticeTextW(nr.Width);
                TextRenderer.DrawText(g, NoticeTitle(a), fH, new Rectangle(tx, nr.Y + S(14), tw2, S(22)), Theme.Text, Ux.L);
                TextRenderer.DrawText(g, NoticeText(a), fSmall, new Rectangle(tx, nr.Y + S(38), tw2, nh - S(38)), Theme.Sub,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                int bx2 = tx, by2 = nr.Bottom - S(44);
                if (a.PawnIO == false && a.PawnSetup != null)
                    bx2 += Button(g, a, "pawn", null, "Install PawnIO", bx2, by2, hitBy2, true, h: S(30)) + S(8);
                string la = "PawnIO  \u00b7  pawnio.eu", lb = "PresentMon  \u00b7  GitHub";
                if (bx2 + LinkChipW(g, la) + S(6) + LinkChipW(g, lb) > nr.Right - S(12)) { la = "PawnIO"; lb = "PresentMon"; }
                bx2 += LinkChip(g, a, "link:pawnio", la, bx2, by2, hitBy2) + S(6);
                LinkChip(g, a, "link:presentmon", lb, bx2, by2, hitBy2);
            }
        }

        static string Uptime(TimeSpan t) =>
            t.TotalMinutes < 1 ? "just started" : t.TotalHours < 1 ? (int)t.TotalMinutes + " min"
            : t.TotalDays < 1 ? (int)t.TotalHours + " h " + t.Minutes + " m" : (int)t.TotalDays + " d " + t.Hours + " h";

        int Button(Graphics g, AppInfo a, string id, string glyph, string text, int x, int y, int hitY, bool primary, bool disabled = false, int h = 0)
        {
            if (h == 0) h = S(32);
            int gw = glyph != null ? S(20) : 0;
            int w = Math.Max(S(92), TextW(g, text, fBtn) + gw + S(34));
            bool hv = !disabled && Hov(a, id);
            bool prs = !disabled && Prs(a, id);
            float bounce = prs ? Math.Max(1f, s) : 0f;
            var rf = new RectangleF(x, y + bounce, w, h - bounce);

            if (disabled)
                Surface.FillRound(g, rf, Theme.BtnOff, S(7));
            else if (primary)
                Surface.DrawAccentFill(g, rf, S(7), s, hv ? 1f : 0f, prs ? 1f : 0f);
            else
                Surface.DrawSecondaryButton(g, rf, S(7), s, hv ? 1f : 0f, prs ? 1f : 0f);

            Color fg = disabled ? Theme.Sub : primary ? Theme.OnAccent : Theme.Text;
            int tw = TextW(g, text, fBtn);
            int sx = x + (w - tw - gw) / 2;
            int ry = y + (int)Math.Round(bounce), rh = h - (int)Math.Round(bounce);
            if (glyph != null) TextRenderer.DrawText(g, glyph, fBtnIcon, new Rectangle(sx, ry, S(14), rh), fg, Ux.C);
            TextRenderer.DrawText(g, text, fBtn, new Rectangle(sx + gw, ry, tw + S(4), rh), fg, Ux.L);
            if (!disabled) Hit(new Rectangle(x, hitY, w, h), id, a);
            return w;
        }

        int LinkChipW(Graphics g, string text) => TextW(g, text, fChip) + S(40);

        int LinkChip(Graphics g, AppInfo a, string id, string text, int x, int y, int hitY)
        {
            int w = LinkChipW(g, text);
            bool hv = Hov(a, id), prs = Prs(a, id);
            float b = prs ? Math.Max(1f, s * 0.8f) : 0f;
            var r = new Rectangle(x, y + (int)Math.Round(b), w, S(30) - (int)Math.Round(b));
            Surface.DrawSecondaryButton(g, r, S(7), s, hv ? 1f : 0f, prs ? 1f : 0f, false, Theme.Chip, Theme.ChipHover, Theme.ChipEdge);
            Color c = hv ? Theme.Text : Theme.Sub;
            TextRenderer.DrawText(g, text, fChip, new Rectangle(r.X + S(12), r.Y, w - S(34), r.Height), c, Ux.L);
            TextRenderer.DrawText(g, "\uE8A7", fChipIcon, new Rectangle(r.Right - S(26), r.Y, S(16), r.Height), c, Ux.C);
            Hit(new Rectangle(x, hitY, w, S(30)), id, a);
            return w;
        }

        int ChipW(Graphics g, string text) => TextW(g, text, fChip) + S(40);

        int Chip(Graphics g, AppInfo a, string id, string glyph, string text, int x, int y, int hitY)
        {
            int w = ChipW(g, text);
            bool hv = Hov(a, id), prs = Prs(a, id);
            float b = prs ? Math.Max(1f, s * 0.8f) : 0f;
            var r = new Rectangle(x, y + (int)Math.Round(b), w, S(32) - (int)Math.Round(b));
            if (hv)
            {
                Surface.FillRound(g, r, Theme.Hover, S(7));
                if (Theme.Hairline != Color.Empty) Surface.StrokeRound(g, r, Theme.Hairline, S(7), Math.Max(1f, s));
            }
            Color c = hv ? Theme.Text : Theme.Sub;
            TextRenderer.DrawText(g, glyph, fChipIcon, new Rectangle(r.X + S(10), r.Y, S(16), r.Height), c, Ux.C);
            TextRenderer.DrawText(g, text, fChip, new Rectangle(r.X + S(30), r.Y, w - S(34), r.Height), c, Ux.L);
            Hit(new Rectangle(x, hitY, w, S(32)), id, a);
            return w;
        }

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
            string card = id == null ? null : id.Substring(0, id.IndexOf('#'));
            if (id != null && id.EndsWith("#card")) id = null;
            if (id != hover || card != hoverCard) { hover = id; hoverCard = card; Cursor = id != null ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (sc.MouseDown(e)) return;
            if (e.Button == MouseButtons.Left)
            {
                var h = HitAt(e.Location);
                string id = h?.Item2;
                if (id != null && !id.EndsWith("#card")) { downId = id; Invalidate(); }
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); sc.CaptureLost(); downId = null; }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); sc.Leave(); downId = null; if (hover != null || hoverCard != null) { hover = null; hoverCard = null; Invalidate(); } }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (downId != null) { downId = null; Invalidate(); }
            if (sc.MouseUp(e)) return;
            if (e.Button != MouseButtons.Left) return;
            var h = HitAt(e.Location);
            if (h == null || h.Item2.EndsWith("#card")) return;
            string id = h.Item2.Substring(h.Item2.IndexOf('#') + 1);
            Act?.Invoke(h.Item3, id);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            sc.Wheel(e.Delta, S(110));
        }

        public void MoveTest(Point p) => OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0));
        public void ClickTest(Point p) { OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0)); OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0)); }
        public List<Tuple<Rectangle, string, AppInfo>> HitsForTest => hits;
        public string DebugScroll => contentH + "/" + Height + "/" + scroll;
        public void BarTest(int x, int y)
        {
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, x, y, 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        }
        public void MouseWheelTest(int delta) => OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 10, 10, delta));

        protected override void OnResize(EventArgs e) { base.OnResize(e); sc.Fit(); }
    }
}

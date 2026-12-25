using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Minibar
{
    // "Keep my apps updated": the background checks and installs, the tray note, and the lines on Settings and Updates.
    partial class MainWindow
    {
        Timer bgTimer;
        readonly DateTime bgStarted = DateTime.UtcNow;
        DateTime lastAttempt = DateTime.MinValue, wokeAt = DateTime.MinValue;
        TimeSpan jitter = NewJitter();
        bool bgLooking;
        readonly List<string> round = new List<string>();                                            // updated, not yet told
        readonly HashSet<string> held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);      // needs admin: leave until the next check

        Toggle keepT, bootT;
        NoteLine keepLine, keepOffer;
        Action layoutKeep;

        // closing hides to the tray for anything that only works from there
        bool StaysInTray => st.KeepUpdated || NightModes.Any(st);

        static TimeSpan NewJitter() => TimeSpan.FromSeconds(new Random().Next(30, 300));
        bool WindowShown => Visible && WindowState != FormWindowState.Minimized;

        // ------------------------------------------------------------ the switch
        void SetKeepUpdated(bool on)
        {
            st.KeepUpdated = on;
            st.KeepOfferDone = true;
            st.Save();
            SyncKeep();
            if (!on) return;
            held.Clear();
            lastAttempt = DateTime.UtcNow;
            CheckForUpdates(false);   // also fetches what older saved releases don't have (the digest)
        }

        // the timer, the two lines and the Auto switches follow the setting
        void SyncKeep()
        {
            if (st.KeepUpdated && bgTimer == null)
            {
                bgTimer = new Timer { Interval = 30000 };
                bgTimer.Tick += (o, e) => BgTick();
                bgTimer.Start();
            }
            else if (!st.KeepUpdated && bgTimer != null) { bgTimer.Stop(); bgTimer.Dispose(); bgTimer = null; }
            if (keepT != null) keepT.On = st.KeepUpdated;
            layoutKeep?.Invoke();
            ulist?.Invalidate();
        }

        void SetStartWithWindows(bool on)
        {
            try { TrayStartup.Set(on, Application.ExecutablePath); } catch (Exception ex) { Log.Crash(ex); }
            if (bootT != null) bootT.On = TrayStartup.IsOn;
            layoutKeep?.Invoke();
        }

        // ------------------------------------------------------------ the background round
        void BgTick()
        {
            try
            {
                if (!st.KeepUpdated || bgLooking || checking || windowClosing || closeWhenDone || IsDisposed) return;
                var now = DateTime.UtcNow;
                if (AutoRules.CheckDue(now, bgStarted, st.LastCheck, lastAttempt, wokeAt, jitter))
                {
                    lastAttempt = now;
                    jitter = NewJitter();
                    CheckForUpdates(false);
                    return;
                }
                if (Volatile.Read(ref workers) > 0 || self.Updating || selfAfterAll || updateQueue.Count > 0 || apps.Any(a => a.Updating)) return;
                foreach (var a in apps) if (a.Exe != null) Apps.ReadVersion(a, false);   // it may have updated itself
                var waiting = apps.Where(a => !a.Queued && !held.Contains(a.Def.Name) && AutoRules.Eligible(st, a)).ToList();
                bool selfToo = AutoRules.Eligible(st, self);
                if (waiting.Count == 0 && !selfToo) { FlushRound(); return; }
                bool shown = WindowShown, flyoutOpen = flyout != null && flyout.Visible;
                bgLooking = true;
                Task.Run(() =>
                {
                    AppInfo pick = null;
                    bool selfNow = false;
                    try
                    {
                        pick = waiting.FirstOrDefault(a => { var pids = Apps.PidsNow(a); return MayNow(a, pids.Count > 0, pids); });
                        if (pick == null && selfToo && !flyoutOpen) selfNow = MaySelfNow(shown);
                    }
                    catch (Exception ex) { Log.Crash(ex); }
                    Ui(() =>
                    {
                        bgLooking = false;
                        if (!st.KeepUpdated || closeWhenDone || Volatile.Read(ref workers) > 0) return;
                        if (pick != null) BackgroundInstall(pick);
                        else if (selfNow) BackgroundSelfUpdate();
                        else FlushRound();
                    });
                });
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // may this app be closed and updated right now? (off the UI thread: listening for sound takes a moment)
        static bool MayNow(AppInfo a, bool running, List<int> pids)
        {
            if (!running) return true;
            if (!Apps.QuietOk(a, pids)) return false;
            bool busy = a.Def.WaitForWork && Native.DescendantsOf(pids).Count > 0;
            var idle = Presence.Idle();
            bool ask = !busy && idle >= AutoRules.AwayAfter;
            bool full = ask && Presence.Fullscreen();
            bool sound = ask && !full && Presence.SoundPlaying();
            return AutoRules.MayInstall(running, idle, full, sound, busy);
        }

        static bool MaySelfNow(bool shown)
        {
            var idle = Presence.Idle();
            bool ask = shown && idle >= AutoRules.AwayAfter;
            bool full = ask && Presence.Fullscreen();
            bool sound = ask && !full && Presence.SoundPlaying();
            return AutoRules.MaySelf(shown, idle, full, sound);
        }

        void BackgroundInstall(AppInfo a)
        {
            if (a.Updating || a.Busy != null || !AutoRules.Eligible(st, a)) return;
            a.Updating = true;
            a.Busy = "Waiting…";
            a.Error = null;
            list.Invalidate(); ulist.Invalidate();
            string tag = a.Rel.Tag, name = a.Def.Name;
            RunWorker("Minibar background update " + name,
                () => Updater.Install(a, msg => Ui(() => { a.Busy = msg; list.Invalidate(); ulist.Invalidate(); }), true,
                    (running, pids) => st.KeepUpdated && !st.NoAuto.Contains(name) && !closeWhenDone && MayNow(a, running, pids)),
                err =>
                {
                    a.Busy = null;
                    a.Updating = false;
                    Apps.ReadVersion(a, true);
                    a.Icon?.Dispose(); a.Icon = null;
                    Outcome(a, tag, err);
                    if (err == null) round.Add(name);
                    RefreshBackups();
                    Rescan();
                    ulist.Invalidate();
                    UpdateCheckedText();
                    if (!(err is NotNowException)) BgTick();   // the next one of this round
                });
        }

        // what a background install leaves behind: nothing, a reason on the row, or a version not to try again
        void Outcome(AppInfo a, string tag, Exception err)
        {
            string name = a.Def.Name;
            if (err is NeedsAdminException) held.Add(name);
            if (err is NotNowException) return;
            if (err == null) { st.Skip.Remove(name); st.Fails.Remove(name); }
            else
            {
                Log.Crash(err);
                if (err is UpdateCrashedException) st.Skip[name] = tag;
                AutoRules.Failed(st, name, tag, err.Message);
                a.Error = err.Message;
                a.ErrorUntil = DateTime.MaxValue;
            }
            st.Save();
        }

        // the reason stays on the row (also after a restart) until that version goes in or a newer one appears
        void ShowFailReasons()
        {
            foreach (var a in AllRows)
            {
                if (a.Rel?.Tag != null && Updater.State(a) == UpdState.Available && AutoRules.Fail(st, a.Def.Name, a.Rel.Tag, out _, out _, out string why))
                { a.Error = why; a.ErrorUntil = DateTime.MaxValue; }
                else if (a.ErrorUntil == DateTime.MaxValue) { a.Error = null; a.ErrorUntil = DateTime.MinValue; }
            }
        }

        // Minibar last; it comes back hidden in the tray
        void BackgroundSelfUpdate()
        {
            if (self.Updating || !AutoRules.Eligible(st, self)) return;
            self.Updating = true;
            self.Busy = "Downloading…";
            self.Error = null;
            ulist.Invalidate();
            string tag = self.Rel.Tag;
            round.Add(self.Def.Name);
            SaveRound();   // the new Minibar shows the note
            Updater.SelfArgsExtra = " " + TrayRules.HiddenArg;
            RunWorker("Minibar background self-update",
                () => Updater.SelfUpdate(self, msg => Ui(() => { self.Busy = msg; ulist.Invalidate(); }), () =>
                {
                    var now = (Tuple<bool, bool>)Invoke(new Func<Tuple<bool, bool>>(() =>
                        Tuple.Create(st.KeepUpdated && !closeWhenDone && (flyout == null || !flyout.Visible), WindowShown)));
                    return now.Item1 && MaySelfNow(now.Item2);
                }),
                err =>
                {
                    self.Updating = false;
                    self.Busy = null;
                    if (err == null) { closeWhenDone = false; Close(); return; }
                    st.UpdateNote = string.Join(",", st.UpdateNote.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(n => n != self.Def.Name));
                    Outcome(self, tag, err);
                    st.Save();
                    ulist.Invalidate();
                    ShowNote();
                });
        }

        // ------------------------------------------------------------ one tray note per round
        void SaveRound()
        {
            if (round.Count == 0) return;
            st.UpdateNote = string.Join(",", st.UpdateNote.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Concat(round).Distinct());
            round.Clear();
            st.Save();
        }

        void FlushRound()
        {
            if (round.Count == 0) return;
            SaveRound();
            ShowNote();
        }

        // only while the tray icon is showing; otherwise it waits in settings.ini for the next time Minibar opens
        void ShowNote()
        {
            if (st.UpdateNote.Length == 0 || tray == null || !tray.Visible) return;
            string text = AutoRules.RoundText(st.UpdateNote.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            st.UpdateNote = "";
            st.Save();
            if (text != null) tray.ShowBalloonTip(10000, "Minibar", text, ToolTipIcon.None);
        }

        // opened with a note still waiting: borrow a tray icon long enough to show it
        void ShowNoteOnOpen()
        {
            if (st.UpdateNote.Length == 0) return;
            try
            {
                EnsureTray();
                tray.Visible = true;
                ShowNote();
                var t = new Timer { Interval = 15000 };
                t.Tick += (o, e) => { t.Stop(); t.Dispose(); UpdateTray(); };
                t.Start();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }
    }

    // one line in a card: centred text, then its buttons, the whole group centred
    class NoteLine : MbControl
    {
        readonly Font f;
        readonly List<FlatBtn> buttons = new List<FlatBtn>();
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        string line = "";
        Rectangle textRect;

        public NoteLine(float scale) : base(scale) { f = Theme.Ui(9f); Height = S(44); }

        public string Line { get => line; set { line = value; Arrange(); } }

        public FlatBtn Add(string text, int width, bool primary, Action click)
        {
            var b = new FlatBtn(text, s, primary) { Size = new Size(S(width), S(30)) };
            b.Click += (o, e) => click();
            buttons.Add(b);
            Controls.Add(b);
            Arrange();
            return b;
        }

        public void ShowButtons(bool on) { foreach (var b in buttons) b.Visible = on; showButtons = on; Arrange(); }
        bool showButtons = true;

        void Arrange()
        {
            var shown = showButtons ? buttons : new List<FlatBtn>();
            int bw = shown.Sum(b => b.Width + S(8));
            int tw = Math.Min(TextRenderer.MeasureText(line, f, new Size(int.MaxValue, int.MaxValue), Flags).Width + S(4), Math.Max(0, Width - bw - S(24)));
            int gap = shown.Count > 0 ? S(4) : 0;
            int x = Math.Max(S(8), (Width - tw - bw - gap) / 2);
            textRect = new Rectangle(x, 0, tw, Height);
            x += tw + gap;
            foreach (var b in shown) { b.Location = new Point(x + S(8), (Height - b.Height) / 2); x += b.Width + S(8); }
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            if (Width <= 0 || Height <= 0) return;
            Surface.DrawCard(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), S(10), s, 0f, false, Theme.Tile, Theme.Hairline != Color.Empty ? Theme.Hairline : Theme.TileEdge);
            foreach (var b in buttons) if (b.BackColor != Theme.Tile) b.BackColor = Theme.Tile;
            TextRenderer.DrawText(g, line, f, textRect, Theme.Sub, Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing) { if (disposing) f.Dispose(); base.Dispose(disposing); }
    }
}

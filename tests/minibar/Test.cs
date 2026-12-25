using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Minibar;

static partial class Test
{
    static int fails, checks;
    static void Ok(bool c, string what) { checks++; if (!c) { fails++; Console.WriteLine("FAIL " + what); } else Console.WriteLine("ok   " + what); }
    // a running app gets closed, updated and started again (Linux stand-ins: a "Pulp" process, taskkill.exe + xdg-open shims)
    static int E2E(string root)
    {
        var fake = Process.Start(new ProcessStartInfo(Path.Combine(root, "shim", "Pulp"), "600") { UseShellExecute = false });
        Thread.Sleep(400);
        var a = new AppInfo(Catalog.All.First(x => x.Name == "Pulp")) { Exe = Path.Combine(root, "app", "Pulp.exe") };
        a.Pids = Apps.PidsNow(a); a.Running = a.Pids.Count > 0;
        Ok(a.Running, "fake Pulp is running (pid " + string.Join(",", a.Pids) + ")");
        Ok(!Apps.BusyWithWork(a), "Pulp doesn't wait: the update goes ahead");
        a.Rel = new Release { Repo = "pulp", Tag = "v1.1", AssetUrl = "https://example/Pulp-1.1.zip", AssetName = "Pulp-1.1.zip" };
        Updater.DownloadOverride = (u, dir, pct) => { var f = Path.Combine(dir, "Pulp-1.1.zip"); File.Copy(Path.Combine(root, "Pulp-1.1.zip"), f); return f; };
        Updater.ExtractOverride = (zip, dir) => { using (var p = Process.Start("unzip", "-q -o \"" + zip + "\" -d \"" + dir + "\"")) { p.WaitForExit(); return p.ExitCode == 0; } };
        var msgs = new List<string>();
        Updater.Install(a, m => msgs.Add(m));
        Ok(fake.WaitForExit(3000), "the running Pulp was closed");
        Ok(msgs.Contains("Closing Pulp…"), "it said it was closing Pulp (" + string.Join(" / ", msgs) + ")");
        Ok(Apps.VersionText(a.Exe) == "1.1", "Pulp.exe is now 1.1 (" + Apps.VersionText(a.Exe) + ")");
        Ok(File.ReadAllText(Path.Combine(root, "app", "settings.ini")).Trim() == "keep=1", "its settings.ini was kept");
        Thread.Sleep(2500);   // the restarted app writes its args on its own time
        string log = File.Exists(Path.Combine(root, "log.txt")) ? File.ReadAllText(Path.Combine(root, "log.txt")) : "";
        Ok(log.Contains("taskkill") && log.IndexOf("taskkill") < log.IndexOf("started"), "closed before it was started again");
        Ok(log.Contains("started") && log.Contains("--tray"), "started again the way it runs (--tray): " + log.Replace("\n", " | "));
        Ok(Updater.LatestBackup(a) != null, "the old version was kept for Restore");

        // a second update while it's not running: no close, no restart
        File.WriteAllText(Path.Combine(root, "log.txt"), "");
        a.Pids = Apps.PidsNow(a); a.Running = false;
        msgs.Clear();
        File.Copy(Path.Combine(root, "v1.0", "Pulp.exe"), a.Exe, true);
        Updater.Install(a, m => msgs.Add(m));
        Ok(!msgs.Contains("Closing Pulp…") && File.ReadAllText(Path.Combine(root, "log.txt")).Length == 0, "a closed app is updated without starting it");
        Console.WriteLine(checks + " checks, " + fails + " failed");
        return fails == 0 ? 0 : 1;
    }

    static byte[] FakeExe(byte fill) { var b = new byte[4096]; for (int i = 0; i < b.Length; i++) b[i] = fill; b[0] = 0x4D; b[1] = 0x5A; return b; }
    static string Ls(string dir) => string.Join(", ", Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x));

    // 1.7.2: renamed exes, self-update undo, loose folders, zip temp folders, rollback skip, restore cleanup, startup
    static void Fixes172(string tmpHome)
    {
        // not under Temp: Minibar now (rightly) treats anything in Temp as a zip's throwaway copy
        string home = Path.Combine(Path.GetDirectoryName(typeof(Test).Assembly.Location), "fixes-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(home);
        Ok(!Apps.InTemp(home), "test folder is outside Temp (" + home + ")");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(home, "local"));
        string real = typeof(Test).Assembly.Location;   // a real exe with a version resource (ProductName MinibarTests)
        string minibar = Path.Combine(Path.GetDirectoryName(real), "Minibar.exe");
        if (!File.Exists(minibar)) minibar = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(real), "..", "..", "..", "..", "..", "src", "bin", "Release", "net48", "Minibar.exe"));
        Ok(File.Exists(minibar), "a built Minibar.exe to test with (" + minibar + ")");

        // --- self-update keeps the real name and never touches a loose folder's other files
        string dl = Path.Combine(home, "Downloads"); Directory.CreateDirectory(dl);
        string mine = Path.Combine(dl, "Minibar (1).exe"); File.Copy(minibar, mine, true);
        File.WriteAllText(Path.Combine(dl, "README.txt"), "his own readme");
        Updater.DownloadOverride = (u, dir, pct) => { var f = Path.Combine(dir, "Minibar-9.9.zip"); File.WriteAllText(f, "PK"); return f; };
        Updater.ExtractOverride = (zip, dir) =>
        {
            var d = Path.Combine(dir, "Minibar"); Directory.CreateDirectory(d);
            File.WriteAllBytes(Path.Combine(d, "Minibar.exe"), FakeExe(7));
            File.WriteAllText(Path.Combine(d, "Minibar.exe.config"), "<configuration/>");
            File.WriteAllText(Path.Combine(d, "README.txt"), "MINIBAR README");
            return true;
        };
        string started = null;
        Updater.SelfStartOverride = (exe, args) => started = exe;
        Release R(string app) => new Release { Repo = app.ToLowerInvariant(), Tag = "v9.9", AssetUrl = "https://example/x.zip", AssetName = app + "-9.9.zip" };
        var self = new AppInfo(Catalog.Minibar) { Exe = mine, Rel = R("Minibar") };
        try { Updater.SelfUpdate(self, m => { }); } catch (Exception ex) { Ok(false, "self-update threw: " + ex.Message); }
        Ok(started == mine && File.ReadAllBytes(mine).SequenceEqual(FakeExe(7)), "renamed Minibar (1).exe: new version written under its own name and started (" + Path.GetFileName(started) + ")");
        Ok(File.ReadAllText(Path.Combine(dl, "README.txt")) == "his own readme", "a loose Minibar never overwrites README.txt beside it");
        Ok(!File.Exists(Path.Combine(dl, "Minibar.exe")) && !File.Exists(mine + ".config"), "no extra Minibar.exe / .config dropped in Downloads (" + Ls(dl) + ")");

        // a start that fails puts everything back
        File.Copy(minibar, mine, true);
        foreach (var f in Directory.GetFiles(dl, "Minibar.old*.exe")) File.Delete(f);
        byte[] before = File.ReadAllBytes(mine);
        Updater.SelfStartOverride = (exe, args) => { throw new System.ComponentModel.Win32Exception(2); };
        bool threw = false;
        try { Updater.SelfUpdate(self, m => { }); } catch { threw = true; }
        Ok(threw && File.ReadAllBytes(mine).SequenceEqual(before) && !Directory.GetFiles(dl, "Minibar.old*.exe").Any(), "failed start: the old Minibar is back under its name, no .old left (" + Ls(dl) + ")");

        // in Minibar's own folder the README comes along
        string own = Path.Combine(home, "Apps", "Minibar"); Directory.CreateDirectory(own);
        string ownExe = Path.Combine(own, "Minibar.exe"); File.Copy(minibar, ownExe, true);
        Updater.SelfStartOverride = (exe, args) => started = exe;
        try { Updater.SelfUpdate(new AppInfo(Catalog.Minibar) { Exe = ownExe, Rel = R("Minibar") }, m => { }); } catch (Exception ex) { Ok(false, "own-folder self-update threw: " + ex.Message); }
        Ok(File.Exists(Path.Combine(own, "README.txt")) && File.Exists(ownExe + ".config"), "Minibar's own folder gets README + config (" + Ls(own) + ")");

        // --- which files are the app
        var pulpDef = Catalog.All.First(x => x.Name == "Pulp");
        var juiceDef = Catalog.All.First(x => x.Name == "Juice");
        string ren = Path.Combine(home, "ren"); Directory.CreateDirectory(ren);
        string mb2 = Path.Combine(ren, "Minibar (2).exe"); File.Copy(minibar, mb2, true);
        Ok(Apps.IsAppExe(mb2, Catalog.Minibar), "a renamed exe is recognised by its version resource");
        string notPulp = Path.Combine(ren, "Pulp (2).exe"); File.Copy(minibar, notPulp, true);
        Ok(!Apps.IsAppExe(notPulp, pulpDef), "an exe that says it's something else isn't taken for Pulp");
        string juice2 = Path.Combine(ren, "Juice (2).exe"); File.WriteAllBytes(juice2, FakeExe(1));
        Ok(Apps.IsAppExe(juice2, juiceDef), "no version resource (Juice): a download-style name is enough");
        string juiceOther = Path.Combine(ren, "Juicer.exe"); File.WriteAllBytes(juiceOther, FakeExe(1));
        Ok(!Apps.IsAppExe(juiceOther, juiceDef), "but not any name that starts with Juice");
        string oldOne = Path.Combine(ren, "Juice.old.exe"); File.WriteAllBytes(oldOne, FakeExe(1));
        Ok(!Apps.IsAppExe(oldOne, juiceDef), "an .old exe still never counts");
        var js = new Settings(); js.Seen["Juice"] = juice2;
        var ja = new AppInfo(juiceDef); Apps.Locate(ja, js, null);
        Ok(ja.Exe == juice2, "a renamed Juice (2).exe is found (" + ja.Exe + ")");

        // --- an app's own updater swaps its exe in place: Minibar reads the version from the exe every time, never a remembered one
        {
            string sd = Path.Combine(home, "SelfUpdated"); Directory.CreateDirectory(sd);
            string se = Path.Combine(sd, "Pulp.exe"); File.Copy(minibar, se, true);
            var sa = new AppInfo(pulpDef) { Exe = se };
            Apps.ReadVersion(sa, true);
            string verBefore = sa.Version;
            Ok(verBefore != null && !Apps.ReadVersion(sa, false), "an unchanged exe keeps its version without re-reading");
            string notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
            File.Copy(notepad, se, true);   // what Blend's updater does: same path, new exe
            Ok(Apps.ReadVersion(sa, false) && sa.Version != verBefore, "exe replaced in place: next check shows the new version (" + verBefore + " -> " + sa.Version + ")");
            sa.Rel = new Release { Repo = "pulp", Tag = "v" + sa.Version, AssetUrl = "https://example/x.zip", AssetName = "Pulp-x.zip" };
            Ok(Updater.State(sa) == UpdState.UpToDate, "no update is offered for the version that is already on disk");
            sa.Version = verBefore;   // a stale remembered value must not survive a forced re-read (an app exit)
            Apps.ReadVersion(sa, true);
            Ok(sa.Version != verBefore, "a forced re-read replaces a stale version");
        }
        // --- icons exist whichever page paints first (Updates tab before Apps tab used to leave a bare letter)
        {
            var ia = new AppInfo(pulpDef);
            Ok(Apps.EnsureCardIcon(ia, 36) && ia.Icon != null, "Updates page makes the icon itself, with no Apps page paint first");
            var first = ia.Icon; Apps.EnsureCardIcon(ia, 36);
            Ok(ReferenceEquals(first, ia.Icon), "a ready icon is reused, not rebuilt");
            ia.Icon.Dispose(); ia.Icon = null;
            Ok(Apps.EnsureCardIcon(ia, 36), "an icon dropped after an update comes back on the next paint");
        }
        // --- version normalising: v prefix, trailing .0, BETA and other suffixes all compare equal
        {
            bool Same(string a1, string b1) { var x = Updater.ParseVersion(a1); var y = Updater.ParseVersion(b1); return x != null && x.CompareTo(y) == 0; }
            Ok(Same("v1.10.0", "1.10.0.0"), "v prefix and trailing .0 are ignored");
            Ok(Same("1.10", "1.10.0.0"), "1.10 is 1.10.0.0");
            Ok(Same("Blend 1.10.0 BETA", "1.10.0"), "a BETA label is ignored");
            Ok(Same("v1.10.0-beta2", "1.10.0.0"), "a -beta suffix is ignored");
            Ok(Same("Build 7 v1.2", "1.2"), "the first dotted number is the version");
            Ok(Updater.ParseVersion("1.10.0").CompareTo(Updater.ParseVersion("1.9.0")) > 0, "numeric, not text: 1.10 is newer than 1.9");
            Ok(Updater.ParseVersion("v2").CompareTo(Updater.ParseVersion("1.99.99")) > 0, "a bare major number works");
            Ok(Updater.ParseVersion("beta") == null && Updater.ParseVersion("") == null, "no number means no version");
        }

        // --- an update of a renamed app replaces that file, and Restore puts it back
        string pd = Path.Combine(home, "PulpApp"); Directory.CreateDirectory(pd);
        string pulp2 = Path.Combine(pd, "Pulp (2).exe"); File.WriteAllBytes(pulp2, FakeExe(2));
        Updater.ExtractOverride = (zip, dir) => { var d = Path.Combine(dir, "Pulp"); Directory.CreateDirectory(d); File.WriteAllBytes(Path.Combine(d, "Pulp.exe"), FakeExe(3)); return true; };
        Updater.DownloadOverride = (u, dir, pct) => { var f = Path.Combine(dir, "Pulp-9.9.zip"); File.WriteAllText(f, "PK"); return f; };
        var pa = new AppInfo(pulpDef) { Exe = pulp2, Rel = R("Pulp") };
        try { Updater.Install(pa, m => { }); } catch (Exception ex) { Ok(false, "renamed update threw: " + ex.Message); }
        Ok(File.ReadAllBytes(pulp2).SequenceEqual(FakeExe(3)) && !File.Exists(Path.Combine(pd, "Pulp.exe")), "Pulp (2).exe itself is updated, no second Pulp.exe (" + Ls(pd) + ")");
        try { Updater.Rollback(pa, m => { }); } catch (Exception ex) { Ok(false, "rollback threw: " + ex.Message); }
        Ok(File.ReadAllBytes(pulp2).SequenceEqual(FakeExe(2)) && !File.Exists(Path.Combine(pd, "Pulp.exe")), "Restore puts the old Pulp (2).exe back (" + Ls(pd) + ")");

        // --- opened inside a zip (Explorer's temp copy): apps go to %LOCALAPPDATA%\Programs, never Temp
        string zipped = Path.Combine(Path.GetTempPath(), "Temp1_Minibar-1.7.2.zip", "Minibar", "Minibar.exe");
        Ok(Apps.InTemp(zipped) && !Apps.InTemp(ownExe), "a copy in Temp is noticed, a normal folder isn't");
        Ok(Apps.AppsHome(zipped) == Apps.ProgramsDir, "apps from a zipped Minibar go to Programs (" + Apps.AppsHome(zipped) + ")");
        bool zipThrew = false;
        try { Updater.SelfUpdate(new AppInfo(Catalog.Minibar) { Exe = zipped, Rel = R("Minibar") }, m => { }); } catch { zipThrew = true; }
        Ok(zipThrew, "a zipped Minibar doesn't update itself into Temp");

        // --- skip.<App>= survives save/load
        var sk = new Settings(); sk.Skip["Pulp"] = "v9.9"; sk.Save();
        Ok(Settings.Load().Skip.TryGetValue("Pulp", out var sv) && sv == "v9.9", "skip.Pulp survives save/load");

        // --- a restore only ever deletes its own unpack folder
        string precious = Path.Combine(Updater.Root, "backup"); Directory.CreateDirectory(precious);
        File.WriteAllText(Path.Combine(precious, "keep.txt"), "x");
        SettingsBackup.Discard(new SettingsBackup.Contents { Root = precious, Dir = precious });
        Ok(File.Exists(Path.Combine(precious, "keep.txt")), "restore cleanup never deletes the update backups");
        string unpack = Path.Combine(Updater.Root, "restore-123"); Directory.CreateDirectory(Path.Combine(unpack, "backup"));
        SettingsBackup.Discard(new SettingsBackup.Contents { Root = unpack, Dir = Path.Combine(unpack, "backup") });
        Ok(!Directory.Exists(unpack), "its own restore- folder is removed");

        // --- start with Windows: registry work returns what settings should remember (sandboxed key)
        var pon = new AppInfo(pulpDef) { Exe = pulp2 };
        string runKey = @"Software\Minibar-Sandbox\Run";
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKey)) k.SetValue("Pulp", "\"" + pulp2 + "\" --tray --custom");
        var off = Apps.SetStartup(pon, null, false);
        Ok(off != null && off.Item1 && off.Item2.Contains("--custom") && Apps.RunValue("Pulp") == null, "off: the app's own command is handed back to keep");
        var on = Apps.SetStartup(pon, off.Item2, true);
        Ok(on != null && !on.Item1 && (Apps.RunValue("Pulp") ?? "").Contains("--custom"), "on: the kept command goes back exactly");
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKey)) k.DeleteValue("Pulp", false);

        Updater.DownloadOverride = null; Updater.ExtractOverride = null; Updater.SelfStartOverride = null;
        try { Directory.Delete(home, true); } catch { }
    }

    // offscreen renders of every page (xvfb-run mono MinibarTests.exe render <dir>), with made-up app states.
    // Mono doesn't draw memory-loaded fonts in controls, so this uses the installed Lexend (copy the TTFs to ~/.fonts).
    static int Render(string outDir)
    {
        Directory.CreateDirectory(outDir);
        string home = Path.Combine(Path.GetTempPath(), "mbrender-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(home, "cfg"));
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(home, "local"));
        Directory.CreateDirectory(Settings.Dir);
        File.WriteAllText(Settings.FilePath, "checkupdates=0\nstartmenu=0\n");
        AppFonts.UseInstalled("Lexend Medium", "Lexend");
        Native.IconSource = (path, size) => Native.BuiltInIcon(Path.GetFileNameWithoutExtension(path).Split(' ')[0], size);

        var st = Settings.Load();
        var w = new MainWindow(st) { StartPosition = System.Windows.Forms.FormStartPosition.Manual, Location = new System.Drawing.Point(-4000, -4000) };
        w.Show(); System.Windows.Forms.Application.DoEvents();

        // made-up states: every kind of card and row
        foreach (var a in w.AppsForTest)
        {
            if (a.Def.Name == "Juice") { a.Exe = null; a.Version = null; continue; }   // not installed
            string exe = Path.Combine(home, "apps", a.Def.Name, a.Def.Name + ".exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)); File.WriteAllBytes(exe, FakeExe(1));
            a.Exe = exe; a.Version = "1.3"; a.Startup = true;
        }
        Func<string, AppInfo> A = n => w.AppsForTest.First(x => x.Def.Name == n);
        var rel = new Func<string, Release>(n => new Release { Repo = n.ToLowerInvariant(), Tag = "v1.4.2", AssetUrl = "https://x/" + n + ".zip", AssetName = n + ".zip", Published = "2026-11-20" });
        var pulp = A("Pulp"); pulp.Running = true; pulp.Since = DateTime.Now.AddHours(-3).AddMinutes(-12); pulp.Pids = new List<int> { 1 }; pulp.Rel = rel("Pulp");
        var echoa = A("Echoa"); echoa.Running = true; echoa.Since = DateTime.Now.AddMinutes(-40); echoa.Pids = new List<int> { 2 };
        echoa.Rel = new Release { Repo = "echoa", Tag = "v1.3", Published = "2026-11-01" }; echoa.Backup = home; echoa.BackupLabel = "v1.2.5";
        var pour = A("Pour"); pour.Running = true; pour.Since = DateTime.Now.AddDays(-1).AddHours(-2); pour.Pids = new List<int> { 3 }; pour.Rel = rel("Pour"); pour.Queued = true;
        var fizz = A("Fizz"); fizz.Running = false; fizz.PawnIO = false; fizz.PawnSetup = "PawnIO_setup.exe"; fizz.Startup = null; fizz.StartupNote = "Set up from Fizz itself the first time.";
        fizz.Error = "Fizz didn't close."; fizz.ErrorUntil = DateTime.Now.AddMinutes(5);
        w.SelfForTest.Rel = new Release { Repo = "minibar", Tag = "v1.7.2", Published = "2026-11-23" };
        foreach (var a in w.AppsForTest) a.Icon = null;

        void Shot(string name, int page, int width)
        {
            w.ShowPageForTest(page);
            w.ClientSize = new System.Drawing.Size(width, w.ClientSize.Height);
            System.Windows.Forms.Application.DoEvents();
            foreach (var a in w.AppsForTest) { if (a.Def.Name == "Pulp" || a.Def.Name == "Echoa" || a.Def.Name == "Pour") a.Running = true; }
            using (var bmp = new System.Drawing.Bitmap(w.ClientSize.Width, w.ClientSize.Height))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    // Mono's Form.DrawToBitmap leaves the page panels out: paint the form, then each visible child
                    typeof(MainWindow).GetMethod("OnPaint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        .Invoke(w, new object[] { new System.Windows.Forms.PaintEventArgs(g, new System.Drawing.Rectangle(System.Drawing.Point.Empty, bmp.Size)) });
                    // and Mono's Control.DrawToBitmap leaves children out too: draw every visible control, back to front
                    void Draw(System.Windows.Forms.Control c, System.Drawing.Point at)
                    {
                        if (!c.Visible || c.Width <= 0 || c.Height <= 0) return;
                        using (var cb = new System.Drawing.Bitmap(c.Width, c.Height)) { c.DrawToBitmap(cb, new System.Drawing.Rectangle(System.Drawing.Point.Empty, c.Size)); g.DrawImage(cb, at); }
                        for (int i = c.Controls.Count - 1; i >= 0; i--)
                        {
                            var k = c.Controls[i];
                            Draw(k, new System.Drawing.Point(at.X + k.Left, at.Y + k.Top));
                        }
                    }
                    for (int i = w.Controls.Count - 1; i >= 0; i--) Draw(w.Controls[i], w.Controls[i].Location);
                }
                bmp.Save(Path.Combine(outDir, name + ".png"));
            }
        }
        // the whole card list at once (the Fizz card with its notice is below the fold)
        void Cards(string name, int width)
        {
            var l = w.ListForTest;
            var old = l.Size;
            l.Size = new System.Drawing.Size(width, 1400);
            foreach (var a in w.AppsForTest) { if (a.Def.Name == "Pulp" || a.Def.Name == "Echoa" || a.Def.Name == "Pour") a.Running = true; }
            using (var bmp = new System.Drawing.Bitmap(l.Width, l.Height))
            {
                l.DrawToBitmap(bmp, new System.Drawing.Rectangle(System.Drawing.Point.Empty, bmp.Size));
                bmp.Save(Path.Combine(outDir, name + ".png"));
            }
            l.Size = old;
        }
        int normal = w.ClientSize.Width, narrow = w.MinimumSize.Width - (w.Width - w.ClientSize.Width);
        Shot("1-apps", 0, normal);
        Shot("2-updates", 1, normal);
        Shot("3-settings", 3, normal);
        Cards("4-cards", w.ListForTest.Width);
        Shot("5-apps-narrow", 0, narrow);
        Shot("6-updates-narrow", 1, narrow);
        Shot("7-settings-narrow", 3, narrow);
        Cards("8-cards-narrow", w.ListForTest.Width);
        fizz.PawnIO = true; fizz.Error = null;
        Cards("9-cards-pawnio-installed", w.ListForTest.Width);
        w.Dispose();
        try { Directory.Delete(home, true); } catch { }
        return 0;
    }

    static string Rel(params string[] names) =>
        "{\"tag_name\":\"v1.6.4\",\"published_at\":\"2026-11-22T16:00:00Z\",\"assets\":[" +
        string.Join(",", names.Select(n => "{\"name\":\"" + n + "\",\"browser_download_url\":\"https://github.com/iiiPingo/minibar/releases/download/v1.6.4/" + n + "\"}")) + "]}";

    static int Main(string[] args)
    {
        MainWindow.LiveBrightnessSources = false;      // never read the real built-in panel
        DisplayService.NoHardwareWritesForTest = true; // never change a real screen
        DisplayService.NoHardwareScansForTest = true;
        if (args.Length > 0 && args[0] == "auto") return Auto();
        if (args.Length > 0 && args[0] == "night") return Night();
        if (args.Length > 1 && args[0] == "e2e") return E2E(args[1]);
        if (args.Length > 1 && args[0] == "render") return Render(args[1]);

        // Pour waits only while something it started is still running (console hosts don't count)
        var procs = new List<Tuple<int, int, string>> {
            Tuple.Create(10, 1, "Pour.exe"), Tuple.Create(11, 10, "conhost.exe"), Tuple.Create(12, 10, "yt-dlp.exe"),
            Tuple.Create(13, 12, "ffmpeg.exe"), Tuple.Create(14, 12, "conhost.exe"), Tuple.Create(20, 1, "Pulp.exe") };
        var d = Native.Descendants(procs, new[] { 10 });
        Ok(d.Count == 2 && d.Contains("yt-dlp.exe") && d.Contains("ffmpeg.exe"), "Pour's downloads found (" + string.Join(",", d) + ")");
        Ok(Native.Descendants(procs.Where(x => x.Item3 != "yt-dlp.exe" && x.Item3 != "ffmpeg.exe").ToList(), new[] { 10 }).Count == 0, "an idle Pour (console host only) doesn't wait");
        Ok(Native.Descendants(procs, new[] { 20 }).Count == 0, "other apps have nothing to wait for");
        Ok(Native.Descendants(new List<Tuple<int, int, string>> { Tuple.Create(5, 5, "x.exe") }, new[] { 5 }).Count == 0, "a self-parented entry can't loop");
        var pulpDef = Catalog.All.First(x => x.Name == "Pulp");
        Ok(!pulpDef.WaitForWork && Catalog.All.Where(x => x.WaitForWork).Select(x => x.Name).OrderBy(x => x).SequenceEqual(new[] { "Blend", "Pour" }), "only Pour and Blend wait for their work");

        // which file Minibar's updater downloads, now that releases also carry a setup exe
        var r = new Release(); Updater.Parse(Rel("Minibar-Setup-1.6.4.exe", "Minibar-1.6.4.zip", "Minibar.exe"), "Minibar", r);
        Ok(r.AssetName == "Minibar-1.6.4.zip", "self-update takes the zip, not the setup (" + r.AssetName + ")");
        r = new Release(); Updater.Parse(Rel("Minibar.exe", "Minibar-Setup-1.6.4.exe"), "Minibar", r);
        Ok(r.AssetName == "Minibar.exe", "without a zip: the plain exe, never the setup (" + r.AssetName + ")");
        r = new Release(); Updater.Parse(Rel("Minibar-Setup-1.6.4.exe"), "Minibar", r);
        Ok(r.AssetUrl == null, "a setup-only release is never downloaded as an update");

        // seen.<App>= round trip + used to find an app again (sandboxed via MINIBAR_DATA)
        var home = Path.Combine(Path.GetTempPath(), "mbtest-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("MINIBAR_DATA", Path.Combine(home, "data"));
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(home, "cfg"));
        Ok(Settings.Dir.StartsWith(home), "settings dir redirected for the test (" + Settings.Dir + ")");
        string pulp = Path.Combine(home, "Desktop", "Pulp", "Pulp.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(pulp));
        File.WriteAllBytes(pulp, new byte[] { 0x4D, 0x5A });
        var s = new Settings();
        s.Seen["Pulp"] = pulp;
        s.Located["Fizz"] = @"C:\x\Fizz.exe";
        s.Save();
        var t = Settings.Load();
        Ok(t.Seen.TryGetValue("Pulp", out var p) && p == pulp, "seen.Pulp survives save/load");
        Ok(t.Located["Fizz"] == @"C:\x\Fizz.exe", "other settings still saved");
        Ok(File.ReadAllText(Settings.FilePath).Contains("seen.Pulp="), "settings.ini has the seen line");

        var a = new AppInfo(Catalog.All.First(d => d.Name == "Pulp"));
        Apps.Locate(a, t, null);
        Ok(a.Exe == pulp, "Pulp found where Minibar saw it last (" + a.Exe + ")");

        var t2 = new Settings();
        var b = new AppInfo(Catalog.All.First(d => d.Name == "Pulp"));
        Apps.Locate(b, t2, pulp);   // found as the running copy
        Ok(t2.Seen.TryGetValue("Pulp", out var p2) && p2 == pulp, "a found app is remembered");
        var c = new AppInfo(Catalog.All.First(d => d.Name == "Pulp"));
        var t3 = new Settings(); t3.Located["Pulp"] = pulp;
        Apps.Locate(c, t3, null);
        Ok(!t3.Seen.ContainsKey("Pulp"), "a Located pick isn't duplicated into seen");
        File.Delete(pulp);
        var d2 = new AppInfo(Catalog.All.First(d => d.Name == "Pulp"));
        Apps.Locate(d2, t, null);
        Ok(d2.Exe == null, "a deleted copy isn't returned");
        var old = Path.Combine(home, "Desktop", "Pulp", "Pulp.old.exe"); File.WriteAllBytes(old, new byte[] { 0x4D, 0x5A });
        t.Seen["Pulp"] = old; Apps.Locate(d2, t, null);
        Ok(d2.Exe == null, "an .old exe is never picked");

        InstallInfo.Sync();   // no key: nothing happens, no throw
        Ok(true, "InstallInfo.Sync without a setup install is a no-op");
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(InstallInfo.Key))
        { k.SetValue("InstallLocation", Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath) + "\\"); k.SetValue("DisplayVersion", "0.1"); }
        InstallInfo.Sync();
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(InstallInfo.Key))
            Ok(k.GetValue("DisplayVersion") as string == Apps.VersionText(System.Windows.Forms.Application.ExecutablePath), "installed copy updates DisplayVersion (" + k.GetValue("DisplayVersion") + ")");
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(InstallInfo.Key)) { k.SetValue("InstallLocation", "/somewhere/else"); k.SetValue("DisplayVersion", "0.1"); }
        InstallInfo.Sync();
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(InstallInfo.Key))
            Ok(k.GetValue("DisplayVersion") as string == "0.1", "a portable copy elsewhere leaves the installed entry alone");
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(InstallInfo.Key, false);

        Fixes172(home);

        // 1.8.0: Lexend built in (Medium for text, Bold for names/headings/buttons; the Bold file has only a Bold face)
        Ok(AppFonts.Medium != null && AppFonts.Bold != null, "Lexend loads from the exe's resources");
        // (Windows names them "Lexend Medium" and "Lexend"; Mono's fontconfig calls both "Lexend")
        Ok((AppFonts.Medium?.Name ?? "").StartsWith("Lexend") && AppFonts.Bold?.Name == "Lexend", "families: " + AppFonts.Medium?.Name + " / " + AppFonts.Bold?.Name);
        using (var f1 = Theme.Ui(10f)) Ok(f1.FontFamily.Name.StartsWith("Lexend") && !f1.Bold, "Theme.Ui is Lexend Medium, regular style (" + f1.FontFamily.Name + ", " + f1.Style + ")");
        using (var f2 = Theme.UiSemi(10f)) Ok(f2.FontFamily.Name == "Lexend" && f2.Bold, "Theme.UiSemi is Lexend Bold (" + f2.FontFamily.Name + ", " + f2.Style + ")");
        using (var f3 = Theme.UiTitle(15f)) Ok(f3.FontFamily.Name == "Lexend" && f3.Bold, "Theme.UiTitle is Lexend Bold");
        Ok(Catalog.All.Where(x => x.Openable).Select(x => x.Name).OrderBy(x => x).SequenceEqual(new[] { "Fizz", "Pulp", "Refill" }), "only Fizz, Pulp and Refill get Start-opens + Open");

        // Stage 2: What's new markdown cleaner, ThemeSync INI/JSON updater, DebugInfo sanitization
        Stage2(home);
        PolishTests(home);
        Auto();   // Keep my apps updated (also alone: "auto")
        Night();  // dark mode and night light (also alone: "night")

        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Minibar-Sandbox", false); } catch { }
        try { Directory.Delete(home, true); } catch { }
        Console.WriteLine(checks + " checks, " + fails + " failed");
        return fails == 0 ? 0 : 1;
    }

    static void Stage2(string home)
    {
        // 1. "What's new" markdown cleaner + Release body parsing/packing
        string md = "## What's new\n- **Faster startup** using `Native.Scan`\n* Fixed [bug #12](https://github.com/iiiPingo/minibar/issues/12)\n```cs\nvar x = 1;\n```\n---";
        string cleaned = Updater.CleanNotes(md);
        Ok(!cleaned.Contains("##") && !cleaned.Contains("**") && !cleaned.Contains("`") && !cleaned.Contains("https://"),
            "What's new cleaner strips markdown symbols and URLs");
        Ok(cleaned.Contains("Faster startup using Native.Scan") && cleaned.Contains("Fixed bug #12"),
            "What's new cleaner preserves readable text");
        string preview = Updater.PreviewNotes("Line 1\r\nLine 2\r\nLine 3", 2, 200, out bool trunc);
        Ok(trunc && preview == "Line 1\r\nLine 2", "PreviewNotes limits to 2 lines and sets truncated flag");

        string json = "{\"tag_name\":\"v2.4.0\",\"published_at\":\"2026-12-02T01:00:00Z\",\"body\":\"## Changes\\r\\n- **Dimming** added\",\"assets\":[{\"name\":\"Minibar-2.4.0.zip\",\"browser_download_url\":\"https://example/Minibar-2.4.0.zip\"}]}";
        var rel = new Release();
        Updater.Parse(json, "Minibar", rel);
        Ok(rel.Body != null && rel.Body.Contains("**Dimming**"), "Updater.Parse reads release body");
        var unpacked = Release.Unpack(rel.Pack());
        Ok(unpacked != null && unpacked.Body == rel.Body, "Release Pack/Unpack preserves body across restarts");

        // 2. ThemeSync INI & JSON updater (preserves all unrelated keys in temp files)
        string syncDir = Path.Combine(home, "themesync");
        string echoaDir = Path.Combine(syncDir, "Echoa"); Directory.CreateDirectory(echoaDir);
        string echoaIni = Path.Combine(echoaDir, "settings.ini");
        File.WriteAllText(echoaIni, "; Echoa settings\r\nvolume=75\r\ntheme=dark\r\naccent=#D99A62\r\nmicmute=1\r\n");

        string pulpDir = Path.Combine(syncDir, "Pulp"); Directory.CreateDirectory(pulpDir);
        string pulpIni = Path.Combine(pulpDir, "settings.ini");
        File.WriteAllText(pulpIni, "hotkey=Ctrl+Alt+V\ntheme=dark\nmaxitems=5000\n");

        string fizzDir = Path.Combine(syncDir, "Fizz"); Directory.CreateDirectory(fizzDir);
        string fizzJson = Path.Combine(fizzDir, "settings.json");
        File.WriteAllText(fizzJson, "{\r\n  \"Version\": 2,\r\n  \"Mode\": \"Auto\",\r\n  \"Theme\": \"dark\"\r\n}");

        var testApps = new[]
        {
            new AppInfo(Catalog.All.First(x => x.Name == "Echoa")),
            new AppInfo(Catalog.All.First(x => x.Name == "Pulp")),
            new AppInfo(Catalog.All.First(x => x.Name == "Fizz")),
            new AppInfo(Catalog.All.First(x => x.Name == "Pour")),   // no settings.ini yet -> skipped safely
        };
        int count = ThemeSync.ApplyToApps(testApps, ThemeMode.Light, System.Drawing.Color.FromArgb(76, 168, 255), a => Path.Combine(syncDir, a.Def.Name), broadcast: false);
        Ok(count == 3, "ThemeSync updates the 3 apps with existing settings and skips missing ones (" + count + ")");
        string echoaAfter = File.ReadAllText(echoaIni);
        Ok(echoaAfter.Contains("theme=light") && echoaAfter.Contains("accent=#4CA8FF") && echoaAfter.Contains("volume=75") && echoaAfter.Contains("micmute=1") && echoaAfter.Contains("; Echoa settings"),
            "ThemeSync updates Echoa theme & accent while keeping all other keys and comments");
        string pulpAfter = File.ReadAllText(pulpIni);
        Ok(pulpAfter.Contains("theme=light") && pulpAfter.Contains("accent=#4CA8FF") && pulpAfter.Contains("hotkey=Ctrl+Alt+V") && pulpAfter.Contains("maxitems=5000"),
            "ThemeSync updates an old Pulp's settings.ini theme and accent without touching other keys");
        string fizzAfter = File.ReadAllText(fizzJson);
        Ok(fizzAfter.Contains("\"Theme\": \"Light\"") && fizzAfter.Contains("\"AppAccent\": \"#4CA8FF\"") && fizzAfter.Contains("\"Mode\": \"Auto\""),
            "ThemeSync updates Fizz settings.json Theme (Fizz's own casing) and AppAccent without touching other fields");

        // Pulp 1.7+: settings live in <Pulp Data>\Config\pulp-settings.ini, wherever location.ini points
        string pulp2 = Path.Combine(syncDir, "Pulp2"); Directory.CreateDirectory(pulp2);
        string moved = Path.Combine(syncDir, "Elsewhere", "Pulp Data");
        Directory.CreateDirectory(Path.Combine(moved, "Config"));
        File.WriteAllText(Path.Combine(pulp2, "location.ini"), "; where Pulp keeps its data\r\nfolder=" + moved + "\r\n");
        string pulp2Ini = Path.Combine(moved, "Config", "pulp-settings.ini");
        File.WriteAllText(pulp2Ini, "theme=dark\r\naccent=\r\nhotkey=Ctrl+Alt+V\r\n");
        Ok(ThemeSync.PulpSettingsPath(pulp2) == pulp2Ini, "ThemeSync finds Pulp's moved data folder from location.ini");
        string pulp3 = Path.Combine(syncDir, "Pulp3"); Directory.CreateDirectory(Path.Combine(pulp3, "Pulp Data", "Config"));
        File.WriteAllText(Path.Combine(pulp3, "location.ini"), "folder=\r\n");
        File.WriteAllText(Path.Combine(pulp3, "Pulp Data", "Config", "pulp-settings.ini"), "theme=dark\r\n");
        Ok(ThemeSync.PulpSettingsPath(pulp3) == Path.Combine(pulp3, "Pulp Data", "Config", "pulp-settings.ini"), "ThemeSync: an empty folder= means Pulp Data next to location.ini");
        int pn = ThemeSync.ApplyToApps(new[] { new AppInfo(Catalog.All.First(x => x.Name == "Pulp")) }, ThemeMode.Oled, System.Drawing.Color.FromArgb(76, 168, 255), a => pulp2, broadcast: false);
        string p2 = File.ReadAllText(pulp2Ini);
        Ok(pn == 1 && p2.Contains("theme=oled") && p2.Contains("accent=#4CA8FF") && p2.Contains("hotkey=Ctrl+Alt+V"), "ThemeSync writes the Pulp settings file Pulp really reads");

        // Juice reads [Juice] Theme= with GetPrivateProfileString
        string juiceDir = Path.Combine(syncDir, "Juice"); Directory.CreateDirectory(juiceDir);
        string juiceIni = Path.Combine(juiceDir, "settings.ini");
        File.WriteAllText(juiceIni, "[Juice]\r\nTheme=dark\r\nStartWithWindows=1\r\n\r\n[Names]\r\nabc=Mouse\r\n");
        int jn = ThemeSync.ApplyToApps(new[] { new AppInfo(Catalog.All.First(x => x.Name == "Juice")) }, ThemeMode.Light, System.Drawing.Color.FromArgb(76, 168, 255), a => juiceDir, broadcast: false);
        string j = File.ReadAllText(juiceIni);
        int js = j.IndexOf("[Juice]"), jnames = j.IndexOf("[Names]"), jt = j.IndexOf("Theme=light"), ja = j.IndexOf("Accent=#4CA8FF");
        Ok(jn == 1 && jt > js && jt < jnames && ja > js && ja < jnames && j.Contains("StartWithWindows=1") && j.Contains("abc=Mouse") && !j.Contains("Theme=dark"),
            "ThemeSync updates Juice's [Juice] section, keeping other sections");
        File.WriteAllText(juiceIni, "[Names]\nabc=Mouse\n");
        ThemeSync.ApplyToApps(new[] { new AppInfo(Catalog.All.First(x => x.Name == "Juice")) }, ThemeMode.Oled, System.Drawing.Color.FromArgb(76, 168, 255), a => juiceDir, broadcast: false);
        j = File.ReadAllText(juiceIni);
        Ok(j.Contains("[Juice]\nTheme=oled\nAccent=#4CA8FF") && j.Contains("abc=Mouse"), "ThemeSync adds a [Juice] section when Juice has none yet");
        Ok(Native.WM_THEMESYNC == 0 || (Native.WM_THEMESYNC != Native.WM_SHOWMINIBAR && Native.WM_THEMESYNC != Native.WM_EXITMINIBAR), "ThemeSync tells open apps with its own message (Minibar.Theme.v1)");

        // 3. DebugInfo formatting and username/path sanitization
        string crash = Path.Combine(home, "data", "crash.log");
        Directory.CreateDirectory(Path.GetDirectoryName(crash));
        var crashLines = Enumerable.Range(1, 45).Select(i => $"[2026-12-02] Error {i} in C:\\Users\\SecretUser\\AppData\\Local\\Minibar\\file.txt").ToArray();
        File.WriteAllLines(crash, crashLines);
        var dbgApps = new[] { new AppInfo(Catalog.All[0]) { Exe = @"C:\Users\SecretUser\Apps\Echoa.exe", Version = "1.6.1", Running = true } };
        var dbgDisps = new[] { new DisplayInfo { Name = "Odyssey G50SF", Width = 2560, Height = 1440, Hz = 180, Connection = "DisplayPort", Primary = true } };
        string dbg = DebugInfo.Build("2.4.0", "Windows 11 24H2 (Build 26100)", dbgApps, dbgDisps, crash, @"C:\Users\SecretUser");
        Ok(dbg.Contains("Minibar 2.4.0") && dbg.Contains("Echoa v1.6.1") && dbg.Contains("Odyssey G50SF"), "DebugInfo includes version, installed apps, and display summary");
        Ok(!dbg.Contains("SecretUser") && dbg.Contains("%USERPROFILE%"), "DebugInfo sanitizes Windows username/profile paths");
        Ok(dbg.Contains("Error 45") && !dbg.Contains("Error 10\r") && !dbg.Contains("Error 10\n"), "DebugInfo keeps only the last ~30 lines of crash.log");

        // 4. Unified brightness rounding (AwayFromZero across raw/WMI/DDC ranges) & What's new dialog empty/bullet formatting
        Ok(DisplayMath.ToRaw(67, 0, 50) == 34 && DisplayMath.ToPercent(34, 0, 50) == 68 && DisplayMath.ToRaw(50, 0, 255) == 128,
            "DisplayMath uses consistent AwayFromZero rounding");
        string upToDateNotes = Updater.CleanNotes("### v2.4.0\n* Fixed `tray` click lag\n* **Synced** sliders cleanly");
        Ok(upToDateNotes.Contains("\u2022 Fixed tray click lag") && upToDateNotes.Contains("\u2022 Synced sliders cleanly") && !upToDateNotes.Contains("###"),
            "What's new notes clean cleanly into bullets with zero raw markdown");
        Ok(Updater.CleanNotes(null) == "" && Updater.CleanNotes("   ") == "", "empty What's new body handles null/blank gracefully");

        // 5. DisplayStateStore external WMI brightness event + echo suppression
        var stStore = new DisplayStateStore();
        stStore.MergeScanned(new List<DisplayInfo> {
            new DisplayInfo { Key = "EXT", Name = "Monitor", Internal = false, State = BrightState.Ok, Brightness = 60 },
            new DisplayInfo { Key = "INT", Name = "Built-in", Internal = true, DevicePath = @"\\?\DISPLAY#BOE0A1B#4&1&0&UID1#{x}", State = BrightState.Ok, Brightness = 60 },
        }, DateTime.UtcNow);
        stStore.RecordWrite("INT", 35, 1000);
        stStore.MarkApplied("INT", 35, 1100);
        bool echoHandled = stStore.ProcessExternalWmiBrightness(@"DISPLAY\BOE0A1B\4&1&0&UID1_0", 35, 1200, true, out _, out _);
        Ok(!echoHandled, "ProcessExternalWmiBrightness suppresses Minibar's own echo write within 600ms");
        bool realKey = stStore.ProcessExternalWmiBrightness(@"DISPLAY\BOE0A1B\4&1&0&UID1_0", 80, 2000, true, out var wmiTgt, out var wmiSync);
        Ok(realKey && wmiTgt.Key == "INT" && wmiTgt.Brightness == 80 && wmiSync.Count == 1 && wmiSync[0].Key == "EXT" && wmiSync[0].Value == 80,
            "ProcessExternalWmiBrightness updates built-in and propagates synced target");
        Ok(!stStore.ProcessExternalWmiBrightness(@"DISPLAY\BOE0A1B\4&1&0&UID1_0", 80, 5000, true, out _, out _),
            "the same built-in level reported again (second source) is ignored");
        bool otherInst = stStore.ProcessExternalWmiBrightness(@"DISPLAY\XYZ9999\1&2&3_0", 66, 6000, false, out var wmiTgt2, out var wmiSync2);
        Ok(otherInst && wmiTgt2.Key == "INT" && wmiSync2.Count == 0, "an unmatched WMI instance name still maps to the built-in display (by Internal)");
        stStore.RecordWrite("INT", 40, 7000); stStore.RecordWrite("INT", 45, 7050);
        Ok(!stStore.ProcessExternalWmiBrightness(null, 40, 7200, true, out _, out _), "the echo of an earlier write in a fast run is ignored");
        // a scheduled write still waiting behind slow DDC/CI: the panel reads the old level, which is not a manual change
        stStore.MarkApplied("INT", 45, 7300);
        stStore.RecordWrite("INT", 93, 10000);
        Ok(stStore.HasWriteInFlight("INT", 10900) && !stStore.ProcessExternalWmiBrightness(null, 45, 10900, false, out _, out _),
            "a reading of the old level while Minibar's write is in flight is ignored (past the 600 ms window)");
        stStore.MarkApplied("INT", 93, 11000);
        Ok(!stStore.HasWriteInFlight("INT", 11001) && !stStore.ProcessExternalWmiBrightness(null, 93, 11300, false, out _, out _),
            "after the write lands its echo is ignored for 600 ms from when it landed");
        Ok(stStore.ProcessExternalWmiBrightness(null, 60, 12500, false, out var nTgt, out _) && nTgt.Brightness == 60,
            "a real outside change after the write landed is taken");
        stStore.RecordWrite("INT", 20, 20000);
        Ok(!stStore.HasWriteInFlight("INT", 20000 + DisplayStateStore.InFlightMaxMs + 1), "a lost write stops blocking outside changes after 3 s");

        // 6. Night schedule 05:30 -> 05:45, Fade 15 min, at 05:36: gradual (80 + (20 - 80) * 6/15 = 56), not the instant 20
        var fadeSt = new Settings { NightDim = true, NightStart = "05:30", NightEnd = "05:45", NightFadeMin = 15, NightLevel = 20 };
        var fadeDs = new List<DisplayInfo> { new DisplayInfo { Key = "D", State = BrightState.Ok, Brightness = 80 } };
        var fadeAct = new NightSession().EvaluateSchedule(new DateTime(2026, 12, 2, 5, 36, 0), fadeSt, false, fadeDs);
        int fadeVal = fadeAct.Writes.Count == 1 ? fadeAct.Writes[0].Value : -1;
        Ok(fadeAct.IsActive && fadeVal == 56, "Fade 15 min at 05:36 of 05:30-05:45 gives 56% (gradual), not 20% (got " + fadeVal + ")");
        Ok(Math.Abs(DimSchedule.FadeProgress(new DateTime(2026, 12, 2, 5, 36, 0), new DateTime(2026, 12, 2, 5, 30, 0), 15, null) - 0.4) < 1e-9
            && DimSchedule.FadeProgress(new DateTime(2026, 12, 2, 5, 45, 0), new DateTime(2026, 12, 2, 5, 30, 0), 15, null) == 1.0
            && DimSchedule.FadeProgress(new DateTime(2026, 12, 2, 5, 36, 0), new DateTime(2026, 12, 2, 5, 30, 0), 0, null) == 1.0,
            "fade progress: elapsed / fade, 1 once the fade time is over, 1 for Instant");
        fadeSt.NightFadeMin = 0;
        var instAct = new NightSession().EvaluateSchedule(new DateTime(2026, 12, 2, 5, 36, 0), fadeSt, false, fadeDs);
        Ok(instAct.Writes.Count == 1 && instAct.Writes[0].Value == 20, "Fade Instant at 05:36 goes straight to 20%");
    }

    static void PolishTests(string home)
    {
        // 1. SpringFloat convergence, zero overshoot, OnPaint idempotence, and mid-flight retargeting
        Motion.ResetCountersForTest();
        Motion.SmoothUi = true;
        Motion.ClientAreaAnimationOverride = true;

        var sp = new SpringFloat(28f, 0.002f);
        Ok(sp.Update(10f) == 10f && !sp.IsAnimating && Motion.ActiveCount == 0, "SpringFloat initial Update snaps without starting timer");
        sp.Update(100f, null, forceAnimate: true);
        Ok(sp.IsAnimating && Motion.ActiveCount == 1 && Motion.IsPeriodActive && Motion.BeginPeriodCount == 1, "SpringFloat registers once and acquires timeBeginPeriod(1)");

        // Calling Update with the same target mid-flight (like OnPaint) preserves progress and velocity
        Motion.StepManual(0.016f);
        float midPos = sp.Value, midVel = sp.Velocity;
        Ok(midPos > 10f && midPos < 100f && midVel > 0f, "SpringFloat advances smoothly after 16ms");
        float sameTargetPos = sp.Update(100f, null, forceAnimate: true);
        Ok(Math.Abs(sameTargetPos - midPos) < 1e-5f && Math.Abs(sp.Velocity - midVel) < 1e-5f, "retargeting to same target in OnPaint never resets progress or velocity");

        // Mid-flight retargeting to a new target preserves live position and velocity
        sp.Update(50f, null, forceAnimate: true);
        Ok(Math.Abs(sp.Value - midPos) < 1e-5f && Math.Abs(sp.Velocity - midVel) < 1e-5f && sp.Target == 50f, "mid-flight retargeting preserves live position and velocity");

        // Converges cleanly to exact target and shuts down timer + releases timeEndPeriod(1) at 0 active count
        var spZero = new SpringFloat(28f, 0.001f);
        spZero.Snap(0f);
        spZero.Update(1f, null, forceAnimate: true);
        bool overshot = false;
        for (int i = 0; i < 120 && (sp.IsAnimating || spZero.IsAnimating); i++)
        {
            Motion.StepManual(0.016f);
            if (spZero.Value > 1.0001f) overshot = true;
        }
        Ok(!overshot && spZero.Value == 1f && sp.Value == 50f, "critically-damped SpringFloat converges with zero overshoot");
        Ok(Motion.ActiveCount == 0 && !Motion.IsTimerRunning && !Motion.IsPeriodActive && Motion.BeginPeriodCount == Motion.EndPeriodCount,
            "zero-active animations immediately stop timer and pair timeEndPeriod(1) (" + Motion.BeginPeriodCount + "/" + Motion.EndPeriodCount + ")");

        // Quintic ease-out math
        Ok(Motion.QuinticOut(0f) == 0f && Motion.QuinticOut(1f) == 1f && Math.Abs(Motion.QuinticOut(0.5f) - 0.96875f) < 1e-5f,
            "QuinticOut matches 1 - (1 - t)^5");

        // 2. SmoothUi default, settings.ini round-trip, and instant FlushAll + timeEndPeriod release
        var defSt = new Settings();
        Ok(defSt.SmoothUi, "SmoothUi is true by default");
        defSt.SmoothUi = false;
        defSt.SidebarCollapsed = true;
        defSt.Save();
        var loadedSt = Settings.Load();
        Ok(!loadedSt.SmoothUi && loadedSt.SidebarCollapsed && File.ReadAllText(Settings.FilePath).Contains("smoothui=0"),
            "smoothui=0 and navcollapsed=1 round-trip through settings.ini");
        var copiedSt = new Settings();
        copiedSt.CopyFrom(loadedSt);
        Ok(!copiedSt.SmoothUi && copiedSt.SidebarCollapsed, "CopyFrom copies SmoothUi and SidebarCollapsed");
        defSt.SmoothUi = true;
        defSt.SidebarCollapsed = false;
        defSt.Save();
        Ok(Settings.Load().SmoothUi, "smoothui=1 round-trips back to true");

        var flushSp = new SpringFloat(24f, 0.001f);
        flushSp.Snap(0f);
        flushSp.Update(100f, null, forceAnimate: true);
        Ok(Motion.ActiveCount == 1 && Motion.IsPeriodActive, "animation active before disabling SmoothUi");
        Motion.SmoothUi = false;
        Ok(flushSp.Value == 100f && !flushSp.IsAnimating && Motion.ActiveCount == 0 && !Motion.IsTimerRunning && !Motion.IsPeriodActive && Motion.BeginPeriodCount == Motion.EndPeriodCount,
            "disabling SmoothUi immediately flushes animations, stops timer, and pairs timeEndPeriod(1)");
        Motion.SmoothUi = true;

        // 3. SPI_GETCLIENTAREAANIMATION disabled -> instant snap, zero timer
        Motion.ClientAreaAnimationOverride = false;
        var spiSp = new SpringFloat(28f, 0.001f);
        spiSp.Snap(0f);
        float spiVal = spiSp.Update(42f);
        Ok(spiVal == 42f && !spiSp.IsAnimating && Motion.ActiveCount == 0 && !Motion.IsPeriodActive,
            "SPI_GETCLIENTAREAANIMATION=false snaps immediately with zero background ticks");
        Motion.ClientAreaAnimationOverride = null;

        // StopForWindow flushes only that window's hierarchy and releases period at 0
        using (var dummyWin = new System.Windows.Forms.Panel())
        using (var dummyChild = new System.Windows.Forms.Control())
        {
            dummyWin.Controls.Add(dummyChild);
            var winTw = new TweenFloat(180f);
            winTw.Start(0f, 1f, 180f, dummyChild, forceAnimate: true);
            Ok(Motion.ActiveCount == 1 && Motion.IsPeriodActive, "window child animation registered");
            Motion.StopForWindow(dummyWin);
            Ok(winTw.Value == 1f && Motion.ActiveCount == 0 && !Motion.IsPeriodActive && Motion.BeginPeriodCount == Motion.EndPeriodCount,
                "StopForWindow snaps child animations and pairs timeEndPeriod(1)");
        }

        // 4. Dark / OLED / Warm-Light contrast safety across Honey, all presets, and extreme custom colors + fixed AppIcon
        var customColors = Theme.Presets.Concat(new[]
        {
            System.Drawing.Color.FromArgb(0, 0, 0),
            System.Drawing.Color.FromArgb(255, 255, 255),
            System.Drawing.Color.FromArgb(20, 35, 92),
            System.Drawing.Color.FromArgb(248, 244, 166),
        }).ToArray();
        bool contrastAllOk = true;
        string contrastFail = "";
        foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
        {
            Theme.SetMode(mode);
            foreach (var col in customColors)
            {
                Theme.SetAccent(col);
                double fillContrast = Theme.ContrastRatio(col, Theme.OnAccent);
                double textTileContrast = Theme.ContrastRatio(Theme.AccentText, Theme.Tile);
                double textBgContrast = Theme.ContrastRatio(Theme.AccentText, Theme.Bg);
                if (fillContrast < 4.5 || textTileContrast < 3.0 || textBgContrast < 3.0)
                {
                    contrastAllOk = false;
                    contrastFail = mode + " " + Theme.Hex(col) + ": fill=" + fillContrast.ToString("0.0") + " tile=" + textTileContrast.ToString("0.0") + " bg=" + textBgContrast.ToString("0.0");
                    break;
                }
            }
        }
        Ok(contrastAllOk, "guaranteed readable OnAccent & AccentText contrast across Dark, OLED, and Warm Light for all presets and custom colors (" + contrastFail + ")");

        Theme.SetAccent(Theme.DefaultAccent);
        Theme.SetMode(ThemeMode.Dark);
        var defaultIcon = Theme.AppIcon;
        Theme.SetAccent(System.Drawing.Color.FromArgb(255, 92, 158));
        Ok(ReferenceEquals(Theme.AppIcon, defaultIcon),
            "AppIcon stays the built-in Minibar icon when accent color changes");
        Theme.SetAccent(Theme.DefaultAccent);

        // 5. Ctrl+Backspace, Ctrl+Delete, and live TextBox word deletion
        string w1 = TextInputHelper.DeletePrevWord("hello brave world", 17, 0, out int c1);
        Ok(w1 == "hello brave " && c1 == 12, "Ctrl+Backspace deletes previous word ('" + w1 + "', caret " + c1 + ")");
        string w2 = TextInputHelper.DeletePrevWord(w1, c1, 0, out int c2);
        Ok(w2 == "hello " && c2 == 6, "Ctrl+Backspace skips trailing spaces before deleting word ('" + w2 + "', caret " + c2 + ")");
        string w3 = TextInputHelper.DeletePrevWord("path/to/file.exe", 16, 0, out int c3);
        Ok(w3 == "path/to/file." && c3 == 13, "Ctrl+Backspace stops cleanly at punctuation boundary ('" + w3 + "')");
        string wSel = TextInputHelper.DeletePrevWord("select me now", 7, 2, out int cSel);
        Ok(wSel == "select  now" && cSel == 7, "Ctrl+Backspace with active selection deletes selection only");
        string wNext = TextInputHelper.DeleteNextWord("hello   world next", 5, 0, out int cNext);
        Ok(wNext == "hello next" && cNext == 5, "Ctrl+Delete deletes leading whitespace + next word ('" + wNext + "')");
        using (var tb = new System.Windows.Forms.TextBox { Text = "alpha beta gamma" })
        {
            TextInputHelper.Attach(tb);
            tb.SelectionStart = tb.Text.Length;
            TextInputHelper.ApplyCtrlBackspace(tb);
            Ok(tb.Text == "alpha beta " && !tb.Text.Contains('\x7f') && tb.SelectionStart == 11, "live TextBox Ctrl+Backspace deletes word with zero 0x7F box char");
        }

        // 6. Memory bar proportion & heavy-usage math
        long GB = 1024L * 1024 * 1024, MB = 1024L * 1024;
        Ok(MemMath.BarProportion(0, 4 * GB, 32 * GB) == 0f && MemMath.BarProportion(-10, 4 * GB, 32 * GB) == 0f && MemMath.BarProportion(100 * MB, 0, 32 * GB) == 0f,
            "MemMath.BarProportion handles zero/negative safely");
        Ok(Math.Abs(MemMath.BarProportion(4 * GB, 4 * GB, 32 * GB) - 1f) < 1e-5f && Math.Abs(MemMath.BarProportion(2 * GB, 4 * GB, 32 * GB) - 0.5f) < 1e-5f,
            "MemMath.BarProportion scales linearly against top heavy row");
        Ok(MemMath.BarProportion(80 * MB, 160 * MB, 32 * GB) < 0.1f, "MemMath.BarProportion avoids exaggerating tiny processes on high-RAM systems");
        Ok(MemMath.IsHeavy(3 * GB, 32 * GB) && !MemMath.IsHeavy(400 * MB, 32 * GB), "MemMath.IsHeavy flags multi-GB consumers for red tint");
    }
}

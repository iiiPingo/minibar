using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Minibar;

// "Keep my apps updated". Run alone: MinibarTests.exe auto
static partial class Test
{
    static int Auto()
    {
        string home = Path.Combine(Path.GetTempPath(), "mbauto-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("MINIBAR_DATA", Path.Combine(home, "data"));
        Ok(Settings.Dir.StartsWith(home), "sandboxed (" + Settings.Dir + ")");

        // --- the timing decision
        TimeSpan M(int n) => TimeSpan.FromMinutes(n);
        Ok(AutoRules.MayInstall(false, M(0), true, true, true), "a closed app updates right away");
        Ok(!AutoRules.MayInstall(true, M(9), false, false, false), "running: not while he's at the PC");
        Ok(AutoRules.MayInstall(true, M(10), false, false, false), "running: after 10 idle minutes");
        Ok(!AutoRules.MayInstall(true, M(60), true, false, false), "not during a fullscreen app or game");
        Ok(!AutoRules.MayInstall(true, M(60), false, true, false), "not while sound plays");
        Ok(!AutoRules.MayInstall(true, M(60), false, false, true), "not while it's busy");
        Ok(AutoRules.MaySelf(false, M(0), true, true) && !AutoRules.MaySelf(true, M(0), false, false) && AutoRules.MaySelf(true, M(11), false, false),
            "Minibar: when its window is hidden, or he's away");

        var now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        DateTime none = DateTime.MinValue;
        DateTime H(double h) => now.AddHours(-h);
        bool Due(DateTime started, DateTime last, DateTime tried, DateTime woke) => AutoRules.CheckDue(now, started, last, tried, woke, M(2));
        Ok(!Due(now.AddMinutes(-2), none, none, none) && Due(now.AddMinutes(-3), none, none, none), "first check 3 minutes after start");
        Ok(!Due(H(1), H(5), none, none) && !Due(H(1), H(6), none, none) && Due(H(1), H(6.1), none, none), "then every 6 hours plus the jitter, restarts add none");
        Ok(!Due(H(1), H(9), now.AddMinutes(-10), none) && Due(H(1), H(9), now.AddMinutes(-31), none), "a failed check waits 30 minutes");
        Ok(Due(H(9), H(2), none, now.AddMinutes(-3)) && !Due(H(9), H(2), none, now.AddMinutes(-1)) && !Due(H(9), H(0.5), none, now.AddMinutes(-3)),
            "after sleep: once the network had 2 minutes, if the last check is over an hour old");

        // --- the real probes answer on this PC (a wrong COM declaration would log and throw)
        var idle = Presence.Idle();
        bool full = Presence.Fullscreen(), sound = Presence.SoundPlaying();
        Ok(idle >= TimeSpan.Zero && !File.Exists(Log.Path), "idle " + (int)idle.TotalSeconds + " s, fullscreen " + full + ", sound " + sound);

        // --- the digest of the asset that was picked
        string Sha(byte[] b) { using (var s = SHA256.Create()) return "sha256:" + BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        string one = "sha256:" + new string('1', 64), two = "sha256:" + new string('2', 64);
        string A(string name, string digest) => "{\"url\":\"u\",\"name\":\"" + name + "\",\"uploader\":{\"login\":\"x\"},\"digest\":" + (digest == null ? "null" : "\"" + digest + "\"") +
            ",\"browser_download_url\":\"https://example/" + name + "\"}";
        var r = new Release();
        Updater.Parse("{\"tag_name\":\"v2.0\",\"assets\":[" + A("Pulp-Setup.exe", one) + "," + A("Pulp-2.0.zip", two) + "],\"body\":\"a } { \\\"b\\\"\"}", "Pulp", r);
        Ok(r.AssetName == "Pulp-2.0.zip" && r.Digest == two, "digest of exactly the picked asset (" + r.Digest + ")");
        r = new Release(); Updater.Parse("{\"tag_name\":\"v2.0\",\"assets\":[" + A("Pulp-2.0.zip", null) + "," + A("other.exe", one) + "]}", "Pulp", r);
        Ok(r.AssetUrl != null && r.Digest == null, "no digest on it: none, not a neighbour's");

        var old6 = Release.Unpack("pulp|v1.0|u|n|2026-01-01|");
        var old7 = Release.Unpack("pulp|v1.0|u|n|2026-01-01||notes");
        Ok(old6 != null && old6.Tag == "v1.0" && old6.Digest == null && old7 != null && old7.Body == "notes" && old7.Digest == null, "old saved lines still read");
        Ok(Release.Unpack(new Release { Repo = "pulp", Tag = "v1", Body = "a\nb", Digest = one }.Pack()).Digest == one, "the digest is saved with the release");

        // --- install: match, mismatch, missing
        var def = Catalog.All.First(x => x.Name == "Pulp");
        string dir = Path.Combine(home, "app"); Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "Pulp.exe");
        byte[] zip = { (byte)'P', (byte)'K', 3, 4 };
        Updater.DownloadOverride = (u, d, pct) => { var f = Path.Combine(d, "Pulp.zip"); File.WriteAllBytes(f, zip); return f; };
        Updater.ExtractOverride = (z, d) => { var p = Path.Combine(d, "Pulp"); Directory.CreateDirectory(p); File.WriteAllBytes(Path.Combine(p, "Pulp.exe"), FakeExe(9)); return true; };
        AppInfo App(string digest) => new AppInfo(def) { Exe = exe, Rel = new Release { Repo = "pulp", Tag = "v2.0", AssetUrl = "https://example/p.zip", AssetName = "Pulp.zip", Digest = digest } };
        bool Is(byte fill) => File.ReadAllBytes(exe).SequenceEqual(FakeExe(fill));
        var running = new List<int> { 1 };
        var closed = new List<int>();
        Updater.PidsOverride = a => closed;
        Updater.StayMs = 1;

        File.WriteAllBytes(exe, FakeExe(1));
        Updater.Install(App(Sha(zip)), m => { });
        Ok(Is(9), "matching digest: installed");
        File.WriteAllBytes(exe, FakeExe(1));
        bool threw = false;
        try { Updater.Install(App(one), m => { }); } catch (Exception ex) { threw = ex.Message.Contains("doesn't match"); }
        Ok(threw && Is(1), "wrong digest: nothing changes");
        Updater.Install(App(null), m => { });
        Ok(Is(9), "no digest: a click still installs");

        // --- the switch, opt-out, Skip
        var st = new Settings { KeepUpdated = true };
        File.WriteAllBytes(exe, FakeExe(1));
        AppInfo Ready(string digest) { var a = App(digest); a.Version = "1.0"; return a; }
        var ready = Ready(one);
        Ok(AutoRules.Eligible(st, ready), "switch on: every installed app is covered");
        Ok(!AutoRules.Eligible(st, Ready(null)), "no digest: the background leaves that release alone");
        AutoRules.FlipAuto(st, "Pulp");
        Ok(!AutoRules.AutoOn(st, "Pulp") && !AutoRules.Eligible(st, ready), "one app switched off stays off");
        st.Save();
        var back = Settings.Load();
        Ok(back.KeepUpdated && back.NoAuto.Contains("Pulp"), "both choices saved");
        AutoRules.FlipAuto(st, "Pulp");
        Ok(AutoRules.Eligible(st, ready), "and back on");
        File.WriteAllText(Settings.FilePath, "auto.Pulp=1\r\n");
        var legacy = Settings.Load();
        Ok(!legacy.KeepUpdated && AutoRules.AutoOn(legacy, "Pulp") && !AutoRules.Eligible(legacy, ready), "an old auto.Pulp=1 still works with the switch off");
        st.Skip["Pulp"] = "v2.0";
        Ok(!AutoRules.Eligible(st, ready), "after Restore that version isn't put back");
        st.Skip["Pulp"] = "v1.9";
        Ok(AutoRules.Eligible(st, ready), "a newer one is");
        st.Skip.Clear();

        // --- failures: once per check, three times per version
        st.LastCheck = now;
        AutoRules.Failed(st, "Pulp", "v2.0", "boom | bad");
        Ok(!AutoRules.Eligible(st, ready), "failed: not again before the next check");
        for (int i = 1; i < 3; i++) { st.LastCheck = now.AddHours(i * 6); Ok(AutoRules.Eligible(st, ready), "try " + (i + 1)); AutoRules.Failed(st, "Pulp", "v2.0", "boom"); }
        st.LastCheck = now.AddDays(9);
        Ok(!AutoRules.Eligible(st, ready) && AutoRules.MayTry(st, "Pulp", "v2.1"), "three tries, then only a new version");
        st.Save();
        Ok(AutoRules.Fail(Settings.Load(), "Pulp", "v2.0", out int tries, out _, out _) && tries == 3, "tries survive a restart");

        // --- not now: the download is in, but he's back
        threw = false;
        try { Updater.Install(App(null), m => { }, true, (run, pids) => false); } catch (NotNowException) { threw = true; }
        Ok(threw && Is(1), "asked again before anything is touched");

        // --- the new version doesn't stay up
        int starts = 0, asked = 0;
        Updater.StopOverride = a => { };
        Updater.StartOverride = (a, args) => starts++;
        Updater.PidsOverride = a => asked++ == 0 ? running : closed;
        var crash = App(null);
        int backups = Directory.GetDirectories(Path.Combine(Updater.BackupRoot, "Pulp")).Length;
        threw = false;
        try { Updater.Install(crash, m => { }); } catch (UpdateCrashedException) { threw = true; }
        Ok(threw && Is(1) && starts == 2, "crashed: the old version is back and started (" + starts + " starts)");
        Ok(Directory.GetDirectories(Path.Combine(Updater.BackupRoot, "Pulp")).Length <= backups, "and no Restore entry for the bad one");
        Updater.PidsOverride = a => running;   // the same app, or the copy it handed over to
        starts = 0;
        Updater.Install(App(null), m => { });
        Ok(Is(9) && starts == 1, "still running (or handed over): the update stays");

        Ok(AutoRules.RoundText(new[] { "Refill", "Fizz" }) == "Refill and Fizz updated" && AutoRules.RoundText(new[] { "Pulp" }) == "Pulp updated", "one note per round");

        Updater.PidsOverride = null; Updater.StopOverride = null; Updater.StartOverride = null; Updater.DownloadOverride = null; Updater.ExtractOverride = null;
        try { Directory.Delete(home, true); } catch { }
        Console.WriteLine(checks + " checks, " + fails + " failed");
        return fails == 0 ? 0 : 1;
    }
}

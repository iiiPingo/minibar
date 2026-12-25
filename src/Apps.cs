using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Minibar
{
    // ---------------------------------------------------------------- what Minibar knows about each app
    class AppDef
    {
        public string Name, Blurb;
        public string RunName;          // value name under HKCU\...\Run (null = starts through a scheduled task)
        public string RunArgs = "";     // args the app itself writes into its Run value
        public string StartArgs = "";   // args when Minibar starts it (quietly, into the tray)
        public string TaskName;         // Fizz: logon task instead of the Run key
        public string LogName = "crash.log";
        public Func<string, string> DataDir;   // exe path -> data folder
        public string[] Repos;          // github.com/iiiPingo/<repo>, tried in order (Echoa: "echoa", then its old name "sip")
        public bool Self;               // Minibar itself (Updates page only)
        public Version ExitSince;        // from this version on, "<App>.exe --exit" asks the running app to close cleanly
        public string Highlights;       // the line under the name: what the app is best at
        public string InfoTitle, Info;   // the (i) note on the card (Juice: which devices work)
        public bool WaitForWork;         // Pour, Blend: an update waits while it has a download or export running (yt-dlp/ffmpeg under it)
        public string WaitFor = "downloads finish";   // what such a queued update says it waits for: "Updates after <this>"
        public bool Beta;                // Blend: a BETA tag next to its name
        public bool ProductOnly;         // Blend: Visual Studio ships a Blend.exe too, so only an exe whose ProductName is exactly this app's counts
        public bool HasStartup => RunName != null || TaskName != null;   // Blend: a video player has nothing to start with Windows
        public bool Openable;            // Fizz, Pulp: Start also shows the app's window, and an Open button brings it back
        public bool NeedsAdmin;          // Fizz: runs as admin, so force-closing it (when --exit didn't work within 4 s) needs an admin prompt
    }

    static class Catalog
    {
        static string Roam(string n) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), n);

        public static readonly AppDef[] All =
        {
            new AppDef { Name = "Echoa", Blurb = "Volume mixer", RunName = "Echoa", DataDir = e => Roam("Echoa"), Highlights = "One click sets the default output  \u00b7  remembers each app's volume  \u00b7  quick mic mute", Repos = new[] { "echoa", "sip" }, ExitSince = new Version(1, 6) },
            new AppDef
            {
                Name = "Juice", Blurb = "Battery levels", RunName = "Juice", RunArgs = "--autostart", LogName = "juice.log",
                // Juice keeps its files next to the exe when it can write there, otherwise in %APPDATA%\Juice
                DataDir = e =>
                {
                    string d = e == null ? null : Path.GetDirectoryName(e);
                    return d != null && (File.Exists(Path.Combine(d, "settings.ini")) || File.Exists(Path.Combine(d, "juice.log"))) ? d : Roam("Juice");
                },
                Highlights = "Battery rings in the taskbar  \u00b7  low-battery alerts held during games  \u00b7  Bluetooth, AirPods, Logitech",
                Repos = new[] { "juice" }, ExitSince = new Version(1, 1),
                InfoTitle = "Which devices Juice can read",
                Info = "\u2022  Any Bluetooth device that shows a battery in Windows Settings: headphones, earbuds, mice, keyboards, controllers\n" +
                       "\u2022  AirPods and Beats (left, right and case)\n" +
                       "\u2022  Logitech mice and keyboards on a Unifying, Bolt or Lightspeed receiver (new in Juice 1.1)\n" +
                       "\u2022  SteelSeries Arctis Nova 5 / 5P / 5X\n" +
                       "\u2022  Attack Shark, Ajazz, ATK, VXE and similar 2.4 GHz mouse receivers\n" +
                       "\u2022  Xbox (over Bluetooth) and GameSir controllers\n\n" +
                       "Not yet: Razer, Corsair, HyperX and other brands' own USB receivers. Right-click Juice > Diagnostics shows everything it can see."
            },
            new AppDef { Name = "Pour", Blurb = "Video downloader", RunName = "Pour", RunArgs = "--tray", StartArgs = "--tray", DataDir = e => Roam("Pour"), Highlights = "Copy a link, get MP4 or MP3 up to 2K  \u00b7  whole playlists", Repos = new[] { "pour" }, ExitSince = new Version(1, 2), WaitForWork = true },
            // 2.0.0: Refill joins, right below Pour. Its hidden watcher (--watch) is what runs in the background;
            // Start / Open show its window (which also starts the watcher). --exit closes both.
            new AppDef { Name = "Refill", Blurb = "Download sorter", RunName = "Refill", RunArgs = "--watch", StartArgs = "--watch", DataDir = e => Roam("Refill"), Highlights = "Sorts new downloads into tidy folders  \u00b7  Undo for every move  \u00b7  waits until a download is done", Repos = new[] { "refill" }, ExitSince = new Version(1, 0), Openable = true },
            new AppDef { Name = "Pulp", Blurb = "Clipboard history", RunName = "Pulp", RunArgs = "--tray", StartArgs = "--tray", DataDir = e => Roam("Pulp"), Highlights = "Ctrl+Alt+V history with search and pins  \u00b7  strips tracking from links  \u00b7  screenshots too", Repos = new[] { "pulp" }, ExitSince = new Version(1, 3), Openable = true },
            // 3.0.0: Blend joins as a beta. Nothing of it runs in the background, so no start with Windows; Start just opens the player.
            new AppDef { Name = "Blend", Blurb = "Video player", DataDir = e => Roam("Blend"), Highlights = "HDR playback  ·  Anime4K upscaling  ·  skip intro  ·  built-in editor", Repos = new[] { "blend" }, ExitSince = new Version(1, 0), WaitForWork = true, WaitFor = "the export finishes", Beta = true, ProductOnly = true },
            // Fizz last: its card can carry the PawnIO / anti-cheat notice
            new AppDef { Name = "Fizz", Blurb = "In-game overlay", TaskName = "Fizz", DataDir = e => Roam("Fizz"), Highlights = "FPS + 1% low, temps, load, RAM and VRAM  \u00b7  easy to customize  \u00b7  nothing injected into games", Repos = new[] { "fizz" }, ExitSince = new Version(1, 1), NeedsAdmin = true, Openable = true },
        };

        public static readonly AppDef Minibar = new AppDef { Name = "Minibar", Blurb = "This app", Self = true, DataDir = e => Settings.Dir, Repos = new[] { "minibar" } };
    }

    // ---------------------------------------------------------------- live state of one app
    class AppInfo
    {
        public readonly AppDef Def;
        public AppInfo(AppDef d) { Def = d; }

        public string Exe;               // null = not found
        public string Source;            // where the path came from: "located", "running", "startup", "found"
        public string Version;           // null = unknown; always read from the exe itself, never stored
        public string ExeStamp;          // size|write time of the exe when Version was read
        public Bitmap Icon;
        public int IconFor;              // pixel size the icon was made for
        public string IconPath;

        public bool Running;
        public List<int> Pids = new List<int>();
        public long MemBytes;
        public DateTime? Since;          // when the oldest running process started (uptime in the pill)
        public string OtherCopy;         // running, but from a different exe than the one shown

        public bool? Startup;            // null = can't tell / not set up
        public string StartupNote;       // shown under the toggle when it can't be changed here
        public string StartupCmd;        // current Run value (or null)

        public string Busy;              // "Starting…" etc.
        public string Error; public DateTime ErrorUntil;

        // Fizz only
        public bool? PawnIO;
        public string PawnSetup;         // tools\PawnIO_setup*.exe next to Fizz.exe, if there

        public bool RecentCrash;         // its crash.log changed in the last 7 days

        // updates
        public Release Rel;              // latest release on GitHub (null = not checked yet)
        public bool Updating;
        public bool Queued;              // update waits until the app is idle (Pour: its downloads are done), then closes, updates and reopens it
        bool oldCleaned;
        // leftovers from swapping a running exe (Pour.old-123.exe): gone once the app is closed
        public void CleanOld()
        {
            if (Running) { oldCleaned = false; return; }
            if (oldCleaned || Exe == null || Def.Self) return;
            oldCleaned = true;
            try
            {
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Exe), Def.Name + ".old*.exe"))
                    try { File.Delete(f); } catch { }
            }
            catch { }
        }
        public string Backup;            // newest backup folder Minibar can restore (null = none)
        public string BackupLabel;       // its "was=" version, read once (not on every paint)
        public string Note; public DateTime NoteUntil;   // good news for a few seconds ("Updated to v1.3")

        public bool Found => Exe != null;
        public string DataDir => Def.DataDir(Exe);
        public string LogPath => Path.Combine(DataDir, Def.LogName);
    }

    static class Apps
    {
        static string RunKey => Settings.Sandbox != null ? @"Software\Minibar-Sandbox\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string ApprovedKey => Settings.Sandbox != null ? @"Software\Minibar-Sandbox\StartupApproved" : @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        public static string ProjectsRoot => Settings.Sandbox != null ? Path.Combine(Settings.Sandbox, "projects") : Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\", "Claude Projects");
        public static string Downloads => Settings.Sandbox != null ? Path.Combine(Settings.Sandbox, "downloads") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        // ------------------------------------------------------------ finding the exe
        public static string ExeFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int q = cmd.IndexOf('"', 1);
                return q > 1 ? cmd.Substring(1, q - 1) : null;
            }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return i > 0 ? cmd.Substring(0, i + 4) : null;
        }

        public static string ArgsFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return "";
            cmd = cmd.Trim();
            if (cmd.StartsWith("\"")) { int q = cmd.IndexOf('"', 1); return q > 0 ? cmd.Substring(q + 1).Trim() : ""; }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return i > 0 ? cmd.Substring(i + 4).Trim() : "";
        }

        public static string RunValue(string name)
        {
            if (name == null) return null;
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(name) as string; }
            catch { return null; }
        }

        static bool DisabledInTaskManager(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                    return k?.GetValue(name) is byte[] b && b.Length > 0 && (b[0] & 1) != 0;
            }
            catch { return false; }
        }

        public static bool SameFile(string a, string b) =>
            a != null && b != null && string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        public static Version FileVer(string path)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
            }
            catch { return new Version(0, 0); }
        }

        // ------------------------------------------------------------ is this file (or process) one of the apps?
        // Never by file name alone: Discord and browsers save repeat downloads as "Pulp (2).exe". The version
        // resource (ProductName / FileDescription / OriginalFilename) says what it really is.
        static readonly Dictionary<string, string> productCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static string ProductOf(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                string key = fi.FullName + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                lock (productCache)
                    if (productCache.TryGetValue(key, out var hit)) return hit;
                var v = FileVersionInfo.GetVersionInfo(path);
                string id = string.Join("|", new[] { v.ProductName, v.FileDescription, Path.GetFileNameWithoutExtension(v.OriginalFilename ?? ""), Path.GetFileNameWithoutExtension(v.InternalName ?? "") }
                    .Select(x => (x ?? "").Trim()));
                lock (productCache) { if (productCache.Count > 500) productCache.Clear(); productCache[key] = id; }
                return id;
            }
            catch { return null; }
        }

        // "Pulp.exe", "Pulp (2).exe", "Pulp(1) (1).exe": the names a download of Pulp.exe ends up with
        static bool DownloadName(string file, string app) =>
            System.Text.RegularExpressions.Regex.IsMatch(file, "^" + System.Text.RegularExpressions.Regex.Escape(app) + @"(\s*\(\d+\))*\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public static bool IsOldCopy(string path) => path != null && Path.GetFileName(path).IndexOf(".old", StringComparison.OrdinalIgnoreCase) >= 0;

        // allowOld: only for "is this process the app?". A running exe renamed during an update (Juice.old.exe, which
        // then wrote its own startup entry) is still the app running; it's just never picked as the exe to show or start.
        public static bool IsAppExe(string path, AppDef d, bool allowOld = false)
        {
            if (string.IsNullOrEmpty(path) || d == null) return false;
            string file = Path.GetFileName(path);
            if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || (!allowOld && IsOldCopy(path))) return false;
            // another program can have the same file name (Visual Studio's Blend.exe): the product name alone decides
            if (d.ProductOnly)
                return File.Exists(path) && (!IsOldCopy(path) || file.StartsWith(d.Name + ".old", StringComparison.OrdinalIgnoreCase))
                    && (ProductOf(path) ?? "").Split('|')[0].Equals(d.Name, StringComparison.OrdinalIgnoreCase);
            if (allowOld && IsOldCopy(path))
            {
                // "Juice.old.exe", "Pour.old-123.exe": what's left of the name must be the app's, and the version resource must not say otherwise
                if (!file.StartsWith(d.Name + ".old", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
                var p = (ProductOf(path) ?? "").Split('|');
                return !p.Any(x => x.Length > 0) || p.Any(x => x.Equals(d.Name, StringComparison.OrdinalIgnoreCase));
            }
            if (!File.Exists(path)) return false;
            // its own name: always (as before; an old Echoa build may still say "Sip" inside)
            if (file.Equals(d.Name + ".exe", StringComparison.OrdinalIgnoreCase)) return true;
            var parts = (ProductOf(path) ?? "").Split('|');
            // renamed: the version resource names the app, whatever the file is called
            if (parts.Any(x => x.Equals(d.Name, StringComparison.OrdinalIgnoreCase))) return true;
            // no version resource at all (Juice): a download-style name ("Juice (2).exe") is enough
            return !parts.Any(x => x.Length > 0) && DownloadName(file, d.Name);
        }

        // Explorer runs an exe opened inside a zip from %TEMP%\Temp1_<zip>\: nothing installed beside it would last
        public static bool InTemp(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return false;
                string full = Path.GetFullPath(path);
                foreach (var t in new[] { Path.GetTempPath(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp") })
                {
                    if (string.IsNullOrEmpty(t)) continue;
                    string root = Path.GetFullPath(t).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                    if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        public static string ProgramsDir => Settings.Sandbox != null ? Path.Combine(Settings.Sandbox, "programs") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

        // <App>.exe under C:\Claude Projects (a few levels deep, backups and .old.exe skipped) and Downloads\<App>
        // where installed apps go: beside Minibar's own folder when it has one (Downloads\Minibar -> Downloads\Pulp),
        // otherwise beside the exe itself (Minibar.exe straight in Downloads -> Downloads\Pulp)
        public static string AppsHome(string selfExe)
        {
            if (InTemp(selfExe)) return ProgramsDir;   // opened inside the zip: never install into Temp
            string mine = Path.GetDirectoryName(selfExe ?? "") ?? "";
            if (Path.GetFileName(mine).Equals("Minibar", StringComparison.OrdinalIgnoreCase))
                return Path.GetDirectoryName(mine) ?? mine;
            return mine;
        }

        static IEnumerable<string> Candidates(AppDef d, Settings s)
        {
            var found = new List<string>();
            void Walk(string dir, int depth)
            {
                if (depth < 0) return;
                try
                {
                    foreach (var f in Directory.GetFiles(dir, "*.exe"))
                        if (IsAppExe(f, d)) found.Add(f);
                    foreach (var sub in Directory.GetDirectories(dir))
                    {
                        string n = Path.GetFileName(sub);
                        if (n.Equals("Backups", StringComparison.OrdinalIgnoreCase) || n.Equals("backup", StringComparison.OrdinalIgnoreCase)
                            || n.Equals("source", StringComparison.OrdinalIgnoreCase) || n.StartsWith(".")) continue;
                        Walk(sub, depth - 1);
                    }
                }
                catch { }
            }
            try
            {
                if (Directory.Exists(ProjectsRoot))
                    foreach (var sub in Directory.GetDirectories(ProjectsRoot))
                        if (Path.GetFileName(sub).StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)
                            || (d.Name == "Echoa" && Path.GetFileName(sub).StartsWith("Echoa", StringComparison.OrdinalIgnoreCase)))
                            Walk(sub, 2);
            }
            catch { }
            string dl = Path.Combine(Downloads, d.Name);
            if (Directory.Exists(dl)) Walk(dl, 2);
            // a download saved loose (Discord: Downloads\Pulp (2).exe), and loose beside Minibar itself
            void Loose(string dir)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    foreach (var f in Directory.GetFiles(dir, d.Name + "*.exe"))
                        if (IsAppExe(f, d)) found.Add(f);
                }
                catch { }
            }
            Loose(Downloads);
            try { Loose(AppsHome(System.Windows.Forms.Application.ExecutablePath)); } catch { }
            // where Minibar's Install puts apps: next to Minibar's folder, or %LOCALAPPDATA%\Programs\<App>
            try
            {
                string side = Path.Combine(AppsHome(System.Windows.Forms.Application.ExecutablePath), d.Name);
                if (Directory.Exists(side) && !side.Equals(dl, StringComparison.OrdinalIgnoreCase)) Walk(side, 1);
            }
            catch { }
            string progs = Path.Combine(ProgramsDir, d.Name);
            if (Directory.Exists(progs)) Walk(progs, 1);
            // where Minibar found it before (Minibar may have moved: setup, a new folder), and its Start menu shortcut
            void Add(string f)
            {
                try
                {
                    if (string.IsNullOrEmpty(f) || !IsAppExe(f, d)) return;
                    found.Add(f);
                }
                catch { }
            }
            if (s != null && s.Seen.TryGetValue(d.Name, out var seen)) Add(seen);
            Add(StartMenu.TargetOf(d.Name));
            var distinct = new List<string>();
            foreach (var f in found) if (!distinct.Any(x => SameFile(x, f))) distinct.Add(f);
            return distinct;
        }

        public static void Locate(AppInfo a, Settings s, string runningPath)
        {
            string exe = null, src = null;
            if (s.Located.TryGetValue(a.Def.Name, out var loc) && File.Exists(loc)) { exe = loc; src = "located"; }
            else if (runningPath != null && File.Exists(runningPath) && !IsOldCopy(runningPath)) { exe = runningPath; src = "running"; }
            else
            {
                string run = ExeFromCommand(RunValue(a.Def.RunName));
                if (run == null && s.RunCmd.TryGetValue(a.Def.Name, out var kept)) run = ExeFromCommand(kept);
                if (run != null && IsAppExe(run, a.Def)) { exe = run; src = "startup"; }
                else
                {
                    exe = Candidates(a.Def, s).OrderByDescending(FileVer).ThenByDescending(f => { try { return File.GetLastWriteTimeUtc(f); } catch { return DateTime.MinValue; } }).FirstOrDefault();
                    src = exe != null ? "found" : null;
                }
            }
            if (exe != null && src != "located" && !a.Def.Self && (!s.Seen.TryGetValue(a.Def.Name, out var was) || !SameFile(was, exe)))
                s.Seen[a.Def.Name] = exe;   // saved with the other settings
            bool changed = !SameFile(exe, a.Exe) || (exe == null) != (a.Exe == null);
            a.Exe = exe;
            a.Source = src;
            ReadVersion(a, true);
            if (a.Def.Name == "Fizz") CheckFizz(a);
        }

        // The card icon, made on demand by whichever page draws first (Apps or Updates), so it never depends on which tab
        // was opened before. Rebuilt when the exe or size changes; always falls back to the built-in logo.
        public static void EnsureIcon(AppInfo a, int size)
        {
            string key = a.Exe ?? "builtin";
            if (a.Icon != null && a.IconFor == size && a.IconPath == key) return;
            a.Icon?.Dispose();
            a.Icon = null;
            try { a.Icon = (a.Found ? Native.ExeIcon(a.Exe, size) : null) ?? Native.BuiltInIcon(a.Def.Name, size); } catch { }
            a.IconFor = size;
            a.IconPath = key;
        }

        // for the smaller icon slots (Updates page, 36 px): same cached 44 px-style bitmap, scaled when drawn
        public static bool EnsureCardIcon(AppInfo a, int slotWidth)
        {
            EnsureIcon(a, (int)Math.Round(slotWidth * 44.0 / 36.0));
            return a.Icon != null;
        }

        public static string StampOf(string path)
        {
            try { var fi = new FileInfo(path); return fi.Exists ? fi.Length + "|" + fi.LastWriteTimeUtc.Ticks : null; }
            catch { return null; }
        }

        // The installed version is whatever the exe on disk says right now. An app's own updater swaps its exe in
        // place (same path), so a version remembered from an earlier look goes stale: re-read when the exe's size or
        // write time changed, or when force is set. Returns true when the shown version changed.
        public static bool ReadVersion(AppInfo a, bool force)
        {
            string stamp = a.Exe != null ? StampOf(a.Exe) : null;
            if (!force && stamp == a.ExeStamp && (a.Version != null || stamp == null)) return false;
            string old = a.Version;
            a.ExeStamp = stamp;
            a.Version = stamp != null ? VersionText(a.Exe) : null;
            if (old != a.Version) { a.Icon?.Dispose(); a.Icon = null; }
            return old != a.Version;
        }

        public static string VersionText(string path)
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                if (v.FileMajorPart == 0 && v.FileMinorPart == 0 && v.FileBuildPart == 0) return null;
                if (v.FileBuildPart == 0 && v.FilePrivatePart == 0) return v.FileMajorPart + "." + v.FileMinorPart;
                if (v.FilePrivatePart == 0) return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
                return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart;
            }
            catch { return null; }
        }

        // ------------------------------------------------------------ running or not (one process snapshot for all apps)
        public static void Scan(IList<AppInfo> apps, Settings s)
        {
            var byName = new Dictionary<string, List<Tuple<int, long>>>(StringComparer.OrdinalIgnoreCase);
            var started = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in apps) byName[a.Def.Name] = new List<Tuple<int, long>>();
            Process[] all = new Process[0];
            try { all = Process.GetProcesses(); } catch { }
            foreach (var p in all)
            {
                try
                {
                    var a = apps.FirstOrDefault(x => IsAppProcess(p, x));
                    if (a != null)
                    {
                        var l = byName[a.Def.Name];
                        long mem = 0;
                        try { mem = p.WorkingSet64; } catch { }
                        l.Add(Tuple.Create(p.Id, mem));
                        try { var st = p.StartTime; if (!started.TryGetValue(a.Def.Name, out var cur) || st < cur) started[a.Def.Name] = st; } catch { }   // admin processes: unknown
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
            foreach (var a in apps)
            {
                var l = byName[a.Def.Name];
                string path = null;
                // prefer a process running from the real exe; a leftover .old copy only counts as "running"
                foreach (var t in l)
                {
                    string p = Native.ProcessPath(t.Item1);
                    if (p == null || IsOldCopy(p)) continue;
                    path = p; break;
                }
                bool wasRunning = a.Running;
                a.Running = l.Count > 0;
                if (wasRunning && !a.Running && a.Exe != null) ReadVersion(a, true);   // it just exited (often after updating itself)
                a.Pids = l.Select(t => t.Item1).ToList();
                a.MemBytes = l.Sum(t => t.Item2);
                a.Since = a.Running && started.TryGetValue(a.Def.Name, out var since) ? since : (DateTime?)null;
                // the exe was moved or deleted (an old copy cleaned up): find it again
                if (a.Exe != null && !File.Exists(a.Exe)) { a.Icon?.Dispose(); a.Icon = null; a.Version = null; Locate(a, s, path); }
                // follow the running copy unless he picked a path himself
                if (a.Running && path != null && !SameFile(path, a.Exe) && !(a.Source == "located"))
                    Locate(a, s, path);
                if (a.Exe != null) ReadVersion(a, false);   // the exe changed under us (its own updater)
                a.OtherCopy = a.Running && path != null && a.Exe != null && !SameFile(path, a.Exe) ? path : null;
                if (a.Running != wasRunning && a.Def.Name == "Fizz") CheckFizz(a);
                a.CleanOld();
                a.RecentCrash = false;
                if (a.Def.LogName == "crash.log")
                    try
                    {
                        var fi = new FileInfo(a.LogPath);
                        a.RecentCrash = fi.Exists && fi.Length > 0 && fi.LastWriteTime > DateTime.Now.AddDays(-7);
                    }
                    catch { }
            }
        }

        // ------------------------------------------------------------ start / stop
        public static void Start(AppInfo a, string args = null)
        {
            if (a.Exe == null) throw new InvalidOperationException("Minibar can't find " + a.Def.Name + ".exe.");
            if (a.Def.TaskName != null && TaskQuery(a.Def.TaskName, out _) == 0)
            {
                // Fizz: its logon task runs it as admin without a UAC prompt
                if (Run("schtasks.exe", "/Run /TN \"" + a.Def.TaskName + "\"", out string o) == 0) return;
            }
            var psi = new ProcessStartInfo(a.Exe, args ?? a.Def.StartArgs)
            {
                UseShellExecute = true,                    // lets apps that need admin (Fizz) show their UAC prompt
                WorkingDirectory = Path.GetDirectoryName(a.Exe)
            };
            try { Process.Start(psi)?.Dispose(); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new OperationCanceledException("Cancelled at the admin prompt."); }
        }

        // a process of this app: called <App>, or a renamed copy ("Pulp (2)", or the exe he picked) that really is the app
        static bool IsAppProcess(Process p, AppInfo a)
        {
            string n = p.ProcessName;
            if (!a.Def.ProductOnly && n.Equals(a.Def.Name, StringComparison.OrdinalIgnoreCase)) return true;
            bool picked = a.Exe != null && n.Equals(Path.GetFileNameWithoutExtension(a.Exe), StringComparison.OrdinalIgnoreCase);
            if (!picked && !n.StartsWith(a.Def.Name, StringComparison.OrdinalIgnoreCase)) return false;
            string path = Native.ProcessPath(p.Id);
            return path != null && (SameFile(path, a.Exe) || IsAppExe(path, a.Def, allowOld: true));
        }

        // Start from the card for an app that shows nothing when it starts: start it and show its window
        // (Pulp: without --tray it opens its panel; Fizz: started, then asked to open its settings once it's up)
        public static void StartAndOpen(AppInfo a)
        {
            if (!a.Def.Openable) { Start(a); return; }
            if (a.Def.TaskName == null) { Start(a, ""); return; }
            Start(a);
            // Fizz may sit at an admin prompt first; once it runs, give it a moment to set up, then ask it to open
            for (int i = 0; i < 300 && PidsNow(a).Count == 0; i++) System.Threading.Thread.Sleep(100);
            if (PidsNow(a).Count == 0) return;
            System.Threading.Thread.Sleep(3000);
            Open(a);
        }

        // brings a running app's window up: a second "<App>.exe" (no args) tells the running one to show itself
        // (Pulp: its panel; Fizz: its settings, without an admin prompt)
        public static void Open(AppInfo a)
        {
            string exe = a.OtherCopy ?? a.Exe;
            if (exe == null || !File.Exists(exe)) throw new InvalidOperationException("Minibar can't find " + a.Def.Name + ".exe.");
            Process.Start(new ProcessStartInfo(exe, "") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
        }

        // the processes of this app right now (any copy, renamed ones too)
        public static List<int> PidsNow(AppInfo a)
        {
            var list = new List<int>();
            Process[] all = new Process[0];
            try { all = Process.GetProcesses(); } catch { }
            foreach (var p in all)
            {
                try { if (IsAppProcess(p, a)) list.Add(p.Id); }
                catch { }
                finally { p.Dispose(); }
            }
            return list;
        }

        // the args the app normally starts with: its own start-with-Windows command if it has one, else Minibar's quiet start
        public static string RestartArgs(AppInfo a)
        {
            string cmd = RunValue(a.Def.RunName);
            return cmd != null && SameFile(ExeFromCommand(cmd), a.Exe) ? ArgsFromCommand(cmd) : a.Def.StartArgs;
        }

        // busy with something an update would cut off: Pour downloading, Blend exporting (any process it started that's still running)
        public static bool BusyWithWork(AppInfo a)
        {
            if (!a.Def.WaitForWork || !a.Running || a.Pids.Count == 0) return false;
            try { return Native.DescendantsOf(a.Pids).Count > 0; } catch { return false; }
        }

        // can the background close it and start it again without any admin prompt?
        public static bool QuietOk(AppInfo a, List<int> pids)
        {
            if (!a.Def.NeedsAdmin) return pids.All(Native.CanTerminate);
            return a.Def.TaskName != null && a.Exe != null && a.Def.ExitSince != null && FileVer(a.Exe) >= a.Def.ExitSince
                && TaskQuery(a.Def.TaskName, out _) == 0;
        }

        // the args for starting it without a window: its start-with-Windows command, else the one it would write
        public static string QuietArgs(AppInfo a)
        {
            string cmd = RunValue(a.Def.RunName);
            return cmd != null && SameFile(ExeFromCommand(cmd), a.Exe) ? ArgsFromCommand(cmd) : a.Def.RunArgs;
        }

        // Start from the background: no admin prompt (it fails instead), and a window that was open comes back without focus
        public static void StartQuiet(AppInfo a, string args, bool showWindow, bool minimized)
        {
            if (a.Exe == null) throw new InvalidOperationException("Minibar can't find " + a.Def.Name + ".exe.");
            if (a.Def.TaskName != null && TaskQuery(a.Def.TaskName, out _) == 0
                && Run("schtasks.exe", "/Run /TN \"" + a.Def.TaskName + "\"", out string o) == 0) return;
            if (showWindow) Presence.StartNoFocus(a.Exe, args, minimized);
            else Process.Start(new ProcessStartInfo(a.Exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(a.Exe) })?.Dispose();
        }

        // force-closes the app and anything it started (Pour's yt-dlp, Fizz's PresentMon), then clears its tray icon.
        // quiet: never an admin prompt (NeedsAdminException instead).
        public static void Stop(AppInfo a, bool quiet = false)
        {
            // the processes right now: the last scan can be 1.5 s old
            var pids = PidsNow(a);
            if (pids.Count == 0) return;
            a.Pids = pids;
            // newer apps close themselves cleanly when asked (tray icon removed, everything saved)
            if (a.Def.ExitSince != null && a.Exe != null && FileVer(a.Exe) >= a.Def.ExitSince)
            {
                try
                {
                    try
                    {
                        using (var p = Process.Start(new ProcessStartInfo(a.Exe, "--exit") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(a.Exe) }))
                            p?.WaitForExit(3000);
                    }
                    catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
                    {
                        // only for an exe whose manifest demands admin. Fizz 1.1+ is asInvoker and its hub accepts
                        // --exit from a non-admin process, so it never gets here: no prompt for a clean close.
                        if (quiet) throw new NeedsAdminException(a.Def.Name);
                        RunElevated(a.Exe, "--exit", Path.GetDirectoryName(a.Exe));
                    }
                    for (int i = 0; i < 40 && StillRunning(pids); i++) System.Threading.Thread.Sleep(100);
                    if (!StillRunning(pids)) return;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { Log.Crash(ex); }
            }
            var wins = Native.WindowsOf(new HashSet<int>(pids));
            string args = "/F /T " + string.Join(" ", pids.Select(p => "/PID " + p));
            int rc = Run("taskkill.exe", args, out string output);
            if (!(a.Def.NeedsAdmin && rc != 0))
                for (int i = 0; i < 30 && StillRunning(pids); i++) System.Threading.Thread.Sleep(100);
            // only a process Minibar isn't allowed to close (running as admin) gets the admin prompt
            if (StillRunning(pids) && (a.Def.NeedsAdmin || pids.Any(p => !Native.CanTerminate(p))))
            {
                if (quiet) throw new NeedsAdminException(a.Def.Name);
                RunElevated("taskkill.exe", args);
                for (int i = 0; i < 30 && StillRunning(pids); i++) System.Threading.Thread.Sleep(100);
            }
            Native.RemoveTrayIcons(wins);
            if (StillRunning(pids)) throw new Exception(a.Def.Name + " didn't close.");
        }

        static bool StillRunning(List<int> pids)
        {
            foreach (int p in pids)
            {
                try { using (var pr = Process.GetProcessById(p)) if (!pr.HasExited) return true; }
                catch (ArgumentException) { }          // gone
                catch { return true; }                 // exists but we can't look at it (admin)
            }
            return false;
        }

        static int Run(string exe, string args, out string output)
        {
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                var sb = new System.Text.StringBuilder();
                using (var outDone = new System.Threading.ManualResetEvent(false))
                using (var errDone = new System.Threading.ManualResetEvent(false))
                using (var p = new Process { StartInfo = psi })
                {
                    // read both pipes as they come, so the timeout below always applies (a blocking read can hang forever)
                    p.OutputDataReceived += (o, e) => { if (e.Data == null) { try { outDone.Set(); } catch { } } else lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (o, e) => { if (e.Data == null) { try { errDone.Set(); } catch { } } else lock (sb) sb.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } lock (sb) output = sb.ToString(); return -1; }
                    outDone.WaitOne(2000); errDone.WaitOne(2000);
                    lock (sb) output = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -1; }
        }

        // one UAC prompt; throws OperationCanceledException if he says no
        static int RunElevated(string exe, string args, string dir = null)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true };
                if (dir != null) psi.WorkingDirectory = dir;
                using (var p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    p.WaitForExit(20000);
                    return p.HasExited ? p.ExitCode : -1;
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new OperationCanceledException("Cancelled at the admin prompt."); }
        }

        // ------------------------------------------------------------ start with Windows
        public static void ReadStartup(AppInfo a, Settings s, bool queryTask)
        {
            if (!a.Def.HasStartup) { a.Startup = null; a.StartupNote = null; return; }
            if (a.Def.RunName != null)
            {
                a.StartupCmd = RunValue(a.Def.RunName);
                string runExe = ExeFromCommand(a.StartupCmd);
                // an entry that points at a deleted copy doesn't start anything: show it as off (turning it on rewrites it)
                bool dead = runExe != null && !File.Exists(runExe);
                a.Startup = a.StartupCmd != null && !dead && !DisabledInTaskManager(a.Def.RunName);
                a.StartupNote = null;
                return;
            }
            if (!queryTask) return;
            int rc = TaskQuery(a.Def.TaskName, out bool enabled);
            if (rc != 0) { a.Startup = null; a.StartupNote = "Set up from Fizz itself the first time (it needs admin once)."; }
            else { a.Startup = enabled; a.StartupNote = null; }
        }

        static int TaskQuery(string name, out bool enabled)
        {
            enabled = false;
            int rc = Run("schtasks.exe", "/Query /TN \"" + name + "\" /FO CSV /NH", out string o);
            if (rc == 0) enabled = o.IndexOf("\"Disabled\"", StringComparison.OrdinalIgnoreCase) < 0;
            return rc;
        }

        // What to remember in settings.ini afterwards (run.<App>=), applied by the caller on the UI thread:
        // null = leave it as it is; Item1 true = the command to keep (Item2) / Item1 false = forget it.
        // Runs off the UI thread, so it never touches Settings itself.
        public static Tuple<bool, string> SetStartup(AppInfo a, string kept, bool on)
        {
            if (a.Def.TaskName != null)
            {
                if (TaskQuery(a.Def.TaskName, out _) != 0) throw new Exception("Open Fizz once and turn on \"Start with Windows\" there first.");
                RunElevated("schtasks.exe", "/Change /TN \"" + a.Def.TaskName + "\" " + (on ? "/ENABLE" : "/DISABLE"));
                return null;
            }
            Tuple<bool, string> remember = null;
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on)
                {
                    if (a.Exe == null) throw new Exception("Minibar can't find " + a.Def.Name + ".exe.");
                    // restore the app's own command if it was for this exe, otherwise write it the way the app does
                    string cmd = kept != null && SameFile(ExeFromCommand(kept), a.Exe) ? kept
                        : ("\"" + a.Exe + "\" " + a.Def.RunArgs).Trim();
                    string cur = k.GetValue(a.Def.RunName) as string;
                    if (cur == null || !SameFile(ExeFromCommand(cur), a.Exe)) k.SetValue(a.Def.RunName, cmd);
                    remember = Tuple.Create(false, (string)null);
                    try
                    {
                        using (var ap = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                            if (ap?.GetValue(a.Def.RunName) is byte[] b && b.Length > 0 && (b[0] & 1) != 0) ap.DeleteValue(a.Def.RunName, false);
                    }
                    catch { }
                }
                else
                {
                    if (k.GetValue(a.Def.RunName) is string cur) remember = Tuple.Create(true, cur);
                    k.DeleteValue(a.Def.RunName, false);
                }
            }
            return remember;
        }

        // ------------------------------------------------------------ Fizz: what it needs before it works
        public static void CheckFizz(AppInfo a)
        {
            bool installed = false;
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                        if (k != null && k.GetValue("DisplayVersion") != null) installed = true;
                }
                catch { }
            }
            a.PawnIO = installed;
            a.PawnSetup = null;
            try
            {
                string tools = a.Exe == null ? null : Path.Combine(Path.GetDirectoryName(a.Exe), "tools");
                if (tools != null && Directory.Exists(tools))
                    a.PawnSetup = Directory.GetFiles(tools, "PawnIO_setup*.exe").OrderByDescending(f => f).FirstOrDefault();
            }
            catch { }
        }

        public static void InstallPawnIO(AppInfo a)
        {
            if (a.PawnSetup == null) throw new Exception("PawnIO's installer isn't in Fizz's tools folder.");
            try { Process.Start(new ProcessStartInfo(a.PawnSetup) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(a.PawnSetup) })?.Dispose(); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new OperationCanceledException("Cancelled at the admin prompt."); }
        }

        // ------------------------------------------------------------ explorer helpers
        public static void OpenFolder(string dir)
        {
            if (!Directory.Exists(dir)) throw new Exception("That folder doesn't exist yet.");
            Process.Start("explorer.exe", "\"" + dir + "\"")?.Dispose();
        }

        public static void ShowFile(string file)
        {
            if (!File.Exists(file)) throw new Exception("No file there yet.");
            Process.Start("explorer.exe", "/select,\"" + file + "\"")?.Dispose();
        }

        public static void OpenText(string file)
        {
            if (!File.Exists(file)) throw new Exception("No log yet. That's a good sign.");
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + file + "\"") { UseShellExecute = true })?.Dispose();
        }
    }
}

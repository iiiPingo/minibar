using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace Minibar
{
    // One process as the Memory page sees it (filled by MemNative, or by hand in the tests)
    sealed class ProcSample
    {
        public int Pid, Session;
        public long Created;          // FILETIME, so a reused pid is never mistaken for the old process
        public long Private;          // private working set, bytes (Task Manager's "Memory" column)
        public string Image;          // file name, like "brave.exe"
        public string Path;           // null = Minibar may not look at it
        public bool SameUser;         // runs as the signed-in user (false also when that can't be checked)
        public string Name;           // what the row says: the exe's description, else its file name
        public string Product;        // the exe's ProductName (drink apps are found by it)
    }

    // One row: every process of the same app added up
    sealed class MemApp
    {
        public string Key, Name, Path, Drink;
        public long Bytes;
        public List<int> Pids = new List<int>();
        public List<long> Created = new List<long>();
        public bool Gone;             // closed while the mouse was over the list (the row stays until it leaves)
        public Bitmap Icon;
    }

    static class MemMath
    {
        public const int TopCount = 10;

        // Windows itself: never listed, never closed
        public static readonly HashSet<string> SystemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "Registry", "Memory Compression", "Secure System", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe",
            "services.exe", "lsass.exe", "lsaiso.exe", "svchost.exe", "dwm.exe", "fontdrvhost.exe", "sihost.exe", "taskhostw.exe",
            "ctfmon.exe", "RuntimeBroker.exe", "explorer.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe",
            "SearchApp.exe", "SearchUI.exe", "SearchIndexer.exe", "TextInputHost.exe", "conhost.exe", "dllhost.exe", "audiodg.exe", "spoolsv.exe",
            "WUDFHost.exe", "LockApp.exe", "ApplicationFrameHost.exe", "SystemSettings.exe", "smartscreen.exe", "SecurityHealthService.exe",
            "SecurityHealthSystray.exe", "MsMpEng.exe", "NisSrv.exe", "MpDefenderCoreService.exe", "MpCmdRun.exe", "SgrmBroker.exe",
            "WmiPrvSE.exe", "unsecapp.exe", "backgroundTaskHost.exe", "UserOOBEBroker.exe", "CompPkgSrv.exe", "Widgets.exe", "WidgetService.exe",
            "PhoneExperienceHost.exe", "CrossDeviceService.exe", "LogonUI.exe", "consent.exe", "dasHost.exe", "wlanext.exe", "taskmgr.exe",
            "ShellHost.exe", "StartMenuExperienceHost.exe", "msedgewebview2.exe", "AggregatorHost.exe", "MoUsoCoreWorker.exe", "TrustedInstaller.exe",
        };

        // security software (by file name, and by the folder it's installed in)
        public static readonly HashSet<string> SecurityNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "avp.exe", "avpui.exe", "ksde.exe", "ekrn.exe", "egui.exe", "bdagent.exe", "vsserv.exe", "bdservicehost.exe", "AvastUI.exe",
            "AvastSvc.exe", "avgui.exe", "AVGSvc.exe", "NortonSecurity.exe", "NortonUI.exe", "ns.exe", "mcshield.exe", "McUICnt.exe",
            "mbam.exe", "mbamtray.exe", "MBAMService.exe", "SophosUI.exe", "SophosHealth.exe", "CSFalconService.exe", "SentinelAgent.exe",
            "SentinelUI.exe", "PccNTMon.exe", "WRSA.exe", "fsorsp64.exe", "avguard.exe", "Avira.Systray.exe", "PSUAMain.exe", "360Tray.exe",
        };
        public static readonly string[] SecurityFolders =
        {
            @"\Windows Defender", @"\Microsoft\Windows Defender", @"\Kaspersky", @"\ESET\", @"\Bitdefender", @"\Avast Software", @"\AVG\",
            @"\Norton", @"\McAfee", @"\Malwarebytes", @"\Sophos", @"\CrowdStrike", @"\SentinelOne", @"\Trend Micro", @"\Webroot",
            @"\F-Secure", @"\Avira", @"\Panda Security", @"\Windows Security",
        };

        // Not listed (and so never closable): Windows, services, other users, security software, anything Minibar can't
        // look at, and Minibar itself.
        public static bool Excluded(ProcSample p, int mySession, int myPid, string myExe, string windir)
        {
            if (p == null || p.Pid <= 4 || p.Pid == myPid) return true;
            if (p.Session == 0 || p.Session != mySession) return true;          // services, other users' sessions
            if (!p.SameUser) return true;                                         // SYSTEM in this session, another user, or access denied
            if (string.IsNullOrEmpty(p.Path)) return true;                        // Minibar may not look at it
            if (SystemNames.Contains(p.Image ?? "") || SecurityNames.Contains(p.Image ?? "")) return true;
            string path = p.Path;
            if (myExe != null && string.Equals(path, myExe, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(p.Product, "Minibar", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(windir) && path.StartsWith(windir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (path.IndexOf(@"\WindowsApps\MicrosoftWindows.", StringComparison.OrdinalIgnoreCase) >= 0) return true;   // Start, Search, Widgets
            foreach (var f in SecurityFolders) if (path.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static string KeyOf(ProcSample p) => (!string.IsNullOrWhiteSpace(p.Name) ? p.Name.Trim() : p.Path ?? p.Image ?? "").ToLowerInvariant();

        // every process of one app becomes one row (all the brave.exe processes = "Brave Browser"), biggest first
        public static List<MemApp> Group(IEnumerable<ProcSample> samples, Func<string, string> drinkOf = null)
        {
            var byKey = new Dictionary<string, MemApp>();
            foreach (var p in samples)
            {
                string k = KeyOf(p);
                if (!byKey.TryGetValue(k, out var a))
                {
                    byKey[k] = a = new MemApp
                    {
                        Key = k, Path = p.Path,
                        Name = !string.IsNullOrWhiteSpace(p.Name) ? p.Name.Trim() : System.IO.Path.GetFileNameWithoutExtension(p.Image ?? "?"),
                        Drink = drinkOf?.Invoke(p.Product),
                    };
                }
                a.Bytes += Math.Max(0, p.Private);
                a.Pids.Add(p.Pid);
                a.Created.Add(p.Created);
            }
            return Sort(byKey.Values);
        }

        public static List<MemApp> Sort(IEnumerable<MemApp> apps) =>
            apps.OrderByDescending(a => a.Bytes).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Key, StringComparer.Ordinal).ToList();

        public static List<MemApp> Top(List<MemApp> sorted, int n = TopCount) => sorted.Take(n).ToList();

        // The mouse is over the list: rows keep their places. Numbers still update, a closed app stays as a dimmed row,
        // and newcomers wait. Once the mouse leaves, the fresh order goes in.
        public static List<MemApp> Merge(List<MemApp> shown, List<MemApp> latest, bool hold)
        {
            if (!hold || shown == null || shown.Count == 0) return latest;
            var now = latest.ToDictionary(a => a.Key);
            var list = new List<MemApp>();
            foreach (var old in shown)
            {
                if (now.TryGetValue(old.Key, out var fresh)) list.Add(fresh);
                else { old.Gone = true; list.Add(old); }
            }
            return list;
        }

        // "850 MB", "1.2 GB", "12 GB"
        public static string Size(long bytes)
        {
            double mb = Math.Max(0, bytes) / (1024.0 * 1024.0);
            if (mb < 1000) return Math.Round(mb).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            double gb = mb / 1024.0;
            return gb.ToString(gb < 100 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
        }

        public static int Percent(long used, long total) => total <= 0 ? 0 : (int)Math.Max(0, Math.Min(100, Math.Round(used * 100.0 / total)));

        // Smooth visual proportion (0..1) for a process row bar, anchored to max(topRowBytes, totalRam / 10)
        public static float BarProportion(long appBytes, long maxRowBytes, long totalRamBytes)
        {
            if (appBytes <= 0 || maxRowBytes <= 0) return 0f;
            long baseline = Math.Max(maxRowBytes, totalRamBytes > 0 ? totalRamBytes / 10 : 512L * 1024 * 1024);
            double f = (double)appBytes / Math.Max(1L, baseline);
            return f < 0 ? 0f : (f > 1.0 ? 1f : (float)f);
        }

        // Heavy memory consumer (>= 2 GB or >= 1/6th of system RAM): softly tinted with Theme.Red
        public static bool IsHeavy(long appBytes, long totalRamBytes)
        {
            if (appBytes <= 0) return false;
            const long TwoGb = 2L * 1024 * 1024 * 1024;
            return appBytes >= TwoGb || (totalRamBytes > 0 && appBytes >= totalRamBytes / 6);
        }

        public static string Usage(long used, long total) => Size(used) + " of " + Size(total);

        public const long LittleFreed = 100L * 1024 * 1024;   // under 100 MB counts as "little"

        // the honest result of Clean RAM, from "in use" measured before and after
        public static string CleanResult(long before, long after)
        {
            long freed = before - after;
            string change = "In use " + Size(before) + " → " + Size(after) + ".";
            if (freed <= 0) return "Nothing was freed. " + change + " Windows was already using memory well.";
            if (freed < LittleFreed) return "Only " + Size(freed) + " was freed. " + change + " Windows was already using memory well.";
            return "Freed " + Size(freed) + ". " + change;
        }

        public const string CleanCancelled = "Clean RAM was cancelled. Nothing was changed.";
        public const string CleanFailed = "Clean RAM couldn't run. Nothing was changed.";
    }

    sealed class MemSnapshot
    {
        public long Total, Used;
        public List<MemApp> Top = new List<MemApp>();
        public bool Failed;
    }

    static class MemNative
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        // the start of SYSTEM_PROCESS_INFORMATION (enough for what's needed; same layout on 32 and 64 bit through IntPtr)
        [StructLayout(LayoutKind.Sequential)]
        struct SPI
        {
            public uint NextEntryOffset, NumberOfThreads;
            public long WorkingSetPrivateSize;
            public uint HardFaultCount, NumberOfThreadsHighWatermark;
            public ulong CycleTime;
            public long CreateTime, UserTime, KernelTime;
            public ushort NameLength, NameMax;
            public IntPtr NameBuffer;
            public int BasePriority;
            public IntPtr UniqueProcessId, InheritedFromUniqueProcessId;
            public uint HandleCount, SessionId;
        }
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int needed);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, int access, out IntPtr tok);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr tok, int cls, IntPtr buf, int len, out int needed);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);

        public static bool Status(out long total, out long used)
        {
            var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            total = used = 0;
            if (!GlobalMemoryStatusEx(ref m)) return false;
            total = (long)m.ullTotalPhys;
            used = (long)(m.ullTotalPhys - m.ullAvailPhys);
            return true;
        }

        // every process with its private working set, in one call that needs no access to the processes
        public static List<ProcSample> Processes()
        {
            var list = new List<ProcSample>();
            int len = 1 << 20;
            IntPtr buf = IntPtr.Zero;
            try
            {
                for (int tries = 0; tries < 6; tries++)
                {
                    buf = Marshal.AllocHGlobal(len);
                    int st = NtQuerySystemInformation(5 /* SystemProcessInformation */, buf, len, out int needed);
                    if (st == 0) break;
                    Marshal.FreeHGlobal(buf); buf = IntPtr.Zero;
                    if (st != unchecked((int)0xC0000004)) return list;   // not STATUS_INFO_LENGTH_MISMATCH
                    len = Math.Max(len * 2, needed + (64 << 10));
                }
                if (buf == IntPtr.Zero) return list;
                long off = 0;
                for (int guard = 0; guard < 100000; guard++)
                {
                    var e = (SPI)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + off), typeof(SPI));
                    int pid = (int)e.UniqueProcessId.ToInt64();
                    string name = pid == 0 ? "Idle" : e.NameBuffer != IntPtr.Zero && e.NameLength > 0 ? Marshal.PtrToStringUni(e.NameBuffer, e.NameLength / 2) : "System";
                    list.Add(new ProcSample { Pid = pid, Session = (int)e.SessionId, Created = e.CreateTime, Private = e.WorkingSetPrivateSize, Image = name });
                    if (e.NextEntryOffset == 0) break;
                    off += e.NextEntryOffset;
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
            return list;
        }

        static readonly SecurityIdentifier me = SafeMe();
        static SecurityIdentifier SafeMe() { try { using (var w = WindowsIdentity.GetCurrent()) return w.User; } catch { return null; } }

        // the process runs as this user (any failure = no, so it's left out)
        public static bool SameUser(int pid)
        {
            if (me == null) return false;
            IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
            if (h == IntPtr.Zero) return false;
            IntPtr tok = IntPtr.Zero, buf = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(h, 0x0008 /* TOKEN_QUERY */, out tok)) return false;
                GetTokenInformation(tok, 1 /* TokenUser */, IntPtr.Zero, 0, out int need);
                if (need <= 0 || need > 4096) return false;
                buf = Marshal.AllocHGlobal(need);
                if (!GetTokenInformation(tok, 1, buf, need, out need)) return false;
                var sid = new SecurityIdentifier(Marshal.ReadIntPtr(buf));
                return sid == me;
            }
            catch { return false; }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (tok != IntPtr.Zero) CloseHandle(tok);
                CloseHandle(h);
            }
        }

        // still the very process that was listed (a pid can be reused after it exits)
        public static bool IsSame(int pid, long created)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return false;
            try { return GetProcessTimes(h, out long c, out _, out _, out _) && c == created; }
            finally { CloseHandle(h); }
        }

        public static bool Alive(int pid, long created)
        {
            IntPtr h = OpenProcess(0x00101000 /* QUERY_LIMITED | SYNCHRONIZE */, false, pid);
            if (h == IntPtr.Zero) return false;
            try
            {
                if (!GetProcessTimes(h, out long c, out long exit, out _, out _) || c != created) return false;
                return exit == 0;
            }
            finally { CloseHandle(h); }
        }

        public static bool VisibleTopLevel(IntPtr w) => IsWindowVisible(w) && GetWindow(w, 4 /* GW_OWNER */) == IntPtr.Zero;
    }

    // Reads memory on its own thread when asked (only while the Memory page shows), and closes apps.
    sealed class MemoryService : IDisposable
    {
        sealed class Info { public string Path, Name, Product; public bool SameUser; }

        readonly Action<Action> post;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<string, Info> info = new Dictionary<string, Info>();            // pid:created -> what it is (worker only)
        readonly Dictionary<string, Tuple<string, string>> desc = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase);  // path -> name, product
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly int mySession, myPid;
        readonly string myExe, windir;
        Thread th;
        volatile bool stop, wanted;
        public int IconSize = 32;

        public event Action<MemSnapshot> Sampled;

        public MemoryService(Action<Action> post)
        {
            this.post = post;
            using (var p = Process.GetCurrentProcess()) { mySession = p.SessionId; myPid = p.Id; }
            try { myExe = System.Windows.Forms.Application.ExecutablePath; } catch { }
            windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        }

        // one reading, soon (does nothing if one is already waiting)
        public void Request()
        {
            if (th == null)
            {
                th = new Thread(Loop) { IsBackground = true, Name = "Minibar memory" };
                th.SetApartmentState(ApartmentState.STA);   // icons come from the shell
                th.Start();
            }
            wanted = true;
            wake.Set();
        }

        void Loop()
        {
            while (!stop)
            {
                wake.WaitOne();
                if (stop) break;
                if (!wanted) continue;
                wanted = false;
                MemSnapshot snap;
                try { snap = Sample(); }
                catch (Exception ex) { Log.Crash(ex); snap = new MemSnapshot { Failed = true }; }
                if (!stop) post(() => Sampled?.Invoke(snap));
            }
        }

        MemSnapshot Sample()
        {
            var snap = new MemSnapshot();
            snap.Failed = !MemNative.Status(out snap.Total, out snap.Used);
            var procs = MemNative.Processes();
            var seen = new HashSet<string>();
            var keep = new List<ProcSample>();
            foreach (var p in procs)
            {
                if (p.Pid <= 4 || p.Session != mySession || p.Pid == myPid) continue;   // cheap rules first: nothing opened for these
                if (MemMath.SystemNames.Contains(p.Image) || MemMath.SecurityNames.Contains(p.Image)) continue;
                string k = p.Pid + ":" + p.Created;
                seen.Add(k);
                if (!info.TryGetValue(k, out var i))
                {
                    i = new Info { Path = Native.ProcessPath(p.Pid) };
                    i.SameUser = i.Path != null && MemNative.SameUser(p.Pid);
                    if (i.Path != null)
                    {
                        var d = Describe(i.Path);
                        i.Name = d.Item1; i.Product = d.Item2;
                    }
                    info[k] = i;
                }
                p.Path = i.Path; p.SameUser = i.SameUser; p.Name = i.Name; p.Product = i.Product;
                if (!MemMath.Excluded(p, mySession, myPid, myExe, windir)) keep.Add(p);
            }
            foreach (var k in info.Keys.Where(k => !seen.Contains(k)).ToList()) info.Remove(k);
            snap.Top = MemMath.Top(MemMath.Group(keep, DrinkOf));
            foreach (var a in snap.Top) a.Icon = IconOf(a.Path);
            return snap;
        }

        public static string DrinkOf(string product)
        {
            if (string.IsNullOrEmpty(product)) return null;
            var d = Catalog.All.FirstOrDefault(x => string.Equals(x.Name, product.Trim(), StringComparison.OrdinalIgnoreCase));
            return d?.Name;
        }

        Tuple<string, string> Describe(string path)
        {
            if (desc.TryGetValue(path, out var t)) return t;
            string name = null, product = null;
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                product = v.ProductName?.Trim();
                name = v.FileDescription?.Trim();
                if (string.IsNullOrEmpty(name) || name.Length > 60) name = product;
                if (!string.IsNullOrEmpty(name) && name.Length > 60) name = null;
            }
            catch { }
            if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(path);
            if (desc.Count > 2000) desc.Clear();
            return desc[path] = Tuple.Create(name, product);
        }

        Bitmap IconOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (icons.TryGetValue(path, out var b)) return b;
            try { b = Native.ExeIcon(path, IconSize); } catch { b = null; }
            if (icons.Count < 300) icons[path] = b;   // kept for good: shared with the UI, so never disposed while it may draw
            return b;
        }

        // ------------------------------------------------------------ closing (on a pool thread, never the UI)
        static List<Process> Live(MemApp a)
        {
            var list = new List<Process>();
            for (int i = 0; i < a.Pids.Count; i++)
            {
                if (!MemNative.IsSame(a.Pids[i], a.Created[i])) continue;
                try { list.Add(Process.GetProcessById(a.Pids[i])); } catch { }
            }
            return list;
        }

        public static int Remaining(MemApp a)
        {
            int n = 0;
            for (int i = 0; i < a.Pids.Count; i++) if (MemNative.Alive(a.Pids[i], a.Created[i])) n++;
            return n;
        }

        static void WaitGone(MemApp a, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms && Remaining(a) > 0) Thread.Sleep(150);
        }

        // Asks the app to close the normal way: drink apps with --exit, others by closing their windows (as the X does).
        // Returns how many of its processes are still running after a few seconds.
        public static int AskToClose(MemApp a, int waitMs = 5000)
        {
            var live = Live(a);
            try
            {
                if (live.Count == 0) return 0;
                var def = a.Drink == null ? null : Catalog.All.FirstOrDefault(d => d.Name == a.Drink);
                if (def != null && def.ExitSince != null && a.Path != null && Apps.FileVer(a.Path) >= def.ExitSince)
                {
                    try
                    {
                        using (var p = Process.Start(new ProcessStartInfo(a.Path, "--exit") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(a.Path) }))
                            p?.WaitForExit(3000);
                    }
                    catch (Win32Exception) { }
                }
                else
                {
                    var pids = new HashSet<int>(live.Select(p => p.Id));
                    foreach (var w in Native.WindowsOf(pids))
                        if (MemNative.VisibleTopLevel(w)) Native.PostMessage(w, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                    foreach (var p in live) { try { p.CloseMainWindow(); } catch { } }
                }
                WaitGone(a, waitMs);
                return Remaining(a);
            }
            finally { foreach (var p in live) p.Dispose(); }
        }

        // Only after he confirmed that unsaved work will be lost. Processes Minibar may not end are skipped.
        public static int ForceClose(MemApp a)
        {
            var live = Live(a);
            try
            {
                var wins = Native.WindowsOf(new HashSet<int>(live.Select(p => p.Id)));
                foreach (var p in live) { try { p.Kill(); } catch { } }
                WaitGone(a, 3000);
                Native.RemoveTrayIcons(wins);
                return Remaining(a);
            }
            finally { foreach (var p in live) p.Dispose(); }
        }

        public void Dispose()
        {
            stop = true;
            wake.Set();
        }
    }
}

namespace Minibar
{
    // Clean RAM. Minibar itself stays non-admin: the button starts "Minibar.exe --mb-clean-ram" elevated (runas),
    // which does only this, opens no window and exits. It takes no other input. Anything that says no is skipped.
    static class RamCleaner
    {
        public const string Switch = "--mb-clean-ram";

        // exactly the switch and nothing else (anything more = not the helper's call; it does nothing)
        public static bool IsHelper(string[] args) => args != null && args.Length >= 1 && args[0] == Switch;
        public static bool ValidHelperArgs(string[] args) => args != null && args.Length == 1 && args[0] == Switch;

        [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int cls, ref int info, int len);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetSystemFileCacheSize(IntPtr min, IntPtr max, int flags);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, int access, out IntPtr tok);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string sys, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr tok, bool all, ref TokPriv np, int len, IntPtr prev, IntPtr retLen);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);

        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct TokPriv { public int Count; public long Luid; public int Attr; }

        const int SystemMemoryListInformation = 80;
        const int MemoryEmptyWorkingSets = 2, MemoryFlushModifiedList = 3, MemoryPurgeStandbyList = 4;

        static bool Enable(string name)
        {
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008 /* ADJUST_PRIVILEGES | QUERY */, out IntPtr tok)) return false;
                try
                {
                    if (!LookupPrivilegeValue(null, name, out long luid)) return false;
                    var tp = new TokPriv { Count = 1, Luid = luid, Attr = 2 /* SE_PRIVILEGE_ENABLED */ };
                    return AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 0;
                }
                finally { CloseHandle(tok); }
            }
            catch { return false; }
        }

        static bool Command(int cmd)
        {
            try { int c = cmd; return NtSetSystemInformation(SystemMemoryListInformation, ref c, sizeof(int)) == 0; }
            catch { return false; }
        }

        // the helper's whole job. Exit code: 0 = at least one step worked, 1 = nothing could be done.
        public static int Run()
        {
            int done = 0;
            Enable("SeProfileSingleProcessPrivilege");   // memory list commands
            Enable("SeIncreaseQuotaPrivilege");          // the system working set (file cache)
            Enable("SeDebugPrivilege");                  // other processes' working sets

            // 1. every process's working set
            if (Command(MemoryEmptyWorkingSets)) done++;
            else
            {
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        IntPtr h = OpenProcess(0x1000 | 0x0100 /* QUERY_LIMITED | SET_QUOTA */, false, p.Id);
                        if (h == IntPtr.Zero) continue;   // access denied: skipped
                        try { if (EmptyWorkingSet(h)) done++; } finally { CloseHandle(h); }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            // 2. the system working set (file cache)
            try { if (SetSystemFileCacheSize(new IntPtr(-1), new IntPtr(-1), 0)) done++; } catch { }
            // 3. write the modified list out, 4. then drop the standby list
            if (Command(MemoryFlushModifiedList)) done++;
            if (Command(MemoryPurgeStandbyList)) done++;
            return done > 0 ? 0 : 1;
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Minibar
{
    // "Keep my apps updated": when a background install may happen. Pure, so it can be tested.
    static class AutoRules
    {
        public static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(10);
        public const int MaxTries = 3;   // per version

        public static bool Away(TimeSpan idle, bool fullscreen, bool sound) => idle >= AwayAfter && !fullscreen && !sound;

        // a closed app updates right away; a running one only when he's away and it has no download or export going
        public static bool MayInstall(bool running, TimeSpan idle, bool fullscreen, bool sound, bool busy) =>
            !running || (!busy && Away(idle, fullscreen, sound));

        // Minibar itself restarts: fine while its window is hidden, otherwise only when he's away
        public static bool MaySelf(bool windowShown, TimeSpan idle, bool fullscreen, bool sound) => !windowShown || Away(idle, fullscreen, sound);

        // 3 minutes after start, then every 6 hours (plus jitter) counted from the last good check, so restarts add none.
        // After waking from sleep: again if the last one is over an hour old. A check that failed waits 30 minutes.
        public static bool CheckDue(DateTime now, DateTime started, DateTime lastCheck, DateTime lastAttempt, DateTime woke, TimeSpan jitter)
        {
            if (now - started < TimeSpan.FromMinutes(3)) return false;
            if (woke > DateTime.MinValue && now - woke < TimeSpan.FromMinutes(2)) return false;
            if (now - lastAttempt < TimeSpan.FromMinutes(30) && woke <= lastAttempt) return false;
            var every = woke > lastCheck ? TimeSpan.FromHours(1) : TimeSpan.FromHours(6) + jitter;
            return lastCheck > now || now - lastCheck >= every;
        }

        // ---- settings
        // what an app's Auto switch shows
        public static bool AutoOn(Settings st, string app) => st.KeepUpdated ? !st.NoAuto.Contains(app) : st.AutoUpdate.Contains(app);

        public static void FlipAuto(Settings st, string app)
        {
            if (AutoOn(st, app)) { st.AutoUpdate.Remove(app); st.NoAuto.Add(app); }
            else { st.NoAuto.Remove(app); st.AutoUpdate.Add(app); }
        }

        // he went back from this version with Restore (or it didn't stay up)
        public static bool Skipped(Settings st, string app, string tag) =>
            st.Skip.TryGetValue(app, out var sk) && SameVersion(sk, tag);

        public static bool SameVersion(string a, string b)
        {
            var x = Updater.ParseVersion(a);
            return x != null ? x.Equals(Updater.ParseVersion(b)) : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // fail.<App>= tag|tries|lastcheck it happened after|reason
        public static void Failed(Settings st, string app, string tag, string reason)
        {
            int tries = Fail(st, app, tag, out int n, out _, out _) ? n : 0;
            st.Fails[app] = string.Join("|", tag, (tries + 1).ToString(), st.LastCheck.Ticks.ToString(),
                (reason ?? "").Replace("|", "/").Replace("\r", " ").Replace("\n", " "));
        }

        public static bool Fail(Settings st, string app, string tag, out int tries, out long check, out string reason)
        {
            tries = 0; check = 0; reason = null;
            if (!st.Fails.TryGetValue(app, out var v)) return false;
            var p = v.Split(new[] { '|' }, 4);
            if (p.Length < 4 || !SameVersion(p[0], tag) || !int.TryParse(p[1], out tries) || !long.TryParse(p[2], out check)) return false;
            reason = p[3];
            return true;
        }

        // after a failure: once more at the next check, three times at most
        public static bool MayTry(Settings st, string app, string tag) =>
            !Fail(st, app, tag, out int tries, out long check, out _) || (tries < MaxTries && check != st.LastCheck.Ticks);

        // may the background install this one at all (timing aside)?
        public static bool Eligible(Settings st, AppInfo a)
        {
            string name = a.Def.Name;
            return st.KeepUpdated && !st.NoAuto.Contains(name) && Updater.CanUpdate(a)
                && a.Rel.Digest != null                 // nothing to check the download against: only a click installs it
                && !Skipped(st, name, a.Rel.Tag) && MayTry(st, name, a.Rel.Tag);
        }

        public static string RoundText(IList<string> names)
        {
            var n = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (n.Count == 0) return null;
            string list = n.Count == 1 ? n[0] : string.Join(", ", n.Take(n.Count - 1)) + " and " + n[n.Count - 1];
            return list + " updated";
        }
    }

    // what Windows says he is doing right now
    static class Presence
    {
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public int cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);

        public static TimeSpan Idle()
        {
            var i = new LASTINPUTINFO { cbSize = Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.dwTime)) : TimeSpan.Zero;
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT Monitor, Work; public int Flags; }
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int max);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        const int GWL_STYLE = -16, GWL_EXSTYLE = -20, WS_CAPTION = 0x00C00000, WS_EX_TOOLWINDOW = 0x80;

        // a game, a presentation, or a borderless window covering its whole screen
        public static bool Fullscreen()
        {
            try
            {
                int state = 0;
                if (SHQueryUserNotificationState(out state) != 0) state = 0;
                if (state == 1) return false;   // locked or screen saver: the lock screen is a borderless fullscreen window too
                if (state == 2 || state == 3 || state == 4 || state == 7) return true;
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero || (GetWindowLong(h, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false;
                var cls = new System.Text.StringBuilder(64);
                GetClassName(h, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;   // the desktop itself
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                return GetWindowRect(h, out var r) && GetMonitorInfo(MonitorFromWindow(h, 2), ref mi)
                    && r.Left <= mi.Monitor.Left && r.Top <= mi.Monitor.Top && r.Right >= mi.Monitor.Right && r.Bottom >= mi.Monitor.Bottom;
            }
            catch { return true; }   // can't tell: don't interrupt
        }

        // anything audible on the default output, listened to for a second and a half (call off the UI thread)
        public static bool SoundPlaying()
        {
            object en = null, dev = null, meter = null;
            try
            {
                en = new MMDeviceEnumeratorCom();
                int hr = ((IMMDeviceEnumerator)en).GetDefaultAudioEndpoint(0 /* eRender */, 0 /* eConsole */, out var d);
                if (hr == unchecked((int)0x80070490)) return false;   // no output device at all
                Marshal.ThrowExceptionForHR(hr);
                dev = d;
                var iid = typeof(IAudioMeterInformation).GUID;
                Marshal.ThrowExceptionForHR(d.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out meter));
                for (int i = 0; i < 10; i++)
                {
                    Marshal.ThrowExceptionForHR(((IAudioMeterInformation)meter).GetPeakValue(out float peak));
                    if (peak > 0.0001f) return true;
                    Thread.Sleep(150);
                }
                return false;
            }
            catch (Exception ex) { Log.Crash(ex); return true; }
            finally
            {
                if (meter != null) Marshal.ReleaseComObject(meter);
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        // does one of these processes have a normal window on screen or in the taskbar (not an overlay or widget)?
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        public static void OpenWindow(ICollection<int> pids, out bool shown, out bool minimized)
        {
            bool s = false, m = true;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out int pid);
                if (pids.Contains(pid) && IsWindowVisible(h) && (GetWindowLong(h, GWL_STYLE) & WS_CAPTION) == WS_CAPTION
                    && (GetWindowLong(h, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) == 0) { s = true; m &= IsIconic(h); }
                return true;
            }, IntPtr.Zero);
            shown = s; minimized = s && m;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int pid, tid; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessW(string app, System.Text.StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string dir,
            ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        // starts an app so that its first window shows without taking focus
        public static void StartNoFocus(string exe, string args, bool minimized)
        {
            var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), dwFlags = 1 /* STARTF_USESHOWWINDOW */,
                wShowWindow = (short)(minimized ? 7 /* SW_SHOWMINNOACTIVE */ : 4 /* SW_SHOWNOACTIVATE */) };
            var cmd = new System.Text.StringBuilder(("\"" + exe + "\" " + args).Trim());
            if (!CreateProcessW(exe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr prms, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace Minibar
{
    static class Native
    {
        public static readonly int WM_SHOWMINIBAR = SafeRegister("Minibar.Show.v1");
        public static readonly int WM_EXITMINIBAR = SafeRegister("Minibar.Exit.v1");   // Minibar.exe --exit
        // "Apply to all apps" wrote new theme/accent values into the apps' settings files: open apps re-read them
        // (theme and accent only) and retheme live. Posted to every top-level window, wParam and lParam 0.
        public static readonly int WM_THEMESYNC = SafeRegister("Minibar.Theme.v1");
        public static void BroadcastThemeSync() { try { if (WM_THEMESYNC != 0) PostMessage(new IntPtr(0xFFFF), WM_THEMESYNC, IntPtr.Zero, IntPtr.Zero); } catch { } }
        static int SafeRegister(string n) { try { return RegisterWindowMessage(n); } catch { return 0; } }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string s);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        public const int SW_RESTORE = 9;
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        // ------------------------------------------------------------ processes
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder buf, ref int size);
        const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public static string ProcessPath(int pid)
        {
            if (pid <= 0) return null;
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString(0, n) : null;
            }
            finally { CloseHandle(h); }
        }

        // ------------------------------------------------------------ processes a process started (and theirs), console hosts left out
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32W
        {
            public int dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public int th32ModuleID, cntThreads, th32ParentProcessID, pcPriClassBase, dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W e);

        public static List<string> DescendantsOf(ICollection<int> pids)
        {
            var all = new List<Tuple<int, int, string>>();   // pid, parent, exe
            IntPtr snap = CreateToolhelp32Snapshot(2 /* TH32CS_SNAPPROCESS */, 0);
            if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return new List<string>();
            try
            {
                var e = new PROCESSENTRY32W { dwSize = Marshal.SizeOf(typeof(PROCESSENTRY32W)) };
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    all.Add(Tuple.Create(e.th32ProcessID, e.th32ParentProcessID, e.szExeFile ?? ""));
            }
            finally { CloseHandle(snap); }
            return Descendants(all, pids);
        }

        // pure part (tested in the workspace): walk the parent links down from pids
        public static List<string> Descendants(IList<Tuple<int, int, string>> all, ICollection<int> pids)
        {
            var found = new List<string>();
            var frontier = new HashSet<int>(pids);
            var seen = new HashSet<int>(pids);
            while (frontier.Count > 0)
            {
                var next = new HashSet<int>();
                foreach (var p in all)
                    if (frontier.Contains(p.Item2) && p.Item1 != p.Item2 && seen.Add(p.Item1))
                    {
                        next.Add(p.Item1);
                        string n = p.Item3.ToLowerInvariant();
                        if (n != "conhost.exe" && n != "werfault.exe") found.Add(p.Item3);
                    }
                frontier = next;
            }
            return found;
        }

        // ------------------------------------------------------------ windows of a process (for removing a stopped app's tray icon)
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

        // top-level windows and message-only windows (EnumWindows skips those; a tray icon is often owned by one)
        public static List<IntPtr> WindowsOf(ICollection<int> pids)
        {
            var list = new List<IntPtr>();
            try
            {
                EnumWindows((h, l) =>
                {
                    GetWindowThreadProcessId(h, out int pid);
                    if (pids.Contains(pid)) list.Add(h);
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            try
            {
                IntPtr h = IntPtr.Zero;
                for (int guard = 0; guard < 20000; guard++)
                {
                    h = FindWindowEx(HWND_MESSAGE, h, null, null);
                    if (h == IntPtr.Zero) break;
                    GetWindowThreadProcessId(h, out int pid);
                    if (pids.Contains(pid) && !list.Contains(h)) list.Add(h);
                }
            }
            catch { }
            return list;
        }

        // false only when the process is there but Minibar isn't allowed to close it (it runs as admin)
        public static bool CanTerminate(int pid)
        {
            try
            {
                IntPtr h = OpenProcess(0x0001 /* PROCESS_TERMINATE */, false, pid);
                if (h != IntPtr.Zero) { CloseHandle(h); return true; }
                return Marshal.GetLastWin32Error() != 5;   // 5 = access denied; anything else: gone
            }
            catch { return true; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA d);

        // a force-closed app leaves its tray icon behind until the mouse passes over it; remove it ourselves.
        // Matches icons added by window + id (WinForms NotifyIcon, and our own Shell_NotifyIcon code with small ids);
        // an icon added with a GUID (NIF_GUID) can't be removed this way, so apps should keep closing cleanly with --exit.
        public static void RemoveTrayIcons(IEnumerable<IntPtr> windows)
        {
            foreach (var h in windows)
                for (int id = 0; id <= 8; id++)
                {
                    try
                    {
                        var d = new NOTIFYICONDATA { cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)), hWnd = h, uID = id };
                        Shell_NotifyIcon(2, ref d);   // NIM_DELETE
                    }
                    catch { return; }
                }
        }

        // ------------------------------------------------------------ icons
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, int count, int flags);

        // test hook: lets the harness hand in icon frames where user32 isn't available
#pragma warning disable CS0649
        public static Func<string, int, Bitmap> IconSource;
#pragma warning restore CS0649

        static Bitmap RawIcon(string path, int size)
        {
            if (IconSource != null) return IconSource(path, size);
            try
            {
                var h = new IntPtr[1];
                var ids = new int[1];
                if (PrivateExtractIcons(path, 0, size, size, h, ids, 1, 0) < 1 || h[0] == IntPtr.Zero) return null;
                try { using (var ic = Icon.FromHandle(h[0])) return ic.ToBitmap(); }
                finally { DestroyIcon(h[0]); }
            }
            catch { return null; }
        }

        // The exe icon at `size`, with any transparent border trimmed off. Some icons
        // (Juice, Pour) draw their tile a little inside the canvas; without trimming
        // that tile comes out smaller than the others and the card's shadow shows
        // around it as a dark ring.
        public static Bitmap ExeIcon(string path, int size)
        {
            var bmp = RawIcon(path, size);
            if (bmp == null) return null;
            try
            {
                var r = TileBounds(bmp);
                int pad = Math.Min(Math.Min(r.Left, r.Top), Math.Min(bmp.Width - r.Right, bmp.Height - r.Bottom));
                if (r.Width < 4 || pad < 2) return bmp;           // tile already fills the canvas

                // ask for a bigger copy so the trimmed tile still has full detail
                int big = Math.Min(256, (int)Math.Ceiling(size * (double)bmp.Width / r.Width) + 1);
                var src = big > size ? RawIcon(path, big) : null;
                if (src != null) { bmp.Dispose(); bmp = src; r = TileBounds(bmp); }

                var outb = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(outb))
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);   // no fading at the cut edges
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(bmp, new Rectangle(0, 0, size, size), r.X, r.Y, r.Width, r.Height, GraphicsUnit.Pixel, ia);
                }
                bmp.Dispose();
                return outb;
            }
            catch { return bmp; }
        }

        // the app's logo built into Minibar, for apps that aren't installed yet (no exe to take it from)
        public static Bitmap BuiltInIcon(string app, int size)
        {
            try
            {
                using (var st = typeof(Native).Assembly.GetManifestResourceStream("appicon." + app + ".png"))
                {
                    if (st == null) return null;
                    using (var src = new Bitmap(st))
                    {
                        var outb = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using (var g = Graphics.FromImage(outb))
                        {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            g.DrawImage(src, new Rectangle(0, 0, size, size));
                        }
                        return outb;
                    }
                }
            }
            catch { return null; }
        }

        // square box around the clearly visible pixels (alpha > 128), centred on them
        static Rectangle TileBounds(Bitmap b)
        {
            int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly,
                               System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[d.Stride];
                for (int y = 0; y < b.Height; y++)
                {
                    Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, d.Stride);
                    for (int x = 0; x < b.Width; x++)
                        if (row[x * 4 + 3] > 128)
                        {
                            if (x < x0) x0 = x; if (x > x1) x1 = x;
                            if (y < y0) y0 = y; if (y > y1) y1 = y;
                        }
                }
            }
            finally { b.UnlockBits(d); }
            if (x1 < 0) return new Rectangle(0, 0, b.Width, b.Height);
            int w = x1 - x0 + 1, h = y1 - y0 + 1, s = Math.Max(w, h);
            int cx = x0 + w / 2, cy = y0 + h / 2;
            int rx = Math.Max(0, Math.Min(b.Width - s, cx - s / 2)), ry = Math.Max(0, Math.Min(b.Height - s, cy - s / 2));
            return new Rectangle(rx, ry, Math.Min(s, b.Width), Math.Min(s, b.Height));
        }
        // Live Win32 monitor + work area (never stale from .NET Screen static cache)
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [StructLayout(LayoutKind.Sequential)]
        struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }
        [DllImport("shell32.dll")] static extern uint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

        public static bool HasMonitorAt(Point pt)
        {
            try { return MonitorFromPoint(new POINT { X = pt.X, Y = pt.Y }, 0 /* MONITOR_DEFAULTTONULL */) != IntPtr.Zero; }
            catch { return true; }
        }

        public static List<Rectangle> TaskbarRects()
        {
            var rects = new List<Rectangle>();
            try
            {
                var h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
                if (h != IntPtr.Zero && IsWindowVisible(h) && GetWindowRect(h, out var r))
                    rects.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));

                IntPtr h2 = IntPtr.Zero;
                for (int guard = 0; guard < 32; guard++)
                {
                    h2 = FindWindowEx(IntPtr.Zero, h2, "Shell_SecondaryTrayWnd", null);
                    if (h2 == IntPtr.Zero) break;
                    if (IsWindowVisible(h2) && GetWindowRect(h2, out var r2))
                        rects.Add(Rectangle.FromLTRB(r2.Left, r2.Top, r2.Right, r2.Bottom));
                }

                var abd = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)) };
                if (SHAppBarMessage(5 /* ABM_GETTASKBARPOS */, ref abd) != 0)
                {
                    var rc = Rectangle.FromLTRB(abd.rc.Left, abd.rc.Top, abd.rc.Right, abd.rc.Bottom);
                    if (rc.Width > 0 && rc.Height > 0) rects.Add(rc);
                }
            }
            catch { }
            return rects;
        }

        public static bool MonitorWorkArea(Point pt, out Rectangle workingArea, out Rectangle monitorBounds)
        {
            try
            {
                IntPtr hm = MonitorFromPoint(new POINT { X = pt.X, Y = pt.Y }, 2 /* MONITOR_DEFAULTTONEAREST */);
                if (hm != IntPtr.Zero)
                {
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    if (GetMonitorInfo(hm, ref mi))
                    {
                        workingArea = Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
                        monitorBounds = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
                        return true;
                    }
                }
            }
            catch { }
            workingArea = Rectangle.Empty;
            monitorBounds = Rectangle.Empty;
            return false;
        }
    }
}

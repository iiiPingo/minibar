using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;

namespace Minibar
{
    enum BrightState { Reading, Ok, Unavailable }

    // one connected display, as shown on the Displays page (owned by the UI thread once handed over)
    class DisplayInfo
    {
        public string Key;              // GDI device name, e.g. \\.\DISPLAY1 (stable while it stays plugged in)
        public string Name;             // the monitor's own name (EDID), e.g. "DELL S2721DGF"
        public bool Primary, Internal;
        public string Connection;       // "HDMI", "DisplayPort", "Built-in"... or null
        public int Width, Height, Hz, Scale;   // Scale = Windows scaling in percent (100, 125, 150...)
        public Rectangle Bounds;        // physical pixels, for the order
        public BrightState State = BrightState.Reading;
        public int Brightness = -1;     // 0-100, -1 = not known yet
        public string Why;              // short reason when unavailable
        public List<int> RefreshRates = new List<int>();
        public List<InputOption> Inputs = new List<InputOption>();
        public int CurrentInput = -1;
        public string DevicePath;
        public DisplayExtrasCaps Extras;          // Contrast / Sharpness / Color preset support, from the cached capabilities string (null = none)
        public DisplayExtrasValues ExtraValues;   // read only when the drawer is opened; a fresh scan starts without them

        public bool HasExtras => !Internal && Extras != null && Extras.Any;

        public DisplayInfo Clone() => new DisplayInfo
        {
            Key = Key, Name = Name, Primary = Primary, Internal = Internal, Connection = Connection,
            Width = Width, Height = Height, Hz = Hz, Scale = Scale, Bounds = Bounds,
            State = State, Brightness = Brightness, Why = Why,
            RefreshRates = RefreshRates != null ? new List<int>(RefreshRates) : new List<int>(),
            Inputs = Inputs != null ? new List<InputOption>(Inputs) : new List<InputOption>(),
            CurrentInput = CurrentInput,
            DevicePath = DevicePath,
            Extras = Extras?.Clone()
        };
    }

    // Single shared live brightness & display state observed by both Displays page and Tray flyout.
    sealed class DisplayStateStore
    {
        struct WriteStamp { public int Pct; public long TimeMs; }
        public const int SettleGraceMs = 4500;

        readonly List<DisplayInfo> displays = new List<DisplayInfo>();
        readonly Dictionary<string, WriteStamp> writes = new Dictionary<string, WriteStamp>(StringComparer.OrdinalIgnoreCase);
        public DateTime LastRefreshUtc { get; private set; } = DateTime.MinValue;

        public IReadOnlyList<DisplayInfo> Displays => displays;

        public List<DisplayInfo> Snapshot() => displays.Select(d => d.Clone()).ToList();

        public bool NeedsRefresh(DateTime nowUtc, int maxAgeSeconds = 8) =>
            displays.Count == 0 || displays.Any(d => d.State == BrightState.Reading) || (nowUtc - LastRefreshUtc).TotalSeconds >= maxAgeSeconds;

        public void MergeScanned(List<DisplayInfo> scanned, DateTime nowUtc)
        {
            LastRefreshUtc = nowUtc;
            var merged = new List<DisplayInfo>();
            if (scanned != null)
            {
                foreach (var src in scanned)
                {
                    var d = src.Clone();
                    var was = displays.Find(x => string.Equals(x.Key, d.Key, StringComparison.OrdinalIgnoreCase));
                    if (was != null)
                    {
                        if (d.State == BrightState.Reading && d.Brightness < 0 && was.State == BrightState.Ok && was.Brightness >= 0)
                        {
                            d.State = BrightState.Ok;
                            d.Brightness = was.Brightness;
                        }
                        if (d.RefreshRates.Count == 0 && was.RefreshRates.Count > 0)
                            d.RefreshRates = new List<int>(was.RefreshRates);
                        if (!d.Internal && d.Inputs.Count == 0 && was.Inputs.Count > 0)
                        {
                            d.Inputs = new List<InputOption>(was.Inputs);
                            d.CurrentInput = was.CurrentInput;
                        }
                        if (!d.Internal && d.Extras == null && was.Extras != null) d.Extras = was.Extras.Clone();
                    }
                    merged.Add(d);
                }
            }
            displays.Clear();
            displays.AddRange(merged);
        }

        public void ReplaceForTest(List<DisplayInfo> list)
        {
            displays.Clear();
            writes.Clear();
            if (list != null) displays.AddRange(list.Select(d => d.Clone()));
            LastRefreshUtc = DateTime.UtcNow;
        }

        public void RecordWrite(string key, int pct, long nowMs)
        {
            if (string.IsNullOrEmpty(key)) return;
            pct = DisplayMath.Clamp(pct);
            writes[key] = new WriteStamp { Pct = pct, TimeMs = nowMs };
            // a short history, so the echo of an earlier step of a fast run of writes (Dim now, a drag) is still recognised
            if (!recent.TryGetValue(key, out var h)) recent[key] = h = new List<WriteStamp>();
            h.Add(new WriteStamp { Pct = pct, TimeMs = nowMs });
            h.RemoveAll(x => nowMs - x.TimeMs > EchoWindowMs || x.TimeMs > nowMs);
            if (h.Count > 32) h.RemoveRange(0, h.Count - 32);
            inFlight[key] = new WriteStamp { Pct = pct, TimeMs = nowMs };
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (d != null && d.State == BrightState.Ok) d.Brightness = pct;
        }

        public const int EchoWindowMs = 600;
        // a write Minibar asked for that DisplayService hasn't sent yet (slow DDC/CI ahead of it in the queue): until it lands,
        // a reading of the panel is the old level, not him changing it. Expires so a lost write can't block outside changes.
        public const int InFlightMaxMs = 3000;
        readonly Dictionary<string, List<WriteStamp>> recent = new Dictionary<string, List<WriteStamp>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, WriteStamp> inFlight = new Dictionary<string, WriteStamp>(StringComparer.OrdinalIgnoreCase);

        // DisplayService finished a write (sent, skipped or failed): the echo window for that value starts now
        public void MarkApplied(string key, int pct, long nowMs)
        {
            if (string.IsNullOrEmpty(key)) return;
            pct = DisplayMath.Clamp(pct);
            if (!recent.TryGetValue(key, out var h)) recent[key] = h = new List<WriteStamp>();
            h.Add(new WriteStamp { Pct = pct, TimeMs = nowMs });
            h.RemoveAll(x => nowMs - x.TimeMs > EchoWindowMs || x.TimeMs > nowMs);
            if (inFlight.TryGetValue(key, out var f) && f.Pct == pct) inFlight.Remove(key);
        }

        public bool HasWriteInFlight(string key, long nowMs)
        {
            if (string.IsNullOrEmpty(key) || !inFlight.TryGetValue(key, out var f)) return false;
            long age = nowMs - f.TimeMs;
            return age >= 0 && age < InFlightMaxMs;
        }

        public bool IsRecentWriteEcho(string key, int pct, long nowMs, int echoWindowMs = EchoWindowMs)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (HasWriteInFlight(key, nowMs)) return true;
            bool Near(WriteStamp st) { long age = nowMs - st.TimeMs; return age >= 0 && age < echoWindowMs && Math.Abs(pct - st.Pct) <= 2; }
            if (writes.TryGetValue(key, out var last) && Near(last)) return true;
            return recent.TryGetValue(key, out var h) && h.Any(Near);
        }

        public void ApplyExternalBrightness(string key, int pct)
        {
            if (string.IsNullOrEmpty(key)) return;
            pct = DisplayMath.Clamp(pct);
            writes.Remove(key);
            recent.Remove(key);
            inFlight.Remove(key);
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (d == null) return;
            d.State = BrightState.Ok;
            d.Why = null;
            d.Brightness = pct;
        }

        // The built-in panel's brightness changed outside Minibar (Fn keys, Quick Settings, Windows power plan): from
        // WmiMonitorBrightnessEvent, the power-setting notification or the internal-panel poll. Only the built-in panel
        // reports through WMI, so the target is always an Internal display (the instance name only picks between two
        // built-in panels). Ignored: Minibar's own writes coming back (echo) and a value the store already has, so the
        // three sources can report the same change without it being applied twice.
        public bool ProcessExternalWmiBrightness(string instanceName, int pct, long nowMs, bool syncEnabled,
            out DisplayInfo target, out List<KeyValuePair<string, int>> syncTargets)
        {
            target = null;
            syncTargets = new List<KeyValuePair<string, int>>();
            pct = DisplayMath.Clamp(pct);
            var internals = displays.Where(d => d.Internal).ToList();
            target = internals.Count > 1 && !string.IsNullOrEmpty(instanceName)
                ? internals.Find(d => !string.IsNullOrEmpty(d.DevicePath) && Brightness.Matches(instanceName, d.DevicePath)) ?? internals[0]
                : internals.FirstOrDefault();
            if (target == null) return false;
            string key = target.Key;
            if (IsRecentWriteEcho(key, pct, nowMs)) return false;
            if (target.State == BrightState.Ok && target.Brightness == pct) return false;
            ApplyExternalBrightness(key, pct);
            target = displays.Find(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
            if (syncEnabled)
            {
                foreach (var d in displays)
                {
                    if (d.State == BrightState.Ok && d.Key != null && !string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        RecordWrite(d.Key, pct, nowMs);
                        syncTargets.Add(new KeyValuePair<string, int>(d.Key, pct));
                    }
                }
            }
            return true;
        }

        public int MergeBrightnessRead(string key, int pct, string why, long nowMs)
        {
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (pct < 0)
            {
                writes.Remove(key);
                if (d != null) { d.State = BrightState.Unavailable; d.Why = why; }
                return -1;
            }
            pct = DisplayMath.Clamp(pct);
            int effective = pct;
            if (writes.TryGetValue(key, out var st))
            {
                long age = nowMs - st.TimeMs;
                if ((age >= 0 && age < SettleGraceMs) || Math.Abs(pct - st.Pct) <= 1)
                    effective = st.Pct;
                else
                    writes.Remove(key);
            }
            if (d != null) { d.State = BrightState.Ok; d.Why = null; d.Brightness = effective; }
            return effective;
        }

        public void MarkFailed(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            writes.Remove(key);
            inFlight.Remove(key);
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (d != null) { d.State = BrightState.Unavailable; d.Why = d.Internal ? "WMI" : "DDC/CI"; }
        }

        public void SetInputs(string key, List<InputOption> opts, int current)
        {
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (d == null) return;
            d.Inputs = opts != null ? new List<InputOption>(opts) : new List<InputOption>();
            d.CurrentInput = current;
        }

        public void SetExtrasCaps(string key, DisplayExtrasCaps caps)
        {
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (d != null && !d.Internal) d.Extras = caps?.Clone();
        }

        public void SetRate(string key, int hz)
        {
            var d = displays.Find(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
            if (d != null) d.Hz = hz;
        }
    }

    // ---------------------------------------------------------------- pure logic (tested off Windows)
    static class DisplayMath
    {
        public static int Clamp(int v) => v < 0 ? 0 : v > 100 ? 100 : v;

        // GetDpiForMonitor's effective DPI as the percentage Settings shows (96 = 100%, 144 = 150%)
        public static int ScalePercent(uint dpi) => dpi == 0 ? 100 : (int)Math.Round(dpi * 100.0 / 96.0);

        // a monitor's raw brightness range (DDC/CI: usually 0-100, some 0-255 or 0-50) <-> percent
        public static uint ToRaw(int pct, uint min, uint max)
        {
            pct = Clamp(pct);
            if (max <= min) return min;
            return (uint)(min + Math.Round((max - min) * pct / 100.0, MidpointRounding.AwayFromZero));
        }

        public static int ToPercent(uint raw, uint min, uint max)
        {
            if (max <= min) return 0;
            if (raw <= min) return 0;
            if (raw >= max) return 100;
            return Clamp((int)Math.Round((raw - min) * 100.0 / (max - min), MidpointRounding.AwayFromZero));
        }

        // dmDisplayFrequency is 0 or 1 when the driver uses its default: then the path's exact rate, rounded
        public static int Hz(int dmFrequency, uint num, uint den)
        {
            if (dmFrequency > 1) return dmFrequency;
            if (den == 0 || num == 0) return 0;
            return (int)Math.Round(num / (double)den);
        }

        // Primary first, then left to right, top to bottom
        public static List<DisplayInfo> Order(IEnumerable<DisplayInfo> all) =>
            all.OrderByDescending(d => d.Primary).ThenBy(d => d.Bounds.X).ThenBy(d => d.Bounds.Y).ThenBy(d => d.Key, StringComparer.OrdinalIgnoreCase).ToList();

        // DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY
        public static bool IsInternal(int tech) => tech == 6 /* LVDS */ || tech == 11 /* DP embedded (eDP) */ || tech == 13 /* UDI embedded */ || tech == unchecked((int)0x80000000);

        public static string Connection(int tech)
        {
            switch (tech)
            {
                case 0: return "VGA";
                case 4: return "DVI";
                case 5: return "HDMI";
                case 10: return "DisplayPort";
                case 15: return "Miracast";
                case 16: return "Wireless";
                case 17: return "Wireless";
                default: return IsInternal(tech) ? "Built-in" : null;
            }
        }

        public static string Resolution(DisplayInfo d) => d.Width > 0 && d.Height > 0 ? d.Width + " \u00D7 " + d.Height : "Unknown";
        public static string Rate(DisplayInfo d) => d.Hz > 0 ? d.Hz + " Hz" : "Unknown";
        public static string ScaleText(DisplayInfo d) => d.Scale > 0 ? d.Scale + "%" : "Unknown";

        // the name to show: the monitor's own, else something plain
        public static string NameFor(string friendly, bool internalPanel, int index)
        {
            friendly = (friendly ?? "").Trim();
            if (friendly.Length > 0 && !friendly.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)) return friendly;
            return internalPanel ? "Built-in display" : "Display " + index;
        }

        // The tray popup's tag on an external screen: its connection ("HDMI", "DisplayPort"...). Screens with the same
        // name on the same kind of connection also get "#1", "#2", counted left to right. null = no tag.
        public static string TrayTag(DisplayInfo d, IEnumerable<DisplayInfo> all)
        {
            if (d == null || d.Internal) return null;
            string conn = string.IsNullOrEmpty(d.Connection) ? null : d.Connection;
            var twins = (all ?? Enumerable.Empty<DisplayInfo>())
                .Where(x => x != null && !x.Internal && string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase)
                            && (string.IsNullOrEmpty(x.Connection) ? null : x.Connection) == conn)
                .OrderBy(x => x.Bounds.X).ThenBy(x => x.Bounds.Y).ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (twins.Count < 2) return conn;
            int n = twins.FindIndex(x => string.Equals(x.Key, d.Key, StringComparison.OrdinalIgnoreCase)) + 1;
            if (n == 0) return conn;
            return conn == null ? "#" + n : conn + " #" + n;
        }
    }

    // Rate limit for slider drags: the first value goes at once, then at most one every IntervalMs,
    // always ending on the last value (Tick while dragging, Flush on mouse-up). Time is passed in, so it's testable.
    sealed class Coalescer
    {
        public int IntervalMs = 70;
        long lastSent = long.MinValue / 2;
        int? pending, sentValue;

        public bool HasPending => pending != null;

        public int? Push(int v, long nowMs) { pending = DisplayMath.Clamp(v); return Tick(nowMs); }

        public int? Tick(long nowMs)
        {
            if (pending == null || nowMs - lastSent < IntervalMs) return null;
            return Take(nowMs);
        }

        public int? Flush(long nowMs) => pending == null ? null : Take(nowMs);

        int? Take(long nowMs)
        {
            int v = pending.Value;
            pending = null;
            if (sentValue == v) return null;   // already there
            sentValue = v;
            lastSent = nowMs;
            return v;
        }

        // the value on screen was read again (refresh): forget what was sent
        public void Reset() { pending = null; sentValue = null; lastSent = long.MinValue / 2; }
    }

    // ---------------------------------------------------------------- Win32: monitors, modes, names
    static class DisplayNative
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        delegate bool MonitorEnumProc(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int cbSize;
            public RECT rcMonitor, rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFOEX mi);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY;
            public int dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lParam);
        const int DM_DISPLAYFREQUENCY = 0x00400000;
        const int DM_INTERLACED = 2;
        const uint CDS_UPDATEREGISTRY = 0x00000001;
        const uint CDS_TEST = 0x00000002;
        const int DISP_CHANGE_SUCCESSFUL = 0;

        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);

        // ---- QueryDisplayConfig
        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)]
        struct PATH_SOURCE { public LUID adapterId; public uint id, modeInfoIdx, statusFlags; }
        [StructLayout(LayoutKind.Sequential)]
        struct PATH_TARGET
        {
            public LUID adapterId; public uint id, modeInfoIdx;
            public int outputTechnology, rotation, scaling;
            public uint refreshNum, refreshDen;
            public int scanLineOrdering, targetAvailable;
            public uint statusFlags;
        }
        [StructLayout(LayoutKind.Sequential)] struct PATH_INFO { public PATH_SOURCE source; public PATH_TARGET target; public uint flags; }
        [StructLayout(LayoutKind.Explicit, Size = 64)] struct MODE_INFO { [FieldOffset(0)] public uint infoType; }
        [StructLayout(LayoutKind.Sequential)] struct HEADER { public int type; public int size; public LUID adapterId; public uint id; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SOURCE_NAME { public HEADER header; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TARGET_NAME
        {
            public HEADER header;
            public uint flags;
            public int outputTechnology;
            public ushort edidManufactureId, edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
        }
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH_INFO[] paths, ref uint numModes, [Out] MODE_INFO[] modes, IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME req);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME req);
        const uint QDC_ONLY_ACTIVE_PATHS = 2;

        public class Target { public string Friendly, DevicePath; public int Tech; public uint RefreshNum, RefreshDen; }

        // GDI device name (\\.\DISPLAY1) -> the monitor's EDID name, connection type and exact refresh rate
        static Dictionary<string, Target> Targets()
        {
            var map = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
            try
            {
                PATH_INFO[] paths = null; MODE_INFO[] modes = null;
                uint np = 0, nm = 0;
                for (int tries = 0; tries < 3; tries++)
                {
                    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0) return map;
                    paths = new PATH_INFO[np]; modes = new MODE_INFO[nm];
                    int rc = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero);
                    if (rc == 0) break;
                    if (rc != 122 /* ERROR_INSUFFICIENT_BUFFER: changed in between */) return map;
                    paths = null;
                }
                if (paths == null) return map;
                for (int i = 0; i < np; i++)
                {
                    var p = paths[i];
                    var src = new SOURCE_NAME { header = new HEADER { type = 1, size = Marshal.SizeOf(typeof(SOURCE_NAME)), adapterId = p.source.adapterId, id = p.source.id } };
                    if (DisplayConfigGetDeviceInfo(ref src) != 0 || string.IsNullOrEmpty(src.viewGdiDeviceName)) continue;
                    var tgt = new TARGET_NAME { header = new HEADER { type = 2, size = Marshal.SizeOf(typeof(TARGET_NAME)), adapterId = p.target.adapterId, id = p.target.id } };
                    bool named = DisplayConfigGetDeviceInfo(ref tgt) == 0;
                    var t = new Target
                    {
                        Friendly = named ? tgt.monitorFriendlyDeviceName : null,
                        DevicePath = named ? tgt.monitorDevicePath : null,
                        Tech = named ? tgt.outputTechnology : p.target.outputTechnology,
                        RefreshNum = p.target.refreshNum, RefreshDen = p.target.refreshDen
                    };
                    // duplicated screens: one source, several targets; keep the first that has a name
                    if (!map.TryGetValue(src.viewGdiDeviceName, out var had) || (string.IsNullOrWhiteSpace(had.Friendly) && !string.IsNullOrWhiteSpace(t.Friendly)))
                        map[src.viewGdiDeviceName] = t;
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            return map;
        }

        // ---- which screens are in HDR (a gamma tint can't be used there)
        [StructLayout(LayoutKind.Sequential)] struct COLOR_INFO { public HEADER header; public uint value, colorEncoding, bitsPerColorChannel; }
        [StructLayout(LayoutKind.Sequential)] struct COLOR_INFO2 { public HEADER header; public uint value, colorEncoding, bitsPerColorChannel, activeColorMode; }
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref COLOR_INFO req);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref COLOR_INFO2 req);

        public static HashSet<string> HdrDevices()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint np, out uint nm) != 0) return set;
                var paths = new PATH_INFO[np]; var modes = new MODE_INFO[nm];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return set;
                for (int i = 0; i < np; i++)
                {
                    var p = paths[i];
                    var src = new SOURCE_NAME { header = new HEADER { type = 1, size = Marshal.SizeOf(typeof(SOURCE_NAME)), adapterId = p.source.adapterId, id = p.source.id } };
                    if (DisplayConfigGetDeviceInfo(ref src) != 0 || string.IsNullOrEmpty(src.viewGdiDeviceName)) continue;
                    var two = new COLOR_INFO2 { header = new HEADER { type = 15, size = Marshal.SizeOf(typeof(COLOR_INFO2)), adapterId = p.target.adapterId, id = p.target.id } };
                    bool hdr;
                    if (DisplayConfigGetDeviceInfo(ref two) == 0) hdr = two.activeColorMode == 2;   // Windows 11 24H2 and later
                    else
                    {
                        var one = new COLOR_INFO { header = new HEADER { type = 9, size = Marshal.SizeOf(typeof(COLOR_INFO)), adapterId = p.target.adapterId, id = p.target.id } };
                        hdr = DisplayConfigGetDeviceInfo(ref one) == 0 && (one.value & 2) != 0;
                    }
                    if (hdr) set.Add(src.viewGdiDeviceName);
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            return set;
        }

        public class Found { public DisplayInfo Info; public IntPtr HMonitor; public string DevicePath; }

        // every active display. Runs on the display worker thread, switched to per-monitor DPI awareness
        // for the call, so GetDpiForMonitor gives each monitor's own scale (not the system's).
        public static List<Found> Scan(bool includeRates = true)
        {
            IntPtr old = IntPtr.Zero;
            try { old = SetThreadDpiAwarenessContext(new IntPtr(-4) /* PER_MONITOR_AWARE_V2 */); } catch { }
            try
            {
                var targets = Targets();
                var mons = new List<IntPtr>();
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr d) => { mons.Add(h); return true; }, IntPtr.Zero);
                var list = new List<Found>();
                int n = 0;
                foreach (var h in mons)
                {
                    n++;
                    var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                    if (!GetMonitorInfo(h, ref mi)) continue;
                    var d = new DisplayInfo
                    {
                        Key = mi.szDevice,
                        Primary = (mi.dwFlags & 1) != 0,
                        Bounds = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom)
                    };
                    var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                    int freq = 0;
                    if (EnumDisplaySettings(mi.szDevice, -1 /* ENUM_CURRENT_SETTINGS */, ref dm))
                    {
                        d.Width = dm.dmPelsWidth; d.Height = dm.dmPelsHeight; freq = dm.dmDisplayFrequency;
                        if (includeRates) d.RefreshRates = SupportedRates(mi.szDevice, dm);
                    }
                    else { d.Width = d.Bounds.Width; d.Height = d.Bounds.Height; }
                    try { if (GetDpiForMonitor(h, 0 /* MDT_EFFECTIVE_DPI */, out uint dx, out _) == 0) d.Scale = DisplayMath.ScalePercent(dx); } catch { }
                    targets.TryGetValue(mi.szDevice, out var t);
                    d.Internal = t != null && DisplayMath.IsInternal(t.Tech);
                    d.Connection = t == null ? null : DisplayMath.Connection(t.Tech);
                    d.Hz = DisplayMath.Hz(freq, t?.RefreshNum ?? 0, t?.RefreshDen ?? 0);
                    if (d.Hz > 0 && d.RefreshRates.Count > 0 && !d.RefreshRates.Contains(d.Hz))
                    {
                        d.RefreshRates.Add(d.Hz);
                        d.RefreshRates.Sort((a, b) => b.CompareTo(a));
                    }
                    d.Name = DisplayMath.NameFor(t?.Friendly, d.Internal, n);
                    d.DevicePath = t?.DevicePath;
                    list.Add(new Found { Info = d, HMonitor = h, DevicePath = t?.DevicePath });
                }
                var order = DisplayMath.Order(list.Select(f => f.Info));
                // "Display 2" numbers follow the order on the page
                int k = 0;
                foreach (var d in order) { k++; if (d.Name.StartsWith("Display ") && int.TryParse(d.Name.Substring(8), out _)) d.Name = "Display " + k; }
                return order.Select(d => list.First(f => f.Info == d)).ToList();
            }
            finally { try { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); } catch { } }
        }

        static List<int> SupportedRates(string device, DEVMODE cur)
        {
            var rates = new HashSet<int>();
            try
            {
                var m = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                for (int i = 0; EnumDisplaySettings(device, i, ref m); i++)
                {
                    if (m.dmPelsWidth != cur.dmPelsWidth || m.dmPelsHeight != cur.dmPelsHeight) continue;
                    if (m.dmBitsPerPel != cur.dmBitsPerPel || m.dmDisplayOrientation != cur.dmDisplayOrientation) continue;
                    if ((m.dmDisplayFlags & DM_INTERLACED) != 0) continue;
                    if (m.dmDisplayFrequency < 23) continue;
                    rates.Add(m.dmDisplayFrequency);
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            return rates.OrderByDescending(x => x).ToList();
        }

        // Tests with CDS_TEST first before applying with CDS_UPDATEREGISTRY so we never leave a screen black.
        public static bool SetRefreshRate(string device, int hz)
        {
            if (string.IsNullOrEmpty(device) || hz < 23) return false;
            try
            {
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                if (!EnumDisplaySettings(device, -1 /* ENUM_CURRENT_SETTINGS */, ref dm)) return false;
                dm.dmDisplayFrequency = hz;
                dm.dmFields = DM_DISPLAYFREQUENCY;
                if (ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, CDS_TEST, IntPtr.Zero) != DISP_CHANGE_SUCCESSFUL) return false;
                return ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero) == DISP_CHANGE_SUCCESSFUL;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }
    }

    // ---------------------------------------------------------------- brightness: WMI (built-in panel) and DDC/CI (external)
    static class Brightness
    {
        // ---- DDC/CI through dxva2.dll. Handles are opened per call and always destroyed.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string desc; }
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMon, out uint n);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMon, uint n, [Out] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool DestroyPhysicalMonitors(uint n, [In] PHYSICAL_MONITOR[] arr);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint cur, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool SetMonitorBrightness(IntPtr h, uint v);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint cur, out uint max);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool SetVCPFeature(IntPtr h, byte code, uint v);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool GetCapabilitiesStringLength(IntPtr h, out uint len);
        [DllImport("dxva2.dll", SetLastError = true)] static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, [Out] byte[] buf, uint len);
        const byte VcpLuminance = 0x10;
        const byte VcpInput = 0x60;

        static T WithPhysical<T>(IntPtr hMon, Func<IntPtr, T> work, T none)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint n) || n == 0 || n > 16) return none;
            var arr = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, n, arr)) return none;
            try { return work(arr[0].h); }
            finally { try { DestroyPhysicalMonitors(n, arr); } catch { } }
        }

        // method: 1 = VCP 0x10 (fast, no capabilities string), 2 = GetMonitorBrightness (slower, the high-level API)
        public static int DdcRead(IntPtr hMon, out int method)
        {
            int m = 0;
            int pct = WithPhysical(hMon, h =>
            {
                for (int attempt = 0; attempt < 2; attempt++)   // DDC/CI often misses the first request after waking
                {
                    if (GetVCPFeatureAndVCPFeatureReply(h, VcpLuminance, IntPtr.Zero, out uint cur, out uint max) && max > 0) { m = 1; return DisplayMath.ToPercent(cur, 0, max); }
                    if (GetMonitorBrightness(h, out uint mn, out uint c2, out uint mx) && mx > mn) { m = 2; return DisplayMath.ToPercent(c2, mn, mx); }
                    Thread.Sleep(40);
                }
                return -1;
            }, -1);
            method = m;
            return pct;
        }

        public static bool DdcWrite(IntPtr hMon, int method, int pct)
        {
            return WithPhysical(hMon, h =>
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    if (method != 2 && GetVCPFeatureAndVCPFeatureReply(h, VcpLuminance, IntPtr.Zero, out _, out uint max) && max > 0)
                    { if (SetVCPFeature(h, VcpLuminance, DisplayMath.ToRaw(pct, 0, max))) return true; }
                    else if (GetMonitorBrightness(h, out uint mn, out _, out uint mx) && mx > mn)
                    { if (SetMonitorBrightness(h, DisplayMath.ToRaw(pct, mn, mx))) return true; }
                    Thread.Sleep(30);
                }
                return false;
            }, false);
        }

        public static int CapsQueryCountForTest;
        public static int VcpReadCountForTest;

        // the monitor's MCCS capabilities string (one slow query; the caller caches what it parses from it)
        public static string DdcReadCapabilities(IntPtr hMon)
        {
            CapsQueryCountForTest++;
            try
            {
                return WithPhysical(hMon, h =>
                {
                    if (!GetCapabilitiesStringLength(h, out uint len) || len < 4 || len > 16384) return null;
                    var buf = new byte[len];
                    if (!CapabilitiesRequestAndCapabilitiesReply(h, buf, len)) return null;
                    int n = Array.IndexOf(buf, (byte)0);
                    if (n < 0) n = buf.Length;
                    return System.Text.Encoding.ASCII.GetString(buf, 0, n);
                }, null);
            }
            catch (Exception ex) { Log.Crash(ex); return null; }
        }

        public static List<InputOption> DdcReadCapabilitiesInputs(IntPtr hMon) => DdcCapabilities.ParseInputs(DdcReadCapabilities(hMon));

        // any VCP code's current and maximum value (two tries: DDC/CI often misses the first request)
        public static bool DdcReadVcp(IntPtr hMon, byte code, out uint cur, out uint max)
        {
            VcpReadCountForTest++;
            uint c = 0, m = 0;
            bool ok = false;
            try
            {
                ok = WithPhysical(hMon, h =>
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out c, out m)) return true;
                        Thread.Sleep(40);
                    }
                    return false;
                }, false);
            }
            catch (Exception ex) { Log.Crash(ex); ok = false; }
            cur = c; max = m;
            return ok;
        }

        public static bool DdcSetVcp(IntPtr hMon, byte code, uint value)
        {
            try
            {
                return WithPhysical(hMon, h =>
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (SetVCPFeature(h, code, value)) return true;
                        Thread.Sleep(30);
                    }
                    return false;
                }, false);
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        public static int DdcReadCurrentInput(IntPtr hMon)
        {
            try
            {
                return WithPhysical(hMon, h =>
                {
                    if (GetVCPFeatureAndVCPFeatureReply(h, VcpInput, IntPtr.Zero, out uint cur, out _))
                        return (int)(cur & 0xFF);
                    return -1;
                }, -1);
            }
            catch (Exception ex) { Log.Crash(ex); return -1; }
        }

        public static bool DdcSetInput(IntPtr hMon, int code)
        {
            try
            {
                return WithPhysical(hMon, h =>
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (SetVCPFeature(h, VcpInput, (uint)code)) return true;
                        Thread.Sleep(30);
                    }
                    return false;
                }, false);
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // ---- WMI root\wmi for the built-in panel. instance = WmiMonitorBrightness.InstanceName, or null for the first active one.
        public static int WmiRead(string devicePath, out string instance)
        {
            instance = null;
            try
            {
                using (var q = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
                using (var res = q.Get())
                {
                    string first = null; int firstVal = -1;
                    foreach (ManagementObject o in res)
                        using (o)
                        {
                            string inst = o["InstanceName"] as string;
                            int v = Convert.ToInt32(o["CurrentBrightness"]);
                            if (first == null) { first = inst; firstVal = v; }
                            if (Matches(inst, devicePath)) { instance = inst; return DisplayMath.Clamp(v); }
                        }
                    instance = first;
                    return first == null ? -1 : DisplayMath.Clamp(firstVal);
                }
            }
            catch { return -1; }
        }

        public static bool WmiWrite(string instance, int pct)
        {
            try
            {
                using (var mc = new ManagementClass(@"root\wmi", "WmiMonitorBrightnessMethods", null))
                using (var all = mc.GetInstances())
                {
                    foreach (ManagementObject o in all)
                        using (o)
                        {
                            if (instance != null && !string.Equals(o["InstanceName"] as string, instance, StringComparison.OrdinalIgnoreCase)) continue;
                            using (var p = o.GetMethodParameters("WmiSetBrightness"))
                            {
                                p["Timeout"] = (uint)1;
                                p["Brightness"] = (byte)DisplayMath.Clamp(pct);
                                o.InvokeMethod("WmiSetBrightness", p, null)?.Dispose();
                            }
                            return true;
                        }
                }
            }
            catch { }
            return false;
        }

        // WMI: DISPLAY\BOE0A1B\4&2a7f1c0&0&UID8388688_0; device path: \\?\DISPLAY#BOE0A1B#4&2a7f1c0&0&UID8388688#{e6f07b5f-...}
        public static bool Matches(string wmiInstance, string devicePath)
        {
            if (string.IsNullOrEmpty(wmiInstance) || string.IsNullOrEmpty(devicePath)) return false;
            var p = devicePath.Split('#');
            if (p.Length < 3) return false;
            string want = ("DISPLAY\\" + p[1] + "\\" + p[2]).ToUpperInvariant();
            return wmiInstance.ToUpperInvariant().StartsWith(want);
        }
    }

    // ---------------------------------------------------------------- the worker: one background thread does all display work
    // Monitor scans, WMI and DDC/CI (slow I2C) never run on the UI thread. Brightness writes keep only the newest value per
    // display, so a slow monitor never builds up a backlog. Results are handed to `post` (the UI thread).
    sealed class DisplayService : IDisposable
    {
        sealed class Slot { public IntPtr HMon; public bool Internal; public string DevicePath, WmiInstance; public int Method = -1; public bool Dead; }

        readonly Action<Action> post;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Dictionary<string, int> pendingSet = new Dictionary<string, int>();
        readonly Dictionary<string, int> pendingInput = new Dictionary<string, int>();
        readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>();   // worker thread only
        sealed class CapsEntry { public List<InputOption> Inputs; public DisplayExtrasCaps Extras; }
        readonly Dictionary<string, CapsEntry> capsCache = new Dictionary<string, CapsEntry>(StringComparer.OrdinalIgnoreCase);   // worker thread only
        readonly HashSet<string> pendingExtrasRead = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<Tuple<string, byte>, uint> pendingVcp = new Dictionary<Tuple<string, byte>, uint>();
        Thread th;
        int scanGen;          // newest refresh asked for
        int doneGen;          // newest refresh the worker ran
        bool wantRatesAndInputs = true;
        bool wantForceCaps;
        volatile bool stop, quitWhenIdle;

#pragma warning disable CS0649
        public static bool NoHardwareWritesForTest;   // test suites: never change a real screen's brightness
        public static bool NoHardwareScansForTest;    // test suites: a window's real scan must never replace the fake displays
        public Func<bool, List<DisplayNative.Found>> ScanHookForTest;
        public Func<string, int> BrightnessReadHookForTest;
        public Func<IntPtr, List<InputOption>> CapsReadHookForTest;
        public Func<IntPtr, DisplayExtrasCaps> ExtrasCapsHookForTest;
        public Func<string, byte, uint[]> VcpReadHookForTest;      // key, code -> { cur, max } or null
        public Action<string, byte, uint> VcpWriteHookForTest;
#pragma warning restore CS0649

        public event Action<int, string, DisplayExtrasCaps> ExtrasCapsRead;   // gen, key, which extra controls it has
        public event Action<string, DisplayExtrasValues> ExtrasRead;          // key, current values (drawer opened)
        public event Action<string, byte, bool> VcpWritten;                   // key, code, ok

        public event Action<int, List<DisplayInfo>> Scanned;            // gen, displays (Reading state)
        public event Action<int, string, int, string> BrightnessRead;   // gen, key, percent or -1, why when -1
        public event Action<int, string, List<InputOption>, int> InputsRead;   // gen, key, inputs, currentCode
        public event Action<string> WriteFailed;                        // key
        public event Action<string, int> WriteDone;                     // key, percent: a write was sent, skipped or failed
        public event Action<string, int, bool> InputWritten;            // key, code, ok

        public DisplayService(Action<Action> post) { this.post = post; }

        public int Gen { get { lock (gate) return scanGen; } }

        void Ensure()
        {
            if (th != null) return;
            th = new Thread(Loop) { IsBackground = true, Name = "Minibar displays" };
            th.Start();
        }

        public int Refresh() => Refresh(true, false);

        public int Refresh(bool includeRatesAndInputs, bool forceCapabilities = false)
        {
            int g;
            lock (gate)
            {
                g = ++scanGen;
                wantRatesAndInputs = includeRatesAndInputs;
                if (forceCapabilities) wantForceCaps = true;
            }
            Ensure();
            wake.Set();
            return g;
        }

        public void Set(string key, int pct)
        {
            if (key == null) return;
            lock (gate) pendingSet[key] = DisplayMath.Clamp(pct);
            Ensure();
            wake.Set();
        }

        public void SetInput(string key, int code)
        {
            if (key == null || code <= 0) return;
            lock (gate) pendingInput[key] = code;
            Ensure();
            wake.Set();
        }

        // the drawer was opened: read the supported extra VCP codes (never from a scan, never from the tray flyout)
        public void ReadExtras(string key)
        {
            if (key == null) return;
            lock (gate) pendingExtrasRead.Add(key);
            Ensure();
            wake.Set();
        }

        // Contrast / Sharpness / Color preset write; only the newest value per screen and code is kept
        public void SetVcp(string key, byte code, uint value)
        {
            if (key == null) return;
            lock (gate) pendingVcp[Tuple.Create(key, code)] = value;
            Ensure();
            wake.Set();
        }

        void Loop()
        {
            while (!stop)
            {
                try
                {
                    if (!quitWhenIdle) wake.WaitOne();   // sleeps until asked (Dispose wakes it too)
                    if (stop) return;
                    while (!stop)
                    {
                        // brightness writes first (the slider is what he's looking at), newest value only
                        KeyValuePair<string, int>? w = null, inp = null;
                        KeyValuePair<Tuple<string, byte>, uint>? vcp = null;
                        string xread = null;
                        int g;
                        bool doRatesInputs = false, doForceCaps = false;
                        lock (gate)
                        {
                            if (pendingSet.Count > 0) { var f = pendingSet.First(); pendingSet.Remove(f.Key); w = f; }
                            else if (pendingInput.Count > 0) { var f = pendingInput.First(); pendingInput.Remove(f.Key); inp = f; }
                            else if (pendingVcp.Count > 0) { var f = pendingVcp.First(); pendingVcp.Remove(f.Key); vcp = f; }
                            else if (pendingExtrasRead.Count > 0 && !quitWhenIdle) { xread = pendingExtrasRead.First(); pendingExtrasRead.Remove(xread); }
                            g = scanGen;
                            if (g != doneGen && w == null && inp == null && vcp == null && xread == null) { doRatesInputs = wantRatesAndInputs; doForceCaps = wantForceCaps; wantForceCaps = false; }
                        }
                        if (w != null) { Write(w.Value.Key, w.Value.Value); continue; }
                        if (inp != null) { WriteInput(inp.Value.Key, inp.Value.Value); continue; }
                        if (vcp != null) { WriteVcp(vcp.Value.Key.Item1, vcp.Value.Key.Item2, vcp.Value.Value); continue; }
                        if (xread != null) { ReadExtrasNow(xread); continue; }
                        if (g != doneGen && !quitWhenIdle) { doneGen = g; RunScan(g, doRatesInputs, doForceCaps); continue; }
                        break;
                    }
                    if (quitWhenIdle) return;
                }
                catch (Exception ex) { Log.Crash(ex); }
            }
        }

        bool Stale(int g) { if (quitWhenIdle) return true; lock (gate) return g != scanGen; }

        void RunScan(int g, bool includeRatesAndInputs, bool forceCaps)
        {
            List<DisplayNative.Found> found;
            if (NoHardwareScansForTest && ScanHookForTest == null) return;
            try { found = ScanHookForTest != null ? ScanHookForTest(includeRatesAndInputs) : DisplayNative.Scan(includeRatesAndInputs); }
            catch (Exception ex) { Log.Crash(ex); found = new List<DisplayNative.Found>(); }
            var old = new Dictionary<string, Slot>(slots);
            slots.Clear();
            foreach (var f in found)
            {
                old.TryGetValue(f.Info.Key, out var was);
                bool same = was != null && was.DevicePath == f.DevicePath;
                slots[f.Info.Key] = new Slot
                {
                    HMon = f.HMonitor, Internal = f.Info.Internal, DevicePath = f.DevicePath,
                    // same monitor still there: remember which way worked
                    WmiInstance = same ? was.WmiInstance : null,
                    Method = same ? was.Method : -1
                };
            }
            var infos = found.Select(f => f.Info).ToList();
            post(() => Scanned?.Invoke(g, infos));

            // Pass 1: read brightness for all screens first so sliders appear immediately
            foreach (var d in infos)
            {
                if (Stale(g)) return;
                FlushPendingWrites();
                string why = null;
                int pct = BrightnessReadHookForTest != null ? BrightnessReadHookForTest(d.Key) : Read(d.Key, out why);
                string key = d.Key;
                post(() => BrightnessRead?.Invoke(g, key, pct, why));
            }

            // Pass 2 (Displays page only): asynchronously read and cache slow DDC/CI VCP 0x60 input capabilities
            if (!includeRatesAndInputs) return;
            foreach (var d in infos)
            {
                if (Stale(g)) return;
                FlushPendingWrites();
                string key = d.Key;
                if (!slots.TryGetValue(key, out var slot) || slot.Internal) continue;
                string cacheKey = CacheKey(key, slot);
                if (forceCaps || !capsCache.TryGetValue(cacheKey, out var entry))
                {
                    // one capabilities query serves both the input list and the extra controls
                    entry = new CapsEntry();
                    if (CapsReadHookForTest != null || ExtrasCapsHookForTest != null)
                    {
                        entry.Inputs = CapsReadHookForTest?.Invoke(slot.HMon);
                        entry.Extras = ExtrasCapsHookForTest?.Invoke(slot.HMon);
                    }
                    else
                    {
                        string caps = Brightness.DdcReadCapabilities(slot.HMon);
                        try { entry.Inputs = DdcCapabilities.ParseInputs(caps); entry.Extras = DdcCapabilities.ParseExtras(caps); }
                        catch (Exception ex) { Log.Crash(ex); }
                    }
                    entry.Inputs = entry.Inputs ?? new List<InputOption>();
                    entry.Extras = entry.Extras ?? new DisplayExtrasCaps();
                    capsCache[cacheKey] = entry;
                }
                var opts = entry.Inputs;
                if (!Stale(g) && entry.Extras.Any)
                {
                    var xc = entry.Extras.Clone();
                    post(() => ExtrasCapsRead?.Invoke(g, key, xc));
                }
                if (!Stale(g) && opts != null && opts.Count > 1)
                {
                    int cur = CapsReadHookForTest != null ? opts[0].Code : Brightness.DdcReadCurrentInput(slot.HMon);
                    var copy = new List<InputOption>(opts);
                    post(() => InputsRead?.Invoke(g, key, copy, cur));
                }
            }
        }

        void FlushPendingWrites()
        {
            KeyValuePair<string, int>[] ws = null;
            lock (gate)
            {
                if (pendingSet.Count > 0) { ws = pendingSet.ToArray(); pendingSet.Clear(); }
            }
            if (ws == null) return;
            foreach (var w in ws) Write(w.Key, w.Value);
        }

        int Read(string key, out string why)
        {
            why = null;
            if (!slots.TryGetValue(key, out var s)) { why = "gone"; return -1; }
            try
            {
                if (s.Internal)
                {
                    int v = Brightness.WmiRead(s.DevicePath, out string inst);
                    if (v >= 0) { s.WmiInstance = inst; s.Method = 0; return v; }
                }
                int m;
                int pct = Brightness.DdcRead(s.HMon, out m);
                if (pct >= 0) { s.Method = m; return pct; }
                // an external screen that's actually WMI-driven (some all-in-ones / tablets)
                if (!s.Internal)
                {
                    int v = Brightness.WmiRead(s.DevicePath, out string inst);
                    if (v >= 0 && Brightness.Matches(inst, s.DevicePath)) { s.WmiInstance = inst; s.Method = 0; return v; }
                }
                why = s.Internal ? "WMI" : "DDC/CI";
                s.Dead = true;
                return -1;
            }
            catch (Exception ex) { Log.Crash(ex); why = s.Internal ? "WMI" : "DDC/CI"; s.Dead = true; return -1; }
        }

        void Write(string key, int pct)
        {
            try
            {
                if (NoHardwareWritesForTest) return;
                if (!slots.TryGetValue(key, out var s) || s.Dead || s.Method < 0) return;
                bool ok;
                try { ok = s.Method == 0 ? Brightness.WmiWrite(s.WmiInstance, pct) : Brightness.DdcWrite(s.HMon, s.Method, pct); }
                catch (Exception ex) { Log.Crash(ex); ok = false; }
                if (!ok) post(() => WriteFailed?.Invoke(key));
            }
            finally { post(() => WriteDone?.Invoke(key, pct)); }   // the echo window starts when the screen really changed
        }

        void WriteInput(string key, int code)
        {
            if (!slots.TryGetValue(key, out var s) || s.Internal) return;
            bool ok = false;
            try { ok = Brightness.DdcSetInput(s.HMon, code); }
            catch (Exception ex) { Log.Crash(ex); ok = false; }
            post(() => InputWritten?.Invoke(key, code, ok));
        }

        static string CacheKey(string key, Slot slot) => !string.IsNullOrEmpty(slot.DevicePath) ? slot.DevicePath : key;

        void ReadExtrasNow(string key)
        {
            var v = new DisplayExtrasValues();
            try
            {
                if (!slots.TryGetValue(key, out var slot) || slot.Internal || !capsCache.TryGetValue(CacheKey(key, slot), out var entry) || !entry.Extras.Any)
                {
                    v.Failed = true;
                    return;
                }
                bool Read(byte code, out uint cur, out uint max)
                {
                    if (VcpReadHookForTest != null)
                    {
                        var r = VcpReadHookForTest(key, code);
                        cur = r != null ? r[0] : 0; max = r != null ? r[1] : 0;
                        return r != null;
                    }
                    return Brightness.DdcReadVcp(slot.HMon, code, out cur, out max);
                }
                int got = 0;
                if (entry.Extras.Contrast && Read(DdcCapabilities.VcpContrast, out uint c, out uint cm) && cm > 0)
                { v.ContrastMax = cm; v.Contrast = DisplayExtrasValues.ToPercent(c, cm); got++; }
                if (entry.Extras.Sharpness && Read(DdcCapabilities.VcpSharpness, out uint sh, out uint sm) && sm > 0)
                { v.SharpnessMax = sm; v.Sharpness = DisplayExtrasValues.ToPercent(sh, sm); got++; }
                if (entry.Extras.HasPresets && Read(DdcCapabilities.VcpColorPreset, out uint p, out _))
                { v.ColorPreset = (int)(p & 0xFF); got++; }
                v.Failed = got == 0;
            }
            catch (Exception ex) { Log.Crash(ex); v.Failed = true; }
            finally { post(() => ExtrasRead?.Invoke(key, v)); }
        }

        void WriteVcp(string key, byte code, uint value)
        {
            bool ok = false;
            try
            {
                if (VcpWriteHookForTest != null) { VcpWriteHookForTest(key, code, value); ok = true; }
                else if (NoHardwareWritesForTest) ok = true;
                else if (slots.TryGetValue(key, out var s) && !s.Internal) ok = Brightness.DdcSetVcp(s.HMon, code, value);
            }
            catch (Exception ex) { Log.Crash(ex); ok = false; }
            post(() => VcpWritten?.Invoke(key, code, ok));
        }

        // the tray flyout closed: send the brightness still waiting, then end the thread (a scan still going is dropped)
        public void StopWhenIdle()
        {
            quitWhenIdle = true;
            try { wake.Set(); } catch { }
        }

        public void Dispose()
        {
            stop = true;
            try { wake.Set(); } catch { }
        }
    }

    // Event-driven listener for built-in panel brightness keys / Windows Quick Settings (root\WMI WmiMonitorBrightnessEvent).
    // Zero polling; runs only when Sync brightness is on or Minibar/tray flyout is open, and never blocks the UI thread.
    sealed class WmiBrightnessWatcher : IDisposable
    {
        readonly Action<Action> post;
        readonly object gate = new object();
        ManagementEventWatcher watcher;
        bool running, disposed;

        public event Action<string, int> BrightnessChanged;

        public WmiBrightnessWatcher(Action<Action> post) { this.post = post; }

        public bool IsRunning { get { lock (gate) return running; } }

        public void Start()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            lock (gate)
            {
                if (disposed || running) return;
                running = true;
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                ManagementEventWatcher w = null;
                try
                {
                    // must be SELECT *: WqlEventQuery's parser throws "Invalid parameter" on a property list, so the
                    // watcher never started (2.4.0 before this fix)
                    var q = new WqlEventQuery(Query);
                    w = new ManagementEventWatcher(new ManagementScope(@"root\wmi"), q);
                    w.EventArrived += (o, e) =>
                    {
                        try
                        {
                            string inst = e.NewEvent["InstanceName"] as string;
                            int pct = DisplayMath.Clamp(Convert.ToInt32(e.NewEvent["Brightness"]));
                            post(() => BrightnessChanged?.Invoke(inst, pct));
                        }
                        catch { }
                    };
                    w.Start();
                    lock (gate)
                    {
                        if (disposed || !running) { try { w.Stop(); w.Dispose(); } catch { } return; }
                        watcher = w;
                    }
                }
                catch (Exception ex)
                {
                    try { w?.Dispose(); } catch { }
                    lock (gate) running = false;
                    // once per run: a PC without the event (no built-in panel) fails every time; the poll covers it
                    if (!loggedFailure) { loggedFailure = true; Log.Crash(new InvalidOperationException("WmiMonitorBrightnessEvent watcher did not start", ex)); }
                }
            });
        }

        public const string Query = "SELECT * FROM WmiMonitorBrightnessEvent";
        static bool loggedFailure;

        public void Stop()
        {
            ManagementEventWatcher w;
            lock (gate)
            {
                running = false;
                w = watcher;
                watcher = null;
            }
            if (w != null)
                System.Threading.Tasks.Task.Run(() => { try { w.Stop(); w.Dispose(); } catch { } });
        }

        public void Dispose()
        {
            lock (gate) disposed = true;
            Stop();
        }
    }

    // Fallback for laptops whose Fn keys don't raise WmiMonitorBrightnessEvent (common with hybrid GPUs): reads the
    // built-in panel's WmiMonitorBrightness.CurrentBrightness on its own background thread, every PollMs while enabled,
    // and right away on Poke() (the GUID_DEVICE_POWER_POLICY_VIDEO_BRIGHTNESS notification). Internal panel only, through
    // WMI: it never touches DDC/CI. Disabled = the thread sleeps without reading (no polling). Reports every value that
    // differs from its last read; the DisplayStateStore decides whether it's a real outside change.
    static class BrightnessPollRules
    {
        // zero polling when Sync is off and no brightness is on screen
        public static bool ShouldPoll(bool syncOn, bool displaysPageOpen, bool flyoutOpen) => syncOn || displaysPageOpen || flyoutOpen;
    }

    sealed class InternalBrightnessPoller : IDisposable
    {
        public const int PollMs = 500;
        readonly Action<Action> post;
        readonly Func<Tuple<string, int>> read;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object();
        Thread thread;
        bool enabled, stop;
        int last = -1;

        public event Action<string, int> BrightnessRead;

        // read: test hook (instance, percent; percent < 0 = nothing read)
        public InternalBrightnessPoller(Action<Action> post, Func<Tuple<string, int>> read = null)
        {
            this.post = post;
            this.read = read ?? (() => { int v = Brightness.WmiRead(null, out var inst); return Tuple.Create(inst, v); });
        }

        public bool Enabled
        {
            get { lock (gate) return enabled; }
            set
            {
                lock (gate)
                {
                    if (enabled == value || stop) return;
                    enabled = value;
                    if (value) last = -1;   // a fresh start reports the current value once
                    if (value && thread == null)
                    {
                        thread = new Thread(Loop) { IsBackground = true, Name = "Minibar internal brightness", Priority = ThreadPriority.BelowNormal };
                        thread.Start();
                    }
                }
                wake.Set();
            }
        }

        public void Poke() { lock (gate) { if (!enabled) return; } wake.Set(); }

        // one read, on the calling thread (tests, and the loop)
        public bool ReadOnce()
        {
            Tuple<string, int> r;
            try { r = read(); } catch { return false; }
            if (r == null || r.Item2 < 0) return false;
            int v = DisplayMath.Clamp(r.Item2);
            lock (gate) { if (v == last) return false; last = v; }
            post(() => BrightnessRead?.Invoke(r.Item1, v));
            return true;
        }

        void Loop()
        {
            while (true)
            {
                bool on;
                lock (gate) { if (stop) return; on = enabled; }
                wake.WaitOne(on ? PollMs : Timeout.Infinite);
                lock (gate) { if (stop) return; if (!enabled) continue; }
                ReadOnce();
            }
        }

        public void Dispose()
        {
            lock (gate) { stop = true; enabled = false; }
            try { wake.Set(); } catch { }
        }
    }
}

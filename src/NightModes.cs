using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Minibar
{
    // Dark mode and night light on the night schedule's times. Brightness dimming stays where it was (Dimming.cs).

    static class ModeRules
    {
        // inside [start, end) or not, and the start or end time passed last (MinValue: start == end, nothing to do)
        public static bool Phase(DateTime now, string start, string end, out DateTime since)
        {
            if (!DimSchedule.TryParseTime(start, out int a)) a = 22 * 60;
            if (!DimSchedule.TryParseTime(end, out int b)) b = 7 * 60;
            since = DateTime.MinValue;
            if (a == b) return false;
            bool active = DimSchedule.EvaluateWindow(now, a, b, 0).Active;
            since = now.Date.AddMinutes(active ? a : b);
            if (since > now) since = since.AddDays(-1);
            return active;
        }

        // colour of light at `k` of full warmth: 6500 K (no tint) down to 3400 K
        public static double[] Gains(double k)
        {
            double kelvin = 6500 - 3100 * Math.Max(0, Math.Min(1, k));
            double G(double t) => Math.Min(255, 99.4708025861 * Math.Log(t / 100) - 161.1195681661);
            double B(double t) => Math.Min(255, 138.5177312231 * Math.Log(t / 100 - 10) - 305.0447927307);
            return new[] { 1.0, Math.Min(1, G(kelvin) / G(6500)), Math.Min(1, B(kelvin) / B(6500)) };
        }

        // multiplied onto the screen's own ramp (256 red, 256 green, 256 blue), so a calibration stays
        public static ushort[] Tint(ushort[] original, double k)
        {
            var g = Gains(k);
            var r = new ushort[original.Length];
            for (int i = 0; i < r.Length; i++) r[i] = (ushort)Math.Round(original[i] * g[i / 256]);
            return r;
        }

        public static bool Near(ushort[] a, ushort[] b) =>
            a != null && b != null && a.Length == b.Length && a.Zip(b, (x, y) => Math.Abs(x - y)).All(d => d <= 512);
    }

    // ---- what the modes touch; faked in tests
    interface IScreens
    {
        IList<string> Names();
        bool Hdr(string name);
        ushort[] Read(string name);
        bool Write(string name, ushort[] ramp);
    }

    // the warm tint on each screen, with what was there before kept in memory and on disk
    class Tinter
    {
        sealed class Entry { public ushort[] Original, Tinted; }
        readonly Dictionary<string, Entry> mine = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        readonly IScreens screens;
        readonly object gate = new object();
        public List<string> HdrScreens = new List<string>();

        public Tinter(IScreens s) { screens = s; }
        public bool Active => mine.Count > 0;

        static string Folder => Path.Combine(Settings.Dir, "gamma");
        static string FileFor(string name) => Path.Combine(Folder, new string(name.Where(char.IsLetterOrDigit).ToArray()) + ".bin");

        public void Apply(double k)
        {
            lock (gate)
            {
                HdrScreens = new List<string>();
                foreach (var name in screens.Names())
                {
                    if (screens.Hdr(name)) { HdrScreens.Add(name); Restore(name); continue; }
                    var now = screens.Read(name);
                    if (now == null) continue;
                    if (!mine.TryGetValue(name, out var e)) e = new Entry { Original = now, Tinted = now };
                    if (ModeRules.Near(now, e.Tinted) && ModeRules.Near(now, ModeRules.Tint(e.Original, k)) && mine.ContainsKey(name)) continue;
                    // Windows refuses strong ramps on some PCs: the warmest it takes
                    for (double t = k; t > 0.001; t -= 0.05)
                    {
                        var want = ModeRules.Tint(e.Original, t);
                        var before = e.Tinted;
                        e.Tinted = want;
                        Save(name, e);   // on disk before the screen changes, so a killed Minibar can still be repaired
                        if (screens.Write(name, want)) { mine[name] = e; break; }
                        e.Tinted = before;
                    }
                    if (!mine.ContainsKey(name)) Delete(name);
                }
            }
        }

        public void RestoreAll()
        {
            lock (gate) foreach (var name in mine.Keys.ToList()) Restore(name);
        }

        void Restore(string name)
        {
            if (!mine.TryGetValue(name, out var e)) return;
            if (screens.Write(name, e.Original)) Delete(name);   // failed (unplugged): the file stays for the next start
            mine.Remove(name);
        }

        // at start: a tint left behind by a Minibar that was killed. Only if the screen still shows exactly that.
        public void Repair()
        {
            lock (gate)
                foreach (var name in screens.Names())
                {
                    try
                    {
                        string f = FileFor(name);
                        if (!File.Exists(f)) continue;
                        var b = File.ReadAllBytes(f);
                        if (b.Length == 3072)
                        {
                            var original = new ushort[768]; var tinted = new ushort[768];
                            Buffer.BlockCopy(b, 0, original, 0, 1536);
                            Buffer.BlockCopy(b, 1536, tinted, 0, 1536);
                            if (ModeRules.Near(screens.Read(name), tinted) && !screens.Write(name, original)) continue;
                        }
                        File.Delete(f);
                    }
                    catch (Exception ex) { Log.Crash(ex); }
                }
        }

        static void Save(string name, Entry e)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var b = new byte[3072];
                Buffer.BlockCopy(e.Original, 0, b, 0, 1536);
                Buffer.BlockCopy(e.Tinted, 0, b, 1536, 1536);
                File.WriteAllBytes(FileFor(name), b);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        static void Delete(string name) { try { File.Delete(FileFor(name)); } catch { } }
    }

    // the real screens. In a sandbox (tests, trial runs) there are none, so nothing ever changes his colours.
    class RealScreens : IScreens
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr mode);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool GetDeviceGammaRamp(IntPtr dc, [Out] ushort[] ramp);
        [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr dc, ushort[] ramp);

        HashSet<string> hdr = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public IList<string> Names()
        {
            if (Settings.Sandbox != null) return new string[0];
            hdr = DisplayNative.HdrDevices();
            return System.Windows.Forms.Screen.AllScreens.Select(s => s.DeviceName).ToList();
        }
        public bool Hdr(string name) => hdr.Contains(name);

        static T With<T>(string name, Func<IntPtr, T> f)
        {
            IntPtr dc = CreateDC(null, name, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return default(T);
            try { return f(dc); }
            finally { DeleteDC(dc); }
        }
        public ushort[] Read(string name) => With(name, dc => { var r = new ushort[768]; return GetDeviceGammaRamp(dc, r) ? r : null; });
        public bool Write(string name, ushort[] ramp) => With(name, dc => SetDeviceGammaRamp(dc, ramp));
    }

    // ---- Windows' dark mode
    static class WindowsTheme
    {
        static string KeyPath => Settings.Sandbox != null ? @"Software\Minibar-Sandbox\Personalize" : @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        static readonly string[] Values = { "AppsUseLightTheme", "SystemUsesLightTheme" };

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);

        // writes only what differs, then tells running programs
        public static void Set(bool dark)
        {
            bool changed = false;
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                foreach (var v in Values)
                    if (!(k.GetValue(v) is int cur) || cur != (dark ? 0 : 1)) { k.SetValue(v, dark ? 0 : 1, RegistryValueKind.DWord); changed = true; }
            if (!changed || Settings.Sandbox != null) return;
            // off the UI thread, and a hung program is skipped after 2 s
            ThreadPool.QueueUserWorkItem(_ => SendMessageTimeout((IntPtr)0xffff, 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet", 0x0002 /* SMTO_ABORTIFHUNG */, 2000, out IntPtr r));
        }
    }

    // ---- Windows Night light: no public API, so its (undocumented) registry records are read and checked byte for byte.
    // Anything that isn't exactly the layout below is left alone.
    static class WindowsNightLight
    {
        // test hook: path -> bytes, instead of the registry
#pragma warning disable CS0649
        public static Dictionary<string, byte[]> Fake;
#pragma warning restore CS0649

        static string Root => (Settings.Sandbox != null ? @"Software\Minibar-Sandbox\CloudStore" : @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current");
        const string StateName = "windows.data.bluelightreduction.bluelightreductionstate";
        const string SettingsName = "windows.data.bluelightreduction.settings";

        // the state records: the default one, plus per-device ones on newer builds
        static List<string> Keys(string name)
        {
            if (Fake != null) return Fake.Keys.Where(k => k.EndsWith("\\" + name) || k.EndsWith("\\" + name + "perdevice")).ToList();
            var list = new List<string>();
            using (var root = Registry.CurrentUser.OpenSubKey(Root))
                foreach (var sub in root?.GetSubKeyNames() ?? new string[0])
                    foreach (var n in new[] { name, name + "perdevice" })
                        if (sub.EndsWith("$" + n, StringComparison.OrdinalIgnoreCase)) list.Add(sub + "\\" + n);
            return list;
        }

        static byte[] Get(string path)
        {
            if (Fake != null) return Fake.TryGetValue(path, out var b) ? b : null;
            using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + path)) return k?.GetValue("Data") as byte[];
        }

        static void Put(string path, byte[] data)
        {
            if (Fake != null) { Fake[path] = data; return; }
            using (var k = Registry.CurrentUser.OpenSubKey(Root + "\\" + path, true)) k?.SetValue("Data", data, RegistryValueKind.Binary);
        }

        // 43 42 01 00 0A 02 01 00 2A 06 <time> 2A 2B 0E <length> <inner> 00 00 00
        sealed class Blob { public long Time; public byte[] Inner; }

        static Blob Parse(byte[] b)
        {
            byte[] head = { 0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06 };
            if (b == null || b.Length < 24 || !head.SequenceEqual(b.Take(head.Length))) return null;
            int i = head.Length, shift = 0;
            long time = 0;
            while (i < b.Length && shift < 56) { time |= (long)(b[i] & 0x7F) << shift; shift += 7; if ((b[i++] & 0x80) == 0) break; }
            if (i + 4 > b.Length || b[i] != 0x2A || b[i + 1] != 0x2B || b[i + 2] != 0x0E) return null;
            int len = b[i + 3];
            i += 4;
            if (len >= 0x80 || i + len + 3 != b.Length || len < 4 || b.Skip(i + len).Any(x => x != 0)) return null;
            var inner = b.Skip(i).Take(len).ToArray();
            if (inner[0] != 0x43 || inner[1] != 0x42 || inner[2] != 0x01 || inner[3] != 0x00) return null;
            return new Blob { Time = time, Inner = inner };
        }

        static byte[] Build(long time, byte[] inner)
        {
            var o = new List<byte> { 0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06 };
            do { byte c = (byte)(time & 0x7F); time >>= 7; o.Add(time > 0 ? (byte)(c | 0x80) : c); } while (time > 0);
            o.AddRange(new byte[] { 0x2A, 0x2B, 0x0E, (byte)inner.Length });
            o.AddRange(inner);
            o.AddRange(new byte[3]);
            return o.ToArray();
        }

        // the state record's inside: header, [10 00 = on], D0 0A 02 C6 14 <time>, then 00 or 01 00
        static bool? State(Blob blob)
        {
            if (blob == null) return null;
            var n = blob.Inner;
            bool on = n.Length > 6 && n[4] == 0x10 && n[5] == 0x00;
            int i = on ? 6 : 4;
            byte[] mid = { 0xD0, 0x0A, 0x02, 0xC6, 0x14 };
            if (i + mid.Length >= n.Length || !mid.SequenceEqual(n.Skip(i).Take(mid.Length))) return null;
            i += mid.Length;
            while (i < n.Length && (n[i] & 0x80) != 0) i++;
            var tail = n.Skip(i + 1).ToArray();
            bool known = (tail.Length == 1 && tail[0] == 0) || (tail.Length == 2 && tail[0] == 1 && tail[1] == 0);
            return known ? on : (bool?)null;
        }

        // the record with night light switched; null when the layout isn't one we know
        public static byte[] Switched(byte[] data, bool on, long unixNow)
        {
            var blob = Parse(data);
            bool? was = State(blob);
            if (was == null) return null;
            if (was == on) return data;
            var n = blob.Inner.ToList();
            if (on) n.InsertRange(4, new byte[] { 0x10, 0x00 }); else n.RemoveRange(4, 2);
            return Build(Math.Max(unixNow, blob.Time + 1), n.ToArray());
        }

        // on or off; null = can't be read on this Windows version
        public static bool? IsOn()
        {
            try
            {
                var states = Keys(StateName).Select(k => State(Parse(Get(k)))).ToList();
                if (states.Count == 0 || states.Any(s => s == null)) return null;
                return states.Any(s => s == true);
            }
            catch (Exception ex) { Log.Crash(ex); return null; }
        }

        // false = nothing was changed (unknown layout) or it didn't stick
        public static bool Set(bool on)
        {
            try
            {
                var keys = Keys(StateName);
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var writes = keys.Select(k => Tuple.Create(k, Get(k))).Select(t => Tuple.Create(t.Item1, t.Item2, Switched(t.Item2, on, now))).ToList();
                if (writes.Count == 0 || writes.Any(w => w.Item3 == null)) return false;
                Backup(writes.Select(w => Tuple.Create(w.Item1, w.Item2)));
                foreach (var w in writes) if (!ReferenceEquals(w.Item2, w.Item3)) Put(w.Item1, w.Item3);
                return IsOn() == on;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // the records as they were before Minibar first wrote them
        static void Backup(IEnumerable<Tuple<string, byte[]>> records)
        {
            string f = Path.Combine(Settings.Dir, "nightlight-original.txt");
            if (File.Exists(f)) return;
            Directory.CreateDirectory(Settings.Dir);
            File.WriteAllLines(f, records.Select(r => r.Item1 + " = " + BitConverter.ToString(r.Item2)));
        }

        // Windows' own timer for it is on (the two would fight)
        public static bool OwnScheduleOn()
        {
            try
            {
                return Keys(SettingsName).Select(k => Parse(Get(k))).Any(b => b != null && b.Inner.Length > 6 && b.Inner[4] == 0x02 && b.Inner[5] == 0x01);
            }
            catch { return false; }
        }
    }

    // decides and applies. Dark mode and Windows Night light switch once at each start and end time, so a change he makes
    // by hand stays until the next one. The custom tint follows the schedule (and its fade) continuously.
    class NightModes
    {
        readonly Settings st;
        public readonly Tinter Tint;
        public NightModes(Settings settings, IScreens screens) { st = settings; Tint = new Tinter(screens); }

        public bool WindowsUnsupported { get; private set; }

        public static bool Any(Settings st) => st.DarkMode || st.NightLight;

        public void Run(DateTime now, bool fullscreen)
        {
            bool dirty = false;
            if (!st.DarkMode) { if (st.DarkDone != 0) { st.DarkDone = 0; dirty = true; } }
            else
            {
                bool active = ModeRules.Phase(now, st.DarkOwn ? st.DarkStart : st.NightStart, st.DarkOwn ? st.DarkEnd : st.NightEnd, out var since);
                if (since > DateTime.MinValue && st.DarkDone != since.Ticks && !fullscreen)   // not under a game: when it closes
                {
                    WindowsTheme.Set(active);
                    st.DarkDone = since.Ticks;
                    dirty = true;
                }
            }

            bool windows = st.NightLight && st.NightLightWindows, custom = st.NightLight && !st.NightLightWindows;
            // whatever is no longer wanted goes first, so the two tints never stack
            if (!custom) Tint.RestoreAll();
            if (!windows) dirty |= ReleaseWindows();

            var from = st.LightOwn ? st.LightStart : st.NightStart;
            var to = st.LightOwn ? st.LightEnd : st.NightEnd;
            bool lit = ModeRules.Phase(now, from, to, out var began);
            bool paused = st.NightFullscreen && fullscreen;

            if (custom)
            {
                double k = lit && !paused ? st.NightWarmth / 100.0 * DimSchedule.FadeProgress(now, began, st.NightFadeMin, null) : 0;
                if (k > 0.001) Tint.Apply(k); else Tint.RestoreAll();
            }
            if (windows && began > DateTime.MinValue && st.LightDone != began.Ticks && !paused)
            {
                var on = WindowsNightLight.IsOn();
                bool ok = on != null && (on == lit || WindowsNightLight.Set(lit));
                WindowsUnsupported = !ok;
                if (ok && on != lit) st.NightLightOurs = lit;
                st.LightDone = began.Ticks;
                dirty = true;
            }
            if (dirty) st.Save();
        }

        // switched off again only if Minibar was the one that switched it on
        bool ReleaseWindows()
        {
            bool dirty = st.LightDone != 0 || st.NightLightOurs;
            if (st.NightLightOurs) WindowsNightLight.Set(false);
            st.NightLightOurs = false;
            st.LightDone = 0;
            return dirty;
        }

        // the warmth slider: show it while dragging, whatever the time
        public void Preview() { if (st.NightLight && !st.NightLightWindows) Tint.Apply(st.NightWarmth / 100.0); }

        // Minibar is closing: the screens and Night light go back, and the next start works it out again
        public void Shutdown()
        {
            Tint.RestoreAll();
            if (ReleaseWindows()) st.Save();
        }
    }
}

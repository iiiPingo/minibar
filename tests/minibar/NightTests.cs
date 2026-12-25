using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Minibar;
using Microsoft.Win32;

// dark mode and night light. Run alone: MinibarTests.exe night
static partial class Test
{
    class FakeScreens : IScreens
    {
        public Dictionary<string, ushort[]> Ramps = new Dictionary<string, ushort[]>();
        public HashSet<string> Hdrs = new HashSet<string>();
        public int Writes;
        public double Limit = 1;   // warmest ramp "Windows" accepts
        public IList<string> Names() => Ramps.Keys.ToList();
        public bool Hdr(string n) => Hdrs.Contains(n);
        public ushort[] Read(string n) => (ushort[])Ramps[n].Clone();
        public bool Write(string n, ushort[] r)
        {
            if (r[767] < Ramps0[767] * 0.95 * ModeRules.Gains(Limit)[2] - 2) return false;
            Writes++; Ramps[n] = (ushort[])r.Clone(); return true;
        }
    }
    static readonly ushort[] Ramps0 = Enumerable.Range(0, 768).Select(i => (ushort)((i % 256) * 257)).ToArray();

    static byte[] Hex(string s) => s.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray();

    static int Night()
    {
        string home = Path.Combine(Path.GetTempPath(), "mbnight-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("MINIBAR_DATA", Path.Combine(home, "data"));
        Directory.CreateDirectory(Settings.Dir);
        const string themeKey = @"Software\Minibar-Sandbox\Personalize";
        Registry.CurrentUser.DeleteSubKeyTree(themeKey, false);
        int? Light() { using (var k = Registry.CurrentUser.OpenSubKey(themeKey)) return k?.GetValue("AppsUseLightTheme") as int?; }
        void HandSet(int v) { using (var k = Registry.CurrentUser.CreateSubKey(themeKey)) { k.SetValue("AppsUseLightTheme", v); k.SetValue("SystemUsesLightTheme", v); } }
        DateTime At(int h, int m = 0, int day = 10) => new DateTime(2026, 6, day, h, m, 0);

        // the records as Windows wrote them on his PC (build 26300), night light off
        var plain = Hex("43 42 01 00 0A 02 01 00 2A 06 BB 89 DC D7 06 2A 2B 0E 13 43 42 01 00 D0 0A 02 C6 14 D4 EA A5 E8 BD ED DC EE 01 00 00 00 00");
        var device = Hex("43 42 01 00 0A 02 01 00 2A 06 DC D0 E2 D7 06 2A 2B 0E 14 43 42 01 00 D0 0A 02 C6 14 D4 EA A5 E8 BD ED DC EE 01 01 00 00 00 00");
        var schedule = Hex("43 42 01 00 0A 02 01 00 2A 06 95 E0 B1 D2 06 2A 2B 0E 21 43 42 01 00 CA 14 0E 15 00 CA 1E 0E 07 00 CF 28 A8 58 CA 32 0E 12 2E 07 00 CA 3C 0E 06 2E 08 00 00 00 00 00");
        const string K1 = @"a\windows.data.bluelightreduction.bluelightreductionstate", K2 = @"b\windows.data.bluelightreduction.bluelightreductionstateperdevice",
                     KS = @"c\windows.data.bluelightreduction.settings";
        void Records() => WindowsNightLight.Fake = new Dictionary<string, byte[]> { { K1, plain }, { K2, device }, { KS, schedule } };

        // --- old settings files
        File.WriteAllText(Settings.FilePath, "nightdim=1\r\nnightstart=21:00\r\n");
        var old = Settings.Load();
        Ok(old.NightDim && !old.DarkMode && !old.NightLight && !old.NightLightWindows, "an old file: dimming stays, both new switches off, custom night light");

        // --- times
        DateTime since;
        Ok(ModeRules.Phase(At(23), "22:00", "07:00", out since) && since == At(22), "overnight: inside before midnight");
        Ok(ModeRules.Phase(At(3), "22:00", "07:00", out since) && since == At(22, 0, 9), "and after it, same start");
        Ok(!ModeRules.Phase(At(12), "22:00", "07:00", out since) && since == At(7), "by day: since the end time");
        Ok(!ModeRules.Phase(At(12), "08:00", "08:00", out since) && since == DateTime.MinValue, "same start and end: nothing");

        // --- dark mode alone
        var screens = new FakeScreens(); screens.Ramps["D1"] = (ushort[])Ramps0.Clone();
        Records();
        var st = new Settings { DarkMode = true, NightFadeMin = 0 };
        var modes = new NightModes(st, screens);
        HandSet(1);
        modes.Run(At(23), false);
        Ok(Light() == 0 && screens.Writes == 0 && WindowsNightLight.IsOn() == false, "dark mode alone: dark at night, screens and Night light untouched");
        HandSet(1);
        modes.Run(At(23, 30), false);
        Ok(Light() == 1, "changed by hand: left alone");
        new NightModes(Settings.Load(), screens).Run(At(23, 40), false);
        Ok(Light() == 1, "also after a restart in the same night");
        HandSet(0);
        modes.Run(At(8, 0, 11), false);
        Ok(Light() == 1, "light again at the end time");
        modes.Run(At(22, 30, 11), true);
        Ok(Light() == 1, "not under a fullscreen game");
        modes.Run(At(22, 40, 11), false);
        Ok(Light() == 0, "when it closes");
        st.DarkOwn = true; st.DarkStart = "18:00"; st.DarkEnd = "19:00"; st.DarkDone = 0;
        modes.Run(At(18, 30, 12), false);
        Ok(Light() == 0, "own times: dark");
        modes.Run(At(23, 0, 12), false);
        Ok(Light() == 1, "own times beat the shared ones");

        // --- custom night light alone
        var g = ModeRules.Gains(1);
        Ok(Math.Abs(ModeRules.Gains(0)[2] - 1) < 0.001 && g[0] == 1 && g[1] > 0.7 && g[1] < 0.8 && g[2] > 0.48 && g[2] < 0.58, "6500 K to 3400 K (" + g[1].ToString("0.00") + " " + g[2].ToString("0.00") + ")");
        var calibrated = Ramps0.Select(v => (ushort)(v * 0.95)).ToArray();
        screens = new FakeScreens(); screens.Ramps["D1"] = (ushort[])calibrated.Clone(); screens.Ramps["TV"] = (ushort[])Ramps0.Clone(); screens.Hdrs.Add("TV");
        st = new Settings { NightLight = true, NightWarmth = 100, NightFadeMin = 30 };
        modes = new NightModes(st, screens);
        HandSet(1);
        modes.Run(At(22, 15), false);
        Ok(ModeRules.Near(screens.Ramps["D1"], ModeRules.Tint(calibrated, 0.5)), "half way through the fade: half as warm, on top of the calibration");
        modes.Run(At(23), false);
        Ok(ModeRules.Near(screens.Ramps["D1"], ModeRules.Tint(calibrated, 1)) && Light() == 1, "full warmth, theme untouched");
        Ok(screens.Ramps["TV"].SequenceEqual(Ramps0) && modes.Tint.HdrScreens.SequenceEqual(new[] { "TV" }), "an HDR screen is left alone and named");
        screens.Ramps["D1"] = (ushort[])calibrated.Clone();   // a game reset it
        modes.Run(At(23, 1), false);
        Ok(ModeRules.Near(screens.Ramps["D1"], ModeRules.Tint(calibrated, 1)), "reset by a game: put back");
        st.NightFullscreen = true; modes.Run(At(23, 2), true);
        Ok(screens.Ramps["D1"].SequenceEqual(calibrated), "Pause in fullscreen lifts the tint");
        modes.Run(At(23, 3), false);
        modes.Run(At(8, 0, 11), false);
        Ok(screens.Ramps["D1"].SequenceEqual(calibrated), "end time: exactly the original ramp");
        modes.Run(At(23, 0, 11), false); st.NightLight = false; modes.Run(At(23, 1, 11), false);
        Ok(screens.Ramps["D1"].SequenceEqual(calibrated) && !Directory.GetFiles(Path.Combine(Settings.Dir, "gamma")).Any(), "switch off: restored, nothing left on disk");
        st.NightLight = true; modes.Run(At(23, 2, 11), false); modes.Shutdown();
        Ok(screens.Ramps["D1"].SequenceEqual(calibrated), "exit: restored");
        modes.Run(At(23, 3, 11), false);
        var next = new NightModes(st, screens); next.Tint.Repair();   // that one was "killed" with the tint on
        Ok(screens.Ramps["D1"].SequenceEqual(calibrated), "killed: the next start repairs it");
        screens.Limit = 0.6;
        next.Run(At(23, 4, 11), false);
        Ok(ModeRules.Near(screens.Ramps["D1"], ModeRules.Tint(calibrated, 0.6)) || ModeRules.Near(screens.Ramps["D1"], ModeRules.Tint(calibrated, 0.55)), "a PC that refuses a strong tint gets the warmest it takes");
        next.Shutdown();

        // --- Windows Night light records
        var on = WindowsNightLight.Switched(plain, true, 1800000000);
        Ok(on != null && on.Length == plain.Length + 2 && on[18] == 0x15 && on[23] == 0x10 && on[24] == 0x00, "on: the two flag bytes and the length, newer time stamp");
        var back = WindowsNightLight.Switched(on, false, 1800000001);
        Ok(back.Skip(back.Length - 23).SequenceEqual(plain.Skip(plain.Length - 23)), "off again: the same inside as before");
        Ok(WindowsNightLight.Switched(device, true, 1800000000) != null, "the per-device record too");
        var odd = (byte[])plain.Clone(); odd[23] = 0x77;
        Ok(WindowsNightLight.Switched(odd, true, 1800000000) == null && WindowsNightLight.Switched(plain.Take(30).ToArray(), true, 1) == null, "anything else is unknown");
        Records(); WindowsNightLight.Fake[K2] = odd;
        Ok(!WindowsNightLight.Set(true) && WindowsNightLight.Fake[K1] == plain && WindowsNightLight.IsOn() == null, "one unknown record: nothing is written");
        Records();
        Ok(!WindowsNightLight.OwnScheduleOn(), "his Windows schedule is off");

        // --- Windows Night light on the schedule, and switching between the two
        screens = new FakeScreens(); screens.Ramps["D1"] = (ushort[])Ramps0.Clone();
        st = new Settings { NightLight = true, NightLightWindows = true, NightFadeMin = 0 };
        modes = new NightModes(st, screens);
        modes.Run(At(23), false);
        Ok(WindowsNightLight.IsOn() == true && st.NightLightOurs && screens.Writes == 0, "start time: Windows Night light on, no tint");
        WindowsNightLight.Set(false);
        modes.Run(At(23, 30), false);
        Ok(WindowsNightLight.IsOn() == false, "switched by hand: left until the next time");
        modes.Run(At(22, 30, 11), false);
        Ok(WindowsNightLight.IsOn() == true, "next start time: on");
        st.NightLightWindows = false; modes.Run(At(22, 31, 11), false);
        Ok(WindowsNightLight.IsOn() == false && modes.Tint.Active, "to custom mid-night: Windows' off first, then the tint");
        st.NightLightWindows = true; modes.Run(At(22, 32, 11), false);
        Ok(WindowsNightLight.IsOn() == true && screens.Ramps["D1"].SequenceEqual(Ramps0), "and back: tint off, Windows' on");
        modes.Shutdown();
        Ok(WindowsNightLight.IsOn() == false, "exit: off again, Minibar switched it on");
        modes.Run(At(22, 33, 11), false);
        Ok(WindowsNightLight.IsOn() == true, "next start the same night: on again");
        modes.Shutdown();
        WindowsNightLight.Set(true);
        modes.Run(At(22, 34, 11), false); modes.Shutdown();
        Ok(WindowsNightLight.IsOn() == true, "already on by his own hand: not Minibar's to switch off");
        modes.Run(At(8, 0, 12), false);
        Ok(WindowsNightLight.IsOn() == false, "end time: off");

        WindowsNightLight.Fake = null;
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Minibar-Sandbox", false);
        try { Directory.Delete(home, true); } catch { }
        Console.WriteLine(checks + " checks, " + fails + " failed");
        return fails == 0 ? 0 : 1;
    }
}

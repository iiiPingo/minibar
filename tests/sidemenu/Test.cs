using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Minibar;

// Minibar 1.9.0 side menu: Devices (Juice's status.txt), Refill (Refill's status.txt), the update card and the Updates badge.
// Everything lives in a temp folder: MINIBAR_DATA points Minibar's settings and crash.log there, which also keeps
// the real Start menu alone. Fake Juice / Refill files only; nothing is started.
static class SideTest
{
    static int pass, fail;
    static string home;

    static void Ok(bool ok, string name, string detail = "")
    {
        if (ok) pass++; else fail++;
        Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + name + (ok || detail.Length == 0 ? "" : "   (" + detail + ")"));
    }

    [STAThread]
    static int Main(string[] args)
    {
        MainWindow.LiveBrightnessSources = false;      // never read the real built-in panel into fake displays
        DisplayService.NoHardwareWritesForTest = true; // never change a real screen
        DisplayService.NoHardwareScansForTest = true;  // nor let a real scan replace fake displays mid-test
        home = Path.Combine(Path.GetTempPath(), "mbside-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Environment.SetEnvironmentVariable("MINIBAR_DATA", Path.Combine(home, "data"));
        Directory.CreateDirectory(Settings.Dir);
        File.WriteAllText(Settings.FilePath, "checkupdates=0\r\nstartmenu=0\r\n");
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        int code;
        try
        {
            if (args.Length > 1 && args[0] == "render") code = Render(args[1]);
            else
            {
                Console.WriteLine("Minibar side menu tests in " + home);
                if (args.Length > 0 && args[0] == "night")   // just the night card; args[1]: pictures
                {
                    NightCard(args.Length > 1 ? args[1] : null);
                    Console.WriteLine(fail == 0 ? "ALL " + pass + " PASSED" : fail + " FAILED, " + pass + " passed");
                    return fail == 0 ? 0 : 1;
                }
                if (args.Length > 0 && args[0] == "tray")   // just the tray, startup and Keep my apps updated; args[1]: pictures
                {
                    V230();
                    KeepUpdated(args.Length > 1 ? args[1] : null);
                    Console.WriteLine(fail == 0 ? "ALL " + pass + " PASSED" : fail + " FAILED, " + pass + " passed");
                    return fail == 0 ? 0 : 1;
                }
                Logic();
                V200();
                Displays();
                Window();
                Themes();
                Memory();
                V230();
                Stage1();
                Stage2();
                Fixes240();
                MoreControls();
                TrayTags();
                TrayRestore();
                V300();
                KeepUpdated(null);
                NightCard(null);
                Console.WriteLine();
                Console.WriteLine(fail == 0 ? "ALL " + pass + " PASSED" : fail + " FAILED, " + pass + " passed");
                code = fail == 0 ? 0 : 1;
            }
        }
        finally { try { Directory.Delete(home, true); } catch { } }
        return code;
    }

    // ---------------------------------------------------------------- More display controls: Contrast 0x12, Sharpness 0x87, Color preset 0x14
    static void MoreControls()
    {
        Console.WriteLine("More display controls");
        var c = DdcCapabilities.ParseExtras("(prot(monitor)type(lcd)model(X)cmds(01 02 03 0C E3 F3)vcp(02 04 05 08 10 12 14(01 05 08 0B 0E) 16 18 1A 60(0F 11 12) 87 DC(00 02))mccs_ver(2.1))");
        Ok(c.Contrast && c.Sharpness && c.HasPresets && c.Any, "caps: 12, 87 and 14(...) found");
        Ok(string.Join(",", c.ColorPresets.Select(o => o.Name)) == "sRGB,6500K,9300K,User 1", "presets get clean names, vendor code 0E skipped",
            string.Join(",", c.ColorPresets.Select(o => o.Name)));
        var none = DdcCapabilities.ParseExtras("(vcp(02 10 60(0F 12 87) DC(00 02)))");
        Ok(!none.Contrast && !none.Sharpness && !none.Any, "12 and 87 inside another code's value list don't count");
        Ok(!DdcCapabilities.ParseExtras("(vcp(10 14(05)))").Any, "a single color preset isn't worth a dropdown");
        Ok(!DdcCapabilities.ParseExtras(null).Any && !DdcCapabilities.ParseExtras("garbage((").Any, "empty or broken caps: no extra controls");
        Ok(DdcCapabilities.ParseExtras("(vcp(0210120487))").Contrast && DdcCapabilities.ParseExtras("(vcp(0210120487))").Sharpness, "run-together codes are read two digits at a time");
        var opts = DdcCapabilities.PresetOptions(c.ColorPresets, 0x0E);
        Ok(opts.Count == 5 && opts.Last().Name == "Custom", "current vendor preset gets a fallback label");
        Ok(DdcCapabilities.PresetOptions(c.ColorPresets, 0x05).Count == 4, "known current preset adds nothing");
        Ok(DisplayExtrasValues.ToPercent(40, 80) == 50 && DisplayExtrasValues.ToPercent(3, 10) == 30 && DisplayExtrasValues.ToPercent(200, 100) == 100 && DisplayExtrasValues.ToPercent(5, 0) == -1,
            "continuous values normalized against the reported max");
        Ok(DisplayExtrasValues.ToRaw(33, 10) == 3 && DisplayExtrasValues.ToRaw(100, 80) == 80 && DisplayExtrasValues.ToRaw(50, 255) == 128, "percent back to raw with Math.Round");

        // the service: support comes from the one cached caps query, values only when asked
        int capsCalls = 0, vcpReads = 0;
        var writes = new List<string>();
        var capsSeen = new System.Threading.ManualResetEventSlim(false);
        var readDone = new System.Threading.ManualResetEventSlim(false);
        var brightDone = new System.Threading.ManualResetEventSlim(false);
        DisplayExtrasValues got = null;
        using (var svc = new DisplayService(a => a()))
        {
            svc.ScanHookForTest = inc => new List<DisplayNative.Found> {
                new DisplayNative.Found { Info = new DisplayInfo { Key = "D1", Name = "Ext" }, HMonitor = new IntPtr(1), DevicePath = "p1" },
                new DisplayNative.Found { Info = new DisplayInfo { Key = "D2", Name = "Int", Internal = true }, HMonitor = new IntPtr(2), DevicePath = "p2" },
            };
            svc.BrightnessReadHookForTest = k => { if (k == "D2") brightDone.Set(); return 50; };
            svc.CapsReadHookForTest = h => { capsCalls++; return new List<InputOption>(); };
            svc.ExtrasCapsHookForTest = h => c;
            svc.VcpReadHookForTest = (k, code) => { System.Threading.Interlocked.Increment(ref vcpReads); return code == 0x12 ? new uint[] { 40, 80 } : code == 0x87 ? new uint[] { 5, 10 } : new uint[] { 0x05, 0x0D }; };
            svc.VcpWriteHookForTest = (k, code, v) => { lock (writes) writes.Add(k + ":" + code.ToString("X2") + "=" + v); };
            svc.ExtrasCapsRead += (g, k, x) => capsSeen.Set();
            svc.ExtrasRead += (k, v) => { got = v; readDone.Set(); };

            svc.Refresh(false, false);
            Ok(brightDone.Wait(3000), "tray refresh done");
            System.Threading.Thread.Sleep(50);
            Ok(capsCalls == 0 && !capsSeen.IsSet && vcpReads == 0, "tray refresh never touches caps or contrast/sharpness/preset");

            svc.Refresh(true, false);
            Ok(capsSeen.Wait(3000) && capsCalls == 1, "Displays page learns the extra controls from the same caps query");
            System.Threading.Thread.Sleep(50);
            Ok(vcpReads == 0, "no values read until the drawer opens");

            svc.ReadExtras("D1");
            Ok(readDone.Wait(3000) && got != null && got.Contrast == 50 && got.ContrastMax == 80 && got.Sharpness == 50 && got.ColorPreset == 0x05 && !got.Failed,
                "drawer read: values normalized and cached");
            readDone.Reset();
            svc.ReadExtras("D2");
            Ok(readDone.Wait(3000) && got.Failed && got.Contrast < 0, "built-in panel: nothing read");

            svc.SetVcp("D1", 0x12, 60);
            for (int i = 0; i < 60 && writes.Count == 0; i++) System.Threading.Thread.Sleep(20);
            Ok(writes.Count == 1 && writes[0] == "D1:12=60", "SetVcp writes on the worker", string.Join(";", writes));
        }

        // the drawer
        using (var list = new DisplayList(1f) { Size = new Size(700, 600) })
        {
            int opened = 0;
            var sent = new List<string>();
            list.ExtrasOpened += d => opened++;
            list.VcpChanged += (d, code, raw) => sent.Add(code.ToString("X2") + "=" + raw);
            Func<List<DisplayInfo>> make = () => new List<DisplayInfo> {
                new DisplayInfo { Key = "D1", Name = "Ext", State = BrightState.Ok, Brightness = 50, Extras = c.Clone() },
                new DisplayInfo { Key = "D2", Name = "Int", Internal = true, State = BrightState.Ok, Brightness = 50, Extras = c.Clone() },
                new DisplayInfo { Key = "D3", Name = "Plain", State = BrightState.Ok, Brightness = 50 },
            };
            list.SetDisplays(make());
            var d1 = list.Displays[0];
            Ok(d1.HasExtras && !list.Displays[1].HasExtras && !list.Displays[2].HasExtras, "only the external monitor with support gets the chevron");
            list.ToggleExtras(list.Displays[1]);
            list.ToggleExtras(list.Displays[2]);
            Ok(opened == 0, "internal and unsupported cards have no drawer");
            list.ToggleExtras(d1);
            Ok(opened == 1 && list.IsExpanded(d1), "opening the drawer asks for the values once");
            list.SetExtraValues("D1", new DisplayExtrasValues { Contrast = 50, ContrastMax = 80, Sharpness = 50, SharpnessMax = 10, ColorPreset = 0x05 });
            list.ToggleExtras(d1); list.ToggleExtras(d1);
            Ok(opened == 1, "reopening uses the cached values");

            list.DragExtraForTest(d1, 0x12, 60, false);
            list.DragExtraForTest(d1, 0x12, 61, false);
            list.DragExtraForTest(d1, 0x12, 63, false);
            Ok(sent.Count == 1 && sent[0] == "12=48", "drag: first value at once, the rest rate-limited", string.Join(";", sent));
            list.DragExtraForTest(d1, 0x12, 64, true);
            Ok(sent.Last() == "12=51" && d1.ExtraValues.Contrast == 64, "release commits the exact final value", string.Join(";", sent));
            list.PickPresetForTest(d1, 0x0B);
            Ok(sent.Last() == "14=11" && d1.ExtraValues.ColorPreset == 0x0B, "color preset sends its code");

            opened = 0;
            list.SetDisplays(make());
            Ok(opened == 1 && list.IsExpanded(list.Displays[0]), "a refresh re-reads an open drawer");
            list.SetDisplays(new List<DisplayInfo> { new DisplayInfo { Key = "D1", Name = "Ext", State = BrightState.Ok, Brightness = 50 } });
            Ok(list.Displays[0].HasExtras && list.IsExpanded(list.Displays[0]), "caps carried over a scan that hasn't read them yet");
        }
    }

    // ---------------------------------------------------------------- Stage 1: Night dimming, Dim now, Sync, Hz pill, DDC/CI inputs
    static void Stage1()
    {
        Console.WriteLine("Stage 1");
        // 1. Settings defaults (all automatic behaviours off) + round-trip
        var fresh = new Settings();
        Ok(!fresh.NightDim && !fresh.NightFullscreen && !fresh.NightPerScreen && !fresh.SyncBrightness, "Stage 1: all automatic features off by default");
        Ok(fresh.NightStart == "22:00" && fresh.NightEnd == "07:00" && fresh.NightFadeMin == 15 && fresh.NightLevel == 20, "Stage 1: sensible defaults (22:00-07:00, 15 min, 20%)");
        string keep = File.Exists(Settings.FilePath) ? File.ReadAllText(Settings.FilePath) : "";
        try
        {
            var st = Settings.Load();
            st.NightDim = true; st.NightStart = "23:15"; st.NightEnd = "06:30"; st.NightFadeMin = 30;
            st.NightLevel = 15; st.NightPerScreen = true; st.NightLevels[@"\\.\DISPLAY1"] = 10; st.NightLevels[@"\\.\DISPLAY5"] = 25;
            st.NightFullscreen = true; st.SyncBrightness = true;
            st.Save();
            var loaded = Settings.Load();
            Ok(loaded.NightDim && loaded.NightStart == "23:15" && loaded.NightEnd == "06:30" && loaded.NightFadeMin == 30
                && loaded.NightLevel == 15 && loaded.NightPerScreen && loaded.NightFullscreen && loaded.SyncBrightness
                && loaded.NightLevels[@"\\.\DISPLAY1"] == 10 && loaded.NightLevels[@"\\.\DISPLAY5"] == 25,
                "Stage 1 settings.ini round-trip");
            var cp = new Settings(); cp.CopyFrom(loaded);
            Ok(cp.NightDim && cp.NightStart == "23:15" && cp.NightLevels[@"\\.\DISPLAY1"] == 10 && cp.SyncBrightness, "CopyFrom copies Stage 1 settings");
        }
        finally { File.WriteAllText(Settings.FilePath, keep); }

        // 2. DimSchedule math: overnight wrap-around + fade interpolation
        int s22 = 22 * 60, e07 = 7 * 60;
        var wBefore = DimSchedule.EvaluateWindow(new DateTime(2026, 12, 2, 21, 59, 0), s22, e07, 15);
        var wStart = DimSchedule.EvaluateWindow(new DateTime(2026, 12, 2, 22, 0, 0), s22, e07, 15);
        var wHalf = DimSchedule.EvaluateWindow(new DateTime(2026, 12, 2, 22, 15, 0), s22, e07, 30);
        var wWrap = DimSchedule.EvaluateWindow(new DateTime(2026, 12, 3, 2, 30, 0), s22, e07, 30);
        var wEnd = DimSchedule.EvaluateWindow(new DateTime(2026, 12, 3, 7, 0, 0), s22, e07, 30);
        var wInstant = DimSchedule.EvaluateWindow(new DateTime(2026, 12, 2, 22, 0, 0), s22, e07, 0);
        Ok(!wBefore.Active && wStart.Active && wStart.Progress == 0.0, "schedule: inactive at 21:59, active at 22:00");
        Ok(Math.Abs(wHalf.Progress - 0.5) < 0.01 && wWrap.Active && Math.Abs(wWrap.Progress - 1.0) < 0.001, "schedule: overnight wrap-around & 30 min fade interpolation");
        Ok(!wEnd.Active && wInstant.Active && wInstant.Progress == 1.0, "schedule: ends at 07:00, Instant fade jumps to 1.0");
        Ok(wStart.CycleId == wWrap.CycleId, "same overnight cycle keeps identical CycleId across midnight");
        Ok(DimSchedule.TargetForDisplay(80, 20, 0.5) == 50 && DimSchedule.TargetForDisplay(80, 20, 1.0) == 20, "fade interpolates down to the night level");
        Ok(DimSchedule.TargetForDisplay(30, 93, 1.0) == 93 && DimSchedule.TargetForDisplay(92, 93, 1.0) == 93 && DimSchedule.TargetForDisplay(10, 20, 0.5) == 15,
            "night level above the cycle-start level is reached too (no 30% / 92% cap)");

        // Instant inside the window: every screen goes to the exact shared Night brightness, up or down; a stale per-screen
        // value is ignored while Set per screen is off
        {
            var ids = new List<DisplayInfo>
            {
                new DisplayInfo { Key = "BI", Name = "Built-in", Internal = true, State = BrightState.Ok, Brightness = 30 },
                new DisplayInfo { Key = "OD", Name = "Odyssey", State = BrightState.Ok, Brightness = 92 },
            };
            var ist = new Settings { NightDim = true, NightStart = "20:00", NightEnd = "07:00", NightFadeMin = 0, NightLevel = 93, NightPerScreen = false };
            ist.NightLevels["BI"] = 30;   // left over from Set per screen
            Ok(DimSchedule.NightTargetFor(ist, "BI") == 93, "Set per screen off: the shared Night brightness wins over an old per-screen 30%");
            var isess = new NightSession();
            var ia = isess.EvaluateSchedule(new DateTime(2026, 12, 2, 23, 0, 0), ist, false, ids);
            Ok(ia.Writes.Any(w => w.Key == "BI" && w.Value == 93) && ia.Writes.Any(w => w.Key == "OD" && w.Value == 93),
                "Instant inside the window raises Built-in 30% -> 93% and Odyssey 92% -> 93%");
            foreach (var w in ia.Writes) ids.First(x => x.Key == w.Key).Brightness = w.Value;
            ist.NightLevel = 40;
            var ib = isess.EvaluateSchedule(new DateTime(2026, 12, 2, 23, 0, 30), ist, false, ids);
            Ok(ib.Writes.Count == 2 && ib.Writes.All(w => w.Value == 40), "lowering Night brightness mid-cycle moves every screen to the new level");
            foreach (var w in ib.Writes) ids.First(x => x.Key == w.Key).Brightness = w.Value;
            Ok(isess.EvaluateSchedule(new DateTime(2026, 12, 2, 23, 1, 0), ist, false, ids, forceWrite: true).Writes.Count == 2,
                "forceWrite (slider release) sends the final value even when the screens already show it");
            // a 30 min fade: a running cycle follows elapsed / fade; turning it on mid-fade eases from the current level
            var fst = new Settings { NightDim = true, NightStart = "20:00", NightEnd = "07:00", NightFadeMin = 30, NightLevel = 20 };
            var fds = new List<DisplayInfo> { new DisplayInfo { Key = "OD", State = BrightState.Ok, Brightness = 80 } };
            var fsess = new NightSession();
            Ok(fsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 15, 0), fst, false, fds).Writes.Single().Value == 50, "a running cycle fades (50% at 15 of 30 min)");
            fds[0].Brightness = 50;
            fsess.JoinMidFade();   // e.g. he edited the end time: the cycle already running is not restarted
            Ok(fsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 15, 10), fst, false, fds).Writes.Count == 0, "a settings change mid-fade keeps the fade going (no snap to 20%)");
            fst.NightLevel = 40;   // Night brightness moved mid-fade: next step toward the new level, not the level itself
            var fmv = fsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 15, 20), fst, false, fds);
            Ok(fmv.Writes.Single().Value == 60, "moving Night brightness mid-fade applies the faded value toward it at once (" + fmv.Writes.Single().Value + ")");
            fst.NightLevel = 20;
            var jds = new List<DisplayInfo> { new DisplayInfo { Key = "OD", State = BrightState.Ok, Brightness = 80 } };
            var jsess = new NightSession();
            jsess.JoinMidFade();   // turned on at 20:15, half way through the 30 min fade
            Ok(jsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 15, 0), fst, false, jds).Writes.Count == 0, "turned on mid-fade: no jump, starts from the current 80%");
            var j2 = jsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 22, 30), fst, false, jds);
            Ok(j2.Writes.Single().Value == 50, "then eases over the 15 min left (50% half way, " + j2.Writes.Single().Value + ")");
            jds[0].Brightness = 50;
            Ok(jsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 30, 0), fst, false, jds).Writes.Single().Value == 20, "and reaches the night level when the fade time is over");
            var lsess = new NightSession(); jds[0].Brightness = 80;
            lsess.JoinMidFade();   // turned on after the fade time: straight to the level
            Ok(lsess.EvaluateSchedule(new DateTime(2026, 12, 2, 21, 0, 0), fst, false, jds).Writes.Single().Value == 20, "turned on after the fade time is over: the exact night level");
            var nsess = new NightSession();
            nsess.JoinMidFade();   // turned on in the daytime
            nsess.EvaluateSchedule(new DateTime(2026, 12, 2, 12, 0, 0), fst, false, fds);
            fds[0].Brightness = 80;
            Ok(nsess.EvaluateSchedule(new DateTime(2026, 12, 2, 20, 15, 0), fst, false, fds).Writes.Single().Value == 50, "turned on outside the window: the next cycle fades normally from its start");
        }

        // 3. NightSession: manual override pause, resume, next-cycle reset, fullscreen pause & catch-up
        var ds = new List<DisplayInfo>
        {
            new DisplayInfo { Key = "D1", Name = "OLED", State = BrightState.Ok, Brightness = 80 },
            new DisplayInfo { Key = "D2", Name = "Laptop", State = BrightState.Ok, Brightness = 60 },
        };
        var nst = new Settings { NightDim = true, NightStart = "22:00", NightEnd = "07:00", NightFadeMin = 30, NightLevel = 20, NightPerScreen = true, NightFullscreen = true };
        nst.NightLevels["D1"] = 10; nst.NightLevels["D2"] = 30;
        var sess = new NightSession();

        // at 22:15 (50% of 30 min): D1 80->10 => 45, D2 60->30 => 45
        var a1 = sess.EvaluateSchedule(new DateTime(2026, 12, 2, 22, 15, 0), nst, false, ds);
        Ok(a1.IsActive && a1.Writes.Any(w => w.Key == "D1" && w.Value == 45) && a1.Writes.Any(w => w.Key == "D2" && w.Value == 45), "per-display fade target at 50%");
        foreach (var w in a1.Writes) ds.First(x => x.Key == w.Key).Brightness = w.Value;
        // unchanged tick writes nothing
        var aDup = sess.EvaluateSchedule(new DateTime(2026, 12, 2, 22, 15, 0), nst, false, ds);
        Ok(aDup.Writes.Count == 0, "skip write when target brightness has not changed");

        // manual override pauses until next cycle
        sess.NotifyManualChange(new DateTime(2026, 12, 2, 22, 16, 0), nst);
        var aPaused = sess.EvaluateSchedule(new DateTime(2026, 12, 2, 22, 30, 0), nst, false, ds);
        Ok(aPaused.Writes.Count == 0 && aPaused.CanResume && aPaused.Status == "Paused until next cycle", "manual slider drag pauses schedule for rest of cycle");
        sess.ResumeManualPause();
        var aResumed = sess.EvaluateSchedule(new DateTime(2026, 12, 2, 22, 30, 0), nst, false, ds);
        Ok(aResumed.Writes.Any(w => w.Key == "D1" && w.Value == 10) && aResumed.Writes.Any(w => w.Key == "D2" && w.Value == 30), "Resume immediately applies current cycle target");

        // next cycle resets manual pause automatically
        sess.NotifyManualChange(new DateTime(2026, 12, 2, 22, 35, 0), nst);
        sess.EvaluateSchedule(new DateTime(2026, 12, 3, 7, 5, 0), nst, false, ds);   // daytime ends cycle
        ds[0].Brightness = 80; ds[1].Brightness = 60;
        var aNext = sess.EvaluateSchedule(new DateTime(2026, 12, 3, 22, 30, 0), nst, false, ds);
        Ok(!aNext.CanResume && aNext.Writes.Any(w => w.Key == "D1" && w.Value == 10), "manual pause resets automatically on next night cycle");

        // fullscreen pause + smooth catch-up
        var fsSess = new NightSession();
        ds[0].Brightness = 80; ds[1].Brightness = 60;
        var aFs = fsSess.EvaluateSchedule(new DateTime(2026, 12, 4, 22, 30, 0), nst, true, ds);
        Ok(aFs.Writes.Count == 0 && aFs.Status == "Paused during fullscreen" && fsSess.IsFullscreenPaused, "Pause in fullscreen defers dimming while fullscreen app is active");
        var aCatch1 = fsSess.EvaluateSchedule(new DateTime(2026, 12, 4, 22, 35, 0), nst, false, ds);
        Ok(aCatch1.CatchingUp && aCatch1.Writes.First(w => w.Key == "D1").Value == 65, "fullscreen ended: catches up smoothly instead of snapping (80 -> 65)");
        foreach (var w in aCatch1.Writes) ds.First(x => x.Key == w.Key).Brightness = w.Value;
        // step until settled
        for (int k = 0; k < 6; k++)
        {
            var ak = fsSess.EvaluateSchedule(new DateTime(2026, 12, 4, 22, 36, 0), nst, false, ds);
            foreach (var w in ak.Writes) ds.First(x => x.Key == w.Key).Brightness = w.Value;
        }
        Ok(ds[0].Brightness == 10 && ds[1].Brightness == 30, "fullscreen catch-up reaches final night targets");

        // 4. Dim now save/restore + Sync brightness
        ds[0].Brightness = 85; ds[1].Brightness = 55;
        var dnSess = new NightSession();
        var dnOn = dnSess.ToggleDimNow(ds, new Settings { NightLevel = 20 });
        Ok(dnSess.DimNowActive && dnOn.First(w => w.Key == "D1").Value == 20 && dnOn.First(w => w.Key == "D2").Value == 20, "Dim now sets displays to night level");
        foreach (var w in dnOn) ds.First(x => x.Key == w.Key).Brightness = w.Value;
        var dnOff = dnSess.ToggleDimNow(ds, new Settings { NightLevel = 20 });
        Ok(!dnSess.DimNowActive && dnOff.First(w => w.Key == "D1").Value == 85 && dnOff.First(w => w.Key == "D2").Value == 55, "Dim now click again restores exact previous brightness");
        Ok(SyncMath.AverageBrightness(new[] { new DisplayInfo { State = BrightState.Ok, Brightness = 80 }, new DisplayInfo { State = BrightState.Ok, Brightness = 40 } }) == 60, "SyncMath average");
        Ok(SyncMath.SyncTargets(ds, 150).All(t => t.Value == 100), "SyncMath clamps targets");

        // 5. DDC/CI VCP 0x60 capabilities parser
        string caps = "(prot(monitor)type(lcd)model(Odyssey G50SF)cmds(01 02 03 07 0C E3 F3)vcp(02 04 10 12 14(05 08 0B) 60(0F 11 12 1B) 62 D6(01 04))mswhql(1)mccs_ver(2.1))";
        var inputs = DdcCapabilities.ParseInputs(caps);
        Ok(inputs.Count == 4 && inputs[0].Name == "DisplayPort 1" && inputs[1].Name == "HDMI 1" && inputs[2].Name == "HDMI 2" && inputs[3].Name == "USB-C",
            "DDC/CI VCP 0x60 parser returns human-readable input names", string.Join(",", inputs.Select(x => x.Name)));
        Ok(DdcCapabilities.ParseInputs("(prot(monitor)vcp(10 12 62))").Count == 0 && DdcCapabilities.ParseInputs(null).Count == 0 && DdcCapabilities.ParseInputs("garbage").Count == 0,
            "DDC/CI parser returns empty when VCP 0x60 is unsupported");
        var unknownCode = DdcCapabilities.ParseInputs("(vcp(60(3F)))");
        Ok(unknownCode.Count == 1 && !unknownCode[0].Name.Contains("0x") && !unknownCode[0].Name.Contains("3F"), "unknown input code never shows raw hex");
    }

    static void Stage2()
    {
        Console.WriteLine("Stage 2");
        // Auto-sync theme off by default + settings.ini round-trip
        var fresh = new Settings();
        Ok(!fresh.AutoSyncTheme, "AutoSyncTheme off by default");
        string keep = File.Exists(Settings.FilePath) ? File.ReadAllText(Settings.FilePath) : "";
        try
        {
            var st = Settings.Load();
            st.AutoSyncTheme = true; st.Save();
            Ok(File.ReadAllText(Settings.FilePath).Contains("autosynctheme=1") && Settings.Load().AutoSyncTheme, "autosynctheme=1 saved and read back");
            var cp = new Settings(); cp.CopyFrom(st);
            Ok(cp.AutoSyncTheme, "CopyFrom copies AutoSyncTheme");
        }
        finally { File.WriteAllText(Settings.FilePath, keep); }

        // Apps page Update all button + UpdateList What's new preview
        var rig = Make();
        var w = rig.W;
        try
        {
            Updates(rig, 1);
            w.UpdateAppsHeaderForTest();
            Ok(!w.AppsUpdateAllBtnForTest.Visible, "Apps page: Update all hidden with only 1 update");
            Updates(rig, 3);
            w.UpdateAppsHeaderForTest();
            Ok(w.AppsUpdateAllBtnForTest.Visible && w.AppsUpdateAllBtnForTest.Text == "Update all (3)", "Apps page: Update all (3) shown when 2+ updates ready", w.AppsUpdateAllBtnForTest.Text);

            w.AppsForTest[0].Rel.Body = "## Highlights\n- **Added** `Night schedule`\n- Smooth catch-up\n- More improvements here";
            w.ShowPageForTest(1);
            Application.DoEvents();
            using (var bmp = new Bitmap(w.UpdatesForTest.Width, w.UpdatesForTest.Height))
            {
                w.UpdatesForTest.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
            }
            Ok(true, "UpdateList draws What's new preview without throwing");
        }
        finally { w.Dispose(); SideMenu.RunningHook = null; SideMenu.RefillPathHook = null; }
    }

    static void Fixes240()
    {
        Console.WriteLine("2.4.0 Fixes");

        // 1. Consistent rounding & 67% vs 68% readback glitch suppression in DisplayStateStore
        uint r50 = DisplayMath.ToRaw(67, 0, 50);   // 33.5 -> 34 AwayFromZero
        Ok(r50 == 34 && DisplayMath.ToPercent(34, 0, 50) == 68, "consistent AwayFromZero rounding across min/max ranges");
        var store = new DisplayStateStore();
        store.MergeScanned(new List<DisplayInfo> {
            new DisplayInfo { Key = "D1", Name = "Odyssey G50SF", State = BrightState.Reading, Brightness = -1 },
            new DisplayInfo { Key = "D2", Name = "Built-in display", Internal = true, State = BrightState.Reading, Brightness = -1 },
        }, DateTime.UtcNow);
        store.MergeBrightnessRead("D1", 67, null, 1000);
        store.MergeBrightnessRead("D2", 40, null, 1000);
        store.RecordWrite("D1", 67, 2000);
        int glitched = store.MergeBrightnessRead("D1", 68, null, 2500);
        int settled1pct = store.MergeBrightnessRead("D1", 68, null, 10000);
        Ok(glitched == 67 && settled1pct == 67, "DisplayStateStore prevents 67% -> 68% hardware readback drift");
        int realExt = store.MergeBrightnessRead("D1", 52, null, 10000);
        Ok(realExt == 52, "real >=2% external brightness change after settle window updates live state");
        // MergeScanned never blanks existing Ok sliders back to Reading
        store.MergeScanned(new List<DisplayInfo> {
            new DisplayInfo { Key = "D1", Name = "Odyssey G50SF", State = BrightState.Reading, Brightness = -1 },
            new DisplayInfo { Key = "D2", Name = "Built-in display", Internal = true, State = BrightState.Reading, Brightness = -1 },
        }, DateTime.UtcNow);
        Ok(store.Displays[0].State == BrightState.Ok && store.Displays[0].Brightness == 52, "MergeScanned preserves live Ok slider state instead of blanking to Reading");

        // 2. Tray refresh path NEVER queries DDC/CI VCP 0x60 capabilities or RefreshRates
        int capsCalls = 0;
        bool lastIncludeRates = true;
        int capsBefore = Brightness.CapsQueryCountForTest;
        var done = new System.Threading.ManualResetEventSlim(false);
        int readCount = 0;
        using (var svc = new DisplayService(a => a()))
        {
            svc.ScanHookForTest = incRates =>
            {
                lastIncludeRates = incRates;
                return new List<DisplayNative.Found> {
                    new DisplayNative.Found { Info = new DisplayInfo { Key = "D1", Name = "Ext", Internal = false }, HMonitor = new IntPtr(1), DevicePath = "path-ext" },
                    new DisplayNative.Found { Info = new DisplayInfo { Key = "D2", Name = "Int", Internal = true }, HMonitor = new IntPtr(2), DevicePath = "path-int" },
                };
            };
            svc.BrightnessReadHookForTest = key => 75;
            svc.CapsReadHookForTest = h => { capsCalls++; return new List<InputOption> { new InputOption { Code = 0x0F, Name = "DisplayPort 1" }, new InputOption { Code = 0x11, Name = "HDMI 1" } }; };
            svc.BrightnessRead += (g, key, pct, why) => { if (System.Threading.Interlocked.Increment(ref readCount) >= 2) done.Set(); };

            svc.Refresh(false, false);
            Ok(done.Wait(3000), "tray quick refresh completes fast without caps");
            System.Threading.Thread.Sleep(50);
            Ok(!lastIncludeRates && capsCalls == 0 && Brightness.CapsQueryCountForTest == capsBefore, "tray refresh never enumerates Hz or queries DDC/CI 0x60 capabilities");

            // Displays page: queries once asynchronously, then caches on repeat open until forceCapabilities = true
            var inputsDone = new System.Threading.ManualResetEventSlim(false);
            svc.InputsRead += (g, key, opts, cur) => inputsDone.Set();
            readCount = 0; done.Reset();
            svc.Refresh(true, false);
            Ok(done.Wait(3000) && inputsDone.Wait(3000) && capsCalls == 1 && lastIncludeRates, "Displays page queries caps once asynchronously for external monitor");

            inputsDone.Reset();
            svc.Refresh(true, false);
            Ok(inputsDone.Wait(3000) && capsCalls == 1, "subsequent Displays page refresh reuses cached DDC/CI 0x60 capabilities");

            inputsDone.Reset();
            svc.Refresh(true, true);
            Ok(inputsDone.Wait(3000) && capsCalls == 2, "explicit Refresh (forceCapabilities=true) re-queries DDC/CI 0x60 capabilities");
        }

        // 3. Shared brightness sync & Sync mode between Displays page and Tray flyout
        var rig = Make();
        var w = rig.W;
        try
        {
            w.ShowPageForTest(2);
            w.SetDisplaysForTest(FakeDisplays());
            w.TriggerFlyoutOpenForTest();
            var fly = w.FlyoutForTest;
            Ok(fly.ListForTest.Displays.Count == 4 && fly.ListForTest.Displays[0].Brightness == 62, "flyout opens immediately with shared live state (62%)");
            Ok(!w.Controls.Cast<Control>().Any(c => c is FlatBtn && c.Text == "Dim now"), "sidebar has no duplicate Dim now button");
            Ok(w.DispDimBtnForTest.Visible && fly.DimBtnForTest.Visible, "Dim now present on Displays header and tray flyout header");
            fly.Hide();

            // Sync off: independent control + mirrors exact value between Displays page and Tray flyout
            w.ToggleSyncForTest(false);
            w.DisplaysForTest.DragForTest(w.DisplaysForTest.Displays[0], 67, true);
            Ok(w.DisplaysForTest.Displays[0].Brightness == 67 && fly.ListForTest.Displays[0].Brightness == 67 && w.DisplaysForTest.Displays[1].Brightness == 35,
                "Sync off: dragging D1 updates both Displays page and Tray flyout to 67%, leaving D2 unchanged");

            // Sync on: dragging either slider in Displays or Tray moves ALL Ok displays together
            w.ToggleSyncForTest(true);
            w.DisplaysForTest.DragForTest(w.DisplaysForTest.Displays[0], 44, true);
            Ok(w.DisplaysForTest.Displays[0].Brightness == 44 && w.DisplaysForTest.Displays[1].Brightness == 44
                && fly.ListForTest.Displays[0].Brightness == 44 && fly.ListForTest.Displays[1].Brightness == 44,
                "Sync on: dragging Displays slider moves all screens in both Displays and Tray to 44%");

            fly.ListForTest.DragForTest(fly.ListForTest.Displays[1], 78, true);
            Ok(w.DisplaysForTest.Displays[0].Brightness == 78 && w.DisplaysForTest.Displays[1].Brightness == 78
                && fly.ListForTest.Displays[0].Brightness == 78 && fly.ListForTest.Displays[1].Brightness == 78,
                "Sync on: dragging Tray flyout slider moves all screens in both UIs to 78%");

            // Turn Sync off again: independent control restored
            w.ToggleSyncForTest(false);
            w.DisplaysForTest.DragForTest(w.DisplaysForTest.Displays[0], 29, true);
            Ok(w.DisplaysForTest.Displays[0].Brightness == 29 && w.DisplaysForTest.Displays[1].Brightness == 78,
                "turning Sync off restores independent per-display control");

            // 4. In-app What's new overlay works inside MainWindow for Update available and Up to date apps
            Updates(rig, 1);
            var availApp = w.AppsForTest.First(a => a.Def.Name == "Echoa");
            var upToDateApp = w.AppsForTest.First(a => a.Def.Name == "Pulp");
            availApp.Rel.Body = "## New in 1.4.0\n- **Cleaned release card**\n- Fixed `brightness` sync";
            upToDateApp.Rel.Body = "- Latest **v1.3** already installed with `notes` cached";
            w.ShowPageForTest(1); Application.DoEvents();
            Ok(!w.WhatsNewForTest.Visible, "in-app What's new overlay is hidden by default");
            foreach (var app in new[] { availApp, upToDateApp })
            {
                w.OpenWhatsNewForTest(app);
                Application.DoEvents();
                Ok(w.WhatsNewForTest.Visible && w.WhatsNewForTest.CurrentApp == app, "What's new overlay opens inside MainWindow for " + app.Def.Name);
                using (var bmp = Snap(w)) { }
            }
            // Clicking dimmed backdrop outside card closes it
            typeof(WhatsNewOverlay).GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(w.WhatsNewForTest, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 4, 4, 0) });
            Ok(!w.WhatsNewForTest.Visible, "clicking dimmed backdrop outside card closes What's new overlay");
            // Switching nav pages closes it
            w.OpenWhatsNewForTest(availApp);
            Ok(w.WhatsNewForTest.Visible, "What's new overlay reopened");
            w.ShowPageForTest(0);
            Ok(!w.WhatsNewForTest.Visible, "switching nav pages closes What's new overlay");

            // 5. Rounded PopupMenu dropdown: selection, scrolling, keyboard Up/Down/Enter/Esc + toggle-close guard
            string picked = null;
            var timeItems = Enumerable.Range(0, 48).Select(i =>
            {
                string lbl = DimSchedule.FormatTime(i * 30);
                return new PopupItem { Text = lbl, Selected = lbl == "22:00", Click = () => picked = lbl };
            });
            using (var pop = new PopupMenu(1f, timeItems, maxVisibleRows: 9, minWidthPx: 112) { Location = new Point(-4000, -4000) })
            {
                Ok(pop.KeyIndexForTest == 44 && pop.ScrollValueForTest > 0, "PopupMenu focuses selected time (22:00) and scrolls it into view");
                pop.ShowForTest(hoverIndex: 43); Application.DoEvents();
                using (var bmp = new Bitmap(pop.Width, pop.Height)) pop.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                var kd = typeof(PopupMenu).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance);
                kd.Invoke(pop, new object[] { new KeyEventArgs(Keys.Down) });
                Ok(pop.KeyIndexForTest == 45, "PopupMenu Down moves selection index to 45");
                kd.Invoke(pop, new object[] { new KeyEventArgs(Keys.Up) });
                Ok(pop.KeyIndexForTest == 44, "PopupMenu Up moves selection index back to 44");
                kd.Invoke(pop, new object[] { new KeyEventArgs(Keys.Enter) });
                Ok(picked == "22:00" && !pop.Visible, "PopupMenu Enter invokes selection and closes");
            }
            string ratePicked = null;
            using (var rpop = new PopupMenu(1f, new[] {
                new PopupItem { Text = "165 Hz", Selected = true, Click = () => ratePicked = "165" },
                new PopupItem { Text = "120 Hz", Selected = false, Click = () => ratePicked = "120" },
            }) { Location = new Point(-4000, -4000) })
            {
                rpop.ShowForTest(hoverIndex: 1); Application.DoEvents();
                typeof(PopupMenu).GetMethod("OnKeyDown", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(rpop, new object[] { new KeyEventArgs(Keys.Escape) });
                Ok(ratePicked == null && !rpop.Visible, "PopupMenu Escape closes cleanly without invoking item");
            }
            // Toggle-close guard: clicking same trigger pill within ~280ms stays closed, clicking again opens
            using (var guardOwner = new Control())
            {
                PopupMenu.RecordClosedForTest(guardOwner, "start:pick", 1000);
                Ok(PopupMenu.ShouldSwallowTrigger(guardOwner, "start:pick", 1120) && !PopupMenu.ShouldSwallowTrigger(guardOwner, "start:pick", 1130),
                    "dropdown toggle guard swallows immediate re-open click once and allows subsequent click");
                PopupMenu.RecordClosedForTest(guardOwner, "start:pick", 2000);
                Ok(!PopupMenu.ShouldSwallowTrigger(guardOwner, "start:pick", 2400),
                    "dropdown toggle guard allows re-open after close window expires");
            }

            // 6. Live external WMI brightness event + echo suppression + Sync propagation
            w.ShowPageForTest(2);
            w.SetDisplaysForTest(FakeDisplays());
            w.ToggleSyncForTest(false);
            // Minibar's own recent write echo (<600ms, within 2%) is ignored
            w.DispStateForTest.RecordWrite(w.DisplaysForTest.Displays[1].Key, 50, long.MaxValue / 2);
            w.DispStateForTest.ProcessExternalWmiBrightness(null, 50, long.MaxValue / 2 + 100, false, out _, out _);
            Ok(w.DispStateForTest.IsRecentWriteEcho(w.DisplaysForTest.Displays[1].Key, 50, long.MaxValue / 2 + 100),
                "WMI echo suppression ignores Minibar's own recent write");

            w.ToggleSyncForTest(true);
            System.Threading.Thread.Sleep(650);   // let internal clock move past recent-write window
            w.TriggerExternalWmiForTest(null, 58);
            Ok(w.DisplaysForTest.Displays[1].Brightness == 58 && w.DisplaysForTest.Displays[0].Brightness == 58
                && fly.ListForTest.Displays[0].Brightness == 58 && fly.ListForTest.Displays[1].Brightness == 58,
                "external laptop brightness key event updates Displays + Tray immediately and syncs external display when Sync is on");

            // 7. Fallback detector (500 ms poll / power-setting notification) for Fn keys that raise no WMI event
            Ok(!BrightnessPollRules.ShouldPoll(false, false, false) && BrightnessPollRules.ShouldPoll(true, false, false)
                && BrightnessPollRules.ShouldPoll(false, true, false) && BrightnessPollRules.ShouldPoll(false, false, true),
                "internal-panel poll runs only with Sync on, the Displays page open or the tray flyout open");
            Ok(WmiBrightnessWatcher.Query == "SELECT * FROM WmiMonitorBrightnessEvent" && new System.Management.WqlEventQuery(WmiBrightnessWatcher.Query) != null,
                "WMI brightness event query parses (a property list made WqlEventQuery throw)");
            w.SetDisplaysForTest(FakeDisplays());
            w.ToggleSyncForTest(true);
            var inDisp = w.DispStateForTest.Displays.First(d => d.Internal);
            string extKey = w.DisplaysForTest.Displays[0].Key, inKey = inDisp.Key;
            int panel = 35;
            var fp = w.UseFakePollerForTest(() => Tuple.Create(@"DISPLAY\AUO7DB2\5&226d7c69&1&UID803073_0", panel));
            int Ext() => w.DisplaysForTest.Displays.First(d => d.Key == extKey).Brightness;
            int Int() => w.DisplaysForTest.Displays.First(d => d.Key == inKey).Brightness;
            void Settle() { for (int k = 0; k < 4; k++) { System.Threading.Thread.Sleep(15); Application.DoEvents(); } }   // let WriteDone come back
            void Poll() { Settle(); fp.ReadOnce(); Application.DoEvents(); }
            Poll();
            Ok(Int() == 35 && Ext() == 62, "poll reading the level Minibar already knows changes nothing");
            // Minibar's own fast writes (a drag): the echo of an earlier step must not snap the screens back
            w.CommitBrightnessForTest(inDisp, 47);
            w.CommitBrightnessForTest(w.DispStateForTest.Displays.First(d => d.Internal), 52);
            panel = 47; Poll();
            Ok(Int() == 52 && Ext() == 52, "poll ignores the echo of Minibar's own earlier write (" + Int() + "/" + Ext() + ")");
            panel = 52; Poll();
            Ok(Int() == 52 && Ext() == 52, "poll ignores the echo of Minibar's latest write");
            // Fn key on a laptop with no WMI event: only the poll sees it
            panel = 85; Poll();
            Ok(Int() == 85 && Ext() == 85 && fly.ListForTest.Displays.First(d => d.Key == extKey).Brightness == 85
                && fly.ListForTest.Displays.First(d => d.Key == inKey).Brightness == 85,
                "poll catches an outside built-in change and syncs it to the external display, Displays + tray (" + Int() + "/" + Ext() + ")");
            // the same change then also arriving as a WMI event / power notification is applied once, not twice
            w.TriggerExternalWmiForTest(@"DISPLAY\AUO7DB2\5&226d7c69&1&UID803073_0", 85);
            Ok(Int() == 85 && Ext() == 85, "a second source reporting the same change is ignored");
            // Sync off: the built-in change shows, the external stays
            w.ToggleSyncForTest(false);
            panel = 30; Poll();
            Ok(Int() == 30 && Ext() == 85, "with Sync off the outside change updates only the built-in display");

            // 8. Night schedule, Instant, inside the window, Sync off: dragging Night brightness up moves every screen to
            //    the exact level (Built-in past 30%), the release commits it, and the scheduled writes never count as his
            var nst8 = w.SettingsForTest;
            var now8 = DateTime.Now;
            nst8.NightStart = DimSchedule.FormatTime(now8.Hour * 60 + now8.Minute - 60);
            nst8.NightEnd = DimSchedule.FormatTime(now8.Hour * 60 + now8.Minute + 120);
            nst8.NightFadeMin = 0; nst8.NightPerScreen = false; nst8.NightLevel = 30; nst8.NightFullscreen = false;
            nst8.NightLevels[inKey] = 30;   // stale per-screen value
            var d8 = FakeDisplays().Where(d => d.State != BrightState.Reading).ToList(); d8[0].Brightness = 92; d8[1].Brightness = 30;
            w.SetDisplaysForTest(d8);
            panel = 30; Settle(); fp.ReadOnce(); Settle();
            w.ToggleNightScheduleForTest(true); Settle();
            Ok(Int() == 30 && Ext() == 30 && !w.NightForTest.IsManualPaused, "turning Night schedule on inside the window applies Instant right away (" + Int() + "/" + Ext() + ")");
            var card = w.NightCardForTest;
            card.DragSliderForTest("", 55, false);
            Ok(Int() == 55 && Ext() == 55, "first drag step is written at once (" + Int() + "/" + Ext() + ")");
            card.DragSliderForTest("", 70, false);   // inside the 100 ms rate limit: held for the trailing edge
            card.DragSliderForTest("", 93, true);    // release: final exact value right away
            Ok(Int() == 93 && Ext() == 93 && fly.ListForTest.Displays.First(d => d.Key == inKey).Brightness == 93
                && fly.ListForTest.Displays.First(d => d.Key == extKey).Brightness == 93,
                "release commits 93% to Built-in (past the old 30% cap) and Odyssey, Displays + tray, Sync off (" + Int() + "/" + Ext() + ")");
            Ok(Settings.Load().NightLevel == 93, "Night brightness is saved on release");
            // the panel reporting the level the schedule just wrote is not a manual change
            panel = 93; Poll();
            Ok(Int() == 93 && !w.NightForTest.IsManualPaused, "scheduled writes are echo-suppressed: the brightness watcher doesn't pause the schedule");
            // a real outside change during the night does pause it
            System.Threading.Thread.Sleep(DisplayStateStore.EchoWindowMs + 50);
            panel = 60; Poll();
            Ok(Int() == 60 && w.NightForTest.IsManualPaused, "a real outside change still pauses the Night schedule for this cycle");
            w.ToggleNightScheduleForTest(false);
            fp.Dispose();
        }
        finally { w.Dispose(); SideMenu.RunningHook = null; SideMenu.RefillPathHook = null; }
    }

    // ---------------------------------------------------------------- 2.3.0: brightness slider in the tray
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    static void V230()
    {
        // settings round trip
        var fresh = new Settings();
        Ok(!fresh.BrightnessTray, "brightness tray: off by default");
        var st = Settings.Load();
        st.BrightnessTray = true; st.Save();
        Ok(File.ReadAllText(Settings.FilePath).Contains("brighttray=1") && Settings.Load().BrightnessTray, "brighttray=1 saved and read back");
        st.BrightnessTray = false; st.Save();
        Ok(File.ReadAllText(Settings.FilePath).Contains("brighttray=0") && !Settings.Load().BrightnessTray, "brighttray=0 saved and read back");
        var cp = new Settings(); cp.CopyFrom(new Settings { BrightnessTray = true });
        Ok(cp.BrightnessTray, "a settings restore takes brighttray over");
        string keep = File.ReadAllText(Settings.FilePath);
        File.WriteAllText(Settings.FilePath, "brighttray=yes\r\n");
        Ok(!Settings.Load().BrightnessTray, "anything but 1 reads as off");
        File.WriteAllText(Settings.FilePath, keep);

        // the rules
        Ok(TrayRules.IconShown(true, false) && TrayRules.IconShown(false, true) && !TrayRules.IconShown(false, false), "one icon: always with the slider, otherwise only while minimized to it");
        Ok(TrayRules.CloseHides(true) && !TrayRules.CloseHides(false) && TrayRules.CloseHides(false, true), "closing hides to the tray with the slider or Keep my apps updated on");
        Ok(TrayRules.StartHidden(new[] { "--tray" }) && !TrayRules.StartHidden(new string[0]) && TrayRules.StartHidden(new[] { "--after-update", "12", "--TRAY" }),
            "--tray starts hidden, with or without the slider (also after a self-update)");
        Ok(TrayRules.WantsExit(new[] { "--exit" }) && !TrayRules.WantsExit(new[] { "--tray" }) && !TrayRules.WantsExit(null), "--exit");

        // start with Windows (a sandbox Run key: MINIBAR_DATA is set)
        Ok(TrayStartup.KeyPath == @"Software\Minibar-Sandbox\Run", "tests never touch the real Run key", TrayStartup.KeyPath);
        string exe = Path.Combine(home, "Minibar (1).exe");
        File.WriteAllText(exe, "");
        Ok(TrayStartup.Command(exe) == "\"" + exe + "\" --tray" && Apps.ExeFromCommand(TrayStartup.Command(exe)) == exe, "startup command: the quoted exe (any file name) + --tray");
        try
        {
            TrayStartup.Set(false, exe);
            Ok(!TrayStartup.IsOn, "startup: off at first");
            TrayRules.Apply(st, true);
            Ok(st.BrightnessTray && Settings.Load().BrightnessTray && !TrayStartup.IsOn, "the slider doesn't switch start with Windows on");
            TrayStartup.Set(true, exe);
            TrayRules.Apply(st, false);
            Ok(!Settings.Load().BrightnessTray && TrayStartup.IsOn, "or off: it's on its own");
            TrayStartup.Sync(exe);
            Ok(TrayStartup.Value() == TrayStartup.Command(exe), "at start: it's kept with the slider off");
            TrayStartup.Set(false, exe);
            TrayStartup.Sync(exe);
            Ok(!TrayStartup.IsOn, "and never switched on by itself");
            string gone = Path.Combine(home, "moved", "Minibar.exe");
            TrayStartup.Set(true, gone);
            TrayStartup.Sync(exe);
            Ok(TrayStartup.Value() == TrayStartup.Command(exe), "at start: an entry for an exe that's gone follows this exe");
            string other = Path.Combine(home, "Minibar.exe"); File.WriteAllText(other, "");
            TrayStartup.Set(true, other);
            TrayStartup.Sync(exe);
            Ok(TrayStartup.Value() == TrayStartup.Command(other), "at start: an entry for another copy that exists is left alone");
        }
        finally
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Minibar-Sandbox", false); } catch { }
        }

        // flyout live brightness transition while open + taskbar-safe placement
        {
            var store = new DisplayStateStore();
            store.MergeScanned(new List<DisplayInfo>
            {
                new DisplayInfo { Key = @"\\.\DISPLAY1", Name = "Built-in", Internal = true, State = BrightState.Reading, Brightness = -1 },
                new DisplayInfo { Key = @"\\.\DISPLAY2", Name = "Odyssey", Internal = false, State = BrightState.Reading, Brightness = -1 }
            }, DateTime.UtcNow);
            using (var fly = new BrightnessFlyout(1f, store))
            {
                fly.SyncScanned();
                Ok(fly.ListForTest.Displays.Count == 2 && fly.ListForTest.Displays[0].State == BrightState.Reading,
                    "flyout starts in Reading state when brightness has not landed yet");
                fly.SyncBrightness(@"\\.\DISPLAY1", 34, null);
                fly.SyncBrightness(@"\\.\DISPLAY2", 14, null);
                Ok(fly.ListForTest.Displays[0].State == BrightState.Ok && fly.ListForTest.Displays[0].Brightness == 34
                    && fly.ListForTest.Displays[1].State == BrightState.Ok && fly.ListForTest.Displays[1].Brightness == 14,
                    "completing initial brightness read switches open flyout off Reading immediately");
            }

            var mon = new Rectangle(0, 0, 1920, 1080);
            var waBottom = new Rectangle(0, 0, 1920, 1032); // 48 px Windows 11 bottom taskbar
            int gap = 12;
            var rSmall = FlyoutPlacement.ComputeBounds(new Point(1750, 1056), new Size(340, 94), waBottom, mon, gap);
            var rBig = FlyoutPlacement.ComputeBounds(new Point(1750, 1056), new Size(340, 200), waBottom, mon, gap);
            Ok(rSmall.Bottom <= waBottom.Bottom - gap && rBig.Bottom <= waBottom.Bottom - gap && rBig.Bottom == rSmall.Bottom && rBig.Top < rSmall.Top,
                "flyout anchors above bottom taskbar and expands upward when height grows");

            var waTop = new Rectangle(0, 48, 1920, 1032);
            var rTop = FlyoutPlacement.ComputeBounds(new Point(1750, 24), new Size(340, 200), waTop, mon, gap);
            Ok(rTop.Top == waTop.Top + gap && rTop.Bottom <= waTop.Bottom - gap,
                "flyout opens below top taskbar and stays inside workingArea");

            var waLeft = new Rectangle(64, 0, 1856, 1080);
            var rLeft = FlyoutPlacement.ComputeBounds(new Point(32, 950), new Size(340, 200), waLeft, mon, gap);
            Ok(rLeft.Left >= waLeft.Left + gap && rLeft.Bottom <= waLeft.Bottom - gap,
                "flyout respects left taskbar workingArea");

            var waRight = new Rectangle(0, 0, 1856, 1080);
            var rRight = FlyoutPlacement.ComputeBounds(new Point(1888, 950), new Size(340, 200), waRight, mon, gap);
            Ok(rRight.Right <= waRight.Right - gap && rRight.Bottom <= waRight.Bottom - gap,
                "flyout respects right taskbar workingArea");

            // auto-hide / stale WorkingArea (equals monitor bounds) + visible Shell_TrayWnd rect at bottom
            var tbBottom = new Rectangle(0, 1032, 1920, 48);
            var effWa = FlyoutPlacement.SubtractTaskbar(mon, mon, tbBottom);
            Ok(effWa.Bottom == 1032, "SubtractTaskbar removes bottom taskbar height from stale/auto-hide workingArea");
            var rTbSmall = FlyoutPlacement.ComputeBounds(new Point(1750, 1056), new Size(340, 94), effWa, mon, gap);
            var rTbBig = FlyoutPlacement.ComputeBounds(new Point(1750, 1056), new Size(340, 220), effWa, mon, gap);
            Ok(rTbSmall.Bottom <= tbBottom.Top - gap && rTbBig.Bottom <= tbBottom.Top - gap && rTbBig.Bottom == rTbSmall.Bottom,
                "default flyout clears real taskbarTop - gap both initially and after height growth");

            // dragged custom position clamping & settings.ini tray_pos round-trip
            var clampedOff = FlyoutPlacement.ClampPosition(new Point(1800, 980), new Size(340, 200), effWa, gap);
            Ok(clampedOff.X <= effWa.Right - 340 - gap && clampedOff.Y + 200 <= tbBottom.Top - gap,
                "dragged position clamps strictly inside workingArea and above taskbar");
            var clampedNeg = FlyoutPlacement.ClampPosition(new Point(-50, -30), new Size(340, 200), effWa, gap);
            Ok(clampedNeg.X >= effWa.Left + gap && clampedNeg.Y >= effWa.Top + gap,
                "dragged position clamps away from negative/top-left offscreen coordinates");

            var savedPos = new Point(1200, 640);
            st.TrayPos = savedPos;
            st.Save();
            var reloaded = Settings.Load();
            Ok(reloaded.TrayPos == savedPos, "tray_pos=x,y round-trips through settings.ini");
            st.TrayPos = null;
            st.Save();
            var cleared = Settings.Load();
            Ok(!cleared.TrayPos.HasValue, "clearing tray_pos resets back to default positioning");
        }

        // the flyout's compact list
        using (var dl = new DisplayList(1f) { Compact = true, Size = new Size(316, 300) })
        {
            Ok(dl.HeightFor(0) == 40 && dl.HeightFor(1) == 72 && dl.HeightFor(3) == 3 * (64 + 8), "flyout: sized to fit every screen, no scrolling");
            var got = new List<int>();
            dl.Changed += (d, v) => got.Add(v);
            var ds = FakeDisplays();
            dl.SetDisplays(ds);
            dl.DragForTest(ds[0], 140, true);
            Ok(got.Count > 0 && got.Last() == 100, "flyout slider: rate-limited like the Displays page, clamped, final value sent", string.Join(",", got));
        }

        // the window: X / Alt+F4 hides it with the slider on, --exit really closes it
        var s2 = Settings.Load(); s2.BrightnessTray = true; s2.Save();
        var w = new MainWindow(s2) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        try
        {
            w.Show(); Application.DoEvents();
            SendMessage(w.Handle, 0x0112, (IntPtr)0xF060, IntPtr.Zero);   // SC_CLOSE
            Application.DoEvents();
            Ok(!w.IsDisposed && !w.Visible, "slider on: closing the window hides Minibar to the tray");
            SendMessage(w.Handle, Native.WM_SHOWMINIBAR, IntPtr.Zero, IntPtr.Zero);
            Application.DoEvents();
            Ok(!w.IsDisposed && w.Visible, "opening Minibar again shows the hidden window");
            SendMessage(w.Handle, 0x0112, (IntPtr)0xF060, IntPtr.Zero);
            Application.DoEvents();
            SendMessage(w.Handle, Native.WM_EXITMINIBAR, IntPtr.Zero, IntPtr.Zero);
            Application.DoEvents();
            Ok(w.IsDisposed, "--exit closes it while it's hidden in the tray");
        }
        finally { if (!w.IsDisposed) w.Dispose(); }
        var s3 = Settings.Load(); s3.BrightnessTray = false; s3.Save();
        var w2 = new MainWindow(s3) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        try
        {
            w2.Show(); Application.DoEvents();
            SendMessage(w2.Handle, 0x0112, (IntPtr)0xF060, IntPtr.Zero);
            Application.DoEvents();
            Ok(w2.IsDisposed, "slider off: closing quits, as before");
        }
        finally { if (!w2.IsDisposed) w2.Dispose(); }
        var s4 = Settings.Load(); s4.BrightnessTray = true; s4.Save();
        var w3 = new MainWindow(s4, true) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        try
        {
            w3.Show(); Application.DoEvents();
            Ok(!w3.Visible && w3.IsHandleCreated, "--tray: starts hidden, but its window is there for messages");
            SendMessage(w3.Handle, Native.WM_EXITMINIBAR, IntPtr.Zero, IntPtr.Zero);
            Application.DoEvents();
            Ok(w3.IsDisposed, "--exit closes one that started hidden");
        }
        finally { if (!w3.IsDisposed) w3.Dispose(); var s5 = Settings.Load(); s5.BrightnessTray = false; s5.Save(); }
    }

    // ---------------------------------------------------------------- 3.1.0: dark mode and night light on the Displays page
    static void NightCard(string shots)
    {
        var s = Settings.Load(); s.NightDim = false; s.DarkMode = false; s.NightLight = false; s.CheckUpdates = false; s.Save();
        var w = new MainWindow(s) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        void Settle() { for (int i = 0; i < 30; i++) { System.Threading.Thread.Sleep(15); Application.DoEvents(); } }
        void Shot(string name)
        {
            if (shots == null) return;
            Directory.CreateDirectory(shots);
            Settle();
            using (var b = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(b, new Rectangle(Point.Empty, w.Size)); b.Save(Path.Combine(shots, name + ".png")); }
        }
        try
        {
            w.Show(); w.ShowPageForTest(2); w.SetDisplaysForTest(FakeDisplays()); Settle();
            var card = w.NightCardForTest;
            bool Clear() => card.Visible && card.Bottom <= w.DisplaysForTest.Top && w.DisplaysForTest.Height >= 80;
            Ok(Clear() && card.Height < 200, "all off: only the two new switches, above the screens (" + card.Height + ")");
            Ok(!w.SettingsForTest.DarkMode && !w.SettingsForTest.NightLight, "both start off");
            Shot("night-off");
            card.ClickForTest("dark"); Settle();
            Ok(w.SettingsForTest.DarkMode && Settings.Load().DarkMode && !w.SettingsForTest.NightDim, "dark mode on its own, saved");
            Ok(TrayRules.CloseHides(false, true), "it keeps Minibar in the tray");
            card.ClickForTest("light"); card.ClickForTest("darkown"); Settle();
            Ok(Clear(), "with options open the card still leaves the screens room");
            Shot("night-custom");
            card.ClickForTest("type:windows"); Settle();
            Ok(Clear() && w.SettingsForTest.NightLightWindows, "Windows Night light chosen");
            w.ToggleNightScheduleForTest(true); Settle();
            Ok(Clear() && card.Height <= card.MaxHeight && card.PreferredHeight > card.Height, "everything on: it stops growing and scrolls (" + card.Height + " of " + card.PreferredHeight + ")");
            Shot("night-all");
            w.Height = w.Height + 500; Settle();
            Shot("night-tall");
        }
        finally
        {
            w.ToggleNightScheduleForTest(false);
            w.Dispose();
            var back = Settings.Load(); back.DarkMode = back.NightLight = back.NightDim = back.NightLightWindows = back.DarkOwn = false; back.Save();
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Minibar-Sandbox", false); } catch { }
        }
    }

    // ---------------------------------------------------------------- 3.1.0: Keep my apps updated
    static void KeepUpdated(string shots)
    {
        void Shot(MainWindow win, string name)
        {
            if (shots == null) return;
            Directory.CreateDirectory(shots);
            for (int i = 0; i < 30; i++) { System.Threading.Thread.Sleep(15); Application.DoEvents(); }
            using (var b = new Bitmap(win.Width, win.Height)) { win.DrawToBitmap(b, new Rectangle(Point.Empty, win.Size)); b.Save(Path.Combine(shots, name + ".png")); }
        }
        MainWindow Open(Settings st) { var x = new MainWindow(st) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) }; x.Show(); Application.DoEvents(); return x; }

        var s = Settings.Load(); s.KeepUpdated = false; s.KeepOfferDone = false; s.BrightnessTray = false; s.CheckUpdates = false; s.Save();
        var w = Open(s);
        try
        {
            w.ShowPageForTest(1); Application.DoEvents();
            Ok(w.KeepOfferForTest.Visible && !w.BackgroundOnForTest && !w.KeepToggleForTest.On, "off by default: offered once on Updates, nothing runs");
            Ok(w.UpdatesForTest.Top > w.KeepOfferForTest.Bottom, "the offer doesn't cover the list");
            Shot(w, "updates-offer");
            typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w.KeepOfferForTest.Controls.OfType<FlatBtn>().Last(), new object[] { EventArgs.Empty });
            Ok(!w.KeepOfferForTest.Visible && Settings.Load().KeepOfferDone && !Settings.Load().KeepUpdated, "Not now: gone, and saved");
        }
        finally { w.Dispose(); }

        s = Settings.Load(); s.KeepUpdated = true; s.Save();
        w = Open(s);
        try
        {
            w.ShowPageForTest(1); Application.DoEvents();
            Ok(w.BackgroundOnForTest && !w.KeepOfferForTest.Visible, "switch on: background checks run, no offer");
            w.ShowPageForTest(4); Application.DoEvents();
            Ok(w.KeepLineForTest.Visible && w.KeepLineForTest.Line.Contains("Start with Windows is off") && !TrayStartup.IsOn,
                "start with Windows off: offered under the toggle, not switched on");
            Ok(w.KeepLineForTest.Parent.Controls.Cast<Control>().Where(c => c != w.KeepLineForTest && c.Visible).All(c => !c.Bounds.IntersectsWith(w.KeepLineForTest.Bounds)),
                "the line overlaps nothing");
            Shot(w, "settings-line");
            w.StartWithWindowsForTest(true);
            Ok(TrayStartup.IsOn && !w.KeepLineForTest.Line.Contains("is off"), "turned on from the line");
            Shot(w, "settings-on");
            SendMessage(w.Handle, 0x0112, (IntPtr)0xF060, IntPtr.Zero);
            Application.DoEvents();
            Ok(!w.IsDisposed && !w.Visible, "switch on: closing keeps Minibar in the tray");
            SendMessage(w.Handle, Native.WM_EXITMINIBAR, IntPtr.Zero, IntPtr.Zero);
            Application.DoEvents();
            Ok(w.IsDisposed, "Exit still exits");
        }
        finally
        {
            if (!w.IsDisposed) w.Dispose();
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Minibar-Sandbox", false); } catch { }
            var back = Settings.Load(); back.KeepUpdated = false; back.Save();
        }
    }

    // ---------------------------------------------------------------- 2.0.0: Refill's card, .old copies
    static void V200()
    {
        var names = Catalog.All.Select(x => x.Name).ToList();
        Ok(names.Count == 7 && names.IndexOf("Refill") == names.IndexOf("Pour") + 1, "Refill sits right below Pour", string.Join(",", names));
        var r = Catalog.All.First(x => x.Name == "Refill");
        Ok(r.RunName == "Refill" && r.RunArgs == "--watch" && r.StartArgs == "--watch" && r.Repos.SequenceEqual(new[] { "refill" }) && r.ExitSince == new Version(1, 0) && r.Openable,
            "Refill: Run value 'Refill' --watch, repo refill, --exit since 1.0, Start opens its window");
        Ok(names.Last() == "Fizz", "Fizz stays last (its notice)");

        // a fake exe with no version resource: the name decides
        string dir = Path.Combine(home, "juice"); Directory.CreateDirectory(dir);
        string Fake(string n) { string p = Path.Combine(dir, n); File.WriteAllBytes(p, new byte[] { 0x4D, 0x5A }); return p; }
        var juice = Catalog.All.First(x => x.Name == "Juice");
        string old = Fake("Juice.old.exe"), oldTick = Fake("Juice.old-638123.exe"), other = Fake("Pulp.old.exe");
        Ok(!Apps.IsAppExe(old, juice), "Juice.old.exe is never picked as Juice's exe");
        Ok(Apps.IsAppExe(old, juice, allowOld: true) && Apps.IsAppExe(oldTick, juice, allowOld: true), "but a running Juice.old.exe counts as Juice running");
        Ok(!Apps.IsAppExe(other, juice, allowOld: true), "Pulp.old.exe isn't Juice");
        Ok(Apps.IsOldCopy(old) && !Apps.IsOldCopy(Fake("Juice.exe")), "IsOldCopy");
        // Locate never follows a running .old copy
        var a = new AppInfo(juice);
        var s = Settings.Load();
        Apps.Locate(a, s, old);
        Ok(a.Exe == null || !Apps.IsOldCopy(a.Exe), "Locate ignores a running .old path", a.Exe ?? "");
    }

    // ---------------------------------------------------------------- 2.2.0: Memory page (nothing is closed here)
    static ProcSample P(int pid, string image, string name, long mb, string path = null, int session = 1, bool same = true, string product = null) =>
        new ProcSample { Pid = pid, Image = image, Name = name, Private = mb * 1024 * 1024, Path = path ?? @"C:\Program Files\" + name + @"\" + image, Session = session, SameUser = same, Created = 1000 + pid, Product = product };

    static MemSnapshot FakeMemory()
    {
        long G = 1024L * 1024 * 1024;
        var ps = new List<ProcSample>();
        for (int i = 0; i < 14; i++) ps.Add(P(100 + i, "brave.exe", "Brave Browser", 180 + i * 20));
        ps.Add(P(200, "Code.exe", "Visual Studio Code", 640)); ps.Add(P(201, "Code.exe", "Visual Studio Code", 420));
        ps.Add(P(210, "Discord.exe", "Discord", 380)); ps.Add(P(211, "Discord.exe", "Discord", 210));
        ps.Add(P(220, "Spotify.exe", "Spotify", 310));
        ps.Add(P(230, "steam.exe", "Steam", 160)); ps.Add(P(231, "steamwebhelper.exe", "Steam Client WebHelper", 290));
        ps.Add(P(240, "Photoshop.exe", "Adobe Photoshop 2026 with an extremely long product name for testing", 1450));
        ps.Add(P(250, "Pour.exe", "Pour", 95, product: "Pour")); ps.Add(P(251, "Juice.exe", "Juice", 48, product: "Juice"));
        ps.Add(P(260, "Notion.exe", "Notion", 260)); ps.Add(P(261, "obs64.exe", "OBS Studio", 230));
        var top = MemMath.Top(MemMath.Group(ps, MemoryService.DrinkOf));
        foreach (var a in top) if (a.Drink != null) a.Icon = Native.BuiltInIcon(a.Drink, 28);
        return new MemSnapshot { Total = 32 * G - G / 5, Used = (long)(18.4 * G), Top = top };
    }

    static void Memory()
    {
        string win = @"C:\Windows", me = @"C:\Apps\Minibar\Minibar.exe";
        bool Ex(ProcSample p) => MemMath.Excluded(p, 1, 9999, me, win);

        // grouping and sorting
        var ps = new List<ProcSample> { P(1, "brave.exe", "Brave Browser", 300), P(2, "brave.exe", "Brave Browser", 200), P(3, "brave.exe", "Brave Browser", 100),
            P(4, "Code.exe", "Visual Studio Code", 500), P(5, "a.exe", "Zed", 50), P(6, "b.exe", "Alpha", 50), P(7, "x.exe", "", 10, @"C:\Tools\x.exe") };
        var g = MemMath.Group(ps);
        var brave = g.Find(a => a.Name == "Brave Browser");
        Ok(brave != null && brave.Pids.Count == 3 && brave.Bytes == 600L * 1024 * 1024 && g.Count(a => a.Name == "Brave Browser") == 1, "all Brave processes add up to one row (600 MB, 3 processes)");
        Ok(g[0].Name == "Brave Browser" && g[1].Name == "Visual Studio Code", "sorted by memory, biggest first");
        Ok(g.FindIndex(a => a.Name == "Alpha") < g.FindIndex(a => a.Name == "Zed"), "same memory: sorted by name, so the order never flips");
        Ok(g.Exists(a => a.Name == "x"), "no description: the exe's name is shown");
        Ok(MemMath.Group(new[] { P(1, "chrome.exe", "Google Chrome", 10), P(2, "CHROME.EXE", "google chrome", 10) }).Count == 1, "names match case-insensitively");
        var many = new List<ProcSample>(); for (int i = 0; i < 25; i++) many.Add(P(10 + i, "app" + i + ".exe", "App " + i, 100 + i));
        var top = MemMath.Top(MemMath.Group(many));
        Ok(top.Count == 10 && top[0].Name == "App 24" && top[9].Name == "App 15", "top 10 only, the 10 biggest");
        Ok(MemMath.Group(new[] { P(1, "Juice.exe", "Juice", 40, product: "Juice") }, MemoryService.DrinkOf)[0].Drink == "Juice"
           && MemMath.Group(new[] { P(1, "j.exe", "Juice clone", 40, product: "Juicer") }, MemoryService.DrinkOf)[0].Drink == null, "drink apps are known by their ProductName (they close with --exit)");
        var neg = MemMath.Group(new[] { P(1, "a.exe", "A", 10) });
        Ok(MemMath.Group(new[] { new ProcSample { Pid = 1, Image = "a.exe", Name = "A", Private = -5, Path = @"C:\a.exe", Session = 1, SameUser = true } })[0].Bytes == 0, "a bad negative reading counts as 0");

        // what is never listed (so never closed)
        Ok(!Ex(P(50, "brave.exe", "Brave Browser", 100)), "a normal app of this user is listed");
        Ok(Ex(P(50, "explorer.exe", "Windows Explorer", 100, @"C:\Windows\explorer.exe")), "Explorer is left out");
        Ok(Ex(P(50, "svchost.exe", "Host", 100, @"C:\Windows\System32\svchost.exe")) && Ex(P(50, "csrss.exe", "x", 1, @"C:\Windows\System32\csrss.exe")) && Ex(P(50, "dwm.exe", "x", 1, @"C:\Windows\System32\dwm.exe")),
           "Windows processes are left out (svchost, csrss, dwm)");
        Ok(Ex(P(50, "anything.exe", "x", 1, @"C:\Windows\System32\anything.exe")) && Ex(P(50, "a.exe", "x", 1, @"c:\windows\SysWOW64\a.exe")), "anything inside the Windows folder is left out (any case)");
        Ok(!Ex(P(50, "a.exe", "x", 1, @"C:\WindowsApps2\a.exe")) && !Ex(P(50, "a.exe", "x", 1, @"C:\Windows.old.apps\a.exe")), "only the Windows folder itself, not folders that start the same");
        Ok(Ex(P(50, "svc.exe", "x", 1, session: 0)), "services (session 0) are left out");
        Ok(Ex(P(50, "a.exe", "x", 1, session: 2)), "processes in another user's session are left out");
        Ok(Ex(P(50, "a.exe", "x", 1, same: false)), "processes of another user (or SYSTEM) in this session are left out");
        Ok(Ex(new ProcSample { Pid = 50, Image = "a.exe", Session = 1, SameUser = true, Path = null }), "a process Minibar can't look at is left out");
        Ok(Ex(P(9999, "Minibar.exe", "Minibar", 60)) && Ex(P(51, "Minibar (1).exe", "Minibar", 60, me)) && Ex(P(52, "mb.exe", "Minibar", 60, @"D:\x\mb.exe", product: "Minibar")),
           "Minibar itself is left out (its pid, its exe, any renamed copy)");
        Ok(Ex(P(50, "MsMpEng.exe", "Defender", 1, @"C:\ProgramData\Microsoft\Windows Defender\Platform\MsMpEng.exe")) && Ex(P(50, "avp.exe", "Kaspersky", 1))
           && Ex(P(50, "ui.exe", "x", 1, @"C:\Program Files\Malwarebytes\Anti-Malware\ui.exe")) && Ex(P(50, "x.exe", "x", 1, @"C:\Program Files\Bitdefender\x.exe")),
           "security software is left out (by name and by its folder)");
        Ok(Ex(P(50, "SearchHost.exe", "x", 1, @"C:\Program Files\WindowsApps\MicrosoftWindows.Client.CBS_1000\SearchHost.exe"))
           && Ex(P(50, "y.exe", "x", 1, @"C:\Program Files\WindowsApps\MicrosoftWindows.Client.WebExperience_1\y.exe")), "Windows' own Store parts (Start, Search, Widgets) are left out");
        Ok(!Ex(P(50, "Spotify.exe", "Spotify", 1, @"C:\Program Files\WindowsApps\SpotifyAB.SpotifyMusic_1\Spotify.exe")), "Store apps of other makers are listed");
        Ok(Ex(P(4, "System", "System", 1)) && Ex(P(0, "Idle", "Idle", 1)), "System and Idle are left out");

        // rows don't jump while the mouse is over the list
        List<MemApp> L(params (string n, long mb)[] x) => MemMath.Sort(x.Select(i => new MemApp { Key = i.n.ToLowerInvariant(), Name = i.n, Bytes = i.mb }));
        var before = L(("A", 300), ("B", 200), ("C", 100));
        var after = L(("C", 900), ("A", 300), ("D", 250));
        var held = MemMath.Merge(before, after, true);
        Ok(string.Join(",", held.Select(a => a.Name)) == "A,B,C", "mouse over the list: rows keep their places (A, B, C)");
        Ok(held[2].Bytes == 900 && !held[2].Gone, "...but the numbers still update (C now 900)");
        Ok(held[1].Gone && held[1].Name == "B", "...an app that closed stays as a dimmed 'Closed' row");
        Ok(!held.Exists(a => a.Name == "D"), "...and a new app waits until the mouse leaves");
        var free = MemMath.Merge(before, after, false);
        Ok(string.Join(",", free.Select(a => a.Name)) == "C,A,D", "mouse away: the fresh order goes in");
        Ok(MemMath.Merge(new List<MemApp>(), after, true).Count == 3, "nothing shown yet: the first reading shows even with the mouse over it");

        // text
        long MB = 1024 * 1024, GB = 1024 * MB;
        Ok(MemMath.Size(850 * MB) == "850 MB" && MemMath.Size(1536 * MB) == "1.5 GB" && MemMath.Size(0) == "0 MB" && MemMath.Size(-3) == "0 MB", "sizes: 850 MB, 1.5 GB, 0 MB");
        Ok(MemMath.Size(999 * MB) == "999 MB" && MemMath.Size(1000 * MB) == "1.0 GB" && MemMath.Size(128 * GB) == "128 GB", "sizes switch to GB at 1000 MB (no '1000 MB'), big ones without a decimal");
        Ok(MemMath.Usage((long)(11.2 * GB), (long)(31.8 * GB)) == "11.2 GB of 31.8 GB", "top card: '11.2 GB of 31.8 GB'");
        Ok(MemMath.Percent(1, 3) == 33 && MemMath.Percent(5, 0) == 0 && MemMath.Percent(10, 5) == 100, "percent: rounded, never past 0-100");

        // Clean RAM: the honest result text and the helper's switch
        Ok(MemMath.CleanResult(18 * GB, 12 * GB + 700 * MB) == "Freed 5.3 GB. In use 18.0 GB → 12.7 GB.", "cleaned: 'Freed 5.3 GB. In use 18.0 GB → 12.7 GB.'");
        Ok(MemMath.CleanResult(18 * GB, 18 * GB - 40 * MB).StartsWith("Only 40 MB was freed.") && MemMath.CleanResult(18 * GB, 18 * GB - 40 * MB).Contains("already"), "little freed: says only 40 MB, honestly");
        Ok(MemMath.CleanResult(18 * GB, 18 * GB).StartsWith("Nothing was freed.") && MemMath.CleanResult(18 * GB, 19 * GB).StartsWith("Nothing was freed."), "nothing freed (or more in use after): says nothing was freed");
        Ok(MemMath.CleanResult(18 * GB, 18 * GB - 100 * MB).StartsWith("Freed 100 MB"), "100 MB or more counts as freed");
        Ok(MemMath.CleanCancelled.Contains("cancelled") && MemMath.CleanCancelled.Contains("Nothing was changed"), "admin prompt cancelled: says so calmly, nothing changed");
        Ok(RamCleaner.ValidHelperArgs(new[] { "--mb-clean-ram" }) && RamCleaner.IsHelper(new[] { "--mb-clean-ram" }), "the helper runs with exactly its switch");
        Ok(RamCleaner.IsHelper(new[] { "--mb-clean-ram", "x" }) && !RamCleaner.ValidHelperArgs(new[] { "--mb-clean-ram", "x" }), "the switch with anything after it: the helper does nothing (and opens no window)");
        Ok(!RamCleaner.IsHelper(new string[0]) && !RamCleaner.IsHelper(new[] { "--after-update", "--mb-clean-ram" }) && !RamCleaner.IsHelper(new[] { "--MB-CLEAN-RAM" }),
           "no switch, the switch elsewhere, or in other case: a normal start");

        // the real reading on this PC (read only)
        var real = MemNative.Processes();
        Ok(real.Count > 20 && real.Exists(p => p.Pid == System.Diagnostics.Process.GetCurrentProcess().Id && p.Private > 0), "this PC: every process with its private memory (" + real.Count + " processes)");
        Ok(MemNative.Status(out long tot, out long used) && tot > 0 && used > 0 && used < tot, "this PC: RAM in use " + MemMath.Usage(used, tot));
        using (var cur = System.Diagnostics.Process.GetCurrentProcess())
        {
            long c = real.Find(p => p.Pid == cur.Id).Created;
            Ok(MemNative.IsSame(cur.Id, c) && !MemNative.IsSame(cur.Id, c + 1) && MemNative.Alive(cur.Id, c), "a pid is only trusted with its start time (a reused pid is never closed)");
            Ok(MemNative.SameUser(cur.Id), "this process is seen as the signed-in user's");
        }
        var svc = new MemoryService(a => a());
        var snap = (MemSnapshot)typeof(MemoryService).GetMethod("Sample", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(svc, null);
        Ok(snap.Top.Count > 0 && snap.Top.Count <= 10, "this PC: a full reading gives up to 10 apps (" + string.Join(", ", snap.Top.Select(a => a.Name + " " + MemMath.Size(a.Bytes))) + ")");
        Ok(!snap.Top.Exists(a => a.Path != null && (a.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))), "this PC: nothing from the Windows folder is listed");
        Ok(!snap.Top.Exists(a => a.Pids.Contains(System.Diagnostics.Process.GetCurrentProcess().Id)), "this PC: the test itself (as Minibar) isn't listed");

        // the page: shows the made-up reading, holds rows while the mouse is in
        var rig = Make();
        var w = rig.W;
        try
        {
            w.ShowPageForTest(3);
            w.SetMemoryForTest(FakeMemory());
            Application.DoEvents();
            var ml = w.MemoryForTest;
            Ok(ml.Rows.Count == 10 && ml.Rows[0].Name.StartsWith("Brave"), "Memory page: 10 rows, Brave (14 processes) on top");
            ml.CleanNote = MemMath.CleanResult(18 * GB, 13 * GB); ml.CleanGood = true; ml.Invalidate(); Application.DoEvents();
            Ok(true, "Memory page draws with a Clean RAM result");
            ml.CleanNote = null;
            ml.HoldForTest(true);
            var fm = FakeMemory(); fm.Top.Reverse();
            ml.SetSnapshot(fm);
            Ok(ml.Rows[0].Name.StartsWith("Brave"), "Memory page: a new reading while the mouse is over it moves no row");
            ml.HoldForTest(false);
            Ok(ml.Rows[0].Name == fm.Top[0].Name, "Memory page: the mouse leaves, the new order shows");
            var timer = (Timer)typeof(MainWindow).GetField("memTimer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
            Ok(!timer.Enabled, "made-up readings: the real timer is off");
            typeof(MainWindow).GetField("testNoMemory", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(w, false);
            w.ShowPageForTest(3);
            Ok(timer.Enabled, "Memory page open: it reads every few seconds");
            w.ShowPageForTest(0);
            Ok(!timer.Enabled, "another page: no reading at all");
            w.ShowPageForTest(3); w.WindowState = FormWindowState.Minimized; Application.DoEvents();
            Ok(!timer.Enabled, "minimized: no reading at all");
            w.WindowState = FormWindowState.Normal; Application.DoEvents();
            Ok(timer.Enabled, "restored on the Memory page: reading again");
            w.ShowPageForTest(0);
        }
        catch (Exception ex) { Ok(false, "memory page tests crashed", ex.ToString()); }
        finally { w.Dispose(); SideMenu.RunningHook = null; SideMenu.RefillPathHook = null; }
    }

    // ---------------------------------------------------------------- 2.1.0: Displays page (read-only: brightness is never changed here)
    static List<DisplayInfo> FakeDisplays() => new List<DisplayInfo>
    {
        new DisplayInfo { Key = @"\\.\DISPLAY2", Name = "DELL S2721DGF", Primary = true, Connection = "DisplayPort", Width = 2560, Height = 1440, Hz = 165, Scale = 100, State = BrightState.Ok, Brightness = 62,
            RefreshRates = new List<int> { 165, 144, 120, 60 },
            Inputs = new List<InputOption> { new InputOption { Code = 0x0F, Name = "DisplayPort 1" }, new InputOption { Code = 0x11, Name = "HDMI 1" }, new InputOption { Code = 0x12, Name = "HDMI 2" } }, CurrentInput = 0x0F },
        new DisplayInfo { Key = @"\\.\DISPLAY1", Name = "Built-in display", Internal = true, Connection = "Built-in", Width = 1920, Height = 1200, Hz = 60, Scale = 150, State = BrightState.Ok, Brightness = 35,
            RefreshRates = new List<int> { 240, 60 } },
        new DisplayInfo { Key = @"\\.\DISPLAY3", Name = "LG TV SSCR2 with a really long model name that runs on", Connection = "HDMI", Width = 3840, Height = 2160, Hz = 120, Scale = 300, State = BrightState.Unavailable, Why = "DDC/CI" },
        new DisplayInfo { Key = @"\\.\DISPLAY4", Name = "Display 4", Width = 1280, Height = 1024, Hz = 75, Scale = 125, State = BrightState.Reading },
    };

    // two screens of the same model on two cables, a same-cable pair, a long name and the built-in panel
    static List<DisplayInfo> TwinDisplays()
    {
        DisplayInfo D(string key, string name, string conn, int x, int pct, bool internalPanel = false) => new DisplayInfo
        { Key = key, Name = name, Connection = conn, Internal = internalPanel, Bounds = new Rectangle(x, 0, 2560, 1440), State = BrightState.Ok, Brightness = pct };
        return new List<DisplayInfo>
        {
            D("T1", "Odyssey G50SF", "HDMI", 0, 18),
            D("T2", "Odyssey G50SF", "DisplayPort", -2560, 18),
            D("T3", "Built-in display", "Built-in", 2560, 28, true),
            D("T4", "DELL S2721DGF", "DisplayPort", 8000, 40),
            D("T5", "DELL S2721DGF", "DisplayPort", 5000, 40),
            D("T6", "LG TV SSCR2 with a really long model name that runs on", "HDMI", 11000, 55),
        };
    }

    // ---------------------------------------------------------------- 3.0.0: Blend joins as a beta
    // a tiny real exe with a chosen product name; run with an argument it just waits (to be seen in the process list)
    static string FakeExe(string path, string product)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string src = "using System.Reflection; [assembly: AssemblyProduct(\"" + product + "\")] [assembly: AssemblyVersion(\"1.0.0.0\")] " +
                     "class P { static void Main(string[] a) { if (a.Length > 0) System.Threading.Thread.Sleep(30000); } }";
        var o = new System.CodeDom.Compiler.CompilerParameters { GenerateExecutable = true, OutputAssembly = path, CompilerOptions = "/target:winexe" };
        using (var cs = new Microsoft.CSharp.CSharpCodeProvider())
        {
            var r = cs.CompileAssemblyFromSource(o, src);
            if (r.Errors.HasErrors) throw new Exception(r.Errors[0].ErrorText);
        }
        return path;
    }

    static void V300()
    {
        Console.WriteLine("Blend (beta)");
        var names = Catalog.All.Select(x => x.Name).ToList();
        var b = Catalog.All.First(x => x.Name == "Blend");
        Ok(names.IndexOf("Blend") == names.IndexOf("Fizz") - 1, "Blend sits just above Fizz", string.Join(",", names));
        Ok(b.Beta && Catalog.All.Count(x => x.Beta) == 1, "only Blend carries the BETA tag");
        Ok(b.Repos.SequenceEqual(new[] { "blend" }) && b.ExitSince == new Version(1, 0) && b.WaitForWork && b.WaitFor == "the export finishes" && !b.Openable,
            "Blend: repo blend, --exit since 1.0, an update waits for an export");
        Ok(!b.HasStartup && Catalog.All.Where(x => x != b).All(x => x.HasStartup), "only Blend has no start with Windows");
        var info = new AppInfo(b) { Startup = true, StartupNote = "x" };
        Apps.ReadStartup(info, Settings.Load(), true);
        Ok(info.Startup == null && info.StartupNote == null, "nothing is read for its startup, not even a scheduled task");
        Ok(ThemeSync.SupportsTheme("Blend") && ThemeSync.SupportsAccent("Blend"), "theme and accent apply to Blend");
        Ok(MemoryService.DrinkOf("Blend") == "Blend", "the Memory page knows Blend (closes it with --exit)");

        var rel = new Release { Repo = "blend" };
        Updater.Parse("{\"tag_name\":\"v1.0.0\",\"assets\":[{\"browser_download_url\":\"https://github.com/iiiPingo/blend/releases/download/v1.0.0/Blend-1.0.0.zip\"}]}", "Blend", rel);
        Ok(rel.AssetName == "Blend-1.0.0.zip" && rel.Ver == new Version(1, 0, 0, 0), "its GitHub release is read", rel.AssetName);

        // the card: no switch for Blend, one for the others
        var st = Settings.Load();
        var w = new MainWindow(st) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        w.Show(); Application.DoEvents();
        ((Timer)typeof(MainWindow).GetField("timer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w)).Stop();
        try
        {
            var list = (AppList)typeof(MainWindow).GetField("list", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
            var two = new List<AppInfo> { new AppInfo(b) { Exe = @"C:\x\Blend.exe", Version = "1.0" }, new AppInfo(Catalog.All.First(x => x.Name == "Pulp")) { Exe = @"C:\x\Pulp.exe", Version = "1.5", Startup = false } };
            list.SetApps(two);
            using (var bmp = new Bitmap(list.Width, list.Height)) list.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
            var ids = list.HitsForTest.Select(h => h.Item2).ToList();
            Ok(ids.Contains("Pulp#startup") && !ids.Contains("Blend#startup") && ids.Contains("Blend#start") && ids.Contains("Blend#folder"),
                "Blend's card has Start and its folder links, but no startup switch", string.Join(" ", ids));
        }
        finally { w.Dispose(); }

        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;   // the rest builds and runs tiny exes
        string root = Path.Combine(home, "blendid");
        string mine = FakeExe(Path.Combine(root, "mine", "Blend.exe"), "Blend");
        string vs = FakeExe(Path.Combine(root, "vs", "Blend.exe"), "Microsoft Visual Studio");
        string renamed = FakeExe(Path.Combine(root, "dl", "Blend (2).exe"), "Blend");
        string blender = FakeExe(Path.Combine(root, "other", "blender.exe"), "Blender");
        string old = FakeExe(Path.Combine(root, "mine", "Blend.old.exe"), "Blend"), vsOld = FakeExe(Path.Combine(root, "vs", "Blend.old.exe"), "Microsoft Visual Studio");
        string bare = Path.Combine(root, "bare", "Blend.exe"); Directory.CreateDirectory(Path.GetDirectoryName(bare)); File.WriteAllBytes(bare, new byte[] { 0x4D, 0x5A });
        Ok(Apps.IsAppExe(mine, b) && Apps.IsAppExe(renamed, b), "Blend is known by its product name, whatever the file is called");
        Ok(!Apps.IsAppExe(vs, b) && !Apps.IsAppExe(blender, b) && !Apps.IsAppExe(bare, b), "Visual Studio's Blend.exe, Blender and a nameless Blend.exe are not Blend");
        Ok(!Apps.IsAppExe(old, b) && Apps.IsAppExe(old, b, allowOld: true) && !Apps.IsAppExe(vsOld, b, allowOld: true), "a running old copy counts only if it is Blend");

        // running: only ours is seen in the process list (and so only ours could ever be stopped)
        var procs = new[] { vs, mine }.Select(p => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p, "wait") { UseShellExecute = false })).ToArray();
        try
        {
            System.Threading.Thread.Sleep(500);
            var pids = Apps.PidsNow(new AppInfo(b) { Exe = mine });
            Ok(pids.Contains(procs[1].Id) && !pids.Contains(procs[0].Id), "a running Blend is seen; a running Visual Studio Blend.exe is ignored");
        }
        finally { foreach (var p in procs) { try { p.Kill(); p.WaitForExit(3000); } catch { } p.Dispose(); } }
    }

    // ---------------------------------------------------------------- 2.5.3: closed to the tray while minimized
    static void TrayRestore()
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;   // needs real Windows window states
        Console.WriteLine("Open from the tray after closing while minimized");
        var st = Settings.Load();
        st.Window = Rectangle.Empty; st.MinimizeToTray = false; st.BrightnessTray = false;
        var w = new MainWindow(st);
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        ((Timer)typeof(MainWindow).GetField("timer", flags).GetValue(w)).Stop();
        void Settle() { for (int k = 0; k < 20; k++) { System.Threading.Thread.Sleep(15); Application.DoEvents(); } }
        void Call(string m) { typeof(MainWindow).GetMethod(m, flags).Invoke(w, null); Settle(); }
        void Sys(int cmd) { SendMessage(w.Handle, 0x0112 /* WM_SYSCOMMAND */, (IntPtr)cmd, IntPtr.Zero); Settle(); }
        const int Min = 0xF020, Max = 0xF030, Restore = 0xF120;
        bool OnScreen(Rectangle r) => Screen.AllScreens.Any(sc => sc.Bounds.IntersectsWith(r));
        string Seen() => w.WindowState + " " + w.Bounds + ", restores to " + w.RestoreBounds;
        try
        {
            w.Show(); Settle();
            var home0 = w.Bounds;

            Sys(Min); Call("HideToTray"); Call("RestoreFromTray");
            Ok(w.Visible && w.WindowState == FormWindowState.Normal && w.Bounds == home0, "minimized, closed to the tray: one Open brings it back where it was", Seen());
            Sys(Max); Sys(Restore);
            Ok(w.WindowState == FormWindowState.Normal && w.Bounds == home0, "maximize and restore after that stays on screen", Seen());

            Sys(Max); Sys(Min); Call("HideToTray"); Call("RestoreFromTray");
            Ok(w.Visible && w.WindowState == FormWindowState.Maximized && OnScreen(w.Bounds), "a maximized window comes back maximized", Seen());
            Sys(Restore);
            Ok(w.WindowState == FormWindowState.Normal && w.Bounds == home0, "and restores to its old place", Seen());

            st.MinimizeToTray = true;
            Sys(Min);
            Ok(!w.Visible, "minimize to tray hides it");
            Call("RestoreFromTray");
            Ok(w.Visible && w.WindowState == FormWindowState.Normal && w.Bounds == home0, "minimize to tray: one Open brings it back", Seen());
            st.MinimizeToTray = false;

            Sys(Min); Call("RestoreFromTray");
            Ok(w.WindowState == FormWindowState.Normal && w.Bounds == home0, "opened again while minimized in the taskbar", Seen());

            Sys(Min); Call("HideToTray"); Call("RestoreFromTray");
            w.Close(); Settle();
            Ok(OnScreen(st.Window) && Settings.Load().Window == st.Window, "the saved window position is on screen", st.Window.ToString());
        }
        catch (Exception ex) { Ok(false, "tray restore tests crashed", ex.ToString()); }
        finally { w.Dispose(); }
    }

    // ---------------------------------------------------------------- connection tags on the tray popup's cards
    static void TrayTags()
    {
        Console.WriteLine("Tray popup connection tags");
        var all = TwinDisplays();
        string Tag(string key) => DisplayMath.TrayTag(all.Find(d => d.Key == key), all);
        Ok(Tag("T1") == "HDMI" && Tag("T2") == "DisplayPort", "same model on two cables: the connection tells them apart", Tag("T1") + " / " + Tag("T2"));
        Ok(Tag("T3") == null, "the built-in display has no tag");
        Ok(Tag("T5") == "DisplayPort #1" && Tag("T4") == "DisplayPort #2", "same model on the same kind of cable: numbered left to right", Tag("T5") + " / " + Tag("T4"));
        Ok(Tag("T6") == "HDMI", "a screen with its own name is never numbered");
        all.Reverse();
        Ok(Tag("T5") == "DisplayPort #1" && Tag("T4") == "DisplayPort #2", "the numbers don't depend on the card order");
        var unknown = new List<DisplayInfo> {
            new DisplayInfo { Key = "U1", Name = "Same", Bounds = new Rectangle(0, 0, 10, 10) },
            new DisplayInfo { Key = "U2", Name = "same", Connection = "", Bounds = new Rectangle(10, 0, 10, 10) },
            new DisplayInfo { Key = "U3", Name = "Other" } };
        Ok(DisplayMath.TrayTag(unknown[0], unknown) == "#1" && DisplayMath.TrayTag(unknown[1], unknown) == "#2" && DisplayMath.TrayTag(unknown[2], unknown) == null,
            "unknown connection: twins get just a number, a single one nothing");
        var store = new DisplayStateStore();
        store.MergeScanned(TwinDisplays(), DateTime.UtcNow);
        var snap = store.Snapshot();
        Ok(DisplayMath.TrayTag(snap.Find(d => d.Key == "T4"), snap) == "DisplayPort #2", "the shared state the popup opens from keeps what the tag needs");
    }

    static void Displays()
    {
        // scale
        Ok(DisplayMath.ScalePercent(96) == 100 && DisplayMath.ScalePercent(120) == 125 && DisplayMath.ScalePercent(144) == 150 && DisplayMath.ScalePercent(168) == 175 && DisplayMath.ScalePercent(192) == 200,
            "scale: 96/120/144/168/192 dpi = 100/125/150/175/200%");
        Ok(DisplayMath.ScalePercent(0) == 100 && DisplayMath.ScalePercent(288) == 300, "scale: 0 dpi reads as 100%, 288 = 300%");
        // clamping and raw ranges
        Ok(DisplayMath.Clamp(-5) == 0 && DisplayMath.Clamp(150) == 100 && DisplayMath.Clamp(42) == 42, "brightness clamped to 0-100");
        Ok(DisplayMath.ToRaw(50, 0, 100) == 50 && DisplayMath.ToRaw(100, 0, 255) == 255 && DisplayMath.ToRaw(50, 0, 255) == 128 && DisplayMath.ToRaw(-20, 0, 100) == 0 && DisplayMath.ToRaw(300, 10, 50) == 50,
            "percent -> monitor range (0-100, 0-255, 10-50), out of range clamped");
        Ok(DisplayMath.ToPercent(128, 0, 255) == 50 && DisplayMath.ToPercent(5, 10, 50) == 0 && DisplayMath.ToPercent(70, 10, 50) == 100 && DisplayMath.ToPercent(30, 10, 50) == 50,
            "monitor range -> percent, readings outside the range clamped");
        Ok(DisplayMath.ToRaw(40, 5, 5) == 5 && DisplayMath.ToPercent(7, 9, 3) == 0, "a broken range (max <= min) never divides by zero");
        bool round = true; for (int p = 0; p <= 100; p++) if (DisplayMath.ToPercent(DisplayMath.ToRaw(p, 0, 100), 0, 100) != p) round = false;
        Ok(round, "0-100 range: every percent round-trips");
        // refresh rate
        Ok(DisplayMath.Hz(165, 0, 0) == 165 && DisplayMath.Hz(1, 143981, 1000) == 144 && DisplayMath.Hz(0, 0, 0) == 0 && DisplayMath.Hz(0, 60, 0) == 0, "Hz: dmDisplayFrequency, else the path's exact rate rounded");
        // names and kinds
        Ok(DisplayMath.NameFor("DELL S2721DGF", false, 1) == "DELL S2721DGF" && DisplayMath.NameFor("", true, 1) == "Built-in display" && DisplayMath.NameFor("Generic PnP Monitor", false, 2) == "Display 2" && DisplayMath.NameFor(null, false, 3) == "Display 3",
            "names: the monitor's own, never 'Generic PnP Monitor'");
        Ok(DisplayMath.IsInternal(11) && DisplayMath.IsInternal(6) && DisplayMath.IsInternal(unchecked((int)0x80000000)) && !DisplayMath.IsInternal(5) && !DisplayMath.IsInternal(10),
            "eDP / LVDS / internal = built-in; HDMI / DisplayPort = external");
        Ok(DisplayMath.Connection(5) == "HDMI" && DisplayMath.Connection(10) == "DisplayPort" && DisplayMath.Connection(11) == "Built-in" && DisplayMath.Connection(-1) == null, "connection names");
        Ok(DisplayMath.Resolution(new DisplayInfo { Width = 2560, Height = 1440 }) == "2560 \u00D7 1440" && DisplayMath.Rate(new DisplayInfo { Hz = 180 }) == "180 Hz" && DisplayMath.ScaleText(new DisplayInfo { Scale = 150 }) == "150%",
            "card text: '2560 × 1440', '180 Hz', '150%'");
        // order: primary first, then left to right
        var ord = DisplayMath.Order(new[] {
            new DisplayInfo { Key = "a", Bounds = new Rectangle(-1920, 0, 1920, 1080) },
            new DisplayInfo { Key = "b", Bounds = new Rectangle(2560, 0, 1920, 1080) },
            new DisplayInfo { Key = "p", Primary = true, Bounds = new Rectangle(0, 0, 2560, 1440) } });
        Ok(string.Join("", ord.Select(d => d.Key)) == "pab", "order: Primary first, then left to right", string.Join("", ord.Select(d => d.Key)));
        // WMI instance <-> display path
        Ok(Brightness.Matches(@"DISPLAY\BOE0A1B\4&2a7f1c0&0&UID8388688_0", @"\\?\DISPLAY#BOE0A1B#4&2a7f1c0&0&UID8388688#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}")
            && !Brightness.Matches(@"DISPLAY\AUO1234\4&1&0&UID1_0", @"\\?\DISPLAY#BOE0A1B#4&2a7f1c0&0&UID8388688#{x}") && !Brightness.Matches(null, "x") && !Brightness.Matches("x", "nohash"),
            "WMI brightness instance matched to its display");

        // slider rate limit: first value at once, then one per 70 ms, the last value always lands
        var co = new Coalescer();
        var sent = new List<int>();
        void Send(int? v) { if (v != null) sent.Add(v.Value); }
        Send(co.Push(10, 0));
        for (int t = 5; t <= 60; t += 5) Send(co.Push(10 + t, t));          // a fast drag inside one interval
        Ok(sent.SequenceEqual(new[] { 10 }) && co.HasPending, "drag: the first value goes at once, the rest wait", string.Join(",", sent));
        Send(co.Tick(65));
        Ok(sent.Count == 1, "nothing more before 70 ms");
        Send(co.Tick(70));
        Ok(sent.SequenceEqual(new[] { 10, 70 }) && !co.HasPending, "at 70 ms the newest value (70) goes, older ones are skipped", string.Join(",", sent));
        Send(co.Push(80, 90));
        Send(co.Flush(95));
        Ok(sent.Last() == 80 && !co.HasPending, "mouse-up: the final value goes at once, even inside the interval", string.Join(",", sent));
        Send(co.Push(80, 300)); Send(co.Flush(301));
        Ok(sent.Count == 3, "the same value twice isn't sent again");
        Send(co.Push(140, 400));
        Ok(sent.Last() == 100, "values are clamped before they go", string.Join(",", sent));
        co.Reset(); Send(co.Push(100, 401));
        Ok(sent.Last() == 100 && sent.Count == 5, "after a fresh reading the same value may go again");
        Send(co.Flush(500));
        Ok(sent.Count == 5 && co.Flush(600) == null, "flush with nothing waiting sends nothing");

        // the list: drag sends through Changed, rate-limited, final on release
        using (var dl = new DisplayList(1f) { Size = new Size(640, 600) })
        {
            var got = new List<int>();
            dl.Changed += (d, v) => got.Add(v);
            var list = FakeDisplays();
            dl.SetDisplays(list);
            var d0 = dl.Displays[0];
            dl.DragForTest(d0, 63, false); dl.DragForTest(d0, 64, false); dl.DragForTest(d0, 65, false); dl.DragForTest(d0, 71, true);
            Ok(got.First() == 63 && got.Last() == 71 && got.Count <= 3 && d0.Brightness == 71, "slider: first and final values sent, middle ones coalesced", string.Join(",", got));
            dl.SetBrightness(d0.Key, 20, null);
            Ok(d0.Brightness == 20 && d0.State == BrightState.Ok, "a fresh reading shows on the slider");
            dl.SetBrightness(d0.Key, -1, "DDC/CI");
            Ok(d0.State == BrightState.Unavailable && d0.Why == "DDC/CI", "no answer: 'Brightness unavailable (DDC/CI)'");
            dl.SetBrightness("\\\\.\\NOPE", 50, null);
            Ok(true, "a reading for an unplugged display is ignored");
            var again = FakeDisplays(); again[1].Brightness = -1; again[1].State = BrightState.Reading;
            dl.SetDisplays(again);
            Ok(dl.Displays[1].Brightness == 35, "refresh keeps the last value on screen until the new reading arrives");
            using (var bmp = new Bitmap(640, 600)) dl.DrawToBitmap(bmp, new Rectangle(0, 0, 640, 600));
            Ok(true, "draws every state without throwing");
        }

        // this PC's real screens, read only (Windows only)
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            List<DisplayNative.Found> real = null; Exception err = null;
            try { real = DisplayNative.Scan(); } catch (Exception ex) { err = ex; }
            Ok(err == null && real != null && real.Count >= 1, "this PC: at least one display found", err?.Message ?? "");
            if (real != null && real.Count > 0)
            {
                Ok(real[0].Info.Primary || !real.Any(f => f.Info.Primary), "this PC: Primary is first");
                Ok(real.All(f => f.Info.Width > 0 && f.Info.Height > 0 && f.Info.Scale >= 100 && f.Info.Hz > 0), "this PC: resolution, scale and Hz read for every display");
                Ok(real.All(f => f.Info.Name.Length > 0 && f.Info.Name != "Generic PnP Monitor"), "this PC: real names");
                foreach (var f in real)
                {
                    int m; var sw = System.Diagnostics.Stopwatch.StartNew();
                    int pct = f.Info.Internal ? Brightness.WmiRead(f.DevicePath, out _) : Brightness.DdcRead(f.HMonitor, out m);
                    Console.WriteLine("        " + f.Info.Key + "  " + f.Info.Name + "  " + DisplayMath.Resolution(f.Info) + "  " + f.Info.Scale + "%  " + f.Info.Hz + " Hz  "
                        + (f.Info.Internal ? "built-in" : "external") + (f.Info.Connection != null ? " " + f.Info.Connection : "") + (f.Info.Primary ? "  primary" : "")
                        + "  brightness " + (pct < 0 ? "unavailable" : pct + "%") + " (" + sw.ElapsedMilliseconds + " ms)");
                }
            }
        }
    }

    // ---------------------------------------------------------------- plain logic
    static void Logic()
    {
        Ok(Settings.Dir.StartsWith(home), "settings are in the temp folder (" + Settings.Dir + ")");

        // Juice's file
        var d = SideMenu.ParseJuice("# Juice\r\nupdated=2026-11-27 14:03:05\r\ndevice=headset|82|0|Headset\r\ndevice=mouse|46|1|Mouse\r\ndevice=controller|14|0|Pad | two\r\n");
        Ok(d.Count == 3 && d[0].Name == "Headset" && d[0].Percent == 82 && !d[0].Charging && d[0].Type == "headset", "Juice: device lines read");
        Ok(d[1].Charging && d[2].Name == "Pad | two" && d[2].Low && !d[1].Low, "Juice: charging, '|' in a name, 14% is low");
        Ok(SideMenu.ParseJuice("device=mouse|20|0|M").Single().Low && !SideMenu.ParseJuice("device=mouse|21|0|M").Single().Low, "red at 20% or lower");
        Ok(SideMenu.ParseJuice("device=mouse|-1|0|Unknown\ndevice=mouse|x|0|Bad\ndevice=mouse|50|0|\ndevice=mouse|50\ndevice=\n=\nnot a line\n").Count == 0, "Juice: unknown level, bad numbers, empty names and short lines are skipped");
        Ok(SideMenu.ParseJuice(null).Count == 0 && SideMenu.ParseJuice("").Count == 0 && SideMenu.ParseJuice("\0\0\u00ff\u00fe garbage").Count == 0, "Juice: empty or garbage text = no devices");
        Ok(SideMenu.ParseJuice("device=mouse|250|0|M").Single().Percent == 100, "Juice: percent capped at 100");
        Ok(SideMenu.ParseJuice("\uFEFFdevice=mouse|5|0|M").Count == 1, "Juice: a BOM doesn't hide the first line");

        // which devices fit
        var four = new List<Device> {
            new Device { Name = "Headset", Percent = 82 }, new Device { Name = "Mouse", Percent = 46 },
            new Device { Name = "Controller", Percent = 14 }, new Device { Name = "Keyboard", Percent = 60 } };
        var two = SideMenu.Pick(four, 2);
        Ok(two.Select(x => x.Name).SequenceEqual(new[] { "Mouse", "Controller" }), "room for 2: the two lowest, in Juice's order", string.Join(",", two.Select(x => x.Name)));
        Ok(SideMenu.Pick(four, 1).Single().Name == "Controller", "room for 1: the lowest");
        Ok(SideMenu.Pick(four, 0).Count == 0 && SideMenu.Pick(four, 9).Count == 4 && SideMenu.Pick(null, 3).Count == 0, "room for none / all");

        // Refill's file
        var r = SideMenu.ParseRefill("exe=C:\\Apps\\Refill (2).exe\r\nsorted_today=12\r\nlast_file=logo.png\r\nlast_folder=Logos\r\npaused_until=\r\n");
        Ok(r != null && r.Exe == "C:\\Apps\\Refill (2).exe" && r.SortedToday == 12 && r.LastFile == "logo.png" && r.LastFolder == "Logos" && r.Paused == "", "Refill: keys read");
        var now = new DateTime(2026, 11, 27, 15, 0, 0, DateTimeKind.Utc);
        Ok(SideMenu.RefillBadge(r, now) == "12 today" && SideMenu.RefillLine(r, now) == "logo.png to Logos" && !SideMenu.IsPaused(r, now), "Refill: '12 today', 'logo.png to Logos'");
        Ok(SideMenu.ParseRefill("sorted_today=3\nlast_file=a") == null && SideMenu.ParseRefill(null) == null && SideMenu.ParseRefill("\0garbage\0") == null, "Refill: no exe line = hidden");
        var bad = SideMenu.ParseRefill("exe=C:\\R.exe\nsorted_today=lots\nunknown=1");
        Ok(bad != null && bad.SortedToday == 0 && SideMenu.RefillLine(bad, now) == "Nothing sorted yet", "Refill: odd numbers read as 0, no last file");
        r.Paused = "2026-11-27T15:42:00Z";
        Ok(SideMenu.IsPaused(r, now) && SideMenu.RefillBadge(r, now) == "Paused" && SideMenu.RefillLine(r, now) == "Resumes in 42 min", "Refill: paused, 'Resumes in 42 min'", SideMenu.RefillLine(r, now));
        r.Paused = "2026-11-27T16:30:00Z";
        Ok(SideMenu.RefillLine(r, now) == "Resumes in 1 h 30 min", "Refill: longer pauses in hours", SideMenu.RefillLine(r, now));
        r.Paused = "2026-11-27T14:00:00Z";
        Ok(!SideMenu.IsPaused(r, now) && SideMenu.RefillBadge(r, now) == "12 today", "Refill: an ended pause reads as running");
        r.Paused = "resume";
        Ok(SideMenu.IsPaused(r, now) && SideMenu.RefillLine(r, now) == "Until you resume", "Refill: paused until resumed");
        r.Paused = "off";
        Ok(SideMenu.IsPaused(r, now) && SideMenu.RefillBadge(r, now) == "Off" && SideMenu.RefillLine(r, now) == "Sorting is off", "Refill: switched off");
        r.Paused = "nonsense";
        Ok(!SideMenu.IsPaused(r, now), "Refill: an unreadable pause time doesn't pause");

        // update card words
        Ok(SideMenu.UpdateTitle(2, false, false, true) == "2 updates ready" && SideMenu.UpdateTitle(1, false, false, true) == "1 update ready", "card: 'N updates ready'");
        Ok(SideMenu.UpdateTitle(0, false, false, true) == "All up to date" && SideMenu.UpdateTitle(0, false, false, false) == "Not checked yet", "card: 'All up to date' only after a check");
        Ok(SideMenu.UpdateTitle(2, false, true, true) == "Updating…" && SideMenu.UpdateTitle(0, true, false, true) == "Checking…", "card: updating / checking");
        Ok(SideMenu.Ago(TimeSpan.FromMinutes(5)) == "5 min ago" && SideMenu.Ago(TimeSpan.FromSeconds(10)) == "just now" && SideMenu.Ago(TimeSpan.FromHours(3)) == "3 h ago", "card: 'Checked 5 min ago'");

        // reading files never throws
        string dir = Path.Combine(home, "files"); Directory.CreateDirectory(dir);
        string f = Path.Combine(dir, "status.txt");
        Ok(SideMenu.ReadSmall(f) == null && SideMenu.ReadSmall(null) == null && SideMenu.ReadSmall("") == null && SideMenu.ReadSmall("C:\\no\\such\\dir\\status.txt") == null, "missing file = null");
        File.WriteAllText(f, "device=mouse|5|0|M");
        using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Ok(SideMenu.ReadSmall(f) == null, "a file locked while it's written = null, no exception");
        File.WriteAllBytes(f, new byte[200 * 1024]);
        Ok(SideMenu.ReadSmall(f) == null, "a huge file isn't read");
        Ok(SideMenu.ReadSmall(dir) == null, "a folder named like the file = null");
        File.WriteAllBytes(f, new byte[] { 0xFF, 0xFE, 0x00, 0xD8, 0x80 });
        Ok(SideMenu.ParseJuice(SideMenu.ReadSmall(f)).Count == 0 && SideMenu.ParseRefill(SideMenu.ReadSmall(f)) == null, "binary junk = nothing shown");

        // layout: nothing overlaps at any height or DPI, the update card always shows, Devices gives way first
        bool allOk = true; string why = "";
        foreach (float sc in new[] { 1f, 1.25f, 1.5f, 2f })
            for (int h = 600; h <= 1100; h += 7)
                for (int n = 0; n <= 6; n++)
                    foreach (bool rf in new[] { false, true })
                        foreach (bool btn in new[] { false, true })
                        {
                            int H = (int)(h * sc);
                            var L = SideMenu.Arrange(H, sc, n, rf, btn);
                            string e = Overlaps(L, H, sc);
                            if (L.DevicesShown > Math.Min(n, SideMenu.MaxDevices)) e = "too many devices";
                            if (e != null) { allOk = false; why = "s=" + sc + " h=" + h + " n=" + n + " refill=" + rf + " btn=" + btn + ": " + e; }
                        }
        Ok(allOk, "no block overlaps another, the nav or the version at any height from the smallest window up (DPI 100-200%)", why);
        var small = SideMenu.Arrange(600, 1, 4, true, true);   // 600 = the smallest window
        Ok(small.RefillTop >= 0 && small.DevicesShown >= 1 && small.DevicesShown < 4, "smallest window, everything on: Refill stays, Devices shrinks (" + small.DevicesShown + " shown)");
        var tall = SideMenu.Arrange(900, 1, 6, true, true);
        Ok(tall.DevicesShown == 4, "tall window: up to 4 devices");
        var mid = SideMenu.Arrange(680, 1, 4, true, true);
        Ok(mid.DevicesShown >= 1, "default window size: " + mid.DevicesShown + " devices beside Refill and the update card");
        var noRefill = SideMenu.Arrange(600, 1, 4, false, true);
        Ok(noRefill.RefillTop < 0 && noRefill.DevicesShown > small.DevicesShown, "without Refill the devices get its room");
        var none = SideMenu.Arrange(660, 1, 0, false, false);
        Ok(none.DevicesTop < 0 && none.RefillTop < 0 && none.DividerY < 0, "nothing to show: only the card");
    }

    static string Overlaps(SideLayout L, int H, float s)
    {
        int S(float v) => (int)Math.Round(v * s);
        int devBottom = L.DevicesTop < 0 ? -1 : L.DevicesTop + S(SideMenu.DevicesHeight(L.DevicesShown));
        int refBottom = L.RefillTop < 0 ? -1 : L.RefillTop + S(SideMenu.RefillH);
        if (L.DevicesTop >= 0 && L.DevicesTop < S(SideMenu.NavItemsBottom)) return "devices under the nav items";
        if (L.RefillTop >= 0 && L.RefillTop < S(SideMenu.NavItemsBottom)) return "refill under the nav items";
        if (L.DevicesTop >= 0 && L.RefillTop >= 0 && devBottom > L.RefillTop) return "devices run into refill";
        if (devBottom > L.CardTop || refBottom > L.CardTop) return "a block runs into the update card";
        if (L.CardTop < S(SideMenu.NavItemsBottom)) return "card under the nav items";
        if (L.CardTop + L.CardHeight > L.VersionY) return "card covers the version";
        if (L.VersionY + S(20) > H) return "version below the window";
        if (L.DevicesTop >= 0 && L.DevicesShown == 0) return "empty devices block";
        return null;
    }

    // ---------------------------------------------------------------- the real window (offscreen, temp files)
    class Rig
    {
        public MainWindow W;
        public AppInfo Juice;
        public string JuiceStatus, RefillStatus, RefillExe;
        public bool RefillOn = true;
    }

    static Rig Make()
    {
        var rig = new Rig();
        var st = Settings.Load();
        var w = new MainWindow(st) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) };
        w.Show(); Application.DoEvents();
        // keep the live timer from rescanning the real PC under the test
        ((Timer)typeof(MainWindow).GetField("timer", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w)).Stop();
        rig.W = w;

        // Juice: a fake folder with juice.log (so Minibar looks for status.txt there), running
        string jd = Path.Combine(home, "Juice"); Directory.CreateDirectory(jd);
        File.WriteAllText(Path.Combine(jd, "juice.log"), "");
        File.WriteAllBytes(Path.Combine(jd, "Juice.exe"), new byte[] { 0x4D, 0x5A });
        rig.Juice = w.AppsForTest.First(a => a.Def.Name == "Juice");
        rig.Juice.Exe = Path.Combine(jd, "Juice.exe"); rig.Juice.Running = true;
        rig.JuiceStatus = Path.Combine(jd, "status.txt");

        // Refill: a fake exe and status file
        string rd = Path.Combine(home, "Refill"); Directory.CreateDirectory(rd);
        rig.RefillExe = Path.Combine(rd, "Refill.exe"); File.WriteAllBytes(rig.RefillExe, new byte[] { 0x4D, 0x5A });
        rig.RefillStatus = Path.Combine(rd, "status.txt");
        SideMenu.RefillPathHook = rig.RefillStatus;
        SideMenu.RunningHook = () => rig.RefillOn;

        // made-up app states for the update card (every other app: as found on this PC, no release known)
        foreach (var a in w.AppsForTest) { a.Rel = null; a.Queued = false; }
        w.SelfForTest.Rel = new Release { Repo = "minibar", Tag = "v1.9.0", Published = "2026-11-27" };
        return rig;
    }

    static void Updates(Rig rig, int ready)
    {
        int k = 0;
        foreach (var a in rig.W.AppsForTest)
        {
            if (a.Def.Name == "Juice") continue;
            if (a.Exe == null) { a.Exe = Path.Combine(home, a.Def.Name + ".exe"); }
            a.Version = "1.3";
            a.Rel = k++ < ready ? new Release { Repo = a.Def.Name.ToLowerInvariant(), Tag = "v1.4.0", AssetUrl = "https://x/" + a.Def.Name + ".zip", AssetName = a.Def.Name + "-1.4.0.zip", Published = "2026-11-27" }
                                : new Release { Repo = a.Def.Name.ToLowerInvariant(), Tag = "v1.3", Published = "2026-11-01" };
        }
    }

    static void Checked(Rig rig, TimeSpan ago)
    {
        var st = (Settings)typeof(MainWindow).GetField("st", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(rig.W);
        st.LastCheck = ago == TimeSpan.MaxValue ? DateTime.MinValue : DateTime.UtcNow - ago;
    }

    static void Refresh(Rig rig) { rig.Juice.Running = rig.Juice.Exe != null && rig.Juice.Running; rig.W.RefreshSideForTest(); }

    const string ThreeDevices = "updated=x\r\ndevice=headset|82|0|Headset\r\ndevice=mouse|46|0|Mouse\r\ndevice=controller|14|0|Controller\r\n";
    const string FourDevices = ThreeDevices + "device=keyboard|67|1|Keyboard\r\n";
    static string RefillText(string exe, string paused = "", int today = 12) =>
        "exe=" + exe + "\r\nsorted_today=" + today + "\r\nlast_file=logo.png\r\nlast_folder=Logos\r\npaused_until=" + paused + "\r\n";

    static void Window()
    {
        var rig = Make();
        var w = rig.W;
        int navW = (int)Math.Round(MainWindow.ExpandedNavPx * Scale(w));
        long crashBefore = File.Exists(Log.Path) ? new FileInfo(Log.Path).Length : 0;
        try
        {
            File.WriteAllText(rig.JuiceStatus, ThreeDevices);
            File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe));
            Updates(rig, 2); Checked(rig, TimeSpan.FromMinutes(5));
            Refresh(rig);
            Ok(w.SideForTest.DevicesTop >= 0 && w.ShownDevicesForTest.Count >= 1, "Devices block shows Juice's devices (" + w.ShownDevicesForTest.Count + ")");
            Ok(w.SideForTest.RefillTop >= 0, "Refill block shows");
            var btns = w.SideButtonsForTest.ToList();   // Undo, Pause, Update all
            Ok(btns.All(b => b.Visible), "Undo, Pause and Update all are shown");
            Ok(btns[1].Text == "Pause" && btns[0].Enabled, "Refill running: Pause, Undo enabled");

            // nothing overlaps in the real window, from the smallest size up
            string problem = null;
            int minH = w.MinimumSize.Height - (w.Height - w.ClientSize.Height);
            for (int h = minH; h <= minH + 700; h += 20)
            {
                w.ClientSize = new Size(w.ClientSize.Width, h); Application.DoEvents();
                if (w.ClientSize.Height != h) { problem = "couldn't size the window to " + h; break; }
                foreach (var txt in new[] { ThreeDevices, FourDevices, "" })
                {
                    File.WriteAllText(rig.JuiceStatus, txt);
                    Refresh(rig);
                    var e = Overlaps(w.SideForTest, h, Scale(w));
                    var vis = btns.Where(b => b.Visible).ToList();
                    for (int i = 0; i < vis.Count; i++)
                    {
                        if (vis[i].Right > navW || vis[i].Left < 0 || vis[i].Bottom > w.SideForTest.VersionY) e = vis[i].Text + " outside the side menu";
                        for (int j = i + 1; j < vis.Count; j++) if (vis[i].Bounds.IntersectsWith(vis[j].Bounds)) e = vis[i].Text + " covers " + vis[j].Text;
                    }
                    if (btns[0].Visible && w.SideForTest.RefillTop >= 0 && btns[0].Top < w.SideForTest.RefillTop) e = "Undo above its block";
                    if (btns[2].Visible && !new Rectangle(0, w.SideForTest.CardTop, navW, w.SideForTest.CardHeight).Contains(btns[2].Bounds)) e = "Update all outside the card";
                    if (e != null) problem = "client height " + h + ": " + e;
                }
            }
            Ok(problem == null, "real window: buttons and blocks never overlap at any height", problem ?? "");
            w.ClientSize = new Size(w.ClientSize.Width, minH); Application.DoEvents();
            File.WriteAllText(rig.JuiceStatus, FourDevices);
            Refresh(rig);
            Ok(w.SideForTest.RefillTop >= 0 && w.ShownDevicesForTest.Count >= 1 && w.ShownDevicesForTest.Count < 4 && w.ShownDevicesForTest.Any(d => d.Name == "Controller"),
                "smallest window: Refill kept, Devices shrinks and keeps the lowest battery (" + string.Join(", ", w.ShownDevicesForTest.Select(d => d.Name)) + ")");

            w.ClientSize = new Size(w.ClientSize.Width, 900); Application.DoEvents();
            // live: a new reading shows on the next refresh
            File.WriteAllText(rig.JuiceStatus, "device=mouse|9|0|Mouse\r\n");
            Refresh(rig);
            Ok(w.ShownDevicesForTest.Count == 1 && w.ShownDevicesForTest[0].Percent == 9, "a new Juice reading shows on the next refresh");

            // hidden when Juice isn't running or has no devices
            rig.Juice.Running = false; w.RefreshSideForTest();
            Ok(w.SideForTest.DevicesTop < 0, "Juice not running: Devices hidden");
            rig.Juice.Running = true;
            File.WriteAllText(rig.JuiceStatus, "updated=x\r\n"); Refresh(rig);
            Ok(w.SideForTest.DevicesTop < 0, "Juice with no devices: Devices hidden");
            File.Delete(rig.JuiceStatus); Refresh(rig);
            Ok(w.SideForTest.DevicesTop < 0, "no status.txt (older Juice): Devices hidden");

            // Refill hidden when the file or exe is missing or it isn't running
            rig.RefillOn = false; Refresh(rig);
            Ok(w.SideForTest.RefillTop < 0 && !btns[0].Visible && !btns[1].Visible, "Refill not running: block and buttons hidden");
            rig.RefillOn = true;
            File.WriteAllText(rig.RefillStatus, RefillText(Path.Combine(home, "gone", "Refill.exe"))); Refresh(rig);
            Ok(w.SideForTest.RefillTop < 0, "Refill's exe missing: hidden");
            File.Delete(rig.RefillStatus); Refresh(rig);
            Ok(w.SideForTest.RefillTop < 0, "Refill's status.txt missing: hidden");
            File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe, DateTime.UtcNow.AddMinutes(42).ToString("yyyy-MM-ddTHH:mm:ssZ"))); Refresh(rig);
            Ok(w.SideForTest.RefillTop >= 0 && btns[1].Text == "Resume", "paused: the button says Resume");
            File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe, "off")); Refresh(rig);
            Ok(btns[1].Text == "Turn on", "switched off: the button says Turn on");
            File.WriteAllText(rig.RefillStatus, "exe=" + rig.RefillExe + "\r\nsorted_today=0\r\nlast_file=\r\n"); Refresh(rig);
            Ok(!btns[0].Enabled && btns[1].Text == "Pause", "nothing sorted yet: Undo is greyed out");

            // broken files never crash anything
            File.WriteAllBytes(rig.JuiceStatus, new byte[] { 0, 1, 2, 0xFF, 0xFE, (byte)'=', (byte)'|' });
            File.WriteAllBytes(rig.RefillStatus, new byte[300 * 1024]);
            Refresh(rig);
            Ok(w.SideForTest.DevicesTop < 0 && w.SideForTest.RefillTop < 0, "garbage status files: both blocks hidden");
            Directory.CreateDirectory(rig.JuiceStatus + ".d");
            File.Delete(rig.JuiceStatus); Directory.Move(rig.JuiceStatus + ".d", rig.JuiceStatus);
            Refresh(rig);
            Ok(w.SideForTest.DevicesTop < 0, "a folder where status.txt should be: hidden");
            Directory.Delete(rig.JuiceStatus);

            // update card and badge
            File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe));
            Updates(rig, 2); Refresh(rig);
            Ok(btns[2].Visible && w.SideForTest.CardButton, "2 updates ready: Update all shows");
            Ok(Badge(w), "Updates tab has a badge");
            // Tonic 168px -> 52px collapsible sidebar hides side blocks and buttons while collapsed, restores when expanded
            w.ToggleSidebarForTest();
            Ok(w.IsSidebarCollapsedForTest && btns.All(b => !b.Visible), "collapsed sidebar (52px): side blocks and buttons hidden");
            w.ToggleSidebarForTest();
            Ok(!w.IsSidebarCollapsedForTest && btns[2].Visible, "expanded sidebar (168px): side blocks and buttons restored");
            Updates(rig, 0); Refresh(rig);
            Ok(!btns[2].Visible && !w.SideForTest.CardButton, "all up to date: no button");
            Ok(!Badge(w), "no badge at zero");
            Checked(rig, TimeSpan.MaxValue); Refresh(rig);
            Ok(!btns[2].Visible, "never checked: no button");

            long crashAfter = File.Exists(Log.Path) ? new FileInfo(Log.Path).Length : 0;
            Ok(crashAfter == crashBefore, "nothing went to crash.log", crashAfter > crashBefore ? File.ReadAllText(Log.Path) : "");
        }
        catch (Exception ex) { Ok(false, "window tests crashed", ex.ToString()); }
        finally { w.Dispose(); SideMenu.RunningHook = null; SideMenu.RefillPathHook = null; }
    }

    // ---------------------------------------------------------------- 2.2.0: Dark / OLED / Light
    static double Lum(Color c)
    {
        double L(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }
    static double Contrast(Color a, Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
    static bool Near(Color a, Color b, int tol = 3) => Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;

    static void Themes()
    {
        Console.WriteLine("Themes");
        Ok(Theme.ParseMode("oled") == ThemeMode.Oled && Theme.ParseMode(" Light ") == ThemeMode.Light && Theme.ParseMode("dark") == ThemeMode.Dark
           && Theme.ParseMode("") == ThemeMode.Dark && Theme.ParseMode("purple") == ThemeMode.Dark && Theme.ParseMode(null) == ThemeMode.Dark, "theme= parsing, anything unknown is dark");
        Ok(Theme.ModeName(ThemeMode.Dark) == "dark" && Theme.ModeName(ThemeMode.Oled) == "oled" && Theme.ModeName(ThemeMode.Light) == "light", "theme names");

        // settings.ini round trip
        string keep = File.ReadAllText(Settings.FilePath);
        try
        {
            File.WriteAllText(Settings.FilePath, "checkupdates=0\r\nstartmenu=0\r\n");
            Ok(Settings.Load().Theme == "dark", "no theme= line: dark (the default)");
            var s1 = Settings.Load(); s1.Theme = "oled"; s1.Save();
            Ok(File.ReadAllText(Settings.FilePath).Contains("theme=oled") && Settings.Load().Theme == "oled", "theme=oled saved and read back");
            File.WriteAllText(Settings.FilePath, "theme=LIGHT\r\n");
            Ok(Settings.Load().Theme == "light", "theme=LIGHT reads as light");
            File.WriteAllText(Settings.FilePath, "theme=neon\r\n");
            Ok(Settings.Load().Theme == "dark", "a typo in theme= falls back to dark");
            var a = new Settings(); var b = new Settings { Theme = "light" }; a.CopyFrom(b);
            Ok(a.Theme == "light", "restore takes the theme over");
        }
        finally { File.WriteAllText(Settings.FilePath, keep); }

        // Dark is the old look, value for value
        var d = Palette.Dark;
        Ok(d.Bg.ToArgb() == Color.FromArgb(32, 32, 32).ToArgb() && d.Nav.ToArgb() == Color.FromArgb(27, 27, 27).ToArgb() && d.Card.ToArgb() == Color.FromArgb(45, 45, 45).ToArgb()
           && d.Text.ToArgb() == Color.FromArgb(242, 242, 242).ToArgb() && d.Sub.ToArgb() == Color.FromArgb(170, 170, 170).ToArgb() && d.Tile.ToArgb() == Color.FromArgb(43, 43, 43).ToArgb()
           && d.Hairline.IsEmpty, "Dark keeps the original colours (no new borders)");
        var o = Palette.Oled;
        Ok(o.Bg.ToArgb() == Color.Black.ToArgb() && o.Nav.ToArgb() == Color.Black.ToArgb(), "OLED: pure black canvas and side menu");
        bool raised = new[] { o.Card, o.CardSoft, o.Tile, o.Field, o.Btn, o.Pill, o.SideCard }.All(c => c.R >= 0x0D && c.R <= 0x13 && c.B <= 0x16);
        Ok(raised && o.Hairline.ToArgb() == Color.FromArgb(0x1F, 0x1F, 0x24).ToArgb() && o.TileEdge.ToArgb() == o.Hairline.ToArgb(), "OLED: #0D0D10-#131316 surfaces, #1F1F24 hairlines");
        Ok(o.Text.ToArgb() == d.Text.ToArgb() && o.Sub.ToArgb() == d.Sub.ToArgb(), "OLED: text colours unchanged");
        var l = Palette.Light;
        Ok(l.Bg.ToArgb() == Color.FromArgb(0xEA, 0xE5, 0xDC).ToArgb() && l.Nav.ToArgb() == Color.FromArgb(0xE2, 0xDC, 0xD1).ToArgb() && l.Tile.ToArgb() == Color.FromArgb(0xF4, 0xF0, 0xE8).ToArgb() && l.Field.ToArgb() == Color.FromArgb(0xF4, 0xF0, 0xE8).ToArgb()
           && l.Border.ToArgb() == Color.FromArgb(0xD6, 0xCF, 0xC3).ToArgb() && l.TopHighlight.ToArgb() == Color.FromArgb(0xFC, 0xF9, 0xF4).ToArgb()
           && l.Text.ToArgb() == Color.FromArgb(0x1E, 0x1B, 0x18).ToArgb() && l.Sub.ToArgb() == Color.FromArgb(0x6B, 0x63, 0x59).ToArgb(),
           "Light: warm stone #EAE5DC canvas, #E2DCD1 nav, #F4F0E8 cards, #D6CFC3 borders, #FCF9F4 top highlight, #1E1B18 / #6B6359 text");
        foreach (var p in new[] { d, o, l })
        {
            string n = p.Mode.ToString();
            Ok(Contrast(p.Text, p.Bg) >= 7 && Contrast(p.Text, p.Tile) >= 7, n + ": main text contrast >= 7:1");
            Ok(Contrast(p.Sub, p.Tile) >= 4.5 && Contrast(p.Sub, p.Bg) >= 4.5, n + ": secondary text >= 4.5:1");
            Ok(Contrast(p.Dim, p.Tile) >= 3.0, n + ": hint text >= 3:1", Contrast(p.Dim, p.Tile).ToString("0.0"));
            Ok(Contrast(p.Red, p.Tile) >= 3.5, n + ": red error text readable", Contrast(p.Red, p.Tile).ToString("0.0"));
        }
        // accent as text on Light: darkened enough for every family colour
        var acc = Theme.Accent;
        Theme.SetMode(ThemeMode.Light);
        string weak = "";
        foreach (var c in Theme.Presets) { Theme.SetAccent(c); double k = Contrast(Theme.AccentText, l.Tile); if (k < 3) weak += Theme.Hex(c) + "=" + k.ToString("0.0") + " "; }
        Ok(weak.Length == 0, "Light: accent text >= 3:1 on raised card for every preset", weak);
        Theme.SetMode(ThemeMode.Dark); Theme.SetAccent(Theme.DefaultAccent);
        Ok(Theme.AccentText.ToArgb() == Theme.Accent.ToArgb(), "Dark: accent text is the accent itself");
        Theme.SetAccent(acc);

        // the real window switches live
        var rig = Make();
        var w = rig.W;
        long crashBefore = File.Exists(Log.Path) ? new FileInfo(Log.Path).Length : 0;
        try
        {
            float s = Scale(w);
            int S(float v) => (int)Math.Round(v * s);
            Point navPt = new Point(S(160), S(6)), pagePt = new Point(w.ClientSize.Width - S(20), S(10));
            Color dNav, dPage, dTopNav, dTopPage;
            using (var bmp = Snap(w)) { dNav = bmp.GetPixel(navPt.X, navPt.Y); dPage = bmp.GetPixel(pagePt.X, pagePt.Y); dTopNav = bmp.GetPixel(navPt.X, 0); dTopPage = bmp.GetPixel(pagePt.X, 0); }
            Ok(Near(dNav, Palette.Dark.Nav) && Near(dPage, Palette.Dark.Bg), "starts Dark", dNav + " " + dPage);

            var pick = All(w).OfType<Segmented>().FirstOrDefault();
            Ok(pick != null && pick.Items.SequenceEqual(new[] { "Dark", "OLED", "Light" }) && pick.Index == 0, "Settings has the Dark / OLED / Light picker, on Dark");
            typeof(Segmented).GetMethod("Pick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(pick, new object[] { 2 });
            Application.DoEvents();
            Ok(Theme.Mode == ThemeMode.Light && File.ReadAllText(Settings.FilePath).Contains("theme=light"), "picking Light saves theme=light");
            using (var bmp = Snap(w))
                Ok(Near(bmp.GetPixel(navPt.X, navPt.Y), Palette.Light.Nav) && Near(bmp.GetPixel(pagePt.X, pagePt.Y), Palette.Light.Bg), "Light applies at once (side menu and page)");
            var labels = All(w).OfType<Label>().ToList();
            Ok(labels.All(x => x.BackColor.ToArgb() == Palette.Light.Bg.ToArgb()), "every label sits on the Light canvas");
            Ok(labels.All(x => x.ForeColor.ToArgb() != Palette.Dark.Text.ToArgb() && x.ForeColor.ToArgb() != Palette.Dark.Sub.ToArgb() && x.ForeColor.ToArgb() != Palette.Dark.Dim.ToArgb()),
               "no label kept a dark-theme text colour");
            Ok(All(w).OfType<Control>().All(c => c.BackColor.ToArgb() != Palette.Dark.Bg.ToArgb() && c.BackColor.ToArgb() != Palette.Dark.Nav.ToArgb()), "no control kept a dark background");

            typeof(Segmented).GetMethod("Pick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(pick, new object[] { 1 });
            Application.DoEvents();
            using (var bmp = Snap(w))
                Ok(bmp.GetPixel(navPt.X, navPt.Y).ToArgb() == Color.Black.ToArgb() && bmp.GetPixel(pagePt.X, pagePt.Y).ToArgb() == Color.Black.ToArgb(), "OLED: pure black on screen");
            using (var bmp = Snap(w))
                Ok(Near(bmp.GetPixel(navPt.X, 0), Palette.Oled.Hairline, 0) && Near(bmp.GetPixel(pagePt.X, 0), Palette.Oled.Hairline, 0),
                   "OLED: a hairline under the title bar, across the whole window");
            Ok(File.ReadAllText(Settings.FilePath).Contains("theme=oled"), "theme=oled saved");
            var side = w.SideButtonsForTest.ToList();
            Ok(side.All(b => b.BackColor.ToArgb() == Color.Black.ToArgb()), "side menu buttons follow the side menu");

            typeof(Segmented).GetMethod("Pick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(pick, new object[] { 0 });
            Application.DoEvents();
            using (var bmp = Snap(w))
                Ok(Near(bmp.GetPixel(navPt.X, navPt.Y), dNav, 0) && Near(bmp.GetPixel(pagePt.X, pagePt.Y), dPage, 0)
                   && Near(bmp.GetPixel(navPt.X, 0), dTopNav, 0) && Near(bmp.GetPixel(pagePt.X, 0), dTopPage, 0), "back to Dark: exactly as before (no hairline)");
            Ok(side.All(b => b.BackColor.ToArgb() == Palette.Dark.Nav.ToArgb()), "side buttons back on the dark side menu");
            foreach (int pg in new[] { 0, 1, 2, 3, 4 })
                foreach (var m in new[] { ThemeMode.Light, ThemeMode.Oled, ThemeMode.Dark })
                { w.ShowPageForTest(pg); w.ApplyTheme(m); Application.DoEvents(); using (Snap(w)) { } }
            Ok(true, "every page draws in every theme");
            long crashAfter = File.Exists(Log.Path) ? new FileInfo(Log.Path).Length : 0;
            Ok(crashAfter == crashBefore, "theme switching wrote nothing to crash.log", crashAfter > crashBefore ? File.ReadAllText(Log.Path) : "");
        }
        catch (Exception ex) { Ok(false, "theme tests crashed", ex.ToString()); }
        finally { w.ApplyTheme(ThemeMode.Dark); w.Dispose(); SideMenu.RunningHook = null; SideMenu.RefillPathHook = null; }
    }

    static IEnumerable<Control> All(Control c) { foreach (Control k in c.Controls) { yield return k; foreach (var x in All(k)) yield return x; } }

    // the client area as a picture (Form.DrawToBitmap draws the title bar too)
    static Bitmap Snap(MainWindow w)
    {
        using (var all = new Bitmap(w.Width, w.Height))
        {
            w.DrawToBitmap(all, new Rectangle(Point.Empty, all.Size));
            var o = w.PointToScreen(Point.Empty);
            var snap = all.Clone(new Rectangle(o.X - w.Left, o.Y - w.Top, w.ClientSize.Width, w.ClientSize.Height), all.PixelFormat);
            // DrawToBitmap paints child controls in reverse z-order, so a full-window overlay (What's new) ends up under
            // the pages; the real window clips siblings. Draw the overlay last so the picture matches what's on screen.
            var ov = w.WhatsNewForTest;
            if (ov != null && ov.Visible && ov.Width > 0 && ov.Height > 0)
                using (var ob = new Bitmap(ov.Width, ov.Height))
                using (var g = Graphics.FromImage(snap))
                {
                    ov.DrawToBitmap(ob, new Rectangle(Point.Empty, ob.Size));
                    g.DrawImageUnscaled(ob, ov.Left, ov.Top);
                }
            return snap;
        }
    }

    static float Scale(MainWindow w) => (float)typeof(MainWindow).GetField("s", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);

    // the badge's middle pixel is the accent colour
    static bool Badge(MainWindow w)
    {
        float s = Scale(w);
        int S(float v) => (int)Math.Round(v * s);
        var item = new Rectangle(S(10), S(70) + 1 * S(40), S(MainWindow.ExpandedNavPx) - S(20), S(36));
        int cx = item.Right - S(10) - S(10), cy = item.Y + S(18) - S(6);   // above the number's glyph
        using (var bmp = Snap(w))
        {
            var c = bmp.GetPixel(cx, cy);
            return Math.Abs(c.R - Theme.Accent.R) < 12 && Math.Abs(c.G - Theme.Accent.G) < 12 && Math.Abs(c.B - Theme.Accent.B) < 12;
        }
    }

    // ---------------------------------------------------------------- pictures of the side menu (and the whole window)
    static int Render(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rig = Make();
        var w = rig.W;
        float s = Scale(w);
        int navW = (int)Math.Round(MainWindow.ExpandedNavPx * s);
        int normalH = (int)Math.Round(660 * s);
        int minH = w.MinimumSize.Height - (w.Height - w.ClientSize.Height);

        void Shot(string name, int h, bool whole = false)
        {
            w.ClientSize = new Size((int)Math.Round(880 * s), h); Application.DoEvents();
            Refresh(rig);
            using (var bmp = Snap(w))
            {
                if (whole) bmp.Save(Path.Combine(outDir, name + ".png"));
                else using (var crop = bmp.Clone(new Rectangle(0, 0, navW, bmp.Height), bmp.PixelFormat)) crop.Save(Path.Combine(outDir, name + ".png"));
            }
        }

        // like the mockup: devices, Refill sorting, 2 updates ready
        File.WriteAllText(rig.JuiceStatus, ThreeDevices);
        File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe));
        Updates(rig, 2); Checked(rig, TimeSpan.FromMinutes(5));
        Shot("1-side-full", normalH);
        Shot("1-window-full", normalH, true);
        // smallest window, 4 devices: Devices shrinks to the lowest batteries
        File.WriteAllText(rig.JuiceStatus, FourDevices);
        Shot("2-side-smallest-window", minH);
        Shot("2-window-smallest", minH, true);
        // tall window: all 4 devices
        Shot("3-side-tall", (int)Math.Round(900 * s));
        // like the second mockup: Juice closed, Refill paused, all up to date
        rig.Juice.Running = false;
        File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe, DateTime.UtcNow.AddMinutes(42).AddSeconds(30).ToString("yyyy-MM-ddTHH:mm:ssZ")));
        Updates(rig, 0);
        Shot("4-side-paused-up-to-date", normalH);
        // nothing else running, never checked
        rig.RefillOn = false;
        Checked(rig, TimeSpan.MaxValue);
        Shot("5-side-nothing", normalH);
        // updating: Pour waits for its downloads
        rig.Juice.Running = true; rig.RefillOn = true;
        File.WriteAllText(rig.JuiceStatus, "device=headset|100|1|WH-1000XM5\r\ndevice=mouse|20|0|Attack Shark X1 with a very long name\r\n");
        File.WriteAllText(rig.RefillStatus, RefillText(rig.RefillExe, "resume"));
        Updates(rig, 2); Checked(rig, TimeSpan.FromHours(2));
        var pour = w.AppsForTest.First(a => a.Def.Name == "Pour"); pour.Queued = true;
        Shot("6-side-updating-charging-long-name", normalH);
        pour.Queued = false;
        // the Displays page with made-up screens: brightness set, built-in, DDC/CI unavailable, still reading
        w.ShowPageForTest(2);
        w.SetDisplaysForTest(FakeDisplays());
        Shot("7-displays", normalH, true);
        w.ToggleNightScheduleForTest(true);
        var nightSt = (Settings)typeof(MainWindow).GetField("st", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w);
        nightSt.NightPerScreen = true;
        w.NightCardForTest.SetDisplays(w.DisplaysForTest.Displays);
        w.ToggleSyncForTest(true);
        Shot("7-displays-night", normalH, true);
        w.ToggleSyncForTest(false);
        nightSt.NightPerScreen = false;
        w.NightCardForTest.SetDisplays(w.DisplaysForTest.Displays);
        Shot("7-displays-night-2", normalH, true);
        Shot("8-displays-smallest", minH, true);
        w.ToggleNightScheduleForTest(false);
        w.ShowPageForTest(3);
        w.SetMemoryForTest(FakeMemory());
        Shot("10-memory", normalH, true);
        Shot("10-memory-smallest", minH, true);
        w.MemoryForTest.CleanNote = MemMath.CleanResult(22L << 30, (long)(18.4 * (1L << 30))); w.MemoryForTest.CleanGood = true;   // the themes show a Clean RAM result
        w.AppsForTest[0].Rel.Body = "## What's new\n- **Cleaner output switcher** and quicker startup\n- Minor fixes and polish\n- Extra details if you click Read more";
        w.UpdateAppsHeaderForTest();
        // every page in every theme
        foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
        {
            w.ApplyTheme(m);
            string[] names = { "apps", "updates", "displays", "memory", "settings" };
            for (int pg = 0; pg < 5; pg++) { w.ShowPageForTest(pg); Shot("9-" + Theme.ModeName(m) + "-" + (pg + 1) + "-" + names[pg], normalH, true); }
        }
        // Settings at smallest width (Apply to all apps sits cleanly on Theme row)
        w.ShowPageForTest(4);
        Shot("14-settings-smallest", minH, true);
        // the tray flyout, in-app What's new overlay on Updates, and rounded PopupMenu dropdowns in every theme
        w.AppsForTest[0].Rel.Body = "## Highlights\n- **Sync brightness** moves all displays when any slider moves\n- Faster tray popup with instant cached state\n- In-app `What's new` card with smooth scrolling\n- Airy spacing on the Displays page";
        foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
        {
            w.ApplyTheme(m);
            using (var fly = new BrightnessFlyout(s) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) })
            {
                fly.ShowForTest(FakeDisplays(), m == ThemeMode.Oled);
                fly.Show(); Application.DoEvents();
                using (var bmp = new Bitmap(fly.Width, fly.Height))
                {
                    fly.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                    bmp.Save(Path.Combine(outDir, "11-flyout-" + Theme.ModeName(m) + ".png"));
                }
            }
            using (var fly = new BrightnessFlyout(s) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000) })
            {
                fly.ShowForTest(TwinDisplays(), false);
                fly.Show(); Application.DoEvents();
                using (var bmp = new Bitmap(fly.Width, fly.Height))
                {
                    fly.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                    bmp.Save(Path.Combine(outDir, "11-flyout-twins-" + Theme.ModeName(m) + ".png"));
                }
            }
            w.ShowPageForTest(1);
            w.OpenWhatsNewForTest(w.AppsForTest[0]);
            Shot("12-whatsnew-" + Theme.ModeName(m), normalH, true);
            w.WhatsNewForTest.CloseCard();
            var rateEntries = new[]
            {
                new PopupItem { Text = "165 Hz", Selected = true },
                new PopupItem { Text = "144 Hz", Selected = false },
                new PopupItem { Text = "120 Hz", Selected = false },
                new PopupItem { Text = "60 Hz", Selected = false },
            };
            using (var pop = new PopupMenu(s, rateEntries, maxVisibleRows: 8, minWidthPx: (int)Math.Round(116 * s)) { Location = new Point(-4000, -4000) })
            {
                pop.ShowForTest(hoverIndex: 1); Application.DoEvents();
                using (var bmp = new Bitmap(pop.Width, pop.Height))
                {
                    pop.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                    bmp.Save(Path.Combine(outDir, "13-popup-rate-" + Theme.ModeName(m) + ".png"));
                }
            }
            var timeEntries = Enumerable.Range(0, 48).Select(i =>
            {
                string lbl = DimSchedule.FormatTime(i * 30);
                return new PopupItem { Text = lbl, Selected = lbl == "22:00" };
            });
            using (var tpop = new PopupMenu(s, timeEntries, maxVisibleRows: 9, minWidthPx: (int)Math.Round(120 * s)) { Location = new Point(-4000, -4000) })
            {
                tpop.ShowForTest(hoverIndex: 42); Application.DoEvents();
                using (var bmp = new Bitmap(tpop.Width, tpop.Height))
                {
                    tpop.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                    bmp.Save(Path.Combine(outDir, "13-popup-time-" + Theme.ModeName(m) + ".png"));
                }
            }
        }
        // 3.0.0: Blend's card and row, with an update ready and one waiting for an export
        var blend = w.AppsForTest.First(a => a.Def.Name == "Blend");
        blend.Exe = Path.Combine(home, "Blend.exe"); blend.Version = "1.0"; blend.Running = true;
        blend.Rel = new Release { Repo = "blend", Tag = "v1.0.1", AssetUrl = "https://x/Blend.zip", AssetName = "Blend-1.0.1.zip", Published = "2026-12-04" };
        foreach (var m in new[] { ThemeMode.Dark, ThemeMode.Oled, ThemeMode.Light })
        {
            w.ApplyTheme(m);
            w.ShowPageForTest(0); Shot("15-blend-apps-" + Theme.ModeName(m), (int)Math.Round(1240 * s), true);
            w.ShowPageForTest(1); Shot("15-blend-updates-" + Theme.ModeName(m), (int)Math.Round(1000 * s), true);
        }
        blend.Queued = true;
        w.ApplyTheme(ThemeMode.Dark);
        w.ShowPageForTest(0); Shot("16-blend-waiting-apps", (int)Math.Round(1240 * s), true);
        w.ShowPageForTest(1); Shot("16-blend-waiting-updates", (int)Math.Round(1000 * s), true);
        blend.Queued = false;
        w.ApplyTheme(ThemeMode.Dark);
        w.ShowPageForTest(0);
        w.Dispose();
        SideMenu.RunningHook = null; SideMenu.RefillPathHook = null;
        Console.WriteLine("Pictures in " + outDir);
        return 0;
    }
}

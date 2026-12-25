using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Minibar
{
    // wires dark mode and night light to the window: when to look again, and what the card says
    partial class MainWindow
    {
        NightModes modes;
        Timer modeTimer;

        void StartModes()
        {
            modes = new NightModes(st, new RealScreens());
            modes.Tint.Repair();   // a tint left by a Minibar that was killed
            AppDomain.CurrentDomain.ProcessExit += (o, e) => modes.Tint.RestoreAll();
            AppDomain.CurrentDomain.UnhandledException += (o, e) => modes.Tint.RestoreAll();
            nightCard.ModesChanged += RunModes;
            nightCard.SettingsChanged += () => { if (!nightCard.IsDragging) RunModes(); };   // fade and pause count for the tint too
            nightCard.WarmthDragged += () => modes.Preview();
            nightCard.NightLightSettingsClicked += () =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:nightlight") { UseShellExecute = true })?.Dispose(); }
                catch (Exception ex) { Log.Crash(ex); }
            };
            RunModes();
        }

        // switches flipped, the timer, wake, a clock or display change
        void RunModes()
        {
            try
            {
                if (modes == null || windowClosing) return;
                bool any = NightModes.Any(st);
                if (any && modeTimer == null)
                {
                    modeTimer = new Timer { Interval = 30000 };
                    modeTimer.Tick += (o, e) => RunModes();
                    modeTimer.Start();
                }
                else if (!any && modeTimer != null) { modeTimer.Stop(); modeTimer.Dispose(); modeTimer = null; }
                modes.Run(DateTime.Now, any && Presence.Fullscreen());
                ShowModeNotes();
                SyncNightTimer();
            }
            catch (Exception ex) { Log.Crash(ex); }
        }

        // the brightness schedule shares its times with these; changing them must not leave its timer out of step
        void SyncNightTimer() { if (st.NightDim && nightTimer != null && !nightTimer.Enabled) nightTimer.Start(); }

        void ShowModeNotes()
        {
            var lines = new List<string>();
            bool button = false;
            if (st.NightLight && st.NightLightWindows)
            {
                if (modes.WindowsUnsupported || WindowsNightLight.IsOn() == null)
                    lines.Add("Windows Night light can't be controlled on this version.");
                else if (WindowsNightLight.OwnScheduleOn()) { lines.Add("Windows has its own Night light schedule on. Turn one of them off."); button = true; }
                else { lines.Add("Strength is set in Windows."); lines.Add("Screen not warmer? Pick Custom night light."); button = true; }
            }
            else if (st.NightLight)
            {
                if (modes.Tint.HdrScreens.Count > 0)
                    lines.Add(string.Join(", ", modes.Tint.HdrScreens.Select(ScreenName)) + ": not available in HDR.");
                if (modes.Tint.Active && WindowsNightLight.IsOn() == true) lines.Add("Windows Night light is on too, so it will look extra orange.");
            }
            string tray = !NightModes.Any(st) ? null
                : TrayStartup.IsOn ? "Runs while Minibar is in the tray. Closing keeps it there."
                : "Needs Minibar in the tray. Start with Windows is off (see Settings).";
            nightCard.SetModeNotes(lines.ToArray(), button, tray);
        }

        string ScreenName(string device) => dlist.Displays.FirstOrDefault(d => d.Key == device)?.Name ?? device.TrimStart('\\', '.');

        public NightModes ModesForTest => modes;
    }
}

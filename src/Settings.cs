using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;

namespace Minibar
{
    // %APPDATA%\Minibar\settings.ini: plain key=value lines, readable and hand-editable
    class Settings
    {
        // MINIBAR_DATA (tests, trial runs): settings in that folder instead, and Minibar leaves the Start menu alone
        public static string Sandbox => Environment.GetEnvironmentVariable("MINIBAR_DATA") is string d && d.Trim().Length > 0 ? d : null;
        public static string Dir => Sandbox ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Minibar");
        public static string FilePath => Path.Combine(Dir, "settings.ini");

        public string Accent = "";                       // empty = honey
        public string Theme = "dark";                   // theme=dark | oled | light
        public Rectangle Window = Rectangle.Empty;       // negative w/h = maximized
        public bool MinimizeToTray = false;              // tray=1: minimizing hides the window to a tray icon
        public bool BrightnessTray = false;              // brighttray=1: a tray icon with a brightness slider per screen; closing keeps Minibar in the tray
        public Point? TrayPos;                           // tray_pos=x,y: remembered dragged position for brightness flyout (null = default above taskbar)
        public bool CheckUpdates = true;                // checkupdates=0 turns the GitHub check off
        public bool StartMenu = true;                    // startmenu=0: no Start menu shortcuts (Windows search)
        public DateTime LastCheck = DateTime.MinValue;   // lastcheck= (UTC ticks)
        public bool KeepUpdated = false;                 // keepupdated=1: check in the background and install by itself
        public bool KeepOfferDone = false;               // keepoffer=1: the one-time offer on the Updates page was answered
        public string UpdateNote = "";                   // updnote=Refill,Fizz: a tray note still to be shown
        // noauto.<App>=1: he switched that app's Auto off, so "Keep my apps updated" leaves it alone
        public readonly HashSet<string> NoAuto = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // fail.<App>= tag|tries|lastcheck|reason of a background update that didn't go through
        public readonly Dictionary<string, string> Fails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // auto.<App>=1: install that app's updates by itself when Minibar finds them (off by default)
        public readonly HashSet<string> AutoUpdate = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // rel.<App>= the last release Minibar saw on GitHub, so opening Minibar doesn't ask GitHub every time
        public readonly Dictionary<string, string> Releases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // path.<App>= an exe you picked with "Locate..." (wins over everything Minibar finds itself)
        public readonly Dictionary<string, string> Located = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // run.<App>= the app's own start-with-Windows command, kept while it's switched off so turning it back on restores it exactly
        public readonly Dictionary<string, string> RunCmd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // seen.<App>= the last place Minibar found each app, so it's still found after Minibar itself moves (setup, new folder)
        public readonly Dictionary<string, string> Seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // skip.<App>= a release he went back from with Restore: Auto doesn't put it back in (Update still can)
        public readonly Dictionary<string, string> Skip = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // displays: scheduled night dimming & sync (all off by default)
        public bool NightDim = false;                    // nightdim=1
        public string NightStart = "22:00";              // nightstart=HH:mm
        public string NightEnd = "07:00";                // nightend=HH:mm
        public int NightFadeMin = 15;                    // nightfade=0 | 15 | 30
        public int NightLevel = 20;                      // nightlevel=0..100
        public bool NightPerScreen = false;              // nightperscreen=1
        public readonly Dictionary<string, int> NightLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // nightscreen.<key>=0..100
        public bool NightFullscreen = false;             // nightfullscreen=1
        // dark mode and night light: their own switches, on the night schedule's times unless "Own times"
        public bool DarkMode, DarkOwn, NightLight, LightOwn;   // darkmode= darkown= nightlight= lightown=
        public string DarkStart = "22:00", DarkEnd = "07:00", LightStart = "22:00", LightEnd = "07:00";
        public bool NightLightWindows;                   // nightlighttype=windows|custom (default custom)
        public int NightWarmth = 50;                     // nightwarmth=0..100 (custom night light)
        public long DarkDone, LightDone;                 // the start / end time already acted on (ticks)
        public bool NightLightOurs;                      // Minibar switched Windows Night light on
        public bool SyncBrightness = false;              // syncbright=1
        public bool AutoSyncTheme = false;               // autosynctheme=1
        public bool SmoothUi = true;                     // smoothui=1/0 (default on)
        public bool SidebarCollapsed = false;            // navcollapsed=1/0

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k.Equals("accent", StringComparison.OrdinalIgnoreCase)) s.Accent = v;
                    else if (k.Equals("theme", StringComparison.OrdinalIgnoreCase)) s.Theme = Minibar.Theme.ModeName(Minibar.Theme.ParseMode(v));
                    else if (k.Equals("window", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = v.Split(',').Select(x => int.TryParse(x.Trim(), out int n) ? n : int.MinValue).ToArray();
                        if (p.Length == 4 && p.All(n => n != int.MinValue)) s.Window = new Rectangle(p[0], p[1], p[2], p[3]);
                    }
                    else if (k.Equals("tray", StringComparison.OrdinalIgnoreCase)) s.MinimizeToTray = v == "1";
                    else if (k.Equals("brighttray", StringComparison.OrdinalIgnoreCase)) s.BrightnessTray = v == "1";
                    else if (k.Equals("tray_pos", StringComparison.OrdinalIgnoreCase))
                    {
                        var p = v.Split(',').Select(x => int.TryParse(x.Trim(), out int n) ? n : int.MinValue).ToArray();
                        if (p.Length == 2 && p.All(n => n != int.MinValue)) s.TrayPos = new Point(p[0], p[1]);
                    }
                    else if (k.Equals("checkupdates", StringComparison.OrdinalIgnoreCase)) s.CheckUpdates = v != "0";
                    else if (k.Equals("startmenu", StringComparison.OrdinalIgnoreCase)) s.StartMenu = v != "0";
                    else if (k.Equals("lastcheck", StringComparison.OrdinalIgnoreCase)) { if (long.TryParse(v, out long t) && t > 0 && t < DateTime.MaxValue.Ticks) s.LastCheck = new DateTime(t, DateTimeKind.Utc); }
                    else if (k.StartsWith("auto.", StringComparison.OrdinalIgnoreCase)) { if (v == "1") s.AutoUpdate.Add(k.Substring(5)); }
                    else if (k.StartsWith("noauto.", StringComparison.OrdinalIgnoreCase)) { if (v == "1") s.NoAuto.Add(k.Substring(7)); }
                    else if (k.StartsWith("fail.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) s.Fails[k.Substring(5)] = v;
                    else if (k.Equals("keepupdated", StringComparison.OrdinalIgnoreCase)) s.KeepUpdated = v == "1";
                    else if (k.Equals("keepoffer", StringComparison.OrdinalIgnoreCase)) s.KeepOfferDone = v == "1";
                    else if (k.Equals("updnote", StringComparison.OrdinalIgnoreCase)) s.UpdateNote = v;
                    else if (k.StartsWith("rel.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) s.Releases[k.Substring(4)] = v;
                    else if (k.StartsWith("path.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) s.Located[k.Substring(5)] = v;
                    else if (k.StartsWith("run.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) s.RunCmd[k.Substring(4)] = v;
                    else if (k.StartsWith("seen.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) s.Seen[k.Substring(5)] = v;
                    else if (k.StartsWith("skip.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) s.Skip[k.Substring(5)] = v;
                    else if (k.Equals("nightdim", StringComparison.OrdinalIgnoreCase)) s.NightDim = v == "1";
                    else if (k.Equals("nightstart", StringComparison.OrdinalIgnoreCase)) { if (DimSchedule.TryParseTime(v, out int m)) s.NightStart = DimSchedule.FormatTime(m); }
                    else if (k.Equals("nightend", StringComparison.OrdinalIgnoreCase)) { if (DimSchedule.TryParseTime(v, out int m)) s.NightEnd = DimSchedule.FormatTime(m); }
                    else if (k.Equals("nightfade", StringComparison.OrdinalIgnoreCase)) { if (int.TryParse(v, out int fm)) s.NightFadeMin = fm == 0 || fm == 15 || fm == 30 ? fm : 15; }
                    else if (k.Equals("nightlevel", StringComparison.OrdinalIgnoreCase)) { if (int.TryParse(v, out int nl)) s.NightLevel = DisplayMath.Clamp(nl); }
                    else if (k.Equals("nightperscreen", StringComparison.OrdinalIgnoreCase)) s.NightPerScreen = v == "1";
                    else if (k.StartsWith("nightscreen.", StringComparison.OrdinalIgnoreCase) && v.Length > 0) { if (int.TryParse(v, out int sl)) s.NightLevels[k.Substring(12)] = DisplayMath.Clamp(sl); }
                    else if (k.Equals("nightfullscreen", StringComparison.OrdinalIgnoreCase)) s.NightFullscreen = v == "1";
                    else if (k.Equals("darkmode", StringComparison.OrdinalIgnoreCase)) s.DarkMode = v == "1";
                    else if (k.Equals("darkown", StringComparison.OrdinalIgnoreCase)) s.DarkOwn = v == "1";
                    else if (k.Equals("nightlight", StringComparison.OrdinalIgnoreCase)) s.NightLight = v == "1";
                    else if (k.Equals("lightown", StringComparison.OrdinalIgnoreCase)) s.LightOwn = v == "1";
                    else if (k.Equals("darkstart", StringComparison.OrdinalIgnoreCase)) { if (DimSchedule.TryParseTime(v, out int m)) s.DarkStart = DimSchedule.FormatTime(m); }
                    else if (k.Equals("darkend", StringComparison.OrdinalIgnoreCase)) { if (DimSchedule.TryParseTime(v, out int m)) s.DarkEnd = DimSchedule.FormatTime(m); }
                    else if (k.Equals("lightstart", StringComparison.OrdinalIgnoreCase)) { if (DimSchedule.TryParseTime(v, out int m)) s.LightStart = DimSchedule.FormatTime(m); }
                    else if (k.Equals("lightend", StringComparison.OrdinalIgnoreCase)) { if (DimSchedule.TryParseTime(v, out int m)) s.LightEnd = DimSchedule.FormatTime(m); }
                    else if (k.Equals("nightlighttype", StringComparison.OrdinalIgnoreCase)) s.NightLightWindows = v.Equals("windows", StringComparison.OrdinalIgnoreCase);
                    else if (k.Equals("nightwarmth", StringComparison.OrdinalIgnoreCase)) { if (int.TryParse(v, out int nw)) s.NightWarmth = DisplayMath.Clamp(nw); }
                    else if (k.Equals("darkdone", StringComparison.OrdinalIgnoreCase)) { long.TryParse(v, out s.DarkDone); }
                    else if (k.Equals("lightdone", StringComparison.OrdinalIgnoreCase)) { long.TryParse(v, out s.LightDone); }
                    else if (k.Equals("nightlightours", StringComparison.OrdinalIgnoreCase)) s.NightLightOurs = v == "1";
                    else if (k.Equals("syncbright", StringComparison.OrdinalIgnoreCase)) s.SyncBrightness = v == "1";
                    else if (k.Equals("autosynctheme", StringComparison.OrdinalIgnoreCase)) s.AutoSyncTheme = v == "1";
                    else if (k.Equals("smoothui", StringComparison.OrdinalIgnoreCase)) s.SmoothUi = v != "0";
                    else if (k.Equals("navcollapsed", StringComparison.OrdinalIgnoreCase)) s.SidebarCollapsed = v == "1";
                }
            }
            catch (Exception ex) { Log.Crash(ex); }
            return s;
        }

        // after a restore: take over what was read from the restored file
        public void CopyFrom(Settings o)
        {
            Accent = o.Accent; Theme = o.Theme; MinimizeToTray = o.MinimizeToTray; BrightnessTray = o.BrightnessTray; TrayPos = o.TrayPos; CheckUpdates = o.CheckUpdates; StartMenu = o.StartMenu;
            NightDim = o.NightDim; NightStart = o.NightStart; NightEnd = o.NightEnd; NightFadeMin = o.NightFadeMin;
            NightLevel = o.NightLevel; NightPerScreen = o.NightPerScreen; NightFullscreen = o.NightFullscreen; SyncBrightness = o.SyncBrightness;
            DarkMode = o.DarkMode; DarkOwn = o.DarkOwn; NightLight = o.NightLight; LightOwn = o.LightOwn; NightLightWindows = o.NightLightWindows; NightWarmth = o.NightWarmth;
            DarkStart = o.DarkStart; DarkEnd = o.DarkEnd; LightStart = o.LightStart; LightEnd = o.LightEnd;
            AutoSyncTheme = o.AutoSyncTheme; SmoothUi = o.SmoothUi; SidebarCollapsed = o.SidebarCollapsed;
            AutoUpdate.Clear(); foreach (var a in o.AutoUpdate) AutoUpdate.Add(a);
            KeepUpdated = o.KeepUpdated; KeepOfferDone = o.KeepOfferDone;
            NoAuto.Clear(); foreach (var a in o.NoAuto) NoAuto.Add(a);
            Located.Clear(); foreach (var kv in o.Located) Located[kv.Key] = kv.Value;
            RunCmd.Clear(); foreach (var kv in o.RunCmd) RunCmd[kv.Key] = kv.Value;
            Skip.Clear(); foreach (var kv in o.Skip) Skip[kv.Key] = kv.Value;
            NightLevels.Clear(); foreach (var kv in o.NightLevels) NightLevels[kv.Key] = kv.Value;
        }

        static readonly object saveGate = new object();

        public void Save()
        {
            lock (saveGate)
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.AppendLine("# Minibar settings (safe to edit while Minibar is closed)");
                sb.AppendLine("accent=" + Accent);
                sb.AppendLine("theme=" + Theme);
                if (!Window.IsEmpty) sb.AppendLine("window=" + Window.X + "," + Window.Y + "," + Window.Width + "," + Window.Height);
                sb.AppendLine("tray=" + (MinimizeToTray ? "1" : "0"));
                sb.AppendLine("brighttray=" + (BrightnessTray ? "1" : "0"));
                if (TrayPos.HasValue) sb.AppendLine("tray_pos=" + TrayPos.Value.X + "," + TrayPos.Value.Y);
                sb.AppendLine("checkupdates=" + (CheckUpdates ? "1" : "0"));
                sb.AppendLine("startmenu=" + (StartMenu ? "1" : "0"));
                sb.AppendLine("nightdim=" + (NightDim ? "1" : "0"));
                sb.AppendLine("nightstart=" + NightStart);
                sb.AppendLine("nightend=" + NightEnd);
                sb.AppendLine("nightfade=" + NightFadeMin);
                sb.AppendLine("nightlevel=" + DisplayMath.Clamp(NightLevel));
                sb.AppendLine("nightperscreen=" + (NightPerScreen ? "1" : "0"));
                sb.AppendLine("nightfullscreen=" + (NightFullscreen ? "1" : "0"));
                sb.AppendLine("darkmode=" + (DarkMode ? "1" : "0"));
                sb.AppendLine("darkown=" + (DarkOwn ? "1" : "0"));
                sb.AppendLine("darkstart=" + DarkStart);
                sb.AppendLine("darkend=" + DarkEnd);
                sb.AppendLine("nightlight=" + (NightLight ? "1" : "0"));
                sb.AppendLine("nightlighttype=" + (NightLightWindows ? "windows" : "custom"));
                sb.AppendLine("nightwarmth=" + NightWarmth);
                sb.AppendLine("lightown=" + (LightOwn ? "1" : "0"));
                sb.AppendLine("lightstart=" + LightStart);
                sb.AppendLine("lightend=" + LightEnd);
                if (DarkDone != 0) sb.AppendLine("darkdone=" + DarkDone);
                if (LightDone != 0) sb.AppendLine("lightdone=" + LightDone);
                if (NightLightOurs) sb.AppendLine("nightlightours=1");
                sb.AppendLine("syncbright=" + (SyncBrightness ? "1" : "0"));
                sb.AppendLine("autosynctheme=" + (AutoSyncTheme ? "1" : "0"));
                sb.AppendLine("smoothui=" + (SmoothUi ? "1" : "0"));
                sb.AppendLine("navcollapsed=" + (SidebarCollapsed ? "1" : "0"));
                if (LastCheck > DateTime.MinValue) sb.AppendLine("lastcheck=" + LastCheck.Ticks);
                foreach (var a in AutoUpdate.OrderBy(k => k)) sb.AppendLine("auto." + a + "=1");
                foreach (var a in NoAuto.OrderBy(k => k)) sb.AppendLine("noauto." + a + "=1");
                foreach (var kv in Fails.OrderBy(k => k.Key)) sb.AppendLine("fail." + kv.Key + "=" + kv.Value);
                sb.AppendLine("keepupdated=" + (KeepUpdated ? "1" : "0"));
                if (KeepOfferDone) sb.AppendLine("keepoffer=1");
                if (UpdateNote.Length > 0) sb.AppendLine("updnote=" + UpdateNote);
                foreach (var kv in Releases.OrderBy(k => k.Key)) sb.AppendLine("rel." + kv.Key + "=" + kv.Value);
                foreach (var kv in Located.OrderBy(k => k.Key)) sb.AppendLine("path." + kv.Key + "=" + kv.Value);
                foreach (var kv in RunCmd.OrderBy(k => k.Key)) sb.AppendLine("run." + kv.Key + "=" + kv.Value);
                foreach (var kv in Seen.OrderBy(k => k.Key)) sb.AppendLine("seen." + kv.Key + "=" + kv.Value);
                foreach (var kv in Skip.OrderBy(k => k.Key)) sb.AppendLine("skip." + kv.Key + "=" + kv.Value);
                foreach (var kv in NightLevels.OrderBy(k => k.Key)) sb.AppendLine("nightscreen." + kv.Key + "=" + DisplayMath.Clamp(kv.Value));
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Crash(ex); }
        }
    }
}

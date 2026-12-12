using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Minibar
{
    // ---------------------------------------------------------------- Apply theme & accent across family apps
    static class ThemeSync
    {
        // Where each app keeps its theme and accent (shared contract: .task-notes/shared-theme-contract.md):
        //   Echoa, Pour, Refill, Blend   <DataDir>\settings.ini            theme=dark|oled|light, accent=#RRGGBB
        //   Pulp                         <Pulp Data>\Config\pulp-settings.ini (folder from %APPDATA%\Pulp\location.ini), same keys
        //   Juice                        <DataDir>\settings.ini, section [Juice]: Theme=, Accent=
        //   Fizz                         <DataDir>\settings.json  "Theme": "Dark"|"OLED"|"Light", "AppAccent": "#RRGGBB"
        static readonly HashSet<string> IniThemeApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Echoa", "Pour", "Refill", "Pulp", "Blend" };
        static readonly HashSet<string> IniAccentApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Echoa", "Pour", "Refill", "Pulp", "Blend" };

        public static bool SupportsTheme(string appName) =>
            IniThemeApps.Contains(appName) || string.Equals(appName, "Fizz", StringComparison.OrdinalIgnoreCase) || string.Equals(appName, "Juice", StringComparison.OrdinalIgnoreCase);

        public static bool SupportsAccent(string appName) =>
            IniAccentApps.Contains(appName) || string.Equals(appName, "Fizz", StringComparison.OrdinalIgnoreCase) || string.Equals(appName, "Juice", StringComparison.OrdinalIgnoreCase);

        // Pulp keeps its settings inside its "Pulp Data" folder, which can be moved: %APPDATA%\Pulp\location.ini
        // says where (folder= empty means "Pulp Data" next to it). Older Pulp kept settings.ini in %APPDATA%\Pulp.
        public static string PulpSettingsPath(string pulpAppDir)
        {
            if (string.IsNullOrEmpty(pulpAppDir)) return null;
            string root = Path.Combine(pulpAppDir, "Pulp Data");
            try
            {
                string ptr = Path.Combine(pulpAppDir, "location.ini");
                if (File.Exists(ptr))
                    foreach (var line in File.ReadAllLines(ptr, Encoding.UTF8))
                    {
                        string t = line.Trim();
                        if (!t.StartsWith("folder=", StringComparison.OrdinalIgnoreCase)) continue;
                        string f = t.Substring(7).Trim().Trim('"');
                        if (f.Length > 0) root = Path.IsPathRooted(f) ? f : Path.Combine(pulpAppDir, f);
                        break;
                    }
            }
            catch { }
            string modern = Path.Combine(root, "Config", "pulp-settings.ini");
            if (File.Exists(modern)) return modern;
            string legacy = Path.Combine(pulpAppDir, "settings.ini");
            return File.Exists(legacy) ? legacy : null;
        }

        // Juice reads its settings with GetPrivateProfileString from section [Juice]: keys go inside that section.
        public static bool UpdateIniSection(string path, string section, IList<KeyValuePair<string, string>> keys)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                string eol = raw.Contains("\r\n") ? "\r\n" : "\n";
                var lines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
                if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
                int start = -1, end = lines.Count;   // the section's header line, and the line after its last line
                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (!t.StartsWith("[")) continue;
                    if (start >= 0) { end = i; break; }
                    if (t.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase)) start = i;
                }
                if (start < 0)
                {
                    if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                    lines.Add("[" + section + "]");
                    start = lines.Count - 1; end = lines.Count;
                }
                foreach (var kv in keys)
                {
                    bool found = false;
                    for (int i = start + 1; i < end; i++)
                    {
                        string t = lines[i].Trim();
                        if (t.Length == 0 || t[0] == ';' || t[0] == '#') continue;
                        int eq = t.IndexOf('=');
                        if (eq > 0 && t.Substring(0, eq).Trim().Equals(kv.Key, StringComparison.OrdinalIgnoreCase)) { lines[i] = kv.Key + "=" + kv.Value; found = true; }
                    }
                    if (!found)
                    {
                        int at = end;   // after the section's last non-blank line
                        while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--;
                        lines.Insert(at, kv.Key + "=" + kv.Value);
                        end++;
                    }
                }
                WriteAtomic(path, string.Join(eol, lines) + eol);
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // Fizz writes "OLED", "Dark", "Light" (it reads any case).
        public static string FizzModeName(string modeName) =>
            string.Equals(modeName, "oled", StringComparison.OrdinalIgnoreCase) ? "OLED" :
            string.Equals(modeName, "light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";

        // Updates only `theme=` and (when writeAccent is true) `accent=` inside an existing settings.ini,
        // preserving all unrelated keys, comments, blank lines, and line endings.
        public static bool UpdateIni(string path, string themeMode, string accentHex, bool writeAccent)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                string eol = raw.Contains("\r\n") ? "\r\n" : "\n";
                bool endsWithNewline = raw.EndsWith("\n");
                var lines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).ToList();
                if (endsWithNewline && lines.Count > 0 && lines[lines.Count - 1].Length == 0)
                    lines.RemoveAt(lines.Count - 1);

                bool sawTheme = false, sawAccent = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string trim = lines[i].Trim();
                    if (trim.Length == 0 || trim[0] == '#' || trim[0] == ';' || trim[0] == '[') continue;
                    int eq = trim.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = trim.Substring(0, eq).Trim();
                    if (k.Equals("theme", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = "theme=" + themeMode;
                        sawTheme = true;
                    }
                    else if (writeAccent && k.Equals("accent", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = "accent=" + (accentHex ?? "");
                        sawAccent = true;
                    }
                }
                if (!sawTheme) lines.Add("theme=" + themeMode);
                if (writeAccent && !sawAccent) lines.Add("accent=" + (accentHex ?? ""));

                string updated = string.Join(eol, lines) + (endsWithNewline || lines.Count > 0 ? eol : "");
                WriteAtomic(path, updated);
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // Safely updates Fizz's "Theme" (and "AppAccent") JSON fields without altering any other settings in settings.json.
        public static bool UpdateFizzJson(string path, string themeMode, string accentHex = null)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                string updated = SetJsonString(raw, "Theme", FizzModeName(themeMode));
                if (updated != null && !string.IsNullOrEmpty(accentHex)) updated = SetJsonString(updated, "AppAccent", accentHex);
                if (updated == null) return false;
                WriteAtomic(path, updated);
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        // only top-level-looking string fields; the value is a plain word or #RRGGBB, so no escaping is needed
        static string SetJsonString(string raw, string key, string value)
        {
            var rx = new Regex("(\"" + Regex.Escape(key) + "\"\\s*:\\s*\")([^\"]*)(\")");
            if (rx.IsMatch(raw)) return rx.Replace(raw, m => m.Groups[1].Value + value + m.Groups[3].Value, 1);
            int close = raw.LastIndexOf('}');
            if (close <= 0) return null;
            string before = raw.Substring(0, close).TrimEnd();
            string sep = before.EndsWith("{") ? "" : ",";
            return before + sep + "\r\n  \"" + key + "\": \"" + value + "\"\r\n}";
        }

        static void WriteAtomic(string path, string content)
        {
            string tmp = path + ".minibar-tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static int ApplyToApps(IEnumerable<AppInfo> apps, ThemeMode mode, Color accent, Func<AppInfo, string> dataDirOverride = null, bool broadcast = true)
        {
            if (apps == null) return 0;
            string modeName = Theme.ModeName(mode);
            string accentHex = Theme.Hex(accent);
            int updated = 0;
            foreach (var a in apps)
            {
                if (a == null || a.Def == null || a.Def.Self || !SupportsTheme(a.Def.Name)) continue;
                string dir = dataDirOverride != null ? dataDirOverride(a) : a.DataDir;
                if (string.IsNullOrEmpty(dir)) continue;

                string name = a.Def.Name;
                if (string.Equals(name, "Fizz", StringComparison.OrdinalIgnoreCase))
                {
                    string json = Path.Combine(dir, "settings.json");
                    if (File.Exists(json) && UpdateFizzJson(json, modeName, accentHex)) updated++;
                    continue;
                }
                if (string.Equals(name, "Juice", StringComparison.OrdinalIgnoreCase))
                {
                    string jini = Path.Combine(dir, "settings.ini");
                    if (UpdateIniSection(jini, "Juice", new[] { new KeyValuePair<string, string>("Theme", modeName), new KeyValuePair<string, string>("Accent", accentHex) })) updated++;
                    continue;
                }
                string ini = string.Equals(name, "Pulp", StringComparison.OrdinalIgnoreCase) ? PulpSettingsPath(dir) : Path.Combine(dir, "settings.ini");
                if (ini != null && File.Exists(ini) && UpdateIni(ini, modeName, accentHex, SupportsAccent(name))) updated++;
            }
            if (updated > 0 && broadcast) Native.BroadcastThemeSync();
            return updated;
        }
    }

    // ---------------------------------------------------------------- Copy debug info for Discord support
    static class DebugInfo
    {
        public static string Sanitize(string text, string userProfilePath = null)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text;
            string prof = userProfilePath ?? SafeProfile();
            if (!string.IsNullOrEmpty(prof))
            {
                string trimmed = prof.TrimEnd('\\', '/');
                if (trimmed.Length > 0)
                {
                    s = ReplaceOrdinalIgnoreCase(s, trimmed, "%USERPROFILE%");
                    s = ReplaceOrdinalIgnoreCase(s, trimmed.Replace('\\', '/'), "%USERPROFILE%");
                }
            }
            s = Regex.Replace(s, @"[A-Za-z]:[\\/]+Users[\\/]+[^\\/\r\n\s:""']+", "%USERPROFILE%", RegexOptions.IgnoreCase);
            return s;
        }

        static string SafeProfile()
        {
            try { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
            catch { return null; }
        }

        static string ReplaceOrdinalIgnoreCase(string input, string search, string replacement)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(search)) return input;
            var sb = new StringBuilder(input.Length);
            int pos = 0;
            while (true)
            {
                int idx = input.IndexOf(search, pos, StringComparison.OrdinalIgnoreCase);
                if (idx < 0) { sb.Append(input, pos, input.Length - pos); break; }
                sb.Append(input, pos, idx - pos);
                sb.Append(replacement);
                pos = idx + search.Length;
            }
            return sb.ToString();
        }

        public static string WindowsVersion()
        {
            try
            {
                var v = Environment.OSVersion.Version;
                string disp = null, build = null;
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    {
                        disp = k?.GetValue("DisplayVersion") as string;
                        build = k?.GetValue("CurrentBuild") as string ?? k?.GetValue("CurrentBuildNumber") as string;
                    }
                }
                catch { }
                int buildNum = int.TryParse(build, out int bn) ? bn : v.Build;
                string osName = buildNum >= 22000 ? "Windows 11" : "Windows 10";
                string verPart = !string.IsNullOrEmpty(disp) ? " " + disp : "";
                return osName + verPart + " (Build " + buildNum + ")";
            }
            catch
            {
                return Environment.OSVersion.VersionString;
            }
        }

        public static string TailLines(string path, int maxLines = 30)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "No recent errors";
                string raw;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var rd = new StreamReader(fs, Encoding.UTF8))
                    raw = rd.ReadToEnd();
                if (string.IsNullOrWhiteSpace(raw)) return "No recent errors";
                var lines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                    .Select(l => l.TrimEnd('\r'))
                    .ToList();
                while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[lines.Count - 1]))
                    lines.RemoveAt(lines.Count - 1);
                if (lines.Count == 0) return "No recent errors";
                if (lines.Count > maxLines) lines = lines.Skip(lines.Count - maxLines).ToList();
                return string.Join("\r\n", lines);
            }
            catch { return "Couldn't read crash.log"; }
        }

        public static string Build(string minibarVersion, string windowsVersion, IEnumerable<AppInfo> apps, IEnumerable<DisplayInfo> displays, string crashLogPath, string userProfilePath = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Minibar " + (minibarVersion ?? "unknown"));
            sb.AppendLine("Windows: " + (windowsVersion ?? "unknown"));

            var installed = (apps ?? Enumerable.Empty<AppInfo>()).Where(a => a != null && a.Found).ToList();
            if (installed.Count == 0)
            {
                sb.AppendLine("Apps: none installed");
            }
            else
            {
                sb.AppendLine("Apps (" + installed.Count + "):");
                foreach (var a in installed)
                    sb.AppendLine("- " + a.Def.Name + " " + (a.Version != null ? "v" + a.Version : "(version unknown)") + (a.Running ? " [running]" : ""));
            }

            var dispList = (displays ?? Enumerable.Empty<DisplayInfo>()).Where(d => d != null).ToList();
            if (dispList.Count == 0)
            {
                sb.AppendLine("Displays: none detected");
            }
            else
            {
                sb.AppendLine("Displays (" + dispList.Count + "):");
                foreach (var d in dispList)
                {
                    string kind = d.Internal ? "Built-in" : (string.IsNullOrEmpty(d.Connection) ? "External" : d.Connection);
                    sb.AppendLine("- " + d.Name + " (" + DisplayMath.Resolution(d) + ", " + DisplayMath.Rate(d) + ", " + kind + (d.Primary ? ", Primary" : "") + ")");
                }
            }

            sb.AppendLine("Recent errors (last 30 lines):");
            sb.AppendLine(TailLines(crashLogPath, 30));

            return Sanitize(sb.ToString().TrimEnd(), userProfilePath);
        }
    }
}

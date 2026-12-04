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
        static readonly HashSet<string> IniThemeApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Echoa", "Pour", "Refill", "Pulp", "Blend" };
        static readonly HashSet<string> IniAccentApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Echoa", "Pour", "Refill", "Blend" };

        public static bool SupportsTheme(string appName) =>
            IniThemeApps.Contains(appName) || string.Equals(appName, "Fizz", StringComparison.OrdinalIgnoreCase);

        public static bool SupportsAccent(string appName) => IniAccentApps.Contains(appName);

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

        // Safely updates Fizz's "Theme" JSON field without altering any other settings in settings.json.
        public static bool UpdateFizzJson(string path, string themeMode)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                var rx = new Regex("(\"Theme\"\\s*:\\s*\")([^\"]*)(\")");
                string updated;
                if (rx.IsMatch(raw))
                {
                    updated = rx.Replace(raw, m => m.Groups[1].Value + themeMode + m.Groups[3].Value, 1);
                }
                else
                {
                    int close = raw.LastIndexOf('}');
                    if (close <= 0) return false;
                    string before = raw.Substring(0, close).TrimEnd();
                    string sep = before.EndsWith("{") ? "" : ",";
                    updated = before + sep + "\r\n  \"Theme\": \"" + themeMode + "\"\r\n}";
                }
                WriteAtomic(path, updated);
                return true;
            }
            catch (Exception ex) { Log.Crash(ex); return false; }
        }

        static void WriteAtomic(string path, string content)
        {
            string tmp = path + ".minibar-tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static int ApplyToApps(IEnumerable<AppInfo> apps, ThemeMode mode, Color accent, Func<AppInfo, string> dataDirOverride = null)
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

                string ini = Path.Combine(dir, "settings.ini");
                if (File.Exists(ini))
                {
                    if (UpdateIni(ini, modeName, accentHex, SupportsAccent(a.Def.Name))) updated++;
                    continue;
                }
                if (string.Equals(a.Def.Name, "Fizz", StringComparison.OrdinalIgnoreCase))
                {
                    string json = Path.Combine(dir, "settings.json");
                    if (File.Exists(json) && UpdateFizzJson(json, modeName)) updated++;
                }
            }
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

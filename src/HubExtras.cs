using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Minibar
{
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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace Minibar
{
    // ---------------------------------------------------------------- pure dimming, schedule, sync and DDC/CI input logic
    sealed class InputOption
    {
        public int Code;
        public string Name;
    }

    sealed class CycleWindow
    {
        public bool Active;
        public DateTime CycleId;   // local start timestamp of the active cycle (identifies one night cycle)
        public double Progress;    // 0..1 across the fade duration
    }

    sealed class ScheduleAction
    {
        public readonly List<KeyValuePair<string, int>> Writes = new List<KeyValuePair<string, int>>();
        public string Status;
        public bool CanResume;
        public bool IsActive;
        public bool CatchingUp;
    }

    static class DimSchedule
    {
        public static bool TryParseTime(string s, out int minutes)
        {
            minutes = 0;
            if (string.IsNullOrWhiteSpace(s)) return false;
            var parts = s.Trim().Split(':');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)) return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }

        public static string FormatTime(int minutes)
        {
            minutes = ((minutes % 1440) + 1440) % 1440;
            return (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static int StepTime(int minutes, int deltaMinutes) => ((minutes + deltaMinutes) % 1440 + 1440) % 1440;

        // Evaluates whether `nowLocal` falls inside [startMin, endMin) (handling overnight wrap-around like 22:00 -> 07:00),
        // and computes fade progress 0..1 from the cycle start.
        public static CycleWindow EvaluateWindow(DateTime nowLocal, int startMin, int endMin, int fadeMin)
        {
            startMin = ((startMin % 1440) + 1440) % 1440;
            endMin = ((endMin % 1440) + 1440) % 1440;
            if (startMin == endMin) return new CycleWindow();

            int nowMin = nowLocal.Hour * 60 + nowLocal.Minute;
            DateTime today = nowLocal.Date;
            DateTime cycleStart;
            bool active;

            if (startMin > endMin)
            {
                // overnight wrap-around (e.g. 22:00 -> 07:00)
                if (nowMin >= startMin)
                {
                    active = true;
                    cycleStart = today.AddMinutes(startMin);
                }
                else if (nowMin < endMin)
                {
                    active = true;
                    cycleStart = today.AddDays(-1).AddMinutes(startMin);
                }
                else
                {
                    return new CycleWindow();
                }
            }
            else
            {
                // same-day window (e.g. 13:00 -> 16:00)
                if (nowMin >= startMin && nowMin < endMin)
                {
                    active = true;
                    cycleStart = today.AddMinutes(startMin);
                }
                else
                {
                    return new CycleWindow();
                }
            }

            double progress = 1.0;
            if (fadeMin > 0)
            {
                double elapsed = (nowLocal - cycleStart).TotalMinutes;
                progress = Math.Max(0.0, Math.Min(1.0, elapsed / fadeMin));
            }
            return new CycleWindow { Active = active, CycleId = cycleStart, Progress = progress };
        }

        // Interpolates from dayPct (the level when the cycle began) to nightPct by progress (0..1), up or down: at 1 every
        // screen is exactly at its night level. (It used to return dayPct whenever dayPct <= nightPct, so a screen that
        // started the cycle at 30% stayed at 30% even with Night brightness at 93%.)
        public static int TargetForDisplay(int dayPct, int nightPct, double progress)
        {
            dayPct = DisplayMath.Clamp(dayPct);
            nightPct = DisplayMath.Clamp(nightPct);
            double p = Math.Max(0.0, Math.Min(1.0, progress));
            return DisplayMath.Clamp((int)Math.Round(dayPct + (nightPct - dayPct) * p));
        }

        // Fade progress for one evaluation. Instant, or the fade time already over: 1 (the exact night level). Otherwise
        // elapsed / fade from the cycle start; or, when the schedule joined this cycle part-way through (turned on, or From
        // moved, during the fade), from the join time over the fade time that's left, so it eases from where the screens
        // are instead of jumping to the cycle's progress.
        public static double FadeProgress(DateTime nowLocal, DateTime cycleStart, int fadeMin, DateTime? joinedAt)
        {
            if (fadeMin <= 0) return 1.0;
            DateTime fadeEnd = cycleStart.AddMinutes(fadeMin);
            if (nowLocal >= fadeEnd) return 1.0;
            DateTime from = joinedAt != null && joinedAt.Value > cycleStart ? joinedAt.Value : cycleStart;
            if (from >= fadeEnd) return 1.0;
            double p = (nowLocal - from).TotalMinutes / (fadeEnd - from).TotalMinutes;
            return Math.Max(0.0, Math.Min(1.0, p));
        }

        public static int NightTargetFor(Settings st, string displayKey)
        {
            if (st == null) return 20;
            if (st.NightPerScreen && displayKey != null && st.NightLevels.TryGetValue(displayKey, out int v))
                return DisplayMath.Clamp(v);
            return DisplayMath.Clamp(st.NightLevel);
        }
    }

    static class SyncMath
    {
        public static int AverageBrightness(IReadOnlyList<DisplayInfo> displays)
        {
            if (displays == null) return 50;
            var ok = displays.Where(d => d.State == BrightState.Ok && d.Brightness >= 0).ToList();
            if (ok.Count == 0) return 50;
            return DisplayMath.Clamp((int)Math.Round(ok.Average(d => d.Brightness)));
        }

        public static List<KeyValuePair<string, int>> SyncTargets(IReadOnlyList<DisplayInfo> displays, int masterPct)
        {
            var list = new List<KeyValuePair<string, int>>();
            if (displays == null) return list;
            int pct = DisplayMath.Clamp(masterPct);
            foreach (var d in displays)
                if (d.State == BrightState.Ok && d.Key != null)
                    list.Add(new KeyValuePair<string, int>(d.Key, pct));
            return list;
        }
    }

    // Stateful dimming coordinator for Night schedule + Dim now (pure, deterministic, testable without Win32 timers)
    sealed class NightSession
    {
        readonly Dictionary<string, int> scheduleSaved = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> lastSent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> dimNowSaved = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        DateTime? activeCycleId;
        DateTime? manualPausedCycleId;
        DateTime? joinCycleId, joinedAt;   // the schedule started part-way through this cycle: ease from the join time
        bool joinRequested;
        bool fullscreenPaused;
        bool catchUpPending;

        public bool DimNowActive { get; private set; }
        public bool IsFullscreenPaused => fullscreenPaused;
        public bool IsManualPaused => manualPausedCycleId != null;

        public void ResetSchedule()
        {
            scheduleSaved.Clear();
            lastSent.Clear();
            activeCycleId = null;
            manualPausedCycleId = null;
            joinCycleId = null;
            joinedAt = null;
            joinRequested = false;
            fullscreenPaused = false;
            catchUpPending = false;
        }

        // He turned the schedule on or changed its times. If the next evaluation lands in the middle of a cycle this session
        // wasn't running yet, the fade starts from the screens' current level at that moment and runs over the fade time
        // left (no jump). A cycle already running is unaffected, and so is Instant or a fade that's already over.
        public void JoinMidFade() { joinRequested = true; }

        public List<KeyValuePair<string, int>> ToggleDimNow(IReadOnlyList<DisplayInfo> displays, Settings st)
        {
            var writes = new List<KeyValuePair<string, int>>();
            if (displays == null) return writes;
            if (!DimNowActive)
            {
                dimNowSaved.Clear();
                foreach (var d in displays)
                {
                    if (d.State != BrightState.Ok || d.Key == null || d.Brightness < 0) continue;
                    dimNowSaved[d.Key] = d.Brightness;
                    int target = DimSchedule.NightTargetFor(st, d.Key);
                    if (d.Brightness != target) writes.Add(new KeyValuePair<string, int>(d.Key, target));
                }
                DimNowActive = true;
            }
            else
            {
                foreach (var d in displays)
                {
                    if (d.State != BrightState.Ok || d.Key == null) continue;
                    if (dimNowSaved.TryGetValue(d.Key, out int prev) && d.Brightness != prev)
                        writes.Add(new KeyValuePair<string, int>(d.Key, DisplayMath.Clamp(prev)));
                }
                dimNowSaved.Clear();
                DimNowActive = false;
            }
            return writes;
        }

        public void ClearDimNow()
        {
            dimNowSaved.Clear();
            DimNowActive = false;
        }

        public void NotifyManualChange(DateTime nowLocal, Settings st)
        {
            if (st == null || !st.NightDim) return;
            if (!DimSchedule.TryParseTime(st.NightStart, out int startMin)) startMin = 22 * 60;
            if (!DimSchedule.TryParseTime(st.NightEnd, out int endMin)) endMin = 7 * 60;
            var w = DimSchedule.EvaluateWindow(nowLocal, startMin, endMin, st.NightFadeMin);
            if (w.Active)
            {
                manualPausedCycleId = w.CycleId;
                fullscreenPaused = false;
                catchUpPending = false;
            }
        }

        public void ResumeManualPause()
        {
            manualPausedCycleId = null;
            lastSent.Clear();
        }

        // forceWrite: send every target even if the screen already shows it (the final value of a slider drag, so no screen is
        // left behind by a write that was replaced or lost).
        public ScheduleAction EvaluateSchedule(DateTime nowLocal, Settings st, bool isFullscreen, IReadOnlyList<DisplayInfo> displays, bool forceWrite = false)
        {
            var act = new ScheduleAction();
            if (st == null || !st.NightDim)
            {
                ResetSchedule();
                return act;
            }

            if (!DimSchedule.TryParseTime(st.NightStart, out int startMin)) startMin = 22 * 60;
            if (!DimSchedule.TryParseTime(st.NightEnd, out int endMin)) endMin = 7 * 60;
            var w = DimSchedule.EvaluateWindow(nowLocal, startMin, endMin, st.NightFadeMin);

            if (!w.Active)
            {
                // Cycle ended: restore saved day brightness if we were actively dimming (and not manually overridden)
                if (scheduleSaved.Count > 0 && manualPausedCycleId == null && !DimNowActive && displays != null)
                {
                    foreach (var d in displays)
                    {
                        if (d.State == BrightState.Ok && d.Key != null && scheduleSaved.TryGetValue(d.Key, out int dayPct))
                        {
                            if (d.Brightness != dayPct) act.Writes.Add(new KeyValuePair<string, int>(d.Key, dayPct));
                        }
                    }
                }
                scheduleSaved.Clear();
                lastSent.Clear();
                activeCycleId = null;
                manualPausedCycleId = null;
                joinCycleId = null;
                joinedAt = null;
                joinRequested = false;   // turned on outside the window: the next cycle fades normally from its start
                fullscreenPaused = false;
                catchUpPending = false;
                return act;
            }

            act.IsActive = true;
            bool newCycle = activeCycleId != w.CycleId;
            if (newCycle)
            {
                // New night cycle began: reset prior cycle state
                scheduleSaved.Clear();
                lastSent.Clear();
                activeCycleId = w.CycleId;
                fullscreenPaused = false;
                catchUpPending = false;
                if (manualPausedCycleId != null && manualPausedCycleId != w.CycleId)
                    manualPausedCycleId = null;
                if (joinCycleId != null && joinCycleId != w.CycleId) { joinCycleId = null; joinedAt = null; }
            }
            if (joinRequested)
            {
                if (newCycle) { joinCycleId = w.CycleId; joinedAt = nowLocal; }
                joinRequested = false;
            }
            double progress = DimSchedule.FadeProgress(nowLocal, w.CycleId, st.NightFadeMin, joinCycleId == w.CycleId ? joinedAt : null);

            if (DimNowActive)
            {
                act.Status = "Dim now active";
                return act;
            }

            if (manualPausedCycleId == w.CycleId)
            {
                act.CanResume = true;
                act.Status = "Paused until next cycle";
                return act;
            }

            if (st.NightFullscreen && isFullscreen)
            {
                fullscreenPaused = true;
                catchUpPending = true;
                act.Status = "Paused during fullscreen";
                return act;
            }

            if (fullscreenPaused)
                fullscreenPaused = false;

            if (displays == null) return act;

            bool anyCatchUp = false;
            foreach (var d in displays)
            {
                if (d.State != BrightState.Ok || d.Key == null || d.Brightness < 0) continue;
                if (!scheduleSaved.ContainsKey(d.Key))
                    scheduleSaved[d.Key] = d.Brightness;

                int nightTarget = DimSchedule.NightTargetFor(st, d.Key);
                int desired = DimSchedule.TargetForDisplay(scheduleSaved[d.Key], nightTarget, progress);
                int writeVal = desired;

                if (catchUpPending)
                {
                    int cur = d.Brightness;
                    int diff = cur - desired;
                    const int maxStep = 15;
                    if (Math.Abs(diff) > maxStep)
                    {
                        writeVal = DisplayMath.Clamp(cur - Math.Sign(diff) * maxStep);
                        anyCatchUp = true;
                    }
                }

                if (forceWrite || !lastSent.TryGetValue(d.Key, out int prevSent) || prevSent != writeVal)
                {
                    if (forceWrite || d.Brightness != writeVal)
                        act.Writes.Add(new KeyValuePair<string, int>(d.Key, writeVal));
                    lastSent[d.Key] = writeVal;
                }
            }
            catchUpPending = anyCatchUp;
            act.CatchingUp = anyCatchUp;
            return act;
        }
    }

    static class DdcCapabilities
    {
        static readonly Dictionary<int, string> KnownInputs = new Dictionary<int, string>
        {
            { 0x01, "VGA 1" },
            { 0x02, "VGA 2" },
            { 0x03, "DVI 1" },
            { 0x04, "DVI 2" },
            { 0x05, "Composite 1" },
            { 0x06, "Composite 2" },
            { 0x07, "S-Video 1" },
            { 0x08, "S-Video 2" },
            { 0x09, "Tuner 1" },
            { 0x0A, "Tuner 2" },
            { 0x0B, "Tuner 3" },
            { 0x0C, "Component 1" },
            { 0x0D, "Component 2" },
            { 0x0E, "Component 3" },
            { 0x0F, "DisplayPort 1" },
            { 0x10, "DisplayPort 2" },
            { 0x11, "HDMI 1" },
            { 0x12, "HDMI 2" },
            { 0x13, "HDMI 3" },
            { 0x14, "HDMI 4" },
            { 0x19, "USB-C" },
            { 0x1A, "USB-C 2" },
            { 0x1B, "USB-C" },
            { 0x1C, "USB-C 2" },
        };

        public static string InputName(int code, int fallbackIndex = 1)
        {
            if (KnownInputs.TryGetValue(code, out string name)) return name;
            return "Input " + fallbackIndex;
        }

        // Extracts the VCP 0x60 input source values from a monitor's MCCS DDC/CI capabilities string.
        // Example: "(prot(monitor)vcp(10 12 60(0F 11 12) DC(00 02)))" -> [DisplayPort 1, HDMI 1, HDMI 2]
        public static List<InputOption> ParseInputs(string capabilities)
        {
            var result = new List<InputOption>();
            if (string.IsNullOrWhiteSpace(capabilities)) return result;

            string vcpBody = ExtractBlock(capabilities, "vcp");
            if (string.IsNullOrEmpty(vcpBody)) return result;

            string values = FindVcp60Values(vcpBody);
            if (string.IsNullOrEmpty(values)) return result;

            var seen = new HashSet<int>();
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fallback = 1;
            foreach (var tok in values.Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(tok, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code)) continue;
                if (code <= 0 || code > 0xFF || !seen.Add(code)) continue;
                string name = InputName(code, fallback++);
                if (!usedNames.Add(name)) name = name + " (" + usedNames.Count + ")";
                result.Add(new InputOption { Code = code, Name = name });
            }
            return result;
        }

        static string ExtractBlock(string text, string name)
        {
            for (int i = 0; i <= text.Length - name.Length - 1; i++)
            {
                if (string.Compare(text, i, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;
                if (i > 0 && char.IsLetterOrDigit(text[i - 1])) continue;
                int j = i + name.Length;
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                if (j >= text.Length || text[j] != '(') continue;
                int depth = 0;
                int start = j + 1;
                for (int k = j; k < text.Length; k++)
                {
                    if (text[k] == '(') depth++;
                    else if (text[k] == ')')
                    {
                        depth--;
                        if (depth == 0) return text.Substring(start, k - start);
                    }
                }
            }
            return null;
        }

        static string FindVcp60Values(string vcpBody)
        {
            int i = 0;
            while (i < vcpBody.Length)
            {
                while (i < vcpBody.Length && char.IsWhiteSpace(vcpBody[i])) i++;
                if (i >= vcpBody.Length) break;
                int start = i;
                while (i < vcpBody.Length && !char.IsWhiteSpace(vcpBody[i]) && vcpBody[i] != '(' && vcpBody[i] != ')') i++;
                string token = vcpBody.Substring(start, i - start);
                while (i < vcpBody.Length && char.IsWhiteSpace(vcpBody[i])) i++;
                if (i < vcpBody.Length && vcpBody[i] == '(')
                {
                    int depth = 0;
                    int innerStart = i + 1;
                    int innerEnd = -1;
                    while (i < vcpBody.Length)
                    {
                        if (vcpBody[i] == '(') depth++;
                        else if (vcpBody[i] == ')')
                        {
                            depth--;
                            if (depth == 0) { innerEnd = i; i++; break; }
                        }
                        i++;
                    }
                    if (innerEnd > innerStart && token.Equals("60", StringComparison.OrdinalIgnoreCase))
                        return vcpBody.Substring(innerStart, innerEnd - innerStart);
                }
            }
            return null;
        }

        // ---- More display controls: VCP 0x12 Contrast, 0x87 Sharpness, 0x14 Color preset
        public const byte VcpContrast = 0x12, VcpColorPreset = 0x14, VcpSharpness = 0x87;

        static readonly Dictionary<int, string> KnownPresets = new Dictionary<int, string>
        {
            { 0x01, "sRGB" }, { 0x02, "Native" }, { 0x03, "4000K" }, { 0x04, "5000K" }, { 0x05, "6500K" },
            { 0x06, "7500K" }, { 0x07, "8200K" }, { 0x08, "9300K" }, { 0x09, "10000K" }, { 0x0A, "11500K" },
            { 0x0B, "User 1" }, { 0x0C, "User 2" }, { 0x0D, "User 3" },
        };

        public static string PresetName(int code) => KnownPresets.TryGetValue(code, out var n) ? n : null;

        // the presets to offer: the known ones from 14(...), plus the current value if the monitor is on one we skipped
        public static List<InputOption> PresetOptions(List<InputOption> parsed, int current)
        {
            var list = parsed != null ? new List<InputOption>(parsed) : new List<InputOption>();
            if (current > 0 && !list.Any(o => o.Code == current))
                list.Add(new InputOption { Code = current, Name = PresetName(current) ?? "Custom" });
            return list;
        }

        public static DisplayExtrasCaps ParseExtras(string capabilities)
        {
            var caps = new DisplayExtrasCaps();
            if (string.IsNullOrWhiteSpace(capabilities)) return caps;
            string vcpBody = ExtractBlock(capabilities, "vcp");
            if (string.IsNullOrEmpty(vcpBody)) return caps;
            var codes = ParseVcpCodes(vcpBody);
            caps.Contrast = codes.ContainsKey(VcpContrast);
            caps.Sharpness = codes.ContainsKey(VcpSharpness);
            if (codes.TryGetValue(VcpColorPreset, out string values) && !string.IsNullOrEmpty(values))
            {
                var seen = new HashSet<int>();
                foreach (int code in HexTokens(values))
                {
                    string name = PresetName(code);
                    if (name == null || !seen.Add(code)) continue;   // vendor-only codes have no clean name: skipped
                    caps.ColorPresets.Add(new InputOption { Code = code, Name = name });
                }
            }
            return caps;
        }

        // every VCP code in the vcp(...) block -> its value list (null when it has none)
        static Dictionary<int, string> ParseVcpCodes(string vcpBody)
        {
            var map = new Dictionary<int, string>();
            int i = 0;
            while (i < vcpBody.Length)
            {
                while (i < vcpBody.Length && char.IsWhiteSpace(vcpBody[i])) i++;
                if (i >= vcpBody.Length) break;
                if (vcpBody[i] == ')') { i++; continue; }
                int start = i;
                while (i < vcpBody.Length && !char.IsWhiteSpace(vcpBody[i]) && vcpBody[i] != '(' && vcpBody[i] != ')') i++;
                string token = vcpBody.Substring(start, i - start);
                int j = i;
                while (j < vcpBody.Length && char.IsWhiteSpace(vcpBody[j])) j++;
                string inner = null;
                if (j < vcpBody.Length && vcpBody[j] == '(')
                {
                    int depth = 0, innerStart = j + 1;
                    for (i = j; i < vcpBody.Length; i++)
                    {
                        if (vcpBody[i] == '(') depth++;
                        else if (vcpBody[i] == ')' && --depth == 0) { inner = vcpBody.Substring(innerStart, i - innerStart); i++; break; }
                    }
                    if (inner == null) i = vcpBody.Length;
                }
                // some monitors run codes together ("021012"): read them two hex digits at a time; a value list belongs to the last
                var parts = HexTokens(token).ToList();
                for (int k = 0; k < parts.Count; k++)
                {
                    bool last = k == parts.Count - 1;
                    if (!map.ContainsKey(parts[k]) || (last && inner != null)) map[parts[k]] = last ? inner : null;
                }
            }
            return map;
        }

        static IEnumerable<int> HexTokens(string values)
        {
            foreach (var tok in values.Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (tok.Length > 2 && tok.Length % 2 == 0 && tok.All(Uri.IsHexDigit))
                {
                    for (int k = 0; k < tok.Length; k += 2) yield return int.Parse(tok.Substring(k, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    continue;
                }
                if (tok.Length <= 2 && int.TryParse(tok, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code) && code > 0 && code <= 0xFF)
                    yield return code;
            }
        }
    }

    // which of the extra controls a monitor's capabilities string lists (parsed from the cached string, no extra query)
    sealed class DisplayExtrasCaps
    {
        public bool Contrast, Sharpness;
        public List<InputOption> ColorPresets = new List<InputOption>();
        public bool HasPresets => ColorPresets.Count >= 2;
        public bool Any => Contrast || Sharpness || HasPresets;
        public DisplayExtrasCaps Clone() => new DisplayExtrasCaps { Contrast = Contrast, Sharpness = Sharpness, ColorPresets = new List<InputOption>(ColorPresets) };
    }

    // values read when the drawer opens. Continuous ones are in percent of the monitor's reported max; -1 = not read
    sealed class DisplayExtrasValues
    {
        public int Contrast = -1, Sharpness = -1, ColorPreset = -1;
        public uint ContrastMax, SharpnessMax;
        public bool Failed;

        public static int ToPercent(uint cur, uint max) => max == 0 ? -1 : DisplayMath.Clamp((int)Math.Round(Math.Min(cur, max) * 100.0 / max));
        public static uint ToRaw(int pct, uint max) => (uint)Math.Round(DisplayMath.Clamp(pct) * max / 100.0);
    }

    static class FullscreenProbe
    {
        const int QUNS_BUSY = 2;
        const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

        [DllImport("shell32.dll")]
        static extern int SHQueryUserNotificationState(out int pquns);

        public static bool IsFullscreenActive()
        {
            try
            {
                if (SHQueryUserNotificationState(out int state) != 0) return false;
                return state == QUNS_BUSY || state == QUNS_RUNNING_D3D_FULL_SCREEN;
            }
            catch { return false; }
        }
    }
}

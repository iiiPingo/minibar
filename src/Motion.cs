using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Minibar
{
    interface IMotionItem
    {
        Control Owner { get; }
        bool Step(float dt);
        void Flush();
    }

    // Critically-damped spring + quintic ease-out scheduler.
    // Strictly 0% CPU when idle or hidden: timer stops and timeEndPeriod(1) releases immediately when active count hits 0.
    static class Motion
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);
        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        static bool smoothUi = true;
        static bool periodActive;
        static long lastSpiTick = long.MinValue / 2;
        static bool cachedSpi = true;

        static readonly List<IMotionItem> active = new List<IMotionItem>();
        static readonly HashSet<Control> dirtyControls = new HashSet<Control>();
        static readonly Stopwatch clock = new Stopwatch();
        static Timer timer;
        static long lastTickTicks;

        // Test hooks (sandboxed unit tests can inspect exact timer & period pairing without Win32 side effects)
        public static bool? ClientAreaAnimationOverride { get; set; }
        public static int BeginPeriodCount { get; private set; }
        public static int EndPeriodCount { get; private set; }
        public static bool IsPeriodActive => periodActive;
        public static bool IsTimerRunning => timer != null && timer.Enabled;
        public static int ActiveCount => active.Count;

        static Motion()
        {
            Application.ApplicationExit += (o, e) => Shutdown();
            AppDomain.CurrentDomain.ProcessExit += (o, e) => ReleasePeriod();
        }

        public static bool SmoothUi
        {
            get => smoothUi;
            set
            {
                if (smoothUi == value) return;
                smoothUi = value;
                if (!value) FlushAll();
            }
        }

        public static bool IsClientAreaAnimationEnabled()
        {
            if (ClientAreaAnimationOverride.HasValue) return ClientAreaAnimationOverride.Value;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return true;
            long now = Environment.TickCount;
            if (unchecked(now - lastSpiTick) >= 0 && unchecked(now - lastSpiTick) < 2000) return cachedSpi;
            lastSpiTick = now;
            try
            {
                int val = 1;
                if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref val, 0))
                    cachedSpi = val != 0;
            }
            catch { cachedSpi = true; }
            return cachedSpi;
        }

        public static bool EffectiveEnabled => smoothUi && IsClientAreaAnimationEnabled();

        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        // Quintic ease-out: 1 - (1 - t)^5
        public static float QuinticOut(float t)
        {
            t = Clamp01(t);
            float u = 1f - t;
            return 1f - u * u * u * u * u;
        }

        public static bool CanAnimateOwner(Control c)
        {
            if (!EffectiveEnabled) return false;
            if (c == null) return true;
            if (c.IsDisposed || !c.IsHandleCreated || !c.Visible) return false;
            var f = c.FindForm();
            if (f != null && (f.IsDisposed || !f.Visible || f.WindowState == FormWindowState.Minimized || f.Left <= -3000))
                return false;
            return true;
        }

        internal static void Register(IMotionItem item)
        {
            if (item == null || active.Contains(item)) return;
            active.Add(item);
            EnsureRunning();
        }

        internal static void Unregister(IMotionItem item)
        {
            if (item == null) return;
            if (active.Remove(item) && active.Count == 0)
                StopScheduler();
        }

        static void EnsureRunning()
        {
            if (active.Count == 0) return;
            AcquirePeriod();
            if (timer == null)
            {
                timer = new Timer { Interval = 8 }; // ~120 fps while active
                timer.Tick += (o, e) => Tick();
            }
            if (!timer.Enabled)
            {
                if (!clock.IsRunning) clock.Start();
                lastTickTicks = clock.ElapsedTicks;
                timer.Start();
            }
        }

        static void StopScheduler()
        {
            if (timer != null && timer.Enabled) timer.Stop();
            clock.Stop();
            ReleasePeriod();
        }

        static void AcquirePeriod()
        {
            if (periodActive) return;
            periodActive = true;
            BeginPeriodCount++;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try { timeBeginPeriod(1); } catch { }
            }
        }

        static void ReleasePeriod()
        {
            if (!periodActive) return;
            periodActive = false;
            EndPeriodCount++;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try { timeEndPeriod(1); } catch { }
            }
        }

        public static void ResetCountersForTest()
        {
            FlushAll();
            BeginPeriodCount = 0;
            EndPeriodCount = 0;
        }

        static void Tick()
        {
            if (active.Count == 0 || !EffectiveEnabled)
            {
                FlushAll();
                return;
            }
            long now = clock.ElapsedTicks;
            float dt = (float)((now - lastTickTicks) / (double)Stopwatch.Frequency);
            lastTickTicks = now;
            if (dt <= 0f) dt = 0.001f;
            else if (dt > 0.05f) dt = 0.05f; // dt-clamped so a stall never overshoots

            StepManual(dt);
        }

        // Exposed so unit tests can step exact dt slices deterministically without sleeping
        public static void StepManual(float dt)
        {
            if (dt <= 0f) return;
            if (dt > 0.05f) dt = 0.05f;
            dirtyControls.Clear();

            for (int i = active.Count - 1; i >= 0; i--)
            {
                var item = active[i];
                var owner = item.Owner;
                if (!EffectiveEnabled || (owner != null && !CanAnimateOwner(owner)))
                {
                    item.Flush();
                    if (i < active.Count && ReferenceEquals(active[i], item)) active.RemoveAt(i);
                    if (owner != null && !owner.IsDisposed && owner.IsHandleCreated) dirtyControls.Add(owner);
                    continue;
                }
                bool keepGoing = item.Step(dt);
                if (owner != null && !owner.IsDisposed && owner.IsHandleCreated) dirtyControls.Add(owner);
                if (!keepGoing && i < active.Count && ReferenceEquals(active[i], item))
                    active.RemoveAt(i);
            }

            foreach (var c in dirtyControls)
            {
                try { if (!c.IsDisposed && c.IsHandleCreated) c.Invalidate(); } catch { }
            }
            dirtyControls.Clear();

            if (active.Count == 0)
                StopScheduler();
        }

        public static void FlushAll()
        {
            dirtyControls.Clear();
            var copy = active.ToArray();
            active.Clear();
            StopScheduler();
            foreach (var item in copy)
            {
                var owner = item.Owner;
                item.Flush();
                if (owner != null && !owner.IsDisposed && owner.IsHandleCreated)
                    dirtyControls.Add(owner);
            }
            foreach (var c in dirtyControls)
            {
                try { if (!c.IsDisposed && c.IsHandleCreated) c.Invalidate(); } catch { }
            }
            dirtyControls.Clear();
        }

        public static void StopForWindow(Control root)
        {
            if (root == null) return;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var item = active[i];
                if (IsSelfOrChild(root, item.Owner))
                {
                    active.RemoveAt(i);
                    item.Flush();
                }
            }
            if (active.Count == 0)
                StopScheduler();
        }

        static bool IsSelfOrChild(Control root, Control candidate)
        {
            for (var c = candidate; c != null; c = c.Parent)
                if (ReferenceEquals(c, root)) return true;
            return false;
        }

        static void Shutdown()
        {
            active.Clear();
            if (timer != null) { timer.Stop(); timer.Dispose(); timer = null; }
            clock.Stop();
            ReleasePeriod();
        }
    }

    // Critically-damped analytical spring: exact ODE step (zero overshoot, dt-clamped, live velocity preserved on retarget).
    // Safe to call from OnPaint: retargeting to the same value is a no-op; first read snaps without animating from 0.
    sealed class SpringFloat : IMotionItem
    {
        readonly float omega;
        readonly float epsilon;
        bool initialized;
        Control owner;

        public float Value { get; private set; }
        public float Velocity { get; private set; }
        public float Target { get; private set; }
        public bool IsAnimating { get; private set; }
        public Control Owner => owner;

        public SpringFloat(float angularFreq = 28f, float settleEpsilon = 0.002f)
        {
            omega = Math.Max(4f, angularFreq);
            epsilon = Math.Max(0.0001f, settleEpsilon);
        }

        public void Snap(float v)
        {
            initialized = true;
            Value = Target = v;
            Velocity = 0f;
            if (IsAnimating)
            {
                IsAnimating = false;
                Motion.Unregister(this);
            }
        }

        public float Update(float target, Control host = null, bool forceAnimate = false)
        {
            if (host != null) owner = host;
            if (!initialized)
            {
                initialized = true;
                Value = Target = target;
                Velocity = 0f;
                return Value;
            }
            if (Math.Abs(Target - target) <= epsilon * 0.1f)
            {
                if (!forceAnimate && !Motion.CanAnimateOwner(owner) && IsAnimating)
                    Snap(target);
                return Value;
            }
            Target = target;
            if (!forceAnimate && !Motion.CanAnimateOwner(owner))
            {
                Snap(target);
                return Value;
            }
            if (Math.Abs(Value - Target) <= epsilon && Math.Abs(Velocity) <= epsilon * omega)
            {
                Snap(target);
                return Value;
            }
            if (!IsAnimating)
            {
                IsAnimating = true;
                Motion.Register(this);
            }
            return Value;
        }

        public bool Step(float dt)
        {
            dt = Math.Max(0.0001f, Math.Min(0.05f, dt));
            float x = Value - Target;
            float v = Velocity;
            float exp = (float)Math.Exp(-omega * dt);
            float c = v + omega * x;
            float nx = (x + c * dt) * exp;
            float nv = (v - c * omega * dt) * exp;

            if (Math.Abs(nx) <= epsilon && Math.Abs(nv) <= epsilon * omega)
            {
                Value = Target;
                Velocity = 0f;
                IsAnimating = false;
                return false;
            }
            Value = Target + nx;
            Velocity = nv;
            return true;
        }

        public void Flush()
        {
            Value = Target;
            Velocity = 0f;
            IsAnimating = false;
        }
    }

    // Quintic ease-out tween (~180ms popups/overlays, ~130ms hover, ~80ms press).
    // Safe to call from OnPaint: retargeting to the same target never resets progress; mid-flight retargeting starts from live Value.
    sealed class TweenFloat : IMotionItem
    {
        float from;
        float elapsedMs;
        float durationMs = 130f;
        bool initialized;
        Control owner;
        public Action<float> OnStep { get; set; }
        public Action OnDone { get; set; }

        public float Value { get; private set; }
        public float Target { get; private set; }
        public bool IsAnimating { get; private set; }
        public Control Owner => owner;

        public TweenFloat(float defaultMs = 130f)
        {
            durationMs = Math.Max(16f, defaultMs);
        }

        public void Snap(float v)
        {
            initialized = true;
            from = Value = Target = v;
            elapsedMs = durationMs;
            if (IsAnimating)
            {
                IsAnimating = false;
                Motion.Unregister(this);
            }
        }

        public void Start(float startValue, float targetValue, float ms, Control host = null, bool forceAnimate = false)
        {
            if (host != null) owner = host;
            initialized = true;
            durationMs = Math.Max(16f, ms);
            if (!forceAnimate && !Motion.CanAnimateOwner(owner))
            {
                Snap(targetValue);
                OnStep?.Invoke(Value);
                OnDone?.Invoke();
                return;
            }
            from = Value = startValue;
            Target = targetValue;
            elapsedMs = 0f;
            if (Math.Abs(Target - from) <= 0.0005f)
            {
                Snap(targetValue);
                OnStep?.Invoke(Value);
                OnDone?.Invoke();
                return;
            }
            if (!IsAnimating)
            {
                IsAnimating = true;
                Motion.Register(this);
            }
        }

        public float Update(float target, float ms = 0f, Control host = null, bool forceAnimate = false)
        {
            if (host != null) owner = host;
            if (ms > 0f) durationMs = ms;
            if (!initialized)
            {
                initialized = true;
                from = Value = Target = target;
                elapsedMs = durationMs;
                return Value;
            }
            if (Math.Abs(Target - target) <= 0.0005f)
            {
                if (!forceAnimate && !Motion.CanAnimateOwner(owner) && IsAnimating)
                    Snap(target);
                return Value;
            }
            if (!forceAnimate && !Motion.CanAnimateOwner(owner))
            {
                Snap(target);
                return Value;
            }
            from = Value;
            Target = target;
            elapsedMs = 0f;
            if (!IsAnimating)
            {
                IsAnimating = true;
                Motion.Register(this);
            }
            return Value;
        }

        public bool Step(float dt)
        {
            elapsedMs += dt * 1000f;
            float t = Motion.Clamp01(elapsedMs / Math.Max(1f, durationMs));
            float eased = Motion.QuinticOut(t);
            Value = from + (Target - from) * eased;
            OnStep?.Invoke(Value);
            if (t >= 1f)
            {
                Value = Target;
                IsAnimating = false;
                var done = OnDone;
                done?.Invoke();
                return false;
            }
            return true;
        }

        public void Flush()
        {
            bool was = IsAnimating;
            Value = Target;
            elapsedMs = durationMs;
            IsAnimating = false;
            if (was)
            {
                OnStep?.Invoke(Value);
                OnDone?.Invoke();
            }
        }
    }
}

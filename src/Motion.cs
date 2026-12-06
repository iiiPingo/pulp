using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pulp
{
    // Critically-damped spring for 120fps UI motion (unconditionally stable, zero overshoot, momentum-preserving).
    struct SpringFloat
    {
        public float Value;
        public float Velocity;
        public float Target;
        public float Omega;
        public float DampingRatio;

        public SpringFloat(float initial, float omega = 22f, float dampingRatio = 1f)
        {
            Value = initial;
            Target = initial;
            Velocity = 0f;
            Omega = omega > 0f ? omega : 22f;
            DampingRatio = dampingRatio > 0.05f ? dampingRatio : 1f;
        }

        public bool Step(float dtSeconds, float epsilon = 0.002f)
        {
            if (dtSeconds <= 0f) return !IsSettled(epsilon);
            float dt = Math.Min(dtSeconds, 0.05f);
            float w = Omega > 0f ? Omega : 22f;
            float zeta = DampingRatio > 0.05f ? DampingRatio : 1f;
            float x0 = Value - Target;
            float v0 = Velocity;
            float x, v;
            if (zeta >= 0.999f)
            {
                float e = (float)Math.Exp(-w * dt);
                float c = v0 + w * x0;
                x = (x0 + c * dt) * e;
                v = (v0 - c * w * dt) * e;
            }
            else
            {
                float wd = w * (float)Math.Sqrt(1f - zeta * zeta);
                float e = (float)Math.Exp(-zeta * w * dt);
                float cos = (float)Math.Cos(wd * dt);
                float sin = (float)Math.Sin(wd * dt);
                float b = (v0 + zeta * w * x0) / wd;
                x = e * (x0 * cos + b * sin);
                v = e * ((b * wd - zeta * w * x0) * cos - (x0 * wd + zeta * w * b) * sin);
            }
            Value = Target + x;
            Velocity = v;
            if (Math.Abs(x) <= epsilon && Math.Abs(v) <= epsilon * 4f)
            {
                Value = Target;
                Velocity = 0f;
                return false;
            }
            return true;
        }

        public bool IsSettled(float epsilon = 0.002f) =>
            Math.Abs(Value - Target) <= epsilon && Math.Abs(Velocity) <= epsilon * 4f;

        public void Snap(float value)
        {
            Value = value;
            Target = value;
            Velocity = 0f;
        }
    }

    // Shared ~120fps animation engine. Runs ONLY while at least one animation is active and SmoothUi + OS animations
    // are enabled. Pairs timeBeginPeriod(1) / timeEndPeriod(1) cleanly so resting CPU usage is strictly 0%.
    static class Motion
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint uPeriod);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint uPeriod);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out bool pvParam, uint fWinIni);
        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        sealed class Track
        {
            public object Owner;
            public string Key;
            public bool IsSpring;
            public SpringFloat Spring;
            public float From, To, Current;
            public double ElapsedMs, DurationMs;
            public bool Active;
            public Action<float> OnUpdate;
            public Action OnComplete;
        }

        struct TrackKey : IEquatable<TrackKey>
        {
            public readonly object Owner;
            public readonly string Key;
            public TrackKey(object owner, string key) { Owner = owner; Key = key; }
            public bool Equals(TrackKey other) => ReferenceEquals(Owner, other.Owner) && string.Equals(Key, other.Key, StringComparison.Ordinal);
            public override bool Equals(object obj) => obj is TrackKey k && Equals(k);
            public override int GetHashCode() => ((Owner != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Owner) : 0) * 397) ^ (Key != null ? Key.GetHashCode() : 0);
        }

        static readonly Dictionary<TrackKey, Track> tracks = new Dictionary<TrackKey, Track>();
        static readonly Stopwatch clock = new Stopwatch();
        static Timer timer;
        static long lastTicks;
        static bool smoothUi = true;
        static bool periodActive;
        static bool hookRegistered;

        // Test seam: override OS SPI_GETCLIENTAREAANIMATION without touching Windows settings.
        public static bool? SystemAnimationsOverride { get; set; }
        // Test seam: suppress WinForms Timer creation in headless console unit tests.
        public static bool Headless { get; set; }

        public static bool SmoothUiEnabled
        {
            get => smoothUi;
            set
            {
                if (smoothUi == value) return;
                smoothUi = value;
                if (!smoothUi) FlushAll();
            }
        }

        public static bool SystemAnimationsEnabled()
        {
            if (SystemAnimationsOverride.HasValue) return SystemAnimationsOverride.Value;
            try { return SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out bool enabled, 0) ? enabled : true; }
            catch { return true; }
        }

        public static bool EffectiveEnabled => smoothUi && SystemAnimationsEnabled();

        public static int ActiveCount
        {
            get
            {
                int n = 0;
                foreach (var t in tracks.Values) if (t.Active) n++;
                return n;
            }
        }

        public static bool TimerPeriodActive => periodActive;
        public static bool TimerRunning => timer != null && timer.Enabled;

        public static float EaseOutQuint(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float u = 1f - t;
            float u2 = u * u;
            return 1f - u2 * u2 * u;
        }

        public static float Get(object owner, string key, float fallback = 0f)
        {
            if (tracks.TryGetValue(new TrackKey(owner, key), out var tr)) return tr.Current;
            return fallback;
        }

        public static bool Has(object owner, string key) => tracks.ContainsKey(new TrackKey(owner, key));

        public static void Snap(object owner, string key, float value)
        {
            var tk = new TrackKey(owner, key);
            if (!tracks.TryGetValue(tk, out var tr))
            {
                tr = new Track { Owner = owner, Key = key };
                tracks[tk] = tr;
            }
            tr.IsSpring = false;
            tr.From = tr.To = tr.Current = value;
            tr.Spring.Snap(value);
            tr.Active = false;
            tr.OnComplete = null;
            SyncTimer();
        }

        // Quintic ease-out tween. Calling with the same target never resets an already-running animation.
        public static float To(object owner, string key, float target, double durationMs, Action<float> onUpdate = null, Action onComplete = null, float? initial = null)
        {
            var tk = new TrackKey(owner, key);
            bool existed = tracks.TryGetValue(tk, out var tr);
            if (!existed)
            {
                float start = initial ?? target;
                tr = new Track { Owner = owner, Key = key, From = start, To = start, Current = start, Spring = new SpringFloat(start) };
                tracks[tk] = tr;
            }
            if (onUpdate != null) tr.OnUpdate = onUpdate;

            if (!EffectiveEnabled || durationMs <= 0)
            {
                tr.IsSpring = false;
                tr.From = tr.To = tr.Current = target;
                tr.Spring.Snap(target);
                tr.Active = false;
                tr.OnComplete = null;
                SyncTimer();
                onComplete?.Invoke();
                return tr.Current;
            }

            // Same target: never reset an already-running or already-settled animation (safe inside OnPaint).
            if (!tr.IsSpring && Math.Abs(tr.To - target) < 0.0005f)
            {
                if (onComplete != null && tr.Active) tr.OnComplete = onComplete;
                return tr.Current;
            }
            if (Math.Abs(tr.Current - target) < 0.0005f)
            {
                tr.IsSpring = false;
                tr.From = tr.To = tr.Current = target;
                tr.Active = false;
                tr.OnComplete = null;
                SyncTimer();
                onComplete?.Invoke();
                return tr.Current;
            }

            tr.IsSpring = false;
            tr.From = tr.Current;
            tr.To = target;
            tr.ElapsedMs = 0;
            tr.DurationMs = durationMs;
            tr.Active = true;
            tr.OnComplete = onComplete;
            SyncTimer();
            return tr.Current;
        }

        // Spring animation (critically damped by default; optional dampingRatio < 1 for subtle bounce such as accent swatches).
        // Calling with the same target never resets velocity or restarts the spring.
        public static float SpringTo(object owner, string key, float target, float omega = 22f, Action<float> onUpdate = null, Action onComplete = null, float? initial = null, float dampingRatio = 1f)
        {
            var tk = new TrackKey(owner, key);
            bool existed = tracks.TryGetValue(tk, out var tr);
            if (!existed)
            {
                float start = initial ?? target;
                tr = new Track { Owner = owner, Key = key, IsSpring = true, Current = start, To = start, Spring = new SpringFloat(start, omega, dampingRatio) };
                tracks[tk] = tr;
            }
            if (onUpdate != null) tr.OnUpdate = onUpdate;

            if (!EffectiveEnabled)
            {
                tr.IsSpring = true;
                tr.From = tr.To = tr.Current = target;
                tr.Spring.Snap(target);
                tr.Active = false;
                tr.OnComplete = null;
                SyncTimer();
                onComplete?.Invoke();
                return tr.Current;
            }

            if (tr.IsSpring && Math.Abs(tr.Spring.Target - target) < 0.0005f && Math.Abs(tr.Spring.Omega - omega) < 0.01f && Math.Abs(tr.Spring.DampingRatio - dampingRatio) < 0.01f)
            {
                if (onComplete != null && tr.Active) tr.OnComplete = onComplete;
                return tr.Current;
            }

            if (!tr.IsSpring) tr.Spring = new SpringFloat(tr.Current, omega, dampingRatio);
            else
            {
                tr.Spring.Omega = omega > 0f ? omega : 22f;
                tr.Spring.DampingRatio = dampingRatio > 0.05f ? dampingRatio : 1f;
            }

            tr.IsSpring = true;
            tr.To = target;
            tr.Spring.Target = target;
            if (tr.Spring.IsSettled())
            {
                tr.Current = target;
                tr.Spring.Snap(target);
                tr.Active = false;
                tr.OnComplete = null;
                SyncTimer();
                onComplete?.Invoke();
                return tr.Current;
            }
            tr.Active = true;
            tr.OnComplete = onComplete;
            SyncTimer();
            return tr.Current;
        }

        public static void CancelOwner(object owner, bool snapToTarget = false)
        {
            if (owner == null) return;
            var remove = new List<TrackKey>();
            foreach (var kv in tracks)
            {
                if (!ReferenceEquals(kv.Key.Owner, owner)) continue;
                if (snapToTarget)
                {
                    kv.Value.Current = kv.Value.To;
                    kv.Value.Spring.Snap(kv.Value.To);
                    kv.Value.Active = false;
                    kv.Value.OnComplete = null;
                }
                else remove.Add(kv.Key);
            }
            foreach (var k in remove) tracks.Remove(k);
            SyncTimer();
        }

        // Immediately snap every active animation to its target and stop the timer + release timeBeginPeriod(1).
        public static void FlushAll()
        {
            var updates = new List<Tuple<Action<float>, float>>();
            var completes = new List<Action>();
            foreach (var tr in tracks.Values)
            {
                if (!tr.Active) continue;
                tr.Current = tr.To;
                tr.Spring.Snap(tr.To);
                tr.Active = false;
                if (tr.OnUpdate != null) updates.Add(Tuple.Create(tr.OnUpdate, tr.Current));
                if (tr.OnComplete != null) { completes.Add(tr.OnComplete); tr.OnComplete = null; }
            }
            SyncTimer();
            foreach (var u in updates) try { u.Item1(u.Item2); } catch (Exception ex) { Log.Crash(ex); }
            foreach (var c in completes) try { c(); } catch (Exception ex) { Log.Crash(ex); }
        }

        public static void ClearForTest()
        {
            tracks.Clear();
            SyncTimer();
        }

        public static void StepForTest(double dtMs) => Step(dtMs);

        static void Tick()
        {
            if (!EffectiveEnabled) { FlushAll(); return; }
            long now = clock.ElapsedTicks;
            double dtMs = lastTicks == 0 ? 8.333 : (now - lastTicks) * 1000.0 / Stopwatch.Frequency;
            lastTicks = now;
            if (dtMs <= 0) dtMs = 1.0;
            if (dtMs > 50.0) dtMs = 50.0;
            Step(dtMs);
        }

        static void Step(double dtMs)
        {
            if (tracks.Count == 0) { SyncTimer(); return; }
            var snapshot = new List<Track>(tracks.Values);
            var updates = new List<Tuple<Action<float>, float>>();
            var completes = new List<Action>();
            float dtSec = (float)(dtMs / 1000.0);

            foreach (var tr in snapshot)
            {
                if (!tr.Active) continue;
                if (tr.IsSpring)
                {
                    bool still = tr.Spring.Step(dtSec);
                    tr.Current = tr.Spring.Value;
                    tr.Active = still;
                }
                else
                {
                    tr.ElapsedMs += dtMs;
                    float p = tr.DurationMs > 0 ? (float)(tr.ElapsedMs / tr.DurationMs) : 1f;
                    if (p >= 1f)
                    {
                        tr.Current = tr.To;
                        tr.Active = false;
                    }
                    else
                    {
                        tr.Current = tr.From + (tr.To - tr.From) * EaseOutQuint(p);
                    }
                }
                if (tr.OnUpdate != null) updates.Add(Tuple.Create(tr.OnUpdate, tr.Current));
                if (!tr.Active && tr.OnComplete != null)
                {
                    completes.Add(tr.OnComplete);
                    tr.OnComplete = null;
                }
            }

            SyncTimer();
            foreach (var u in updates) try { u.Item1(u.Item2); } catch (Exception ex) { Log.Crash(ex); }
            foreach (var c in completes) try { c(); } catch (Exception ex) { Log.Crash(ex); }
        }

        static void SyncTimer()
        {
            bool need = EffectiveEnabled && ActiveCount > 0;
            if (need)
            {
                if (!hookRegistered)
                {
                    hookRegistered = true;
                    AppDomain.CurrentDomain.ProcessExit += (o, e) => ReleasePeriod();
                }
                AcquirePeriod();
                if (!clock.IsRunning) clock.Start();
                if (!Headless)
                {
                    if (timer == null)
                    {
                        timer = new Timer { Interval = 8 };
                        timer.Tick += (o, e) => { try { Tick(); } catch (Exception ex) { Log.Crash(ex); } };
                    }
                    if (!timer.Enabled)
                    {
                        lastTicks = clock.ElapsedTicks;
                        timer.Start();
                    }
                }
            }
            else
            {
                if (timer != null && timer.Enabled) timer.Stop();
                lastTicks = 0;
                ReleasePeriod();
            }
        }

        static void AcquirePeriod()
        {
            if (periodActive) return;
            try { timeBeginPeriod(1); } catch { }
            periodActive = true;
        }

        static void ReleasePeriod()
        {
            if (!periodActive) return;
            periodActive = false;
            try { timeEndPeriod(1); } catch { }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace Tempo.Core
{
    /// <summary>Runs macros. Each running macro gets its own background thread with precise timing.</summary>
    public sealed class MacroEngine
    {
        private sealed class Runner
        {
            public Macro Source;
            public CancellationTokenSource Cts;
            public Thread Thread;
        }

        private readonly ConcurrentDictionary<Guid, Runner> _running = new();
        private readonly Random _rng = new();

        /// <summary>Raised on a background thread when a macro starts (true) or stops (false).</summary>
        public event Action<Macro, bool> RunningChanged;

        public bool IsRunning(Macro m) => _running.ContainsKey(m.Id);
        public int RunningCount => _running.Count;

        public void Toggle(Macro m)
        {
            if (IsRunning(m)) Stop(m); else Start(m);
        }

        /// <param name="testOnce">Run a single pass (or a couple of seconds for a clicker) regardless of settings.</param>
        public void Start(Macro m, bool testOnce = false)
        {
            if (IsRunning(m)) return;
            // Take a frozen copy so edits in the window can't disturb a running macro.
            var snap = Storage.CloneMacro(m);
            var r = new Runner { Source = m, Cts = new CancellationTokenSource() };
            if (!_running.TryAdd(m.Id, r)) return;
            // Optional time limit: the macro stops itself (and lets go of any held keys) after N seconds.
            if (snap.StopAfterTime && !testOnce) r.Cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(snap.LimitSeconds, 1, 24 * 3600)));
            r.Thread = new Thread(() => Run(r, snap, testOnce)) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Macro " + m.Name };
            RunningChanged?.Invoke(m, true);
            r.Thread.Start();
        }

        public void Stop(Macro m)
        {
            if (_running.TryGetValue(m.Id, out var r)) r.Cts.Cancel();
        }

        public void StopAll()
        {
            foreach (var r in _running.Values.ToList()) r.Cts.Cancel();
        }

        private void Run(Runner r, Macro m, bool testOnce)
        {
            var ct = r.Cts.Token;
            var held = new HashSet<int>();     // keys this macro is holding, released on stop
            var heldMouse = new HashSet<MouseBtn>();
            try
            {
                if (m.Kind == MacroKind.Clicker) RunClicker(m, ct, testOnce, heldMouse);
                else RunSequence(m, ct, testOnce, held, heldMouse);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.WriteLine(ex); }
            finally
            {
                // Never leave a key or button stuck down.
                foreach (var vk in held) InputSender.Key(vk, false);
                foreach (var b in heldMouse) InputSender.MouseButton(b, false);
                _running.TryRemove(m.Id, out _);
                RunningChanged?.Invoke(r.Source, false);
            }
        }

        private void RunClicker(Macro m, CancellationToken ct, bool testOnce, HashSet<MouseBtn> heldMouse)
        {
            double interval = 1000.0 / Math.Clamp(m.Cps, Macro.MinCps, Macro.MaxCps);
            // Short press so games register it, but never longer than half the interval.
            double hold = Math.Min(10, interval / 2.0);
            long count = 0;
            var testUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2;
            var next = Stopwatch.GetTimestamp();
            while (!ct.IsCancellationRequested)
            {
                if (m.ClickAtPoint) InputSender.MoveTo(m.ClickX, m.ClickY);
                InputSender.MouseButton(m.ClickButton, true);
                heldMouse.Add(m.ClickButton);
                if (hold >= 1) Timing.Wait(hold, ct);
                InputSender.MouseButton(m.ClickButton, false);
                heldMouse.Remove(m.ClickButton);
                count++;
                if (m.StopAfterCount && count >= m.ClickCount) break;
                if (testOnce && Stopwatch.GetTimestamp() > testUntil) break;

                // Schedule against an absolute clock so the rate stays accurate over time.
                double wait = Jitter(m, interval);
                next += (long)(wait * Stopwatch.Frequency / 1000.0);
                long now = Stopwatch.GetTimestamp();
                if (next < now) next = now; // fell behind (very high rates): don't try to catch up in a burst
                Timing.WaitUntil(next, ct);
            }
        }

        private void RunSequence(Macro m, CancellationToken ct, bool testOnce, HashSet<int> held, HashSet<MouseBtn> heldMouse)
        {
            if (m.Steps.Count == 0) return;
            int pass = 0;
            while (!ct.IsCancellationRequested)
            {
                foreach (var s in m.Steps)
                {
                    ct.ThrowIfCancellationRequested();
                    Execute(s, ct, held, heldMouse);
                    Timing.Wait(Jitter(m, s.DelayMs), ct);
                }
                pass++;
                bool finished = testOnce || m.Repeat == RepeatMode.Once || (m.Repeat == RepeatMode.Times && pass >= Math.Max(1, m.RepeatCount));
                // A "hold down until stopped" step keeps its key held: stay running until the user stops the macro.
                if (finished && !testOnce && (held.Count > 0 || heldMouse.Count > 0)) ct.WaitHandle.WaitOne();
                if (testOnce) break;
                if (m.Repeat == RepeatMode.Once) break;
                if (m.Repeat == RepeatMode.Times && pass >= Math.Max(1, m.RepeatCount)) break;
                if (m.Steps.All(s => s.DelayMs <= 0)) Thread.Sleep(1); // safety: never spin a zero-delay loop at 100% CPU
            }
        }

        private double Jitter(Macro m, double ms)
        {
            if (!m.Jitter || ms <= 0) return ms;
            lock (_rng) return ms * (1.0 + (_rng.NextDouble() * 0.3 - 0.15));
        }

        private const double ClickHoldMs = 12;
        private const double KeyHoldMs = 30;

        private static void Execute(Step s, CancellationToken ct, HashSet<int> held, HashSet<MouseBtn> heldMouse)
        {
            switch (s.Type)
            {
                case StepType.Click:
                    if (s.AtPoint) InputSender.MoveTo(s.X, s.Y);
                    switch (s.ClickAction)
                    {
                        case ClickAction.Down:
                            InputSender.MouseButton(s.Button, true); heldMouse.Add(s.Button); break;
                        case ClickAction.Up:
                            InputSender.MouseButton(s.Button, false); heldMouse.Remove(s.Button); break;
                        case ClickAction.HoldFor:
                            InputSender.MouseButton(s.Button, true); heldMouse.Add(s.Button);
                            try { Timing.Wait(Math.Max(1, s.HoldMs), ct); }
                            finally { InputSender.MouseButton(s.Button, false); heldMouse.Remove(s.Button); }
                            break;
                        case ClickAction.DoubleClick:
                            Click(s.Button, ct); Timing.Wait(40, ct); Click(s.Button, ct); break;
                        default:
                            Click(s.Button, ct); break;
                    }
                    break;
                case StepType.Key:
                    switch (s.KeyAction)
                    {
                        case KeyAction.Down: InputSender.Key(s.Vk, true); held.Add(s.Vk); break;
                        case KeyAction.HoldFor:
                            InputSender.Key(s.Vk, true); held.Add(s.Vk);
                            try { Timing.Wait(Math.Max(1, s.HoldMs), ct); }
                            finally { InputSender.Key(s.Vk, false); held.Remove(s.Vk); }
                            break;
                        case KeyAction.Up: InputSender.Key(s.Vk, false); held.Remove(s.Vk); break;
                        default:
                            InputSender.Key(s.Vk, true);
                            held.Add(s.Vk);
                            try { Timing.Wait(KeyHoldMs, ct); }
                            finally { InputSender.Key(s.Vk, false); held.Remove(s.Vk); }
                            break;
                    }
                    break;
                case StepType.Move:
                    InputSender.MoveTo(s.X, s.Y);
                    break;
                case StepType.Drag:
                    {
                        int sx, sy;
                        if (s.DragFromCursor) (sx, sy) = InputSender.CursorPos();
                        else { sx = s.X; sy = s.Y; InputSender.MoveTo(sx, sy); Timing.Wait(15, ct); }
                        InputSender.MouseButton(s.Button, true);
                        heldMouse.Add(s.Button);
                        try
                        {
                            int steps = Math.Max(1, Math.Max(1, s.DragMs) / 10);
                            for (int i = 1; i <= steps; i++)
                            {
                                double t = (double)i / steps;
                                InputSender.MoveTo((int)Math.Round(sx + (s.X2 - sx) * t), (int)Math.Round(sy + (s.Y2 - sy) * t));
                                Timing.Wait(Math.Max(1, s.DragMs) / (double)steps, ct);
                            }
                            Timing.Wait(15, ct);
                        }
                        finally
                        {
                            InputSender.MouseButton(s.Button, false);
                            heldMouse.Remove(s.Button);
                        }
                    }
                    break;
                case StepType.Scroll:
                    InputSender.Wheel(s.Scroll);
                    break;
                case StepType.Wait:
                    break;
                case StepType.Text:
                    foreach (char c in (s.Text ?? "").Replace("\r\n", "\n"))
                    {
                        ct.ThrowIfCancellationRequested();
                        var (vk, shift, uni) = InputSender.CharKey(c);
                        if (uni) { InputSender.Unicode(c, true); InputSender.Unicode(c, false); }
                        else
                        {
                            if (shift) { InputSender.Key(0xA0, true); held.Add(0xA0); }
                            InputSender.Key(vk, true); held.Add(vk);
                            try { Timing.Wait(12, ct); }
                            finally
                            {
                                InputSender.Key(vk, false); held.Remove(vk);
                                if (shift) { InputSender.Key(0xA0, false); held.Remove(0xA0); }
                            }
                        }
                        Timing.Wait(18, ct);
                    }
                    if (s.TextEnter) { InputSender.Key(0x0D, true); Timing.Wait(25, ct); InputSender.Key(0x0D, false); }
                    break;
            }
        }

        private static void Click(MouseBtn b, CancellationToken ct)
        {
            InputSender.MouseButton(b, true);
            try { Timing.Wait(ClickHoldMs, ct); }
            finally { InputSender.MouseButton(b, false); }
        }
    }

    /// <summary>Accurate waits: sleeps for most of the time, then spins for the last ~1.5 ms.</summary>
    public static class Timing
    {
        public static void Wait(double ms, CancellationToken ct)
        {
            if (ms <= 0) { ct.ThrowIfCancellationRequested(); return; }
            WaitUntil(Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000.0), ct);
        }

        public static void WaitUntil(long target, CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                long remaining = target - Stopwatch.GetTimestamp();
                if (remaining <= 0) return;
                double remMs = remaining * 1000.0 / Stopwatch.Frequency;
                if (remMs > 2.0)
                {
                    // WaitOne returns early if the macro is cancelled.
                    if (ct.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Min(remMs - 1.5, 50)))) ct.ThrowIfCancellationRequested();
                }
                else
                {
                    Thread.SpinWait(50);
                }
            }
        }
    }
}

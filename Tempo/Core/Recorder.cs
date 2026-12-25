using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Tempo.Core
{
    /// <summary>Records real key presses and mouse clicks and turns them into macro steps.</summary>
    public sealed class Recorder
    {
        private readonly List<InputHook.InputEvent> _events = new();
        public bool IsRecording { get; private set; }

        public void Begin()
        {
            _events.Clear();
            IsRecording = true;
        }

        public void Add(InputHook.InputEvent e)
        {
            if (!IsRecording) return;
            // ignore keyboard auto-repeat (key held down sends repeated "down" events)
            if (!e.IsMouse && e.Down && _events.Count > 0)
            {
                for (int i = _events.Count - 1; i >= 0; i--)
                {
                    var p = _events[i];
                    if (p.Vk == e.Vk && !p.IsMouse) { if (p.Down) return; break; }
                }
            }
            _events.Add(new InputHook.InputEvent { Vk = e.Vk, Down = e.Down, IsMouse = e.IsMouse, X = e.X, Y = e.Y, Ticks = e.Ticks });
        }

        public List<Step> End()
        {
            IsRecording = false;
            var steps = new List<Step>();
            var stepEnd = new List<long>();   // time the step's last event happened
            var stepStart = new List<long>(); // time the step's first event happened
            var used = new bool[_events.Count];

            for (int i = 0; i < _events.Count; i++)
            {
                if (used[i]) continue;
                var e = _events[i];
                used[i] = true;
                Step s;
                long end = e.Ticks;

                // Find the matching release if it directly follows (nothing else happened in between)
                int match = -1;
                if (e.Down && i + 1 < _events.Count && _events[i + 1].Vk == e.Vk && !_events[i + 1].Down && _events[i + 1].IsMouse == e.IsMouse)
                    match = i + 1;

                if (e.IsMouse)
                {
                    var btn = InputSender.VkToMouse(e.Vk);
                    if (match >= 0)
                    {
                        var up = _events[match];
                        used[match] = true; end = up.Ticks;
                        if (Math.Abs(up.X - e.X) <= 4 && Math.Abs(up.Y - e.Y) <= 4)
                            s = new Step { Type = StepType.Click, Button = btn, ClickAction = ClickAction.Click, AtPoint = true, X = e.X, Y = e.Y };
                        else
                        {
                            int ms = (int)Math.Round((up.Ticks - e.Ticks) * 1000.0 / Stopwatch.Frequency);
                            s = new Step { Type = StepType.Drag, Button = btn, DragFromCursor = false, X = e.X, Y = e.Y, X2 = up.X, Y2 = up.Y, DragMs = Math.Clamp(ms, 50, 5000) };
                        }
                    }
                    else
                        s = new Step { Type = StepType.Click, Button = btn, ClickAction = e.Down ? ClickAction.Down : ClickAction.Up, AtPoint = true, X = e.X, Y = e.Y };
                }
                else
                {
                    if (match >= 0)
                    {
                        used[match] = true; end = _events[match].Ticks;
                        s = new Step { Type = StepType.Key, Vk = e.Vk, KeyAction = KeyAction.Tap };
                    }
                    else
                        s = new Step { Type = StepType.Key, Vk = e.Vk, KeyAction = e.Down ? KeyAction.Down : KeyAction.Up };
                }
                steps.Add(s);
                stepStart.Add(e.Ticks);
                stepEnd.Add(end);
            }

            for (int i = 0; i < steps.Count; i++)
            {
                if (i + 1 < steps.Count)
                {
                    double ms = (stepStart[i + 1] - stepEnd[i]) * 1000.0 / Stopwatch.Frequency;
                    steps[i].DelayMs = Math.Max(0, (int)Math.Round(ms));
                }
                else steps[i].DelayMs = 100;
            }
            _events.Clear();
            return steps;
        }
    }
}

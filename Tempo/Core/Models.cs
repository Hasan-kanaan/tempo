using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Tempo.Core
{
    public enum MacroKind { Sequence, Clicker }
    public enum TriggerMode { Toggle, Hold, DoublePress }
    public enum RepeatMode { Loop, Once, Times }
    public enum StepType { Click, Key, Move, Drag, Scroll, Wait, Text }
    public enum ClickAction { Click, DoubleClick, HoldFor, Down, Up }
    public enum KeyAction { Tap, HoldFor, Down, Up }

    public partial class Step : ObservableObject
    {
        [ObservableProperty] private StepType _type;
        [ObservableProperty] private MouseBtn _button = MouseBtn.Left;
        [ObservableProperty] private ClickAction _clickAction = ClickAction.Click;
        [ObservableProperty] private bool _atPoint;
        [ObservableProperty] private int _x;
        [ObservableProperty] private int _y;
        [ObservableProperty] private int _x2;
        [ObservableProperty] private int _y2;
        [ObservableProperty] private bool _dragFromCursor = true;
        [ObservableProperty] private int _dragMs = 250;
        [ObservableProperty] private int _vk = 0x57; // W
        [ObservableProperty] private KeyAction _keyAction = KeyAction.Tap;
        [ObservableProperty] private int _scroll = -3;
        [ObservableProperty] private int _holdMs = 1000;
        [ObservableProperty] private int _delayMs = 50;
        [ObservableProperty] private string _text = "gg";
        [ObservableProperty] private bool _textEnter;

        [ObservableProperty] [property: JsonIgnore] private int _index;
        [ObservableProperty] [property: JsonIgnore] private bool _isCapturing;
        [ObservableProperty] [property: JsonIgnore] private bool _isExpanded;

        [JsonIgnore]
        public string Title => Type switch
        {
            StepType.Click => ClickAction switch
            {
                ClickAction.DoubleClick => Cap(ButtonName(Button)) + " double-click",
                ClickAction.HoldFor => "Hold " + ButtonName(Button) + $" button for {HoldMs} ms",
                ClickAction.Down => "Hold down " + ButtonName(Button) + " button",
                ClickAction.Up => "Release " + ButtonName(Button) + " button",
                _ => Cap(ButtonName(Button)) + " click"
            },
            StepType.Key => KeyAction switch
            {
                KeyAction.HoldFor => $"Hold {KeyNames.Get(Vk)} for {HoldMs} ms",
                KeyAction.Down => "Hold down " + KeyNames.Get(Vk),
                KeyAction.Up => "Release " + KeyNames.Get(Vk),
                _ => "Press " + KeyNames.Get(Vk)
            },
            StepType.Move => "Move mouse",
            StepType.Drag => "Drag with " + ButtonName(Button) + " button",
            StepType.Scroll => Scroll >= 0 ? "Scroll up" : "Scroll down",
            StepType.Wait => "Delay",
            StepType.Text => "Type text",
            _ => "Step"
        };

        [JsonIgnore]
        public string Detail => Type switch
        {
            StepType.Click => (AtPoint ? $"At screen point {X}, {Y}" : "Wherever the cursor is")
                + (ClickAction == ClickAction.Down ? " · stays held until a Release step or the macro stops" : ""),
            StepType.Key => KeyAction switch
            {
                KeyAction.Tap => "Quick tap (down + up)",
                KeyAction.HoldFor => "Held down, then let go",
                KeyAction.Down => "Stays held until a Release step or the macro stops",
                _ => "Lets go of a held key"
            },
            StepType.Move => $"Jump to screen point {X}, {Y}",
            StepType.Drag => (DragFromCursor ? "From cursor" : $"From {X}, {Y}") + $" to {X2}, {Y2} over {DragMs} ms",
            StepType.Scroll => $"{Math.Abs(Scroll)} notch{(Math.Abs(Scroll) == 1 ? "" : "es")}",
            StepType.Wait => "Pause before the next step",
            StepType.Text => "\u201C" + (Text ?? "") + "\u201D" + (TextEnter ? " then Enter" : ""),
            _ => ""
        };

        [JsonIgnore] public string DelayText => $"delay {DelayMs} ms";

        [JsonIgnore] public string KeyName => IsCapturing ? "Press a key…" : KeyNames.Get(Vk);

        public static string ButtonName(MouseBtn b) => b switch
        {
            MouseBtn.Right => "right",
            MouseBtn.Middle => "middle",
            MouseBtn.Back => "mouse 4",
            MouseBtn.Forward => "mouse 5",
            _ => "left"
        };

        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0]) + s.Substring(1);

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.PropertyName is nameof(Title) or nameof(Detail) or nameof(DelayText) or nameof(KeyName) or nameof(IsExpanded) or nameof(Index)) return;
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Title)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Detail)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(DelayText)));
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(KeyName)));
        }

        public Step Clone()
        {
            var json = System.Text.Json.JsonSerializer.Serialize(this, Storage.Options);
            return System.Text.Json.JsonSerializer.Deserialize<Step>(json, Storage.Options);
        }
    }

    public partial class Macro : ObservableObject
    {
        /// <summary>Ticked while picking several to delete.</summary>
        [ObservableProperty] [property: JsonIgnore] private bool _isPicked;
        public Guid Id { get; set; } = Guid.NewGuid();
        [ObservableProperty] private string _name = "New macro";
        [ObservableProperty] private MacroKind _kind = MacroKind.Sequence;
        [ObservableProperty] private bool _armed = true;

        // Activation
        [ObservableProperty] private int _triggerVk;
        [ObservableProperty] private TriggerMode _triggerMode = TriggerMode.Toggle;

        // Playback
        [ObservableProperty] private RepeatMode _repeat = RepeatMode.Loop;
        [ObservableProperty] private int _repeatCount = 5;
        [ObservableProperty] private bool _jitter;
        [ObservableProperty] private bool _stopAfterTime;
        [ObservableProperty] private int _limitSeconds = 60;

        // Sequence
        public ObservableCollection<Step> Steps { get; set; } = new ObservableCollection<Step>();

        // Auto clicker
        [ObservableProperty] private MouseBtn _clickButton = MouseBtn.Left;
        [ObservableProperty] private bool _speedAsDelay;
        [ObservableProperty] private double _cps = 20;
        [ObservableProperty] private bool _clickAtPoint;
        [ObservableProperty] private int _clickX;
        [ObservableProperty] private int _clickY;
        [ObservableProperty] private bool _stopAfterCount;
        [ObservableProperty] private int _clickCount = 100;

        [ObservableProperty] [property: JsonIgnore] private bool _isRunning;
        /// <summary>Name of another macro that uses the same trigger key (null when none).</summary>
        [ObservableProperty] [property: JsonIgnore] [NotifyPropertyChangedFor(nameof(HasClash), nameof(ClashText))] private string _clashWith;
        [JsonIgnore] public bool HasClash => !string.IsNullOrEmpty(ClashWith);
        [JsonIgnore] public string ClashText => HasClash ? $"{KeyNames.Get(TriggerVk)} is also the key for \u201C{ClashWith}\u201D. If both are enabled, both start together." : "";
        [ObservableProperty] [property: JsonIgnore] private bool _isCapturing;

        public const double MinCps = 1.0 / 60.0;
        public const double MaxCps = 1000.0;

        partial void OnCpsChanged(double value)
        {
            var clamped = Math.Clamp(value, MinCps, MaxCps);
            if (Math.Abs(clamped - value) > 1e-9) { Cps = clamped; return; }
        }

        /// <summary>Milliseconds between clicks (derived from clicks per second).</summary>
        [JsonIgnore]
        public double DelayMs
        {
            get => Math.Round(1000.0 / Cps, 1);
            set { if (value > 0) Cps = 1000.0 / value; }
        }

        /// <summary>0..1 slider position on a logarithmic scale between 1 per 60s and 1000/s.</summary>
        [JsonIgnore]
        public double SpeedSlider
        {
            get => (Math.Log10(Cps) - Math.Log10(MinCps)) / (Math.Log10(MaxCps) - Math.Log10(MinCps));
            set
            {
                double v = Math.Pow(10, Math.Log10(MinCps) + Math.Clamp(value, 0, 1) * (Math.Log10(MaxCps) - Math.Log10(MinCps)));
                // round to friendly numbers
                if (v >= 10) v = Math.Round(v);
                else if (v >= 1) v = Math.Round(v * 2) / 2;
                else v = 1.0 / Math.Round(1.0 / v);
                Cps = v;
            }
        }

        [JsonIgnore]
        public string SpeedValueText
        {
            get => SpeedAsDelay ? FormatNum(DelayMs) : FormatNum(Cps);
            set
            {
                if (double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0)
                {
                    if (SpeedAsDelay) DelayMs = d; else Cps = d;
                }
                OnPropertyChanged(nameof(SpeedValueText));
            }
        }

        [JsonIgnore] public string SpeedUnitText => SpeedAsDelay ? "ms between clicks" : "clicks / sec";

        [JsonIgnore]
        public string SpeedEquivText => SpeedAsDelay
            ? $"= {FormatNum(Cps)} clicks per second"
            : (Cps >= 1 ? $"= one click every {FormatNum(DelayMs)} ms" : $"= one click every {FormatNum(DelayMs / 1000.0)} s");

        private static string FormatNum(double d)
        {
            if (d >= 100) return Math.Round(d).ToString(CultureInfo.InvariantCulture);
            if (d >= 10) return Math.Round(d, 1).ToString("0.#", CultureInfo.InvariantCulture);
            return Math.Round(d, 2).ToString("0.##", CultureInfo.InvariantCulture);
        }

        [JsonIgnore] public string TriggerKeyText => IsCapturing ? "Press a key…" : (TriggerVk == 0 ? "Set key" : KeyNames.Get(TriggerVk));

        [JsonIgnore]
        public string TriggerSummary
        {
            get
            {
                if (TriggerVk == 0) return "No trigger key yet";
                string key = KeyNames.Get(TriggerVk);
                string mode = TriggerMode switch { TriggerMode.Hold => "Hold", TriggerMode.DoublePress => "Double-press", _ => "Toggle" };
                string extra = Kind == MacroKind.Sequence && Repeat == RepeatMode.Once ? " · Once" : "";
                return TriggerMode == TriggerMode.DoublePress ? $"Double-press {key}{extra}" : $"{key} · {mode}{extra}";
            }
        }

        [JsonIgnore]
        public string Subtitle
        {
            get
            {
                if (Kind == MacroKind.Clicker)
                    return $"Auto clicker · {Step.ButtonName(ClickButton)} button · {(SpeedAsDelay ? FormatNum(DelayMs) + " ms between clicks" : FormatNum(Cps) + " clicks per second")}";
                int n = Steps.Count;
                double total = Steps.Sum(s => (double)s.DelayMs + ((s.Type == StepType.Key && s.KeyAction == KeyAction.HoldFor) || (s.Type == StepType.Click && s.ClickAction == ClickAction.HoldFor) ? s.HoldMs : 0)) / 1000.0;
                return $"Sequence · {n} step{(n == 1 ? "" : "s")} · about {total.ToString("0.0#", CultureInfo.InvariantCulture)} s per run";
            }
        }

        [JsonIgnore]
        public string LoopNote
        {
            get
            {
                string key = TriggerVk == 0 ? "your trigger key" : KeyNames.Get(TriggerVk);
                if (TriggerMode == TriggerMode.Hold) return Repeat == RepeatMode.Once ? $"Runs once while you hold {key}" : $"Keeps going while you hold {key}";
                string note = Repeat switch
                {
                    RepeatMode.Once => "Runs once each time you trigger it",
                    RepeatMode.Times => $"Runs {RepeatCount} times, then stops",
                    _ => $"Loops back to step 1 until you press {key} again"
                };
                if (StopAfterTime) note += $" (or stops after {LimitSeconds} s)";
                return note;
            }
        }

        [JsonIgnore] public bool IsClicker => Kind == MacroKind.Clicker;

        public void RefreshComputed()
        {
            OnPropertyChanged(nameof(Subtitle));
            OnPropertyChanged(nameof(TriggerSummary));
            OnPropertyChanged(nameof(LoopNote));
        }

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            switch (e.PropertyName)
            {
                case nameof(Cps):
                case nameof(SpeedAsDelay):
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(DelayMs)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(SpeedSlider)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(SpeedValueText)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(SpeedUnitText)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(SpeedEquivText)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Subtitle)));
                    break;
                case nameof(TriggerVk):
                case nameof(IsCapturing):
                case nameof(TriggerMode):
                case nameof(Repeat):
                case nameof(RepeatCount):
                case nameof(StopAfterTime):
                case nameof(LimitSeconds):
                case nameof(Kind):
                case nameof(ClickButton):
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(TriggerKeyText)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(TriggerSummary)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(Subtitle)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(LoopNote)));
                    base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsClicker)));
                    break;
            }
        }
    }

    public partial class AppSettings : ObservableObject
    {
        [ObservableProperty] private int _panicVk = 0x1B; // Esc
        [ObservableProperty] private bool _panicNeedsCtrl = true;
        [ObservableProperty] private bool _sounds = true;
        [ObservableProperty] private bool _overlay = true;
        [ObservableProperty] private int _overlayCorner; // 0 TL, 1 TR, 2 BL, 3 BR
        [ObservableProperty] private bool _closeToTray = true;
        [ObservableProperty] private bool _runAsAdmin;
        [ObservableProperty] private bool _startWithWindows;
        [ObservableProperty] private int _recordStopVk = 0x7B; // F12
        [ObservableProperty] private bool _triggersEnabled = true;
        [ObservableProperty] private int _theme; // 0 dark, 1 light, 2 match Windows
        [ObservableProperty] private int _armVk = 0x13; // Pause/Break
        [ObservableProperty] private bool _armNeedsCtrl;
        public bool TrayHintShown { get; set; }
        /// <summary>Key that makes the overlay clickable (and back). Default Ctrl + `.</summary>
        [ObservableProperty] private int _overlayVk = 0xC0;
        [ObservableProperty] private bool _overlayNeedsCtrl = true;
        /// <summary>Overlay panels that are open, as bits: 1 macros, 2 unused (was counters), 4 timers, 8 notes. They stay open until closed.</summary>
        [ObservableProperty] private int _overlayOpen;
        /// <summary>Where the overlay bar and each panel were dragged to ("bar", "p0".."p3" → x, y).</summary>
        public System.Collections.Generic.Dictionary<string, double[]> OverlayPositions { get; set; } = new();
        [ObservableProperty] private bool _overlayAlways;
        /// <summary>Show the time of day on the overlay bar.</summary>
        [ObservableProperty] private bool _overlayClock;
        [ObservableProperty] private double _overlayOpacity = 1.0;
        [ObservableProperty] private double _overlayScale = 1.0;
        public bool TourShown { get; set; }
        /// <summary>Ask GitHub once a day whether a newer Tempo is out.</summary>
        [ObservableProperty] private bool _checkUpdates = true;
        [ObservableProperty] [property: JsonIgnore] private bool _isCapturingOverlay;

        [JsonIgnore]
        public string OverlayKeyText => IsCapturingOverlay ? "Press a key…" : (OverlayVk == 0 ? "Not set" : (OverlayNeedsCtrl ? "Ctrl+" : "") + KeyNames.Get(OverlayVk));

        [ObservableProperty] [property: JsonIgnore] private bool _isCapturingPanic;
        [ObservableProperty] [property: JsonIgnore] private bool _isCapturingArm;

        [JsonIgnore]
        public string ArmText => IsCapturingArm ? "Press a key…" : (ArmVk == 0 ? "Not set" : (ArmNeedsCtrl ? "Ctrl+" : "") + KeyNames.Get(ArmVk));

        [JsonIgnore]
        public string PanicText => IsCapturingPanic ? "Press a key…" : (PanicNeedsCtrl ? "Ctrl+" : "") + KeyNames.Get(PanicVk);

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.PropertyName is nameof(PanicVk) or nameof(PanicNeedsCtrl) or nameof(IsCapturingPanic))
                base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(PanicText)));
            if (e.PropertyName is nameof(ArmVk) or nameof(ArmNeedsCtrl) or nameof(IsCapturingArm))
                base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(ArmText)));
            if (e.PropertyName is nameof(OverlayVk) or nameof(OverlayNeedsCtrl) or nameof(IsCapturingOverlay))
                base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(OverlayKeyText)));
        }
    }

    public class AppData
    {
        public int Version { get; set; } = 1;
        public AppSettings Settings { get; set; } = new AppSettings();
        public ObservableCollection<Macro> Macros { get; set; } = new ObservableCollection<Macro>();
    }
}

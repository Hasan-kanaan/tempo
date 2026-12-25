using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Tempo.Core
{
    public enum TimerKind { Countdown, Repeat, Counter, Stopwatch }

    /// <summary>One stopwatch lap: the total time when it was pressed, and the time since the lap before.</summary>
    public class Lap
    {
        public int Number { get; set; }
        public double Total { get; set; }
        public double Split { get; set; }
        [JsonIgnore] public string NumberText => "Lap " + Number;
        [JsonIgnore] public string TotalText => TimerItem.Watch(Total);
        [JsonIgnore] public string SplitText => "+" + TimerItem.Watch(Split);
    }

    /// <summary>
    /// A countdown ("10 minutes"), a repeating reminder ("every 3 hours"), a counter, or a stopwatch that counts up.
    /// Running timers keep going while Tempo is closed to the tray, and survive a restart.
    /// </summary>
    public partial class TimerItem : ObservableObject
    {
        /// <summary>Ticked while picking several to delete.</summary>
        [ObservableProperty] [property: JsonIgnore] private bool _isPicked;
        public Guid Id { get; set; } = Guid.NewGuid();
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display), nameof(Summary))] private string _name = "Timer";
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display), nameof(Summary), nameof(IsCounter), nameof(IsClock), nameof(StartText), nameof(IsRepeat), nameof(IsTimerType), nameof(IsCounterType), nameof(IsStopwatch), nameof(IsStopwatchType), nameof(IsCountdown), nameof(IsSetting), nameof(ShowProgress))] private TimerKind _kind;

        /// <summary>Length of a countdown, or the gap between reminders.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display), nameof(Summary), nameof(Hours), nameof(Minutes), nameof(Seconds))] private int _totalSeconds = 600;

        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display), nameof(Summary))] private int _count;
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary))] private int _step = 1;
        /// <summary>Counter goal: alert when the count reaches it. 0 = no goal.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(Display))] private int _goal;

        /// <summary>Optional key: starts/pauses a timer, or adds to a counter.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(KeyText), nameof(Summary))] private int _keyVk;
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(KeyText), nameof(Summary))] private bool _keyCtrl;
        [ObservableProperty] private bool _sound = true;
        [ObservableProperty] private bool _onOverlay = true;

        // running state (saved so a reminder survives a restart)
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(StartText), nameof(Summary), nameof(IsSetting), nameof(ShowProgress))] private bool _isRunning;
        [ObservableProperty] private DateTime _endsAtUtc;
        /// <summary>Seconds left when paused.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display), nameof(IsSetting), nameof(ShowProgress))] private double _left = -1;

        [ObservableProperty] [property: JsonIgnore] [NotifyPropertyChangedFor(nameof(Display), nameof(Progress))] private double _remaining;

        // stopwatch: time counted before the last start, plus when it was last started
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(Display), nameof(StartText))] private double _elapsedBase;
        [ObservableProperty] private DateTime _startedAtUtc;
        public ObservableCollection<Lap> Laps { get; set; } = new ObservableCollection<Lap>();
        /// <summary>Stopwatch time so far, live while running.</summary>
        [JsonIgnore] public double Elapsed => ElapsedBase + (IsRunning ? Math.Max(0, (DateTime.UtcNow - StartedAtUtc).TotalSeconds) : 0);
        [JsonIgnore] public bool HasLaps => Laps.Count > 0;
        [ObservableProperty] [property: JsonIgnore] private bool _isCapturing;
        [ObservableProperty] [property: JsonIgnore] private bool _isAlerting;

        [JsonIgnore] public bool IsCounter => Kind == TimerKind.Counter;
        /// <summary>Shows a time: timer, reminder or stopwatch.</summary>
        [JsonIgnore] public bool IsClock => Kind != TimerKind.Counter;
        [JsonIgnore] public bool IsStopwatch => Kind == TimerKind.Stopwatch;
        /// <summary>Counts down: timer or reminder.</summary>
        [JsonIgnore] public bool IsCountdown => Kind is TimerKind.Countdown or TimerKind.Repeat;
        /// <summary>"Auto repeat": start over by itself each time it goes off.</summary>
        [JsonIgnore] public bool IsRepeat { get => Kind == TimerKind.Repeat; set { if (IsCountdown) Kind = value ? TimerKind.Repeat : TimerKind.Countdown; } }
        [JsonIgnore] public bool IsTimerType { get => IsCountdown; set { if (value && !IsCountdown) { if (IsStopwatch) IsRunning = false; Kind = TimerKind.Countdown; } } }
        [JsonIgnore] public bool IsCounterType { get => IsCounter; set { if (value) { IsRunning = false; Kind = TimerKind.Counter; } } }
        [JsonIgnore] public bool IsStopwatchType { get => IsStopwatch; set { if (value && !IsStopwatch) { if (IsRunning) IsRunning = false; Left = -1; Kind = TimerKind.Stopwatch; } } }
        [JsonIgnore] public string StartText => IsRunning ? "Pause" : (IsStopwatch ? (ElapsedBase > 0 ? "Resume" : "Start") : (Left > 0 && Left < TotalSeconds ? "Resume" : "Start"));
        [JsonIgnore] public string KeyText => KeyVk == 0 ? "None" : (KeyCtrl ? "Ctrl + " : "") + KeyNames.Get(KeyVk);
        [JsonIgnore] public double Progress => TotalSeconds <= 0 ? 0 : Math.Clamp(1 - Remaining / TotalSeconds, 0, 1);

        // Editing one part keeps the others. Extra minutes or seconds roll over (90 m = 1 h 30 m).
        [JsonIgnore] public int Hours { get => TotalSeconds / 3600; set => SetLength(Math.Max(0, value) * 3600 + Minutes * 60 + Seconds); }
        [JsonIgnore] public int Minutes { get => TotalSeconds / 60 % 60; set => SetLength(Hours * 3600 + Math.Max(0, value) * 60 + Seconds); }
        [JsonIgnore] public int Seconds { get => TotalSeconds % 60; set => SetLength(Hours * 3600 + Minutes * 60 + Math.Max(0, value)); }
        private void SetLength(long secs)
        {
            TotalSeconds = (int)Math.Clamp(secs, 1, 99 * 3600 + 59 * 60 + 59);
            // always re-read, so a box shows the rolled-over value
            OnPropertyChanged(nameof(Hours)); OnPropertyChanged(nameof(Minutes)); OnPropertyChanged(nameof(Seconds));
        }
        /// <summary>A stopped, reset timer: its length can be edited in place.</summary>
        [JsonIgnore] public bool IsSetting => IsCountdown && !IsRunning && Left < 0;
        [JsonIgnore] public bool ShowProgress => IsCountdown && !IsSetting;

        [JsonIgnore]
        public string Display => Kind switch
        {
            TimerKind.Counter => Goal > 0 ? $"{Count} / {Goal}" : Count.ToString(),
            TimerKind.Stopwatch => Watch(Elapsed),
            _ => Clock(IsRunning || Left >= 0 ? Remaining : TotalSeconds),
        };

        [JsonIgnore]
        public string Summary
        {
            get
            {
                string s = Kind switch
                {
                    TimerKind.Countdown => Words(TotalSeconds),
                    TimerKind.Repeat => "Every " + Words(TotalSeconds),
                    TimerKind.Stopwatch => Laps.Count == 0 ? "Counts up from 0:00" : Laps.Count + (Laps.Count == 1 ? " lap" : " laps"),
                    _ => Goal > 0 ? $"Goal {Goal}" + (Step == 1 ? "" : $" · +{Step}") : (Step == 1 ? "Counts up" : $"+{Step} each"),
                };
                return KeyVk == 0 ? s : s + " · " + KeyText;
            }
        }

        public static string Clock(double secs)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(secs)));
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        }

        /// <summary>Stopwatch time with tenths: 0:42.3, 12:05.0, 1:02:05.0</summary>
        public static string Watch(double secs)
        {
            var t = TimeSpan.FromSeconds(Math.Floor(Math.Max(0, secs) * 10) / 10);
            int tenth = t.Milliseconds / 100;
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{tenth}" : $"{t.Minutes}:{t.Seconds:00}.{tenth}";
        }

        public static string Words(int secs)
        {
            int h = secs / 3600, m = secs / 60 % 60, s = secs % 60;
            var parts = new System.Collections.Generic.List<string>();
            if (h > 0) parts.Add(h + (h == 1 ? " hour" : " hours"));
            if (m > 0) parts.Add(m + " min");
            if (s > 0) parts.Add(s + " sec");
            return parts.Count == 0 ? "0 sec" : string.Join(" ", parts);
        }

        public void RefreshDisplay() { OnPropertyChanged(nameof(Display)); OnPropertyChanged(nameof(StartText)); }
        public void RefreshLaps() { OnPropertyChanged(nameof(HasLaps)); OnPropertyChanged(nameof(Summary)); }
    }

    public class TimersData
    {
        public int Version { get; set; } = 1;
        public ObservableCollection<TimerItem> Timers { get; set; } = new ObservableCollection<TimerItem>();
    }

    /// <summary>%AppData%\Tempo\timers.json</summary>
    public static class TimersStore
    {
        public static string DataFile => Path.Combine(Storage.Folder, "timers.json");

        public static TimersData Load()
        {
            try
            {
                if (File.Exists(DataFile))
                    return JsonSerializer.Deserialize<TimersData>(File.ReadAllText(DataFile), Storage.Options) ?? new TimersData();
            }
            catch { }
            return new TimersData();
        }

        public static string Serialize(TimersData d) => JsonSerializer.Serialize(d, Storage.Options);

        public static void Save(string json)
        {
            Directory.CreateDirectory(Storage.Folder);
            var tmp = DataFile + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(DataFile)) File.Replace(tmp, DataFile, null);
            else File.Move(tmp, DataFile);
        }
    }
}

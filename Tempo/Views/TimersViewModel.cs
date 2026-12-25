using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>Countdowns, repeating reminders, counters and stopwatches.</summary>
    public partial class TimersViewModel : ObservableObject, IPickHost
    {
        public TimersData Data { get; }
        public ObservableCollection<TimerItem> Timers => Data.Timers;
        /// <summary>Running timers that show on the in-game overlay.</summary>
        public ObservableCollection<TimerItem> OverlayTimers { get; } = new();

        [ObservableProperty] private TimerItem _selected;
        [ObservableProperty] private bool _isNewMenuOpen;

        /// <summary>Raised when a timer goes off: (title, message).</summary>
        public event Action<string, string> Alert;
        public event Action OverlayChanged;
        public Func<string, string, bool> Confirm { get; set; } = (t, m) => true;
        /// <summary>Set by the main view model: wait for the next key press.</summary>
        public Action<Action<int>, Action> BeginCapture { get; set; }
        public Action CancelCapture { get; set; }

        private readonly DispatcherTimer _tick;
        private string _lastSaved;

        public TimersViewModel()
        {
            Data = TimersStore.Load();
            var now = DateTime.UtcNow;
            foreach (var t in Timers)
            {
                if (t.IsRunning && t.Kind == TimerKind.Repeat && t.TotalSeconds > 0)
                    while (t.EndsAtUtc <= now) t.EndsAtUtc = t.EndsAtUtc.AddSeconds(t.TotalSeconds); // skip reminders missed while closed
                if (t.IsRunning && t.Kind == TimerKind.Countdown && t.EndsAtUtc <= now) { t.IsRunning = false; t.Left = -1; }
                if (!t.IsRunning && t.Left >= 0) t.Remaining = t.Left;
                t.Laps.CollectionChanged += (s, e) => t.RefreshLaps();
                t.PropertyChanged += OnTimerChanged;
            }
            Timers.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null) foreach (TimerItem t in e.NewItems) { t.PropertyChanged += OnTimerChanged; t.Laps.CollectionChanged += (s2, e2) => t.RefreshLaps(); }
                SyncOverlay();
                OnPropertyChanged(nameof(HasTimers));
            };
            _lastSaved = TimersStore.Serialize(Data);
            Selected = Timers.FirstOrDefault();
            _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _tick.Tick += (s, e) => Tick();
            _tick.Start();
            Tick();
            SyncOverlay();
        }

        public bool HasTimers => Timers.Count > 0;

        private void OnTimerChanged(object s, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(TimerItem.IsRunning) or nameof(TimerItem.OnOverlay) or nameof(TimerItem.Kind)) SyncOverlay();
            if (s is TimerItem t && e.PropertyName == nameof(TimerItem.TotalSeconds) && !t.IsRunning) { t.Left = -1; t.Remaining = t.TotalSeconds; }
        }

        private void SyncOverlay()
        {
            var want = Timers.Where(t => t.OnOverlay && t.IsClock && t.IsRunning).ToList();
            foreach (var t in OverlayTimers.ToList()) if (!want.Contains(t)) OverlayTimers.Remove(t);
            foreach (var t in want) if (!OverlayTimers.Contains(t)) OverlayTimers.Add(t);
            OverlayChanged?.Invoke();
        }

        private DateTime _lastSaveCheck = DateTime.UtcNow;
        private void Tick()
        {
            var now = DateTime.UtcNow;
            bool watch = false;
            foreach (var t in Timers)
            {
                if (!t.IsRunning || t.Kind == TimerKind.Counter) continue;
                if (t.IsStopwatch) { watch = true; t.RefreshDisplay(); continue; }
                var left = (t.EndsAtUtc - now).TotalSeconds;
                if (left <= 0)
                {
                    if (t.Kind == TimerKind.Repeat && t.TotalSeconds > 0)
                    {
                        while (t.EndsAtUtc <= now) t.EndsAtUtc = t.EndsAtUtc.AddSeconds(t.TotalSeconds);
                        left = (t.EndsAtUtc - now).TotalSeconds;
                        Fire(t, $"Reminder: {t.Name}", $"Next one in {TimerItem.Words(t.TotalSeconds)}.");
                    }
                    else
                    {
                        t.IsRunning = false; t.Left = -1; left = t.TotalSeconds;
                        Fire(t, $"{t.Name} is done", $"{TimerItem.Words(t.TotalSeconds)} are up.");
                    }
                }
                t.Remaining = left;
                t.RefreshDisplay();
            }
            // a running stopwatch shows tenths, so tick faster while one runs
            var want = TimeSpan.FromMilliseconds(watch ? 50 : 250);
            if (_tick != null && _tick.Interval != want) _tick.Interval = want;
            if ((now - _lastSaveCheck).TotalSeconds >= 2) { _lastSaveCheck = now; SaveIfChanged(); }
        }

        private void Fire(TimerItem t, string title, string msg)
        {
            if (t.Sound) Sounds.Alarm();
            t.IsAlerting = true;
            var off = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            off.Tick += (s, e) => { t.IsAlerting = false; off.Stop(); };
            off.Start();
            Alert?.Invoke(title, msg);
        }

        public void SaveIfChanged()
        {
            try
            {
                var json = TimersStore.Serialize(Data);
                if (json == _lastSaved) return;
                TimersStore.Save(json);
                _lastSaved = json;
            }
            catch { }
        }

        // ---------- keys ----------

        /// <summary>A key went down (not auto-repeat). Returns true if a timer used it.</summary>
        public bool OnKey(int vk, bool ctrl)
        {
            bool used = false;
            foreach (var t in Timers)
            {
                if (t.KeyVk == 0 || t.KeyVk != vk || t.KeyCtrl != ctrl) continue;
                used = true;
                if (t.Kind == TimerKind.Counter) Add(t, t.Step);
                else { StartPause(t); if (t.IsRunning) Sounds.On(); else Sounds.Off(); }
            }
            return used;
        }

        // ---------- commands ----------

        [RelayCommand]
        private void New(string kind)
        {
            IsNewMenuOpen = false;
            var k = Enum.Parse<TimerKind>(kind);
            var t = new TimerItem
            {
                Kind = k,
                Name = k switch { TimerKind.Countdown => "Timer", TimerKind.Repeat => "Reminder", TimerKind.Stopwatch => "Stopwatch", _ => "Counter" },
                TotalSeconds = k == TimerKind.Repeat ? 3 * 3600 : 10 * 60,
            };
            t.Remaining = t.TotalSeconds;
            Timers.Add(t);
            Selected = t;
            Created?.Invoke();
        }

        /// <summary>Raised after New, so the view can put the cursor in the name.</summary>
        public event Action Created;


        // ---------------- pick several to delete ----------------
        [ObservableProperty] private bool _isPicking;
        public int PickedCount => Timers.Count(x => x.IsPicked);
        public void TogglePick(object o) { if (o is TimerItem x) { x.IsPicked = !x.IsPicked; OnPropertyChanged(nameof(PickedCount)); } }
        public void BeginPick(object o) { StartPicking(); TogglePick(o); }
        [RelayCommand] private void StartPicking() { foreach (var x in Timers) x.IsPicked = false; IsPicking = true; OnPropertyChanged(nameof(PickedCount)); }
        [RelayCommand] private void CancelPicking() { foreach (var x in Timers) x.IsPicked = false; IsPicking = false; OnPropertyChanged(nameof(PickedCount)); }
        [RelayCommand] private void PickAll()
        {
            var all = Timers.ToList();
            bool every = all.All(x => x.IsPicked);
            foreach (var x in all) x.IsPicked = !every;
            OnPropertyChanged(nameof(PickedCount));
        }
        [RelayCommand] private void DeletePicked()
        {
            var list = Timers.Where(x => x.IsPicked).ToList();
            if (list.Count == 0) return;
            if (!ConfirmPick(list.Count == 1 ? $"Delete “{list[0].Name}”?" : $"Delete {list.Count} items?", "You can't undo this.")) return;
            foreach (var t in list) { t.IsRunning = false; Timers.Remove(t); }
            Selected = Timers.FirstOrDefault();
            IsPicking = false;
            OnPropertyChanged(nameof(PickedCount));
        }

        private bool ConfirmPick(string a, string b) => Confirm(a, b);

        [RelayCommand]
        private void Delete(TimerItem t)
        {
            t ??= Selected; if (t == null) return;
            if (!Confirm($"Delete “{t.Name}”?", "You can't undo this.")) return;
            int i = Timers.IndexOf(t);
            Timers.Remove(t);
            Selected = Timers.Count == 0 ? null : Timers[Math.Clamp(i, 0, Timers.Count - 1)];
        }

        [RelayCommand]
        private void StartPause(TimerItem t)
        {
            t ??= Selected; if (t == null || t.Kind == TimerKind.Counter) return;
            if (t.IsStopwatch)
            {
                if (t.IsRunning) { t.ElapsedBase = t.Elapsed; t.IsRunning = false; }
                else { t.StartedAtUtc = DateTime.UtcNow; t.IsRunning = true; }
                t.RefreshDisplay();
                SaveIfChanged();
                return;
            }
            if (t.TotalSeconds <= 0) return;
            if (t.IsRunning)
            {
                t.Left = Math.Max(0, (t.EndsAtUtc - DateTime.UtcNow).TotalSeconds);
                t.Remaining = t.Left;
                t.IsRunning = false;
            }
            else
            {
                double left = t.Left > 0 ? t.Left : t.TotalSeconds;
                t.EndsAtUtc = DateTime.UtcNow.AddSeconds(left);
                t.Left = 0;
                t.IsRunning = true;
            }
            t.IsAlerting = false;
            t.RefreshDisplay();
            SaveIfChanged();
        }

        [RelayCommand]
        private void Reset(TimerItem t)
        {
            t ??= Selected; if (t == null) return;
            if (t.Kind == TimerKind.Counter) { t.Count = 0; SaveIfChanged(); return; }
            if (t.IsStopwatch)
            {
                t.IsRunning = false; t.ElapsedBase = 0; t.Laps.Clear();
                t.RefreshDisplay(); SaveIfChanged(); return;
            }
            bool was = t.IsRunning;
            t.IsRunning = false; t.Left = -1; t.Remaining = t.TotalSeconds; t.IsAlerting = false;
            if (was) StartPause(t); // reset a running timer = start over
            t.RefreshDisplay();
            SaveIfChanged();
        }

        /// <summary>Stopwatch: note the time now. Newest lap goes on top.</summary>
        [RelayCommand]
        private void AddLap(TimerItem t)
        {
            t ??= Selected; if (t == null || !t.IsStopwatch || !t.IsRunning) return;
            double total = t.Elapsed;
            double prev = t.Laps.Count > 0 ? t.Laps[0].Total : 0;
            t.Laps.Insert(0, new Lap { Number = t.Laps.Count + 1, Total = total, Split = total - prev });
            SaveIfChanged();
        }

        [RelayCommand] private void Plus(TimerItem t) => Add(t ?? Selected, (t ?? Selected)?.Step ?? 1);
        [RelayCommand] private void Minus(TimerItem t) => Add(t ?? Selected, -((t ?? Selected)?.Step ?? 1));

        private void Add(TimerItem t, int by)
        {
            if (t == null) return;
            int before = t.Count;
            t.Count += by;
            if (t.Goal > 0 && before < t.Goal && t.Count >= t.Goal) Fire(t, $"{t.Name}: goal reached", $"You hit {t.Goal}.");
            SaveIfChanged();
        }

        [RelayCommand]
        private void SetPreset(string secs)
        {
            var t = Selected; if (t == null || t.IsRunning) return;
            t.TotalSeconds = int.Parse(secs);
        }

        [RelayCommand]
        private void CaptureKey()
        {
            var t = Selected; if (t == null || BeginCapture == null) return;
            if (t.IsCapturing) { CancelCapture?.Invoke(); return; }
            t.IsCapturing = true;
            BeginCapture(vk =>
            {
                t.IsCapturing = false;
                if (vk > 0) t.KeyVk = vk;
            }, () => t.IsCapturing = false);
        }

        [RelayCommand]
        private void ClearKey()
        {
            if (Selected == null) return;
            Selected.KeyVk = 0;
        }
    }
}

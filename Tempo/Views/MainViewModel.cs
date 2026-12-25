using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>The "brain" behind the window: holds macros, reacts to trigger keys and runs commands from buttons.</summary>
    public partial class MainViewModel : ObservableObject, IPickHost
    {
        public AppData Data { get; }
        public AppSettings Settings => Data.Settings;
        public ObservableCollection<Macro> Macros => Data.Macros;
        public ICollectionView MacrosView { get; }
        public ObservableCollection<Macro> RunningMacros { get; } = new();

        public MacroEngine Engine { get; } = new();
        public InputHook Hook { get; } = new();
        private readonly Recorder _recorder = new();

        private readonly HashSet<int> _down = new();
        private readonly Dictionary<Guid, DateTime> _lastPress = new();
        private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        private volatile Action<int> _capture;
        private Action _captureCancel;
        private bool _dirty;
        private readonly DispatcherTimer _saveTimer;
        private DispatcherTimer _testTimer, _deleteTimer;
        private Macro _recordTarget;

        [ObservableProperty] private Macro _selected;
        [ObservableProperty] private string _searchText = "";
        [ObservableProperty] private bool _isRecording;
        [ObservableProperty] private string _testText = "Test run";
        [ObservableProperty] private bool _deleteConfirm;
        [ObservableProperty] private bool _isNewMenuOpen;
        [ObservableProperty] private bool _isAddStepOpen;
        [ObservableProperty] private bool _isSettingsOpen;
        [ObservableProperty] private string _toast;

        public int RunningCount => RunningMacros.Count;
        public string RunningText => RunningMacros.Count switch { 0 => "Nothing running", 1 => "1 macro running", var n => $"{n} macros running" };
        public bool HasMacros => Macros.Count > 0;
        public bool OverlayVisible => Settings.Overlay && (RunningMacros.Count > 0 || IsRecording || AlertText != null || Timers.OverlayTimers.Count > 0
                                      || Settings.OverlayAlways || Settings.OverlayOpen != 0 || Notes.Data.Folders.Any(f => f.IsGameRunning)) || IsRecording || OverlayInteractive;
        /// <summary>The overlay is clickable (toggled with the overlay key).</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(OverlayVisible))] private bool _overlayInteractive;
        public string RecordStopKeyName => KeyNames.Get(Settings.RecordStopVk);

        /// <summary>Window asks: hide yourself (true) or come back (false).</summary>
        public event Action<bool> RequestHideWindow;
        /// <summary>Window asks: let the user pick a screen point. Callback gets the point or null.</summary>
        [ObservableProperty] private int _mode; // 0 macros, 1 notes, 2 timers
        public NotesViewModel Notes { get; } = new NotesViewModel();
        public TimersViewModel Timers { get; } = new TimersViewModel();
        /// <summary>Latest timer alert, shown on the overlay for a few seconds.</summary>
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(OverlayVisible))] private string _alertText;
        /// <summary>App shows a Windows notification: (title, message).</summary>
        public event Action<string, string> Notify;
        /// <summary>Overlay positions were reset.</summary>
        public event Action OverlayMoved;
        public void SaveSoon() => MarkDirty();
        private DispatcherTimer _alertTimer;
        public Func<(int X, int Y)?> PickPointHandler;

        public MainViewModel()
        {
            Data = Storage.Load() ?? CreateDefaults();
            Notes.Toast = m => ShowToast(m);
            Timers.BeginCapture = BeginCapture;
            Timers.CancelCapture = CancelCapture;
            Timers.OverlayChanged += () => OnPropertyChanged(nameof(OverlayVisible));
            Notes.GamesChanged += () => OnPropertyChanged(nameof(OverlayVisible));
            Timers.Alert += (title, msg) =>
            {
                ShowAlert(title, 10);
                Notify?.Invoke(title, msg);
            };
            StartUpdateChecks();
            UpdateClashes();
            foreach (var m in Macros) Attach(m);
            Macros.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null) foreach (Macro m in e.NewItems) Attach(m);
                UpdateClashes();
                MarkDirty();
                OnPropertyChanged(nameof(HasMacros));
            };
            Settings.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName is nameof(AppSettings.IsCapturingPanic) or nameof(AppSettings.IsCapturingArm) or nameof(AppSettings.IsCapturingOverlay)) return;
                MarkDirty();
                Sounds.Enabled = Settings.Sounds;
                if (e.PropertyName is nameof(AppSettings.StartWithWindows) or nameof(AppSettings.RunAsAdmin)) ApplyStartup();
                OnPropertyChanged(nameof(OverlayVisible));
            };
            Sounds.Enabled = Settings.Sounds;

            MacrosView = CollectionViewSource.GetDefaultView(Macros);
            MacrosView.Filter = o => string.IsNullOrWhiteSpace(SearchText) || ((Macro)o).Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);

            Selected = Macros.FirstOrDefault();

            Engine.RunningChanged += (m, running) => Application.Current?.Dispatcher.BeginInvoke(() => OnRunningChanged(m, running));
            Hook.Swallow = ShouldSwallow;
            Hook.Input += e => _ui.BeginInvoke(DispatcherPriority.Send, () => OnInput(e));

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _saveTimer.Tick += (s, e) => { if (_dirty) SaveNow(); };
            _saveTimer.Start();
        }

        private static AppData CreateDefaults()
        {
            var d = new AppData();
            d.Macros.Add(new Macro { Name = "Auto clicker", Kind = MacroKind.Clicker, TriggerVk = 0x75 /*F6*/, TriggerMode = TriggerMode.Toggle, Cps = 20 });
            var combo = new Macro { Name = "Combo: LMB → RMB → W", Kind = MacroKind.Sequence, TriggerVk = 0x76 /*F7*/, TriggerMode = TriggerMode.Toggle };
            combo.Steps.Add(new Step { Type = StepType.Click, Button = MouseBtn.Left, DelayMs = 10 });
            combo.Steps.Add(new Step { Type = StepType.Click, Button = MouseBtn.Right, DelayMs = 2000 });
            combo.Steps.Add(new Step { Type = StepType.Key, Vk = 0x57, DelayMs = 50 });
            d.Macros.Add(combo);
            return d;
        }

        // ---------- change tracking & saving ----------
        /// <summary>Flags macros that share a trigger key so the list and editor can warn about it.</summary>
        public void UpdateClashes()
        {
            foreach (var m in Macros)
            {
                var other = m.TriggerVk == 0 ? null : Macros.FirstOrDefault(o => o != m && o.TriggerVk == m.TriggerVk);
                if (m.ClashWith != other?.Name) m.ClashWith = other?.Name;
            }
        }

        public Func<List<Macro>, List<Macro>> PickMacrosToExport;

        private void Attach(Macro m)
        {
            m.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName is nameof(Macro.IsRunning) or nameof(Macro.IsCapturing)) return;
                MarkDirty();
                if (e.PropertyName == nameof(Macro.Name)) MacrosView?.Refresh();
                if (e.PropertyName is nameof(Macro.TriggerVk) or nameof(Macro.Name)) UpdateClashes();
            };
            m.Steps.CollectionChanged += (s, e) =>
            {
                if (e.NewItems != null) foreach (Step st in e.NewItems) st.PropertyChanged += StepChanged;
                Reindex(m);
                MarkDirty();
            };
            foreach (var st in m.Steps) st.PropertyChanged += StepChanged;
            Reindex(m);

            void StepChanged(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName is nameof(Step.IsCapturing) or nameof(Step.IsExpanded) or nameof(Step.Index)) return;
                if (e.PropertyName is nameof(Step.DelayMs) or nameof(Step.HoldMs) or nameof(Step.KeyAction) or nameof(Step.ClickAction)) m.RefreshComputed();
                MarkDirty();
            }
        }

        private static void Reindex(Macro m)
        {
            for (int i = 0; i < m.Steps.Count; i++) m.Steps[i].Index = i + 1;
            m.RefreshComputed();
        }

        private void MarkDirty() => _dirty = true;

        public void SaveNow()
        {
            Notes.SaveIfChanged();
            Timers.SaveIfChanged();
            try { Storage.Save(Data); _dirty = false; }
            catch (Exception ex) { ShowToast("Couldn't save: " + ex.Message); }
        }

        partial void OnSearchTextChanged(string value) => MacrosView.Refresh();

        partial void OnSelectedChanged(Macro value)
        {
            DeleteConfirm = false;
            IsAddStepOpen = false;
            CancelCapture();
        }

        // ---------- global input ----------
        /// <summary>
        /// Whether to keep an input from reaching the game. Runs on the hook thread and has to answer at once,
        /// so it only looks at a few fields. OnInput does the actual work afterwards, on the UI thread.
        /// </summary>
        private bool ShouldSwallow(InputHook.InputEvent e)
        {
            if (_capture != null) return e.Down && e.Vk != 1;
            if (IsRecording) return e.Vk == Settings.RecordStopVk;
            return !IsPanicKey(e) && !IsArmKey(e) && IsOverlayKey(e);
        }

        private void ShowAlert(string text, double seconds)
        {
            AlertText = text;
            _alertTimer?.Stop();
            _alertTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            _alertTimer.Tick += (s, e) => { AlertText = null; _alertTimer.Stop(); };
            _alertTimer.Start();
        }

        /// <summary>How to turn triggers back on, for messages.</summary>
        public string TriggersOffHelp => Settings.ArmVk == 0 ? "Turn them on in Tempo." : $"Press {(Settings.ArmNeedsCtrl ? "Ctrl+" : "") + KeyNames.Get(Settings.ArmVk)} to turn them on.";

        private DateTime _lastOffHint;
        /// <summary>A trigger key was pressed while all triggers are off. Say so, or it looks like Tempo is broken.</summary>
        private void HintTriggersOff()
        {
            if ((DateTime.UtcNow - _lastOffHint).TotalSeconds < 30) return; // the key may be in normal use
            _lastOffHint = DateTime.UtcNow;
            Sounds.Off();
            ShowAlert("Triggers are off. " + TriggersOffHelp, 5);
        }

        private bool IsPanicKey(InputHook.InputEvent e) => e.Down && e.Vk == Settings.PanicVk && (!Settings.PanicNeedsCtrl || e.Ctrl);
        private bool IsArmKey(InputHook.InputEvent e) => e.Down && Settings.ArmVk != 0 && e.Vk == Settings.ArmVk && (!Settings.ArmNeedsCtrl || e.Ctrl);

        private void OnInput(InputHook.InputEvent e)
        {
            // 1) Waiting for the user to press a key for a setting
            if (_capture != null)
            {
                if (!e.Down) return;
                if (e.Vk == 1) return; // left click: keep normal clicking working
                var cb = _capture;
                _capture = null; _captureCancel = null;
                if (e.Vk == 0x1B && !Settings.IsCapturingPanic && !Settings.IsCapturingArm) { cb(-1); return; } // Esc cancels
                cb(e.Vk);
                return;
            }

            // 2) Recording
            if (IsRecording)
            {
                if (e.Vk == Settings.RecordStopVk) { if (!e.Down) StopRecording(); return; }
                _recorder.Add(e);
                return;
            }

            // 3) Panic key
            if (IsPanicKey(e))
            {
                if (Engine.RunningCount > 0) { Engine.StopAll(); Sounds.Panic(); }
                return;
            }

            // 4) Master on/off key for all triggers
            if (IsArmKey(e))
            {
                Settings.TriggersEnabled = !Settings.TriggersEnabled;
                if (Settings.TriggersEnabled) Sounds.On(); else Sounds.Off();
                ShowAlert(Settings.TriggersEnabled ? "Triggers on" : "Triggers off", 2.5);
                return;
            }

            // 4b) Overlay key: make the overlay clickable, or give the game back
            if (IsOverlayKey(e))
            {
                if (e.Down && !_down.Contains(Settings.OverlayVk)) { _down.Add(Settings.OverlayVk); ToggleOverlayClickable(); }
                else if (!e.Down) _down.Remove(Settings.OverlayVk);
                return;
            }

            // 5) Trigger keys
            bool wasDown = _down.Contains(e.Vk);
            if (e.Down) { if (wasDown) return; _down.Add(e.Vk); } // ignore auto-repeat
            else _down.Remove(e.Vk);

            // 6) Timer keys (start/pause a timer, or add to a counter)
            if (e.Down && Settings.TriggersEnabled && e.Vk != 1 && e.Vk != 2) Timers.OnKey(e.Vk, e.Ctrl);

            foreach (var m in Macros)
            {
                if (m.TriggerVk == 0 || m.TriggerVk != e.Vk) continue;
                if (!m.Armed || !Settings.TriggersEnabled)
                {
                    // switched off: the key just types normally. Still let go of a held macro.
                    if (!e.Down && m.TriggerMode == TriggerMode.Hold) Engine.Stop(m);
                    if (e.Down && m.Armed) HintTriggersOff();
                    continue;
                }
                switch (m.TriggerMode)
                {
                    case TriggerMode.Toggle:
                        if (e.Down) Engine.Toggle(m);
                        break;
                    case TriggerMode.Hold:
                        if (e.Down) Engine.Start(m); else Engine.Stop(m);
                        break;
                    case TriggerMode.DoublePress:
                        if (!e.Down) break;
                        var now = DateTime.UtcNow;
                        if (_lastPress.TryGetValue(m.Id, out var last) && (now - last).TotalMilliseconds < 400)
                        {
                            _lastPress.Remove(m.Id);
                            Engine.Toggle(m);
                        }
                        else _lastPress[m.Id] = now;
                        break;
                }
            }
        }

        // The default overlay key is the one left of 1 (` on US keyboards). Other layouts give that key a
        // different key code, so match it by its position too.
        private bool IsOverlayKey(InputHook.InputEvent e)
        {
            if (Settings.OverlayVk == 0 || (Settings.OverlayNeedsCtrl && !e.Ctrl)) return false;
            return e.Vk == Settings.OverlayVk || (!e.IsMouse && Settings.OverlayVk == 0xC0 && e.Scan == 0x29);
        }

        /// <summary>Makes the overlay clickable (to move it and press its tabs), or gives clicks back to the game.</summary>
        [RelayCommand]
        public void ToggleOverlayClickable()
        {
            OverlayInteractive = !OverlayInteractive;
            if (Settings.Sounds) { if (OverlayInteractive) Sounds.On(); else Sounds.Off(); }
        }

        private void OnRunningChanged(Macro m, bool running)
        {
            m.IsRunning = running;
            if (running) { if (!RunningMacros.Contains(m)) RunningMacros.Add(m); Sounds.On(); }
            else { RunningMacros.Remove(m); Sounds.Off(); }
            OnPropertyChanged(nameof(RunningCount));
            OnPropertyChanged(nameof(RunningText));
            OnPropertyChanged(nameof(OverlayVisible));
        }

        partial void OnIsRecordingChanged(bool value) => OnPropertyChanged(nameof(OverlayVisible));

        // ---------- key capture ----------
        private void BeginCapture(Action<int> onKey, Action onCancel)
        {
            CancelCapture();
            _capture = onKey;
            _captureCancel = onCancel;
        }

        public void CancelCapture()
        {
            var c = _captureCancel;
            _capture = null; _captureCancel = null;
            c?.Invoke();
        }

        [RelayCommand]
        private void CaptureTrigger()
        {
            var m = Selected; if (m == null) return;
            if (m.IsCapturing) { CancelCapture(); return; }
            m.IsCapturing = true;
            BeginCapture(vk =>
            {
                m.IsCapturing = false;
                if (vk > 0)
                {
                    if (vk == Settings.PanicVk && !Settings.PanicNeedsCtrl) { ShowToast("That key is your panic key. Pick another one."); return; }
                    var clash = Macros.FirstOrDefault(o => o != m && o.Armed && o.TriggerVk == vk);
                    m.TriggerVk = vk;
                    if (clash != null) ShowToast($"Heads up: \"{clash.Name}\" uses {KeyNames.Get(vk)} too. Both will start together.");
                }
            }, () => m.IsCapturing = false);
        }

        [RelayCommand]
        private void CaptureStepKey(Step s)
        {
            if (s == null) return;
            if (s.IsCapturing) { CancelCapture(); return; }
            s.IsCapturing = true;
            BeginCapture(vk => { s.IsCapturing = false; if (vk > 0) s.Vk = vk; }, () => s.IsCapturing = false);
        }

        [RelayCommand]
        private void CapturePanic()
        {
            if (Settings.IsCapturingPanic) { CancelCapture(); return; }
            Settings.IsCapturingPanic = true;
            BeginCapture(vk => { Settings.IsCapturingPanic = false; if (vk > 0) Settings.PanicVk = vk; }, () => Settings.IsCapturingPanic = false);
        }

        [RelayCommand]
        private void CaptureOverlay()
        {
            if (Settings.IsCapturingOverlay) { CancelCapture(); return; }
            Settings.IsCapturingOverlay = true;
            BeginCapture(vk => { Settings.IsCapturingOverlay = false; if (vk > 0) Settings.OverlayVk = vk; }, () => Settings.IsCapturingOverlay = false);
        }

        [RelayCommand]
        private void CaptureArm()
        {
            if (Settings.IsCapturingArm) { CancelCapture(); return; }
            Settings.IsCapturingArm = true;
            BeginCapture(vk => { Settings.IsCapturingArm = false; if (vk > 0) Settings.ArmVk = vk; }, () => Settings.IsCapturingArm = false);
        }

        [RelayCommand]
        private void ToggleTriggers() => Settings.TriggersEnabled = !Settings.TriggersEnabled;

        // ---------- macro list ----------
        [RelayCommand]
        private void NewMacro(string kind)
        {
            IsNewMenuOpen = false;
            var m = kind == "Clicker"
                ? new Macro { Name = "Auto clicker " + (Macros.Count(x => x.IsClicker) + 1), Kind = MacroKind.Clicker, Cps = 10 }
                : new Macro { Name = "Macro " + (Macros.Count + 1), Kind = MacroKind.Sequence };
            if (m.Kind == MacroKind.Sequence) m.Steps.Add(new Step { Type = StepType.Click, DelayMs = 100 });
            Macros.Add(m);
            SearchText = "";
            Selected = m;
        }

        [RelayCommand]
        private void Duplicate(Macro m)
        {
            m ??= Selected; if (m == null) return;
            var c = Storage.CloneMacro(m);
            c.Id = Guid.NewGuid();
            c.Name = m.Name + " (copy)";
            c.Armed = false;
            Macros.Insert(Macros.IndexOf(m) + 1, c);
            Selected = c;
            ShowToast("Copy made. It's switched off until you give it its own key.");
        }

        // ---------------- updates ----------------
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(UpdateButtonText))] private Updater.Release _update;
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(UpdateButtonText))] private bool _isUpdating;
        [ObservableProperty] private string _updateStatus;
        public string VersionText => "Tempo " + Updater.Current.ToString(3);
        public string UpdateButtonText => IsUpdating ? "Updating…" : Update != null ? $"Update to {Update.Version.ToString(3)}" : "Check now";
        private DispatcherTimer _updateTimer;
        private bool _updateNotified;

        private void StartUpdateChecks()
        {
            // first check a little after launch, then once a day
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _updateTimer.Tick += async (s, e) =>
            {
                _updateTimer.Interval = TimeSpan.FromHours(24);
                if (Settings.CheckUpdates) await CheckForUpdate(false);
            };
            _updateTimer.Start();
        }

        private async System.Threading.Tasks.Task CheckForUpdate(bool byHand)
        {
            if (byHand) UpdateStatus = "Checking…";
            var r = await Updater.CheckAsync();
            if (r != null)
            {
                Update = r;
                UpdateStatus = $"Version {r.Version.ToString(3)} is ready.";
                if (!_updateNotified) { _updateNotified = true; Notify?.Invoke("Tempo update ready", $"Version {r.Version.ToString(3)} is out. Open Settings to update."); }
            }
            else if (byHand) UpdateStatus = "You have the latest version.";
        }

        [RelayCommand]
        private async System.Threading.Tasks.Task UpdateNow()
        {
            if (IsUpdating) return;
            if (Update == null) { await CheckForUpdate(true); return; }
            IsUpdating = true;
            try
            {
                var path = await Updater.DownloadAsync(Update, new Progress<double>(p => UpdateStatus = $"Downloading… {p:P0}"));
                UpdateStatus = "Installing…";
                Engine.StopAll();
                SaveNow();
                Updater.RunSetup(path);
                // the setup closes Tempo and opens the new version
            }
            catch (Exception ex)
            {
                UpdateStatus = ex is InvalidOperationException ? ex.Message : "Couldn't download the update. Try again later.";
                IsUpdating = false;
            }
        }


        // ---------------- pick several to delete ----------------
        [ObservableProperty] private bool _isPicking;
        public int PickedCount => MacrosView.Cast<Macro>().Count(x => x.IsPicked);
        public void TogglePick(object o) { if (o is Macro x) { x.IsPicked = !x.IsPicked; OnPropertyChanged(nameof(PickedCount)); } }
        public void BeginPick(object o) { StartPicking(); TogglePick(o); }
        [RelayCommand] private void StartPicking() { foreach (var x in MacrosView.Cast<Macro>()) x.IsPicked = false; IsPicking = true; OnPropertyChanged(nameof(PickedCount)); }
        [RelayCommand] private void CancelPicking() { foreach (var x in MacrosView.Cast<Macro>()) x.IsPicked = false; IsPicking = false; OnPropertyChanged(nameof(PickedCount)); }
        [RelayCommand] private void PickAll()
        {
            var all = MacrosView.Cast<Macro>().ToList();
            bool every = all.All(x => x.IsPicked);
            foreach (var x in all) x.IsPicked = !every;
            OnPropertyChanged(nameof(PickedCount));
        }
        [RelayCommand] private void DeletePicked()
        {
            var list = MacrosView.Cast<Macro>().Where(x => x.IsPicked).ToList();
            if (list.Count == 0) return;
            if (!ConfirmPick(list.Count == 1 ? $"Delete “{list[0].Name}”?" : $"Delete {list.Count} macros?", "You can't undo this.")) return;
            foreach (var m in list) { Engine.Stop(m); Macros.Remove(m); }
            Selected = Macros.FirstOrDefault();
            IsPicking = false;
            OnPropertyChanged(nameof(PickedCount));
        }

        /// <summary>Asks before deleting; the window sets this to its confirm dialog.</summary>
        public Func<string, string, bool> ConfirmPick { get; set; } = (t, m) => true;

        public void RestoreDefaults()
        {
            var d = new AppSettings();
            var s = Settings;
            s.PanicVk = d.PanicVk; s.PanicNeedsCtrl = d.PanicNeedsCtrl;
            s.ArmVk = d.ArmVk; s.ArmNeedsCtrl = d.ArmNeedsCtrl;
            s.OverlayVk = d.OverlayVk; s.OverlayNeedsCtrl = d.OverlayNeedsCtrl; s.OverlayAlways = d.OverlayAlways; s.OverlayClock = d.OverlayClock; s.OverlayOpen = d.OverlayOpen; s.OverlayOpacity = d.OverlayOpacity; s.OverlayScale = d.OverlayScale; s.OverlayPositions.Clear(); OverlayMoved?.Invoke();
            s.Sounds = d.Sounds; s.Overlay = d.Overlay; s.OverlayCorner = d.OverlayCorner;
            s.CloseToTray = d.CloseToTray; s.StartWithWindows = d.StartWithWindows; s.RunAsAdmin = d.RunAsAdmin; s.CheckUpdates = d.CheckUpdates;
            s.RecordStopVk = d.RecordStopVk; s.TriggersEnabled = d.TriggersEnabled; s.Theme = d.Theme;
            ShowToast("Settings restored to defaults. Your macros are unchanged.");
        }

        [RelayCommand]
        private void Delete()
        {
            var m = Selected; if (m == null) return;
            DeleteConfirm = false;
            Engine.Stop(m);
            int i = Macros.IndexOf(m);
            Macros.Remove(m);
            Selected = Macros.Count == 0 ? null : Macros[Math.Clamp(i, 0, Macros.Count - 1)];
        }

        [RelayCommand]
        private void ToggleRun(Macro m)
        {
            m ??= Selected; if (m == null) return;
            Engine.Toggle(m);
        }

        [RelayCommand]
        private void TestRun()
        {
            var m = Selected; if (m == null) return;
            if (_testTimer != null) { _testTimer.Stop(); _testTimer = null; TestText = "Test run"; return; }
            if (m.IsRunning) { Engine.Stop(m); return; }
            int n = 3;
            TestText = $"Starting in {n}…";
            _testTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _testTimer.Tick += (s, e) =>
            {
                n--;
                if (n > 0) { TestText = $"Starting in {n}…"; return; }
                _testTimer.Stop(); _testTimer = null;
                TestText = "Test run";
                Engine.Start(m, testOnce: true);
            };
            _testTimer.Start();
        }

        [RelayCommand]
        private void StopAll()
        {
            Engine.StopAll();
        }

        // ---------- steps ----------
        [RelayCommand]
        private void AddStep(string type)
        {
            IsAddStepOpen = false;
            var m = Selected; if (m == null) return;
            var (cx, cy) = InputSender.CursorPos();
            var s = type switch
            {
                "Key" => new Step { Type = StepType.Key, Vk = 0x57 },
                "Move" => new Step { Type = StepType.Move, X = cx, Y = cy },
                "Drag" => new Step { Type = StepType.Drag, X = cx, Y = cy, X2 = cx + 200, Y2 = cy },
                "Scroll" => new Step { Type = StepType.Scroll, Scroll = -3 },
                "Wait" => new Step { Type = StepType.Wait, DelayMs = 500 },
                "Text" => new Step { Type = StepType.Text, Text = "gg", TextEnter = true },
                _ => new Step { Type = StepType.Click, X = cx, Y = cy }
            };
            s.DelayMs = type == "Wait" ? 500 : 50;
            foreach (var o in m.Steps) o.IsExpanded = false;
            s.IsExpanded = true;
            m.Steps.Add(s);
        }

        [RelayCommand]
        private void RemoveStep(Step s) => Selected?.Steps.Remove(s);

        [RelayCommand]
        private void DuplicateStep(Step s)
        {
            var m = Selected; if (m == null || s == null) return;
            var c = s.Clone(); c.IsExpanded = false; c.IsCapturing = false;
            m.Steps.Insert(m.Steps.IndexOf(s) + 1, c);
        }

        [RelayCommand]
        private void MoveStepUp(Step s)
        {
            var m = Selected; if (m == null) return;
            int i = m.Steps.IndexOf(s); if (i > 0) m.Steps.Move(i, i - 1);
        }

        [RelayCommand]
        private void MoveStepDown(Step s)
        {
            var m = Selected; if (m == null) return;
            int i = m.Steps.IndexOf(s); if (i >= 0 && i < m.Steps.Count - 1) m.Steps.Move(i, i + 1);
        }

        public void MoveStep(Step s, int newIndex)
        {
            var m = Selected; if (m == null) return;
            int i = m.Steps.IndexOf(s);
            newIndex = Math.Clamp(newIndex, 0, m.Steps.Count - 1);
            if (i >= 0 && i != newIndex) m.Steps.Move(i, newIndex);
        }

        [RelayCommand]
        private void ToggleStep(Step s)
        {
            if (s == null || Selected == null) return;
            bool open = !s.IsExpanded;
            foreach (var o in Selected.Steps) o.IsExpanded = false;
            s.IsExpanded = open;
        }

        [RelayCommand]
        private void ClearSteps()
        {
            Selected?.Steps.Clear();
        }

        // ---------- picking a point on screen ----------
        [RelayCommand]
        private void PickPoint(object target)
        {
            if (PickPointHandler == null) return;
            var p = PickPointHandler();
            if (p == null) return;
            switch (target)
            {
                case Step s:
                    s.X = p.Value.X; s.Y = p.Value.Y;
                    if (s.Type == StepType.Click) s.AtPoint = true;
                    if (s.Type == StepType.Drag) s.DragFromCursor = false;
                    break;
                case Macro m:
                    m.ClickX = p.Value.X; m.ClickY = p.Value.Y; m.ClickAtPoint = true;
                    break;
            }
        }

        [RelayCommand]
        private void PickDragEnd(Step s)
        {
            if (PickPointHandler == null || s == null) return;
            var p = PickPointHandler();
            if (p == null) return;
            s.X2 = p.Value.X; s.Y2 = p.Value.Y;
        }

        // ---------- recording ----------
        [RelayCommand]
        private void Record()
        {
            if (IsRecording) { StopRecording(); return; }
            var m = Selected; if (m == null || m.IsClicker) return;
            CancelCapture();
            Engine.StopAll();
            _recordTarget = m;
            RequestHideWindow?.Invoke(true);
            // small delay so the click on "Record" and the window hiding aren't recorded
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            t.Tick += (s, e) => { t.Stop(); _recorder.Begin(); IsRecording = true; };
            t.Start();
        }

        public void StopRecording()
        {
            if (!IsRecording) return;
            var steps = _recorder.End();
            IsRecording = false;
            var m = _recordTarget ?? Selected;
            if (m != null)
            {
                foreach (var s in steps) m.Steps.Add(s);
                Selected = m;
            }
            RequestHideWindow?.Invoke(false);
            ShowToast(steps.Count == 0 ? "Nothing was recorded." : $"Recorded {steps.Count} step{(steps.Count == 1 ? "" : "s")}. Tweak the timing below if you like.");
        }

        // ---------- import / export ----------
        [RelayCommand]
        private void Import()
        {
            var dlg = new OpenFileDialog { Filter = "Tempo macros (*.tempo)|*.tempo|JSON files (*.json)|*.json|All files|*.*", Title = "Import macros" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var list = Storage.Import(dlg.FileName);
                int renamed = 0;
                foreach (var m in list)
                {
                    // Never end up with two macros of the same name: "Combo" becomes "Combo (2)".
                    var baseName = m.Name;
                    for (int n = 2; Macros.Any(o => string.Equals(o.Name, m.Name, StringComparison.OrdinalIgnoreCase)); n++) m.Name = $"{baseName} ({n})";
                    if (m.Name != baseName) renamed++;
                    Macros.Add(m);
                }
                Selected = list.First();
                int clashes = list.Count(m => m.HasClash);
                string msg = $"Imported {list.Count} macro{(list.Count == 1 ? "" : "s")}, switched off for now.";
                if (renamed > 0) msg += $" {renamed} renamed to avoid duplicate names.";
                if (clashes > 0) msg += $" {clashes} use{(clashes == 1 ? "s" : "")} a key another macro already has: look for the red warning.";
                ShowToast(msg);
            }
            catch (Exception ex) { ShowToast("Import failed: " + ex.Message); }
        }

        [RelayCommand]
        private void Export(Macro only)
        {
            var list = only != null ? new List<Macro> { only } : Macros.ToList();
            if (list.Count == 0) return;
            if (only == null && PickMacrosToExport != null)
            {
                list = PickMacrosToExport(list);
                if (list == null || list.Count == 0) return;
                if (list.Count == 1) only = list[0];
            }
            string name = only != null ? Sanitize(only.Name) : "My Tempo macros";
            var dlg = new SaveFileDialog { Filter = "Tempo macros (*.tempo)|*.tempo", FileName = name + ".tempo", Title = "Export macros" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                Storage.Export(dlg.FileName, list);
                ShowToast($"Exported {list.Count} macro{(list.Count == 1 ? "" : "s")}.");
            }
            catch (Exception ex) { ShowToast("Export failed: " + ex.Message); }
        }

        private static string Sanitize(string s)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(c, '-');
            return s;
        }

        // ---------- misc ----------
        [RelayCommand]
        private void ToggleSounds() => Settings.Sounds = !Settings.Sounds;

        private DispatcherTimer _toastTimer;
        public void ShowToast(string text)
        {
            Toast = text;
            _toastTimer?.Stop();
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
            _toastTimer.Tick += (s, e) => { Toast = null; _toastTimer.Stop(); };
            _toastTimer.Start();
        }

        /// <summary>Finishes when the latest change to Windows' startup entries is done.</summary>
        public System.Threading.Tasks.Task StartupSync { get; private set; } = System.Threading.Tasks.Task.CompletedTask;

        /// <summary>Applies "Start with Windows" and "Run as administrator" to Windows, in the background.</summary>
        public void ApplyStartup()
        {
            StartupSync = StartupSync.ContinueWith(_ =>
            {
                try { WindowsStartup.Sync(Settings.StartWithWindows, Settings.RunAsAdmin); }
                catch (Exception ex) { _ui.BeginInvoke(() => ShowToast("Couldn't change startup setting: " + ex.Message)); }
            }, System.Threading.Tasks.TaskScheduler.Default);
        }
    }
}

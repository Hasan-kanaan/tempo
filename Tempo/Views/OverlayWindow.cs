using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>
    /// One floating piece of the in-game overlay (the bar, or a panel). See-through to clicks until the
    /// overlay key makes it clickable; then it can be dragged anywhere and remembers where it was left.
    /// </summary>
    public class OverlayPiece : Window
    {
        private readonly string _key;
        private readonly AppSettings _settings;
        private readonly Action _moved;
        protected bool Interactive;

        public OverlayPiece(string key, AppSettings settings, Action moved)
        {
            _key = key; _settings = settings; _moved = moved;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Tempo overlay";
            FontFamily = OverlayWindow.Ui;
            SourceInitialized += (s, e) => { ApplyStyle(); ApplyLook(); };
            SizeChanged += (s, e) => ApplyStyle();
            IsVisibleChanged += (s, e) => { if (IsVisible) ApplyStyle(); };
            _settings.PropertyChanged += (s, e) => { if (e.PropertyName is nameof(AppSettings.OverlayOpacity) or nameof(AppSettings.OverlayScale)) ApplyLook(); };
            MouseLeftButtonDown += (s, e) =>
            {
                if (!Interactive || e.ButtonState != MouseButtonState.Pressed) return;
                try { DragMove(); } catch { }
                _settings.OverlayPositions[_key] = new[] { Math.Round(Left), Math.Round(Top) };
                _moved?.Invoke();
            };
        }

        /// <summary>Puts the piece where it was dragged to, or at the given spot the first time.</summary>
        public void Place(double x, double y)
        {
            if (_settings.OverlayPositions.TryGetValue(_key, out var p) && p?.Length == 2) { x = p[0]; y = p[1]; }
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            Left = Math.Clamp(x, vs.Left, Math.Max(vs.Left, vs.Right - 60));
            Top = Math.Clamp(y, vs.Top, Math.Max(vs.Top, vs.Bottom - 30));
        }

        private void ApplyLook()
        {
            Opacity = Math.Clamp(_settings.OverlayOpacity, 0.25, 1);
            double k = Math.Clamp(_settings.OverlayScale, 0.6, 1.6);
            if (Content is FrameworkElement fe) fe.LayoutTransform = Math.Abs(k - 1) < 0.01 ? Transform.Identity : new ScaleTransform(k, k);
        }

        public bool HasSavedSpot => _settings.OverlayPositions.ContainsKey(_key);

        public virtual void SetInteractive(bool on)
        {
            Interactive = on;
            Cursor = on ? Cursors.SizeAll : null;
            ApplyStyle();
        }

        private void ApplyStyle()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
            if (Interactive) ex &= ~(long)(Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE);
            else ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        }

        public void KeepOnTop()
        {
            if (!IsVisible) return;
            var hwnd = new WindowInteropHelper(this).Handle;
            // WPF can rewrite the window style on its own (e.g. after a resize), which would make the overlay
            // catch clicks while it should let them through. Put it back if that happened.
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            if (((ex & Native.WS_EX_TRANSPARENT) != 0) == Interactive) ApplyStyle();
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// The in-game overlay bar: tabs for macros, timers and notes, plus the next timer.
    /// Each tab opens its own panel, which stays open until closed, and can be dragged anywhere.
    /// </summary>
    public class OverlayWindow : OverlayPiece
    {
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        private readonly MainViewModel _vm;
        private readonly DispatcherTimer _timer;
        private readonly Button[] _tabs = new Button[3];
        private readonly OverlayPiece[] _panels = new OverlayPiece[3];
        private readonly ContentControl[] _bodies = new ContentControl[3];
        private readonly TextBlock _hint;
        private readonly Border _dot;
        private readonly TextBlock _nextTimer;
        private readonly Border _nextBox;
        private readonly TextBlock _clock;
        private IntPtr _gameWindow;
        private NoteFolder _noteFolder;
        private int _noteFile;

        internal static readonly FontFamily Ui = new("Segoe UI Variable Text, Segoe UI");
        private static readonly Brush White = Brushes.White;
        private static readonly Brush Grey = Freeze(new SolidColorBrush(Color.FromRgb(139, 147, 163)));
        private static readonly Brush DimGrey = Freeze(new SolidColorBrush(Color.FromRgb(93, 101, 117)));
        private static readonly Brush Blue = Freeze(new SolidColorBrush(Color.FromRgb(140, 192, 255)));
        private static readonly Brush BlueBg = Freeze(new SolidColorBrush(Color.FromArgb(70, 90, 162, 255)));
        private static readonly Brush Green = Freeze(new SolidColorBrush(Color.FromRgb(61, 220, 151)));
        private static readonly Brush Yellow = Freeze(new SolidColorBrush(Color.FromRgb(255, 214, 102)));
        private static readonly Brush Accent = Freeze(new SolidColorBrush(Color.FromRgb(46, 111, 216)));
        private static readonly Brush TabGrey = Freeze(new SolidColorBrush(Color.FromRgb(174, 182, 196)));
        private static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)));
        private static readonly Brush Fill = Freeze(new SolidColorBrush(Color.FromRgb(90, 162, 255)));
        private static readonly Brush Glass = Freeze(new SolidColorBrush(Color.FromArgb(215, 11, 13, 17)));
        private static readonly Brush Edge = Freeze(new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)));
        private static readonly Brush EdgeHot = Freeze(new SolidColorBrush(Color.FromArgb(150, 90, 162, 255)));
        private static Brush Freeze(Brush b) { b.Freeze(); return b; }
        private static readonly string[] Names = { "Macros", "Timers", "Notes" };
        /// <summary>Each tab's bit in AppSettings.OverlayOpen and its saved-position name. Slot 1 used to be counters.</summary>
        private static readonly int[] Slots = { 0, 2, 3 };
        private const int MacrosTab = 0, TimersTab = 1, NotesTab = 2;

        public OverlayWindow(MainViewModel vm) : base("bar", vm.Settings, vm.SaveSoon)
        {
            _vm = vm;
            DataContext = vm;

            // ---- the bar: logo | macros | timers | notes      next timer      clock
            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            var logo = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = (Brush)Application.Current.FindResource("LogoTile"),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3A, 0x41, 0x50)), BorderThickness = new Thickness(1),
                Child = new Icon { Data = (Geometry)Application.Current.FindResource("I.Bolt"), Filled = true, Size = 12, Foreground = (Brush)Application.Current.FindResource("LogoGrad"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            bar.Children.Add(logo);
            string[] icons = { "I.Bolt", "I.Clock", "I.Note" };
            for (int i = 0; i < Slots.Length; i++)
            {
                int tab = i;
                var b = new Button { Width = 36, Height = 30, Margin = new Thickness(1, 0, 1, 0), ToolTip = Names[i], Cursor = Cursors.Hand, Focusable = false, Template = FlatButton() };
                b.Content = new Icon { Data = (Geometry)Application.Current.FindResource(icons[i]), Size = 15, Thickness = 1.9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                b.Click += (s, e) => Toggle(tab);
                _tabs[i] = b;
                bar.Children.Add(b);
            }
            _nextTimer = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) };
            var nextRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            nextRow.Children.Add(new Border { Width = 1, Height = 18, Background = Edge, Margin = new Thickness(6, 0, 8, 0) });
            nextRow.Children.Add(new Icon { Data = (Geometry)Application.Current.FindResource("I.Clock"), Size = 13, Thickness = 1.9, Foreground = Blue, VerticalAlignment = VerticalAlignment.Center });
            nextRow.Children.Add(_nextTimer);
            _nextBox = new Border { VerticalAlignment = VerticalAlignment.Center, Child = nextRow };
            bar.Children.Add(_nextBox);
            // time of day (optional)
            _clock = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = TabGrey, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 2, 0) };
            bar.Children.Add(_clock);
            // status dot: blue while the overlay is clickable and draggable, grey while clicks go to the game
            _dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Background = DimGrey };
            bar.Children.Add(_dot);
            var pill = new Border { Background = Glass, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(19), Padding = new Thickness(4, 4, 10, 4), Child = bar };

            var top = new StackPanel { Orientation = Orientation.Horizontal };
            top.Children.Add(pill);

            // ---- alert / recording / hint lines
            var alert = Line("", White, FontWeights.SemiBold, 13);
            alert.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.AlertText)));
            alert.VerticalAlignment = VerticalAlignment.Center;
            var alertRow = new StackPanel { Orientation = Orientation.Horizontal };
            alertRow.Children.Add(new Icon { Data = (Geometry)Application.Current.FindResource("I.Clock"), Size = 16, Thickness = 1.9, Foreground = Blue, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            alertRow.Children.Add(alert);
            var alertBox = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 8, 16, 9), Margin = new Thickness(0, 8, 0, 0), Background = Glass, BorderBrush = EdgeHot, BorderThickness = new Thickness(1), Child = alertRow, HorizontalAlignment = HorizontalAlignment.Left };
            alertBox.SetBinding(VisibilityProperty, new Binding(nameof(MainViewModel.AlertText)) { Converter = new NullToVisibilityConverter() });

            var rec = Line("", White, FontWeights.SemiBold, 12);
            rec.SetBinding(TextBlock.TextProperty, new Binding(nameof(MainViewModel.RecordStopKeyName)) { StringFormat = "●  Recording · press {0} to stop" });
            var recBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 12, 6), Margin = new Thickness(0, 6, 0, 0), Background = Glass, Child = rec, HorizontalAlignment = HorizontalAlignment.Left };
            recBox.SetBinding(VisibilityProperty, new Binding(nameof(MainViewModel.IsRecording)) { Converter = new BoolToVisibilityConverter() });

            _hint = Line("", Blue, FontWeights.SemiBold, 11.5);
            _hint.Margin = new Thickness(12, 6, 0, 0);
            _hint.TextWrapping = TextWrapping.Wrap; _hint.MaxWidth = 300;

            var stack = new StackPanel();
            stack.Children.Add(top);
            stack.Children.Add(_hint);
            stack.Children.Add(alertBox);
            stack.Children.Add(recBox);
            Content = new Border { Margin = new Thickness(6), Child = stack };

            // ---- one floating window per panel
            for (int i = 0; i < Slots.Length; i++) _panels[i] = MakePanel(i);

            KeyDown += (s, e) => { if (e.Key == Key.Escape && _vm.OverlayInteractive) _vm.OverlayInteractive = false; };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) =>
            {
                UpdateNextTimer();
                KeepOnTop();
                foreach (var p in _panels) p.KeepOnTop();
            };
            _timer.Start();

            vm.PropertyChanged += OnVmChanged;
            vm.Settings.OverlayOpen &= ~2; // the counters panel is gone
            vm.Settings.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName is nameof(AppSettings.OverlayOpen) or nameof(AppSettings.OverlayKeyText) or nameof(AppSettings.OverlayClock)) { UpdateTabs(); Sync(); }
            };
            vm.OverlayMoved += () => { Arrange(); };
            vm.Notes.GamesChanged += () => RefreshPanel(NotesTab);
            vm.Timers.Timers.CollectionChanged += (s, e) => { RefreshPanel(TimersTab); };
            vm.Macros.CollectionChanged += (s, e) => RefreshPanel(MacrosTab);
            UpdateTabs();
        }

        private OverlayPiece MakePanel(int i)
        {
            var piece = new OverlayPiece("p" + Slots[i], _vm.Settings, _vm.SaveSoon);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var close = new Button { Width = 22, Height = 20, Focusable = false, Cursor = Cursors.Hand, Template = FlatButton(), Background = Brushes.Transparent, ToolTip = "Close",
                Content = new TextBlock { Text = "✕", FontSize = 11, Foreground = Grey, HorizontalAlignment = HorizontalAlignment.Center } };
            close.Click += (s, e) => Toggle(i);
            close.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(Line(Names[i].ToUpperInvariant(), DimGrey, FontWeights.Bold, 10.5));
            var body = new ContentControl();
            _bodies[i] = body;
            var sp = new StackPanel();
            sp.Children.Add(head);
            sp.Children.Add(body);
            var frame = new Border { Background = Glass, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 12, 12), Width = 300, Child = sp };
            piece.Content = new Border { Margin = new Thickness(6), Child = frame };
            piece.Tag = (frame, close);
            return piece;
        }

        private void Toggle(int tab)
        {
            _vm.Settings.OverlayOpen ^= 1 << Slots[tab];
        }

        private bool IsOpen(int tab) => (_vm.Settings.OverlayOpen & (1 << Slots[tab])) != 0;

        // ---------- look ----------

        private static TextBlock Line(string text, Brush fg, FontWeight w, double size) =>
            new() { Text = text, Foreground = fg, FontWeight = w, FontSize = size, FontFamily = Ui, TextTrimming = TextTrimming.CharacterEllipsis };

        private static ControlTemplate FlatButton()
        {
            var t = new ControlTemplate(typeof(Button));
            var b = new FrameworkElementFactory(typeof(Border), "B");
            b.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            b.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            b.AppendChild(cp);
            t.VisualTree = b;
            return t;
        }

        private static Button SmallButton(string text, Action act, bool primary = false)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = primary ? White : Blue, HorizontalAlignment = HorizontalAlignment.Center },
                Width = 30, Height = 24, Margin = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand, Focusable = false, Template = FlatButton(),
                Background = primary ? new SolidColorBrush(Color.FromRgb(46, 111, 216)) : BlueBg
            };
            b.Click += (s, e) => act();
            return b;
        }

        private void UpdateTabs()
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                bool open = IsOpen(i);
                _tabs[i].Background = open ? Accent : Brushes.Transparent;
                ((Icon)_tabs[i].Content).Foreground = open ? White : TabGrey;
            }
            _hint.Visibility = Visibility.Collapsed;
            _dot.Background = _vm.OverlayInteractive ? Fill : DimGrey;
            _dot.ToolTip = _vm.OverlayInteractive ? $"Clickable. {_vm.Settings.OverlayKeyText} or Esc gives clicks back to the game" : $"Press {_vm.Settings.OverlayKeyText} to click and move the overlay";
            UpdateNextTimer();
        }

        internal void RefreshPanel(int i)
        {
            if (!_panels[i].IsVisible && !IsOpen(i)) return;
            _bodies[i].Content = i switch { MacrosTab => MacrosPanel(), TimersTab => TimersPanel(), _ => NotesPanel() };
        }

        private void UpdateNextTimer()
        {
            _clock.Visibility = _vm.Settings.OverlayClock ? Visibility.Visible : Visibility.Collapsed;
            _clock.Text = DateTime.Now.ToString("t");
            var next = _vm.Timers.Timers.Where(t => t.IsRunning && t.IsCountdown).OrderBy(t => t.Remaining).FirstOrDefault();
            _nextBox.Visibility = next == null ? Visibility.Collapsed : Visibility.Visible;
            if (next != null) _nextTimer.Text = next.Display;
        }

        private static TextBlock Empty(string s)
        {
            var t = Line(s, DimGrey, FontWeights.Normal, 12);
            t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        // ---------- panels ----------

        internal FrameworkElement MacrosPanel()
        {
            var sp = new StackPanel();
            var list = _vm.Macros.Where(m => m.Armed && m.TriggerVk != 0).ToList();
            if (list.Count == 0) sp.Children.Add(Empty("No macros with a trigger key yet."));
            foreach (var m in list)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 3) };
                var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetBinding(Shape.FillProperty, new Binding(nameof(Macro.IsRunning)) { Source = m, Converter = new BoolBrush(Green, DimGrey) });
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                var key = Line("", Grey, FontWeights.SemiBold, 11.5);
                key.SetBinding(TextBlock.TextProperty, new Binding(nameof(Macro.TriggerKeyText)) { Source = m });
                key.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(key, Dock.Right);
                row.Children.Add(key);
                var name = Line("", White, FontWeights.SemiBold, 12.5);
                name.SetBinding(TextBlock.TextProperty, new Binding(nameof(Macro.Name)) { Source = m });
                row.Children.Add(name);
                sp.Children.Add(row);
            }
            return sp;
        }

        internal FrameworkElement TimersPanel()
        {
            var sp = new StackPanel();
            var list = _vm.Timers.Timers.Where(t => t.IsClock).ToList();
            if (list.Count == 0) sp.Children.Add(Empty("No timers yet. Make one in Tempo's Timers tab."));
            foreach (var t in list)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
                if (_vm.OverlayInteractive)
                {
                    var reset = SmallButton("↺", () => _vm.Timers.ResetCommand.Execute(t));
                    DockPanel.SetDock(reset, Dock.Right); row.Children.Add(reset);
                    var go = SmallButton("", () => _vm.Timers.StartPauseCommand.Execute(t), true);
                    ((TextBlock)go.Content).SetBinding(TextBlock.TextProperty, new Binding(nameof(TimerItem.IsRunning)) { Source = t, Converter = new BoolText("❚❚", "▶") });
                    DockPanel.SetDock(go, Dock.Right); row.Children.Add(go);
                    if (t.IsStopwatch)
                    {
                        var lap = SmallButton("Lap", () => _vm.Timers.AddLapCommand.Execute(t)); lap.Width = 38;
                        DockPanel.SetDock(lap, Dock.Right); row.Children.Add(lap);
                    }
                }
                var val = Line("", White, FontWeights.Bold, 14);
                val.SetBinding(TextBlock.TextProperty, new Binding(nameof(TimerItem.Display)) { Source = t });
                val.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(TimerItem.IsRunning)) { Source = t, Converter = new BoolBrush(Blue, Grey) });
                val.Margin = new Thickness(10, 0, 4, 0); val.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(val, Dock.Right); row.Children.Add(val);
                row.Children.Add(NameAndKey(t));
                sp.Children.Add(row);
                if (t.IsStopwatch) { row.Margin = new Thickness(0, 2, 0, 10); continue; } // counts up: no progress bar
                var track = new Grid { Height = 3, Margin = new Thickness(0, 2, 0, 8) };
                track.Children.Add(new Border { Background = Track, CornerRadius = new CornerRadius(2) });
                var bar = new Border { Background = Fill, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
                var mb = new MultiBinding { Converter = new MulConverter() };
                mb.Bindings.Add(new Binding(nameof(TimerItem.Progress)) { Source = t });
                mb.Bindings.Add(new Binding(nameof(ActualWidth)) { Source = track });
                bar.SetBinding(WidthProperty, mb);
                track.Children.Add(bar);
                sp.Children.Add(track);
            }
            return sp;
        }

        private static FrameworkElement NameAndKey(TimerItem t)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var name = Line("", White, FontWeights.SemiBold, 12.5);
            name.SetBinding(TextBlock.TextProperty, new Binding(nameof(TimerItem.Name)) { Source = t });
            sp.Children.Add(name);
            var sub = Line("", DimGrey, FontWeights.Normal, 11);
            sub.SetBinding(TextBlock.TextProperty, new Binding(nameof(TimerItem.Summary)) { Source = t });
            sp.Children.Add(sub);
            return sp;
        }

        internal FrameworkElement NotesPanel()
        {
            var folders = _vm.Notes.Data.Folders;
            var sp = new StackPanel();
            if (folders.Count == 0) { sp.Children.Add(Empty("No notes yet. Add a game in Tempo's Notes tab.")); return sp; }

            // the game you're playing wins, unless you picked another folder by hand
            var playing = folders.FirstOrDefault(f => f.IsGameRunning);
            if (_noteFolder == null || !folders.Contains(_noteFolder)) { _noteFolder = playing ?? folders[0]; _noteFile = 0; }

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (_vm.OverlayInteractive && folders.Count > 1)
            {
                var next = SmallButton("›", () => { _noteFolder = folders[(folders.IndexOf(_noteFolder) + 1) % folders.Count]; _noteFile = 0; RefreshPanel(NotesTab); });
                DockPanel.SetDock(next, Dock.Right); head.Children.Add(next);
                var prev = SmallButton("‹", () => { _noteFolder = folders[(folders.IndexOf(_noteFolder) - 1 + folders.Count) % folders.Count]; _noteFile = 0; RefreshPanel(NotesTab); });
                DockPanel.SetDock(prev, Dock.Right); head.Children.Add(prev);
            }
            var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(Line(_noteFolder.Name, White, FontWeights.Bold, 13.5));
            if (_noteFolder.IsGameRunning) { var p = Line("  · Playing", Green, FontWeights.SemiBold, 11.5); p.VerticalAlignment = VerticalAlignment.Center; title.Children.Add(p); }
            head.Children.Add(title);
            sp.Children.Add(head);

            var files = _noteFolder.Files;
            if (files.Count == 0) { sp.Children.Add(Empty("This folder has no files.")); return sp; }
            _noteFile = Math.Clamp(_noteFile, 0, files.Count - 1);
            if (files.Count > 1)
            {
                var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                for (int i = 0; i < files.Count; i++)
                {
                    int idx = i;
                    var chip = new Button
                    {
                        Content = new TextBlock { Text = files[i].Name, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = i == _noteFile ? Blue : Grey, Margin = new Thickness(9, 3, 9, 4) },
                        Margin = new Thickness(0, 0, 4, 4), Template = FlatButton(), Focusable = false, Cursor = Cursors.Hand,
                        Background = i == _noteFile ? BlueBg : Freeze(new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)))
                    };
                    chip.Click += (s, e) => { _noteFile = idx; RefreshPanel(NotesTab); };
                    chips.Children.Add(chip);
                }
                sp.Children.Add(chips);
            }

            var body = new StackPanel();
            var file = files[_noteFile];
            if (file.Items.Count == 0) body.Children.Add(Empty("Empty file."));
            foreach (var item in file.Items)
            {
                if (!string.IsNullOrWhiteSpace(item.Title)) { var t = Line(item.Title, Grey, FontWeights.SemiBold, 11.5); t.Margin = new Thickness(0, 2, 0, 5); body.Children.Add(t); }
                var c = FilePreview.Content(item);
                c.Resources = ThemeManager.DarkBrushes(); // the overlay is dark in the light theme too
                if (c is RichTextBox rtb) rtb.Foreground = White;
                if (c is TextBlock tb) tb.Foreground = DimGrey;
                body.Children.Add(c);
            }
            sp.Children.Add(new ScrollViewer { Content = body, MaxHeight = 440, VerticalScrollBarVisibility = _vm.OverlayInteractive ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden });
            return sp;
        }

        // ---------- show / hide / clickable ----------

        private void OnVmChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainViewModel.OverlayVisible) or nameof(MainViewModel.AlertText)) Sync();
            if (e.PropertyName == nameof(MainViewModel.OverlayInteractive)) SetAllInteractive(_vm.OverlayInteractive);
            if (e.PropertyName == nameof(MainViewModel.RunningCount)) RefreshPanel(MacrosTab);
        }

        public void Sync()
        {
            bool show = _vm.OverlayVisible;
            if (show && !IsVisible) { Show(); Arrange(); }
            else if (!show && IsVisible) Hide();
            for (int i = 0; i < Slots.Length; i++)
            {
                bool want = show && IsOpen(i);
                if (want && !_panels[i].IsVisible) { RefreshPanel(i); _panels[i].Show(); _panels[i].SetInteractive(_vm.OverlayInteractive); Arrange(); }
                else if (!want && _panels[i].IsVisible) _panels[i].Hide();
            }
        }

        /// <summary>Puts the bar and panels where they were dragged to, or stacks them in the top-left corner.</summary>
        private void Arrange()
        {
            var wa = SystemParameters.WorkArea;
            Place(wa.Left + 10, wa.Top + 10);
            double y = Top + Math.Max(ActualHeight, 50) + 2;
            double x = Left;
            for (int i = 0; i < Slots.Length; i++)
            {
                var p = _panels[i];
                p.Place(x, y);
                if (!p.HasSavedSpot && p.IsVisible) y += Math.Max(p.ActualHeight, 60) + 2;
            }
        }

        private void SetAllInteractive(bool on)
        {
            Sync();
            SetInteractive(on);
            foreach (var p in _panels)
            {
                p.SetInteractive(on);
                if (p.Tag is ValueTuple<Border, Button> t) { t.Item1.BorderBrush = on ? EdgeHot : Edge; t.Item2.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
            }
            UpdateTabs();
            for (int i = 0; i < Slots.Length; i++) RefreshPanel(i);
            var hwnd = new WindowInteropHelper(this).Handle;
            if (on)
            {
                // Take focus from the game so it lets go of the mouse.
                _gameWindow = GetForegroundWindow();
                keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); // tap Alt: lets us take the focus
                SetForegroundWindow(hwnd);
            }
            else
            {
                if (_gameWindow != IntPtr.Zero && _gameWindow != hwnd) SetForegroundWindow(_gameWindow);
                _gameWindow = IntPtr.Zero;
            }
        }

        private class BoolBrush : IValueConverter
        {
            private readonly Brush _on, _off;
            public BoolBrush(Brush on, Brush off) { _on = on; _off = off; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is true ? _on : _off;
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => null;
        }

        private class BoolText : IValueConverter
        {
            private readonly string _on, _off;
            public BoolText(string on, string off) { _on = on; _off = off; }
            public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is true ? _on : _off;
            public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => null;
        }
    }
}

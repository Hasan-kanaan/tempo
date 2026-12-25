using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Tempo.Core;

namespace Tempo.Views
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;
        public bool ReallyClose { get; set; }
        public event Action ClosedToTray;

        public MainWindow(MainViewModel vm)
        {
            InitializeComponent();
            _vm = vm;
            DataContext = vm;
            BuildAddStepMenu();
            vm.PickPointHandler = PickPoint;
            vm.RequestHideWindow += hide =>
            {
                if (hide) Hide();
                else ShowFromTray();
            };
            StateChanged += (s, e) => Shell.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1, round = 2;
                try
                {
                    Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                    Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
                }
                catch { }
            };
            Loaded += (s, e) =>
            {
                KeepInside(SettingsPopup, SettingsBtn);
                _vm.ConfirmPick = (t, m) => ConfirmDialog.Ask(this, t, m, "Delete");
                KeepInside(AddStepPopup, AddStepBtn);
                SettingsPopup.Opened += (s2, e2) => SettingsScroll.MaxHeight = Math.Max(220, ActualHeight - 230);
            };
            _vm.PickMacrosToExport = list => PickMacrosDialog.Ask(this, list);
            Deactivated += (s, e) => _vm.IsSettingsOpen = false;
            LocationChanged += (s, e) => _vm.IsSettingsOpen = false;
            PreviewMouseDown += (s, e) =>
            {
                if (_vm.IsSettingsOpen && e.OriginalSource is DependencyObject src && FindParent<Button>(src) != SettingsBtn && !IsInside(src, SettingsPopup.Child)) _vm.IsSettingsOpen = false;
                // clicking anywhere else cancels a "press a key" prompt
                if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) == null) _vm.CancelCapture();
            };
        }

        public void ShowFromTray()
        {
            if (ReallyClose || _closed) return;
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true; Topmost = false;
            Focus();
        }

        private void BuildAddStepMenu()
        {
            var rows = new (string type, string title, string sub)[]
            {
                ("Click", "Mouse click", "Click, double-click or hold a button, at the cursor or a point"),
                ("Key", "Key press", "Tap a key, hold it for a time, or hold until released"),
                ("Move", "Move mouse", "Jump to an exact screen position"),
                ("Drag", "Drag", "Hold a button, move to a point, let go"),
                ("Scroll", "Scroll", "Wheel up or down"),
                ("Text", "Type text", "Types a word or line, e.g. a chat message"),
                ("Wait", "Delay", "Pause before the next step"),
            };
            // two columns so the menu fits on short screens
            var grid2 = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 0, -8, -8) };
            AddStepMenu.Children.Add(grid2);
            var conv = (StepVisualConverter)FindResource("StepIcon");
            var fg = (StepVisualConverter)FindResource("StepFg");
            var bg = (StepVisualConverter)FindResource("StepBg");
            foreach (var r in rows)
            {
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var box = new Border
                {
                    Width = 32, Height = 32, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 12, 0),
                    Background = (Brush)bg.Convert(r.type, null, null, null),
                    Child = new Icon
                    {
                        Data = (Geometry)conv.Convert(r.type, null, null, null),
                        Foreground = (Brush)fg.Convert(r.type, null, null, null),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                grid.Children.Add(box);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = new TextBlock { Text = r.title, FontSize = 13, FontWeight = FontWeights.Medium };
                title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                text.Children.Add(title);
                text.Children.Add(new TextBlock { Text = r.sub, Style = (Style)FindResource("Sub") });
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
                var btn = new Button { Style = (Style)FindResource("MenuRow"), Content = grid, Command = _vm.AddStepCommand, CommandParameter = r.type, Margin = new Thickness(0, 0, 8, 8) };
                grid2.Children.Add(btn);
            }
        }

        private (int X, int Y)? PickPoint()
        {
            bool wasVisible = IsVisible;
            Hide();
            // give Windows a moment to repaint what's behind us before taking the screenshot
            var until = DateTime.UtcNow.AddMilliseconds(250);
            while (DateTime.UtcNow < until) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(15); }
            (int, int)? result = null;
            try
            {
                var picker = new PickPointWindow();
                if (picker.ShowDialog() == true) result = picker.Result;
            }
            catch (Exception ex) { _vm.ShowToast("Couldn't open the picker: " + ex.Message); }
            if (wasVisible) ShowFromTray();
            return result;
        }

        private void Settings_Click(object sender, RoutedEventArgs e) => _vm.IsSettingsOpen = !_vm.IsSettingsOpen;
        private void CloseSettings_Click(object sender, RoutedEventArgs e) => _vm.IsSettingsOpen = false;

        private void RestoreDefaults_Click(object sender, RoutedEventArgs e)
        {
            _vm.IsSettingsOpen = false;
            if (ConfirmDialog.Ask(this, "Restore default settings?", "Shortcuts, sounds, overlay, theme and startup options go back to how they were. Your macros are kept.", "Restore", danger: false))
                _vm.RestoreDefaults();
        }

        /// <summary>
        /// Places a popup under its button, right-aligned, but never past the bottom or left edge of this window
        /// (so menus don't spill over the taskbar).
        /// </summary>
        private void KeepInside(System.Windows.Controls.Primitives.Popup p, FrameworkElement target)
        {
            p.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
            p.HorizontalOffset = 0; p.VerticalOffset = 0;
            p.CustomPopupPlacementCallback = (popupSize, targetSize, offset) =>
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
                Point t;
                try { t = target.TranslatePoint(new Point(0, 0), this); } catch { t = new Point(0, 0); }
                double x = targetSize.Width - popupSize.Width + 12 * scale;          // right-align (popup panels have a 12 px shadow margin)
                x = Math.Max(x, (4 - t.X) * scale);                                   // not past the window's left edge
                double y = targetSize.Height - 6 * scale;                             // just below the button
                double maxY = (ActualHeight - 6 - t.Y) * scale - popupSize.Height;    // not past the window's bottom edge
                y = Math.Max(Math.Min(y, maxY), -t.Y * scale);
                return new[] { new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(x, y), System.Windows.Controls.Primitives.PopupPrimaryAxis.None) };
            };
        }

        private static bool IsInside(DependencyObject d, DependencyObject root)
        {
            while (d != null)
            {
                if (d == root) return true;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        private void DeleteFromList_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Tempo.Core.Macro m) { _vm.Selected = m; DeleteMacro_Click(sender, e); }
        }

        private void DeleteMacro_Click(object sender, RoutedEventArgs e)
        {
            var m = _vm.Selected; if (m == null) return;
            var name = string.IsNullOrWhiteSpace(m.Name) ? "this macro" : $"\u201C{m.Name}\u201D";
            if (ConfirmDialog.Ask(this, $"Delete {name}?", "This removes the macro and its steps. You can't undo this.", "Delete"))
                _vm.DeleteCommand.Execute(null);
        }
        private void New_Click(object sender, RoutedEventArgs e) => _vm.IsNewMenuOpen = true;
        private void Tour_Click(object sender, RoutedEventArgs e) { _vm.IsSettingsOpen = false; TourDialog.Open(this, _vm); }
        private void AddStep_Click(object sender, RoutedEventArgs e) => _vm.IsAddStepOpen = true;
        private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Max_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void SpeedBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is TextBox tb)
            {
                tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                Keyboard.ClearFocus();
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!ReallyClose && _vm.Settings.CloseToTray)
            {
                e.Cancel = true;
                Hide();
                ClosedToTray?.Invoke();
                return;
            }
            if (!ReallyClose)
            {
                // "Close to tray" is off: closing the window quits Tempo completely.
                e.Cancel = true;
                Dispatcher.BeginInvoke(() => ((App)Application.Current).ExitApp());
                return;
            }
            base.OnClosing(e);
        }

        private bool _closed;
        protected override void OnClosed(EventArgs e) { _closed = true; base.OnClosed(e); }

        private static T FindParent<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }
    }
}

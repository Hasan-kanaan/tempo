using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Tempo.Core;
using Tempo.Views;
using WinForms = System.Windows.Forms;

namespace Tempo
{
    public partial class App : Application
    {
        private readonly SingleInstance _single = new();
        private MainViewModel _vm;
        private MainWindow _main;
        private OverlayWindow _overlay;
        private WinForms.NotifyIcon _tray;
        private System.Windows.Controls.ContextMenu _trayMenu;
        private Window _trayHost;
        private System.Windows.Controls.MenuItem _trayTriggers;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        protected override void OnStartup(StartupEventArgs e)
        {
            // Only one Tempo at a time: a second launch just brings the first window forward.
            bool startHidden = HasArg(e, WindowsStartup.TrayArg);
            if (!_single.TryClaim())
            {
                if (!startHidden) SingleInstance.ShowOther();
                Shutdown();
                return;
            }
            SingleInstance.Listen(
                show: () => Dispatcher.BeginInvoke(() => _main?.ShowFromTray()),
                quit: () => Dispatcher.BeginInvoke(() => { if (_main != null) ExitApp(); }));

            DispatcherUnhandledException += OnUiError;
            AppDomain.CurrentDomain.UnhandledException += (s, a) => Log(a.ExceptionObject as Exception);

            base.OnStartup(e);
            Native.timeBeginPeriod(1); // 1 ms timer resolution for accurate delays

            _vm = new MainViewModel();
            // Admin mode: relaunch elevated so clicks reach games that run as administrator.
            bool adminDeclined = false;
            if (_vm.Settings.RunAsAdmin && !WindowsStartup.IsElevated)
            {
                if (RelaunchAsAdmin(e.Args)) return;
                adminDeclined = true;
            }
            if (WindowsStartup.NeedsSync(_vm.Settings.StartWithWindows, _vm.Settings.RunAsAdmin)) _vm.ApplyStartup();
            if (HasArg(e, WindowsStartup.TaskArg) && !_vm.Settings.StartWithWindows)
            {
                // The setting was turned off without administrator rights, so the task was still there. It's removed now.
                _vm.StartupSync.Wait();
                Shutdown();
                return;
            }
            _vm.Settings.PropertyChanged += OnAdminSettingChanged;
            ThemeManager.Apply(_vm.Settings.Theme);
            _vm.Settings.PropertyChanged += (s, a) => { if (a.PropertyName == nameof(AppSettings.Theme)) ThemeManager.Apply(_vm.Settings.Theme); };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, a) => { if (_vm.Settings.Theme == 2) Dispatcher.BeginInvoke(() => ThemeManager.Apply(2)); };
            _main = new MainWindow(_vm);
            _main.ClosedToTray += () =>
            {
                if (!_vm.Settings.TrayHintShown)
                {
                    _vm.Settings.TrayHintShown = true;
                    _vm.SaveNow();
                    _tray.ShowBalloonTip(4000, "Tempo is still running", "Your trigger keys keep working. Double-click this icon to open Tempo, or right-click to exit.", WinForms.ToolTipIcon.Info);
                }
            };
            _overlay = new OverlayWindow(_vm);

            SetupTray();
            _vm.Hook.Start();
            _vm.Settings.PropertyChanged += (s, a) =>
            {
                if (a.PropertyName == nameof(AppSettings.TriggersEnabled)) UpdateTray();
            };
            _vm.PropertyChanged += (s, a) =>
            {
                if (a.PropertyName == nameof(MainViewModel.RunningCount)) UpdateTray();
            };

            if (adminDeclined)
                _tray.ShowBalloonTip(8000, "Tempo isn't running as administrator", "Triggers won't work in games that run as administrator. To fix it, exit Tempo, open it again and choose Yes.", WinForms.ToolTipIcon.Warning);

            else if (startHidden && !_vm.Settings.TriggersEnabled)
                _tray.ShowBalloonTip(6000, "Tempo's triggers are off", _vm.TriggersOffHelp, WinForms.ToolTipIcon.Info);

            if (!startHidden)
            {
                _main.Show();
                if (!_vm.Settings.TourShown)
                    Dispatcher.BeginInvoke(() => { _vm.Settings.TourShown = true; _vm.SaveNow(); TourDialog.Open(_main, _vm); }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            }
            _overlay.Sync();
        }

        private static bool HasArg(StartupEventArgs e, string arg) => e.Args.Any(a => a.Equals(arg, StringComparison.OrdinalIgnoreCase));

        private void SetupTray()
        {
            // At sign-in Tempo can be up before the taskbar. The taskbar then announces itself and the icon is added,
            // but Windows blocks that message for programs running as administrator unless they ask for it.
            Native.ChangeWindowMessageFilter(Native.RegisterWindowMessage("TaskbarCreated"), Native.MSGFLT_ADD);

            System.Drawing.Icon icon;
            try
            {
                var res = GetResourceStream(new Uri("pack://application:,,,/Assets/tempo.ico"));
                icon = new System.Drawing.Icon(res.Stream);
            }
            catch { icon = System.Drawing.SystemIcons.Application; }

            _trayMenu = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            _trayMenu.Items.Add(TrayItem("Open Tempo", "I.Bolt", () => _main.ShowFromTray()));
            _trayTriggers = TrayItem("Triggers on", "I.Key", () => _vm.Settings.TriggersEnabled = !_vm.Settings.TriggersEnabled);
            _trayMenu.Items.Add(_trayTriggers);
            _trayMenu.Items.Add(TrayItem("Stop all macros", "I.Stop", () => _vm.Engine.StopAll()));
            _trayMenu.Items.Add(TrayItem("Move the overlay", "I.Game", () => { if (!_vm.Settings.Overlay) _vm.Settings.Overlay = true; _vm.ToggleOverlayClickable(); }));
            _trayMenu.Items.Add(new System.Windows.Controls.Separator());
            _trayMenu.Items.Add(TrayItem("Exit", "I.Close", ExitApp));
            _trayMenu.Closed += (s, e) => _trayHost?.Hide();

            _tray = new WinForms.NotifyIcon { Icon = icon, Visible = true };
            _tray.DoubleClick += (s, e) => _main.ShowFromTray();
            _tray.MouseUp += (s, e) =>
            {
                if (e.Button == WinForms.MouseButtons.Left) _main.ShowFromTray();
                else if (e.Button == WinForms.MouseButtons.Right) ShowTrayMenu();
            };
            UpdateTray();
            _vm.Notify += (title, msg) => { try { _tray?.ShowBalloonTip(6000, title, msg, WinForms.ToolTipIcon.None); } catch { } };
        }

        private void UpdateTray()
        {
            if (_tray == null) return;
            SetTriggersItem();
            string t = "Tempo · " + (_vm.Settings.TriggersEnabled ? "triggers on" : "triggers off");
            if (_vm.RunningCount > 0) t += $" · {_vm.RunningCount} running";
            _tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        private System.Windows.Controls.MenuItem TrayItem(string text, string iconKey, Action act)
        {
            var row = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            var ic = new Tempo.Views.Icon { Size = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            if (TryFindResource(iconKey) is System.Windows.Media.Geometry g) ic.Data = g;
            ic.SetResourceReference(Tempo.Views.Icon.ForegroundProperty, "Muted");
            var tb = new System.Windows.Controls.TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(ic); row.Children.Add(tb);
            var mi = new System.Windows.Controls.MenuItem { Header = row, Tag = tb };
            mi.Click += (s, e) => act();
            return mi;
        }

        private void SetTriggersItem()
        {
            if (_trayTriggers?.Tag is not System.Windows.Controls.TextBlock tb) return;
            bool on = _vm.Settings.TriggersEnabled;
            tb.Text = on ? "Turn triggers off" : "Turn triggers on";
            var ic = (Tempo.Views.Icon)((System.Windows.Controls.StackPanel)_trayTriggers.Header).Children[0];
            ic.SetResourceReference(Tempo.Views.Icon.ForegroundProperty, on ? "On" : "Muted");
        }

        private void ShowTrayMenu()
        {
            if (_trayHost == null)
            {
                _trayHost = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent,
                    ShowInTaskbar = false, Width = 1, Height = 1, Left = -32000, Top = -32000, Topmost = true, ShowActivated = true
                };
            }
            SetTriggersItem();
            _trayHost.Show();
            _trayHost.Activate();
            SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(_trayHost).Handle);
            _trayMenu.PlacementTarget = _trayHost;
            _trayMenu.IsOpen = true;
        }

        /// <summary>Starts an elevated copy (Windows shows its prompt) and closes this one. False if the user said no.</summary>
        private bool RelaunchAsAdmin(string[] args)
        {
            try
            {
                _single.Release();
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
                {
                    UseShellExecute = true, Verb = "runas", Arguments = string.Join(" ", args)
                };
                System.Diagnostics.Process.Start(psi);
                try { _vm?.Engine.StopAll(); _vm?.SaveNow(); _vm?.Hook.Dispose(); } catch { }
                if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
                if (_main != null) _main.ReallyClose = true;
                Shutdown();
                return true;
            }
            catch
            {
                // Prompt declined: keep running normally.
                _single.TryClaim();
                return false;
            }
        }

        private void OnAdminSettingChanged(object s, System.ComponentModel.PropertyChangedEventArgs a)
        {
            if (a.PropertyName != nameof(AppSettings.RunAsAdmin) || !_vm.Settings.RunAsAdmin || WindowsStartup.IsElevated) return;
            Dispatcher.BeginInvoke(() =>
            {
                _vm.IsSettingsOpen = false;
                if (ConfirmDialog.Ask(_main, "Restart as administrator?", "Tempo needs to restart. Windows will ask for permission.", "Restart", danger: false))
                {
                    _vm.SaveNow();
                    if (!RelaunchAsAdmin(Array.Empty<string>())) _vm.Settings.RunAsAdmin = false;
                }
            });
        }

        public void ExitApp()
        {
            try { _vm.Engine.StopAll(); } catch { }
            try { _vm.SaveNow(); } catch { }
            _main.ReallyClose = true;
            // Safety net: if anything keeps the process alive after the windows close, end it anyway,
            // so it can't sit invisible holding the one-copy lock (new launches would do nothing).
            new Thread(() => { Thread.Sleep(4000); Environment.Exit(0); }) { IsBackground = true }.Start();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _vm?.Engine.StopAll(); } catch { }
            try { _vm?.SaveNow(); } catch { }
            try { _vm?.Hook.Dispose(); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            _single.Release();
            Native.timeEndPeriod(1);
            base.OnExit(e);
        }

        private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Log(e.Exception);
            e.Handled = true;
            _vm?.ShowToast("Something went wrong: " + e.Exception.Message);
        }

        private static void Log(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(Storage.Folder);
                File.AppendAllText(Path.Combine(Storage.Folder, "error.log"), $"[{DateTime.Now:u}] {ex}\n\n");
            }
            catch { }
        }
    }
}

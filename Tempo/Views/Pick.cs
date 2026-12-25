using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tempo.Views
{
    /// <summary>A list that can pick several items at once (to delete them together).</summary>
    public interface IPickHost : INotifyPropertyChanged
    {
        bool IsPicking { get; }
        void TogglePick(object item);
        void BeginPick(object item);
    }

    /// <summary>
    /// Pick.Row="True" on a list row: while picking, a click ticks the row instead of opening it.
    /// Pressing and holding a row (or Ctrl+click) starts picking with that row ticked.
    /// </summary>
    public static class Pick
    {
        public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
            "Row", typeof(bool), typeof(Pick), new PropertyMetadata(false, (d, e) =>
            {
                if (d is UIElement el && (bool)e.NewValue) el.PreviewMouseLeftButtonDown += OnDown;
            }));
        public static void SetRow(DependencyObject d, bool v) => d.SetValue(RowProperty, v);
        public static bool GetRow(DependencyObject d) => (bool)d.GetValue(RowProperty);

        internal static IPickHost FindHost(DependencyObject d)
        {
            for (var p = d; p != null; p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p))
                if (p is FrameworkElement fe && fe.DataContext is IPickHost h) return h;
            return null;
        }

        private static void OnDown(object sender, MouseButtonEventArgs e)
        {
            var el = (FrameworkElement)sender;
            var host = FindHost(el);
            if (host == null || el.DataContext == null || ReferenceEquals(el.DataContext, host)) return;
            if (host.IsPicking) { host.TogglePick(el.DataContext); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control) { host.BeginPick(el.DataContext); e.Handled = true; }
            else StartHold(el, host, e.GetPosition(el));
        }

        private static DispatcherTimer _hold;

        // Press and hold without moving: after a moment, start picking with this row.
        private static void StartHold(FrameworkElement el, IPickHost host, Point start)
        {
            _hold?.Stop();
            var item = el.DataContext;
            _hold = new DispatcherTimer { Interval = System.TimeSpan.FromMilliseconds(450) };
            _hold.Tick += (s, e) =>
            {
                _hold.Stop();
                if (Mouse.LeftButton != MouseButtonState.Pressed || !el.IsVisible || host.IsPicking) return;
                var now = Mouse.GetPosition(el);
                if (System.Math.Abs(now.X - start.X) > 6 || System.Math.Abs(now.Y - start.Y) > 6) return;
                if (!ReferenceEquals(el.DataContext, item)) return;
                host.BeginPick(item);
                // the release after a hold shouldn't also count as a click on the row
                if (Mouse.Captured is UIElement c) c.ReleaseMouseCapture();
            };
            _hold.Start();
        }
    }

    /// <summary>The round tick shown on each row while picking. Binds to the row's IsPicked.</summary>
    public class PickDot : Border
    {
        public PickDot()
        {
            Width = 18; Height = 18; CornerRadius = new CornerRadius(9); BorderThickness = new Thickness(1.5);
            Margin = new Thickness(0, 0, 10, 0); VerticalAlignment = VerticalAlignment.Center; Visibility = Visibility.Collapsed;
            var tick = new Icon { Size = 11, Thickness = 2.4, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tick.SetResourceReference(Icon.DataProperty, "I.Check");
            Child = tick;
            Loaded += (s, e) =>
            {
                var host = Pick.FindHost(this);
                if (host != null) SetBinding(VisibilityProperty, new Binding(nameof(IPickHost.IsPicking)) { Source = host, Converter = new BoolToVisibilityConverter() });
                Update();
                if (DataContext is INotifyPropertyChanged n) { n.PropertyChanged -= OnItem; n.PropertyChanged += OnItem; }
            };
            Unloaded += (s, e) => { if (DataContext is INotifyPropertyChanged n) n.PropertyChanged -= OnItem; };
        }

        private void OnItem(object s, PropertyChangedEventArgs e) { if (e.PropertyName == "IsPicked") Update(); }

        private void Update()
        {
            bool on = DataContext?.GetType().GetProperty("IsPicked")?.GetValue(DataContext) is true;
            if (on) { SetResourceReference(BackgroundProperty, "Acc"); SetResourceReference(BorderBrushProperty, "Acc"); }
            else { Background = Brushes.Transparent; SetResourceReference(BorderBrushProperty, "Dim"); }
            Child.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }
    }

    /// <summary>
    /// Footer bar for picking. Its DataContext is the list's view model, which has IsPicking, PickedCount
    /// and the commands StartPicking, PickAll, CancelPicking and DeletePicked.
    /// </summary>
    public class PickBar : ContentControl
    {
        public PickBar()
        {
            Focusable = false;
            // only shown while picking; press and hold a row to start

            // picking: "3 selected   All  Cancel  Delete"
            var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var del = new Button { Padding = new Thickness(10, 7, 10, 7), Content = "Delete", Margin = new Thickness(6, 0, 0, 0) };
            del.SetResourceReference(StyleProperty, "BtnDanger");
            del.SetBinding(Button.CommandProperty, new Binding("DeletePickedCommand"));
            del.SetBinding(IsEnabledProperty, new Binding("PickedCount") { Converter = new NonZeroToBoolConverter() });
            DockPanel.SetDock(del, Dock.Right);
            var cancel = new Button { Padding = new Thickness(8, 7, 8, 7), Content = "Cancel", Margin = new Thickness(4, 0, 0, 0) };
            cancel.SetResourceReference(StyleProperty, "BtnGhost");
            cancel.SetBinding(Button.CommandProperty, new Binding("CancelPickingCommand"));
            DockPanel.SetDock(cancel, Dock.Right);
            var all = new Button { Padding = new Thickness(8, 7, 8, 7), Content = "All" };
            all.SetResourceReference(StyleProperty, "BtnGhost");
            all.SetBinding(Button.CommandProperty, new Binding("PickAllCommand"));
            DockPanel.SetDock(all, Dock.Right);
            var count = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            count.SetBinding(TextBlock.TextProperty, new Binding("PickedCount") { StringFormat = "{0} selected" });
            bar.Children.Add(del); bar.Children.Add(cancel); bar.Children.Add(all); bar.Children.Add(count);
            bar.SetBinding(VisibilityProperty, new Binding("IsPicking") { Converter = new BoolToVisibilityConverter() });

            Content = bar;
        }
    }

    public class NonZeroToBoolConverter : IValueConverter
    {
        public object Convert(object v, System.Type t, object p, System.Globalization.CultureInfo c) => v is int i && i != 0;
        public object ConvertBack(object v, System.Type t, object p, System.Globalization.CultureInfo c) => Binding.DoNothing;
    }
}

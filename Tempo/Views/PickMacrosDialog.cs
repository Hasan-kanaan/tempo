using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>Themed dialog with a checkbox per macro, used to choose what to export.</summary>
    public class PickMacrosDialog : Window
    {
        private readonly List<(object m, CheckBox cb)> _rows = new();

        private PickMacrosDialog(Window owner, string heading, string subText, string okText, List<(object item, string name, string detail)> macros)
        {
            Owner = owner;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = owner.FontFamily;

            var panel = new Border
            {
                Width = 380, Padding = new Thickness(22, 20, 22, 18), Margin = new Thickness(24),
                CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            };
            panel.SetResourceReference(Border.BackgroundProperty, "Surf");
            panel.SetResourceReference(Border.BorderBrushProperty, "LineHi");
            panel.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            var stack = new StackPanel();
            var title = new TextBlock { Text = heading, FontSize = 16, FontWeight = FontWeights.Bold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var sub = new TextBlock { Text = subText, FontSize = 12.5, Margin = new Thickness(0, 6, 0, 12) };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            stack.Children.Add(title); stack.Children.Add(sub);

            var list = new StackPanel();
            foreach (var m in macros)
            {
                var label = new StackPanel();
                var n = new TextBlock { Text = m.name, FontSize = 13 };
                n.SetResourceReference(TextBlock.ForegroundProperty, "Text");
                var d = new TextBlock { Text = m.detail, FontSize = 11.5 };
                d.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                label.Children.Add(n); label.Children.Add(d);
                var cb = new CheckBox { Content = label, IsChecked = true, Margin = new Thickness(0, 0, 0, 10) };
                cb.SetResourceReference(StyleProperty, "Switch");
                _rows.Add((m.item, cb));
                list.Children.Add(cb);
            }
            var scroll = new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) };
            var listBox = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 0), Child = scroll };
            listBox.SetResourceReference(Border.BackgroundProperty, "Surf2");
            listBox.SetResourceReference(Border.BorderBrushProperty, "Line");
            stack.Children.Add(listBox);

            var bar = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
            var all = new Button { Content = "Select none", Padding = new Thickness(8, 5, 8, 5) };
            all.SetResourceReference(StyleProperty, "BtnGhost");
            all.Click += (s, e) =>
            {
                bool any = _rows.Any(r => r.cb.IsChecked == true);
                foreach (var r in _rows) r.cb.IsChecked = !any;
                all.Content = any ? "Select all" : "Select none";
            };
            DockPanel.SetDock(all, Dock.Left);
            var ok = new Button { Content = okText, IsDefault = true };
            ok.SetResourceReference(StyleProperty, "BtnPrimary");
            ok.Click += (s, e) => DialogResult = true;
            var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.SetResourceReference(StyleProperty, "Btn");
            cancel.Click += (s, e) => DialogResult = false;
            DockPanel.SetDock(ok, Dock.Right); DockPanel.SetDock(cancel, Dock.Right);
            bar.Children.Add(all); bar.Children.Add(ok); bar.Children.Add(cancel);
            stack.Children.Add(bar);

            panel.Child = stack;
            Content = panel;
        }

        public static List<Macro> Ask(Window owner, List<Macro> macros) =>
            Ask(owner, "Export macros", "Pick which ones go into the file.", "Export", macros, m => m.Name, m => m.TriggerSummary);

        public static List<T> Ask<T>(Window owner, string heading, string sub, string okText, List<T> items, System.Func<T, string> name, System.Func<T, string> detail)
        {
            var d = new PickMacrosDialog(owner, heading, sub, okText, items.Select(i => ((object)i, name(i), detail(i))).ToList());
            if (d.ShowDialog() != true) return null;
            return d._rows.Where(r => r.cb.IsChecked == true).Select(r => (T)r.m).ToList();
        }
    }
}

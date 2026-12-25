using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Tempo.Views
{
    /// <summary>Small themed yes/no dialog that matches the app instead of the grey Windows one.</summary>
    public class ConfirmDialog : Window
    {
        public ConfirmDialog(Window owner, string title, string message, string okText, bool danger = true)
        {
            Owner = owner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = owner.FontFamily;

            var panel = new Border
            {
                Width = 360, Padding = new Thickness(22, 20, 22, 18), Margin = new Thickness(24),
                CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            };
            panel.SetResourceReference(Border.BackgroundProperty, "Surf");
            panel.SetResourceReference(Border.BorderBrushProperty, "LineHi");

            var stack = new StackPanel();
            var t = new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var m = new TextBlock { Text = message, FontSize = 12.5, Margin = new Thickness(0, 8, 0, 20), TextWrapping = TextWrapping.Wrap };
            m.SetResourceReference(TextBlock.ForegroundProperty, "Muted");

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.SetResourceReference(StyleProperty, "Btn");
            cancel.Click += (s, e) => { DialogResult = false; };
            var ok = new Button { Content = okText, IsDefault = true };
            ok.SetResourceReference(StyleProperty, danger ? "BtnDangerSolid" : "BtnPrimary");
            ok.Click += (s, e) => { DialogResult = true; };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);

            stack.Children.Add(t);
            stack.Children.Add(m);
            stack.Children.Add(buttons);
            panel.Child = stack;
            Content = panel;
            panel.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            Loaded += (s, e) => cancel.Focus();
        }

        public static bool Ask(Window owner, string title, string message, string okText, bool danger = true)
            => new ConfirmDialog(owner, title, message, okText, danger).ShowDialog() == true;
    }
}

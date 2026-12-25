using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Tempo.Views
{
    /// <summary>A few tip cards shown on first launch (and from Settings).</summary>
    public class TourDialog : Window
    {
        private int _page;
        private readonly (string icon, string title, string body)[] _pages;
        private readonly TextBlock _title, _body, _count;
        private readonly Tempo.Views.Icon _icon;
        private readonly Button _next, _back;

        private TourDialog(Window owner, MainViewModel vm)
        {
            Owner = owner;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = owner.FontFamily;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); if (e.Key == Key.Right) Go(1); if (e.Key == Key.Left) Go(-1); };

            var s = vm.Settings;
            _pages = new[]
            {
                ("I.Bolt", "Welcome to Tempo", "Tempo presses keys and clicks for you. Make a macro or an auto clicker with the + button, then give it a trigger key."),
                ("I.Key", "Trigger keys", "Press a macro's key in game to start it. Pick how it works: press to toggle, hold to run, or double-press. The \"Triggers on\" switch turns every key on or off at once."),
                ("I.Stop", "Panic key", $"{s.PanicText} stops everything that's running, right away."),
                ("I.Clock", "Notes and timers", "Notes keeps builds per game: text, screenshots and boards. Timers has countdowns, repeating reminders, stopwatches and counters."),
                ("I.Game", "The overlay", $"A small bar shows on top of your game. Its tabs open macros, timers and notes. Press {s.OverlayKeyText} in game to click it and drag things around, and press it again to go back."),
            };

            var panel = new Border
            {
                Width = 420, Padding = new Thickness(26, 24, 26, 20), Margin = new Thickness(24),
                CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            };
            panel.SetResourceReference(Border.BackgroundProperty, "Surf");
            panel.SetResourceReference(Border.BorderBrushProperty, "LineHi");
            panel.MouseLeftButtonDown += (o, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            var stack = new StackPanel();
            var tile = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left };
            tile.SetResourceReference(Border.BackgroundProperty, "AccD");
            _icon = new Tempo.Views.Icon { Size = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _icon.SetResourceReference(Tempo.Views.Icon.ForegroundProperty, "AccHi");
            tile.Child = _icon;
            stack.Children.Add(tile);
            _title = new TextBlock { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 8) };
            _title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            _body = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, LineHeight = 20, MinHeight = 80 };
            _body.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            stack.Children.Add(_title);
            stack.Children.Add(_body);

            var bar = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
            _count = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            _count.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            DockPanel.SetDock(_count, Dock.Left);
            _next = new Button { IsDefault = true, MinWidth = 84 };
            _next.SetResourceReference(StyleProperty, "BtnPrimary");
            _next.Click += (o, e) => { if (_page == _pages.Length - 1) Close(); else Go(1); };
            _back = new Button { Content = "Back", Margin = new Thickness(0, 0, 8, 0) };
            _back.SetResourceReference(StyleProperty, "Btn");
            _back.Click += (o, e) => Go(-1);
            var skip = new Button { Content = "Skip", Margin = new Thickness(0, 0, 8, 0) };
            skip.SetResourceReference(StyleProperty, "BtnGhost");
            skip.Click += (o, e) => Close();
            DockPanel.SetDock(_next, Dock.Right); DockPanel.SetDock(_back, Dock.Right); DockPanel.SetDock(skip, Dock.Right);
            bar.Children.Add(_count); bar.Children.Add(_next); bar.Children.Add(_back); bar.Children.Add(skip);
            stack.Children.Add(bar);

            panel.Child = stack;
            Content = panel;
            Go(0);
        }

        private void Go(int by)
        {
            _page = System.Math.Clamp(_page + by, 0, _pages.Length - 1);
            var p = _pages[_page];
            _icon.SetResourceReference(Tempo.Views.Icon.DataProperty, p.icon);
            _title.Text = p.title;
            _body.Text = p.body;
            _count.Text = $"{_page + 1} of {_pages.Length}";
            _next.Content = _page == _pages.Length - 1 ? "Got it" : "Next";
            _back.Visibility = _page == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        public static void Open(Window owner, MainViewModel vm)
        {
            if (owner == null || !owner.IsVisible) return;
            new TourDialog(owner, vm).ShowDialog();
        }
    }
}

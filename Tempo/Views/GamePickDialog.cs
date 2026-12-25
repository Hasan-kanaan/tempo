using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Tempo.Views
{
    /// <summary>Lists apps that have a window open right now, so a notes folder can be linked to a game.</summary>
    public class GamePickDialog : Window
    {
        private string _picked;

        private GamePickDialog(Window owner)
        {
            Owner = owner;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = owner.FontFamily;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) DialogResult = false; };

            var panel = new Border
            {
                Width = 420, Padding = new Thickness(22, 20, 22, 18), Margin = new Thickness(24),
                CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = 0.5, Color = Colors.Black }
            };
            panel.SetResourceReference(Border.BackgroundProperty, "Surf");
            panel.SetResourceReference(Border.BorderBrushProperty, "LineHi");
            panel.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

            var stack = new StackPanel();
            stack.Children.Add(Text("Link a game", 16, "Text", FontWeights.Bold));
            var sub = Text("Start the game, then pick it here. The folder lights up whenever it's running.", 12.5, "Muted", FontWeights.Normal);
            sub.Margin = new Thickness(0, 6, 0, 12); sub.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(sub);

            var list = new StackPanel();
            foreach (var (name, title) in RunningApps())
            {
                var row = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch };
                row.SetResourceReference(StyleProperty, "MenuRow");
                var content = new StackPanel();
                var t = Text(title, 13, "Text", FontWeights.SemiBold); t.TextTrimming = TextTrimming.CharacterEllipsis;
                content.Children.Add(t);
                content.Children.Add(Text(name + ".exe", 11.5, "Muted", FontWeights.Normal));
                row.Content = content;
                var n = name;
                row.Click += (s, e) => { _picked = n; DialogResult = true; };
                list.Children.Add(row);
            }
            if (list.Children.Count == 0) list.Children.Add(Text("No apps with a window are open.", 12.5, "Dim", FontWeights.Normal));
            stack.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 4, 0) });

            var cancel = new Button { Content = "Cancel", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            cancel.SetResourceReference(StyleProperty, "Btn");
            cancel.Click += (s, e) => DialogResult = false;
            stack.Children.Add(cancel);

            panel.Child = stack;
            Content = panel;
        }

        private static TextBlock Text(string s, double size, string brush, FontWeight weight)
        {
            var t = new TextBlock { Text = s, FontSize = size, FontWeight = weight };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
        {
            "Tempo", "explorer", "ApplicationFrameHost", "SystemSettings", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp"
        };

        private static List<(string name, string title)> RunningApps()
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(p.MainWindowTitle) && !Skip.Contains(p.ProcessName) && !result.ContainsKey(p.ProcessName))
                        result[p.ProcessName] = p.MainWindowTitle;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return result.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Value, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Ask(Window owner)
        {
            var d = new GamePickDialog(owner);
            return d.ShowDialog() == true ? d._picked : null;
        }
    }
}

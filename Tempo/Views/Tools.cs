using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Tempo.Views
{
    /// <summary>Small building blocks shared by the text editor's and the board's toolbars.</summary>
    internal static class Tools
    {
        public static T Themed<T>(this T e, DependencyProperty dp, string key) where T : FrameworkElement { e.SetResourceReference(dp, key); return e; }

        public static TextBlock Label(string text, double size = 12.5, string color = "Muted") =>
            new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }.Themed(TextBlock.ForegroundProperty, color);

        public static Icon Glyph(string icon, double size = 15, string color = "Muted") =>
            new Icon { Size = size, Thickness = 1.8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed(Icon.DataProperty, icon).Themed(Icon.ForegroundProperty, color);

        /// <summary>A flat button that doesn't take the keyboard away from the text being edited.</summary>
        public static Button Flat(object content, string tip, Action act, double width = 28, double height = 26)
        {
            var b = new Button { Content = content, ToolTip = tip, Focusable = false, Width = width, Height = height, Margin = new Thickness(0, 0, 2, 0) }.Themed(FrameworkElement.StyleProperty, "BtnIcon");
            if (act != null) b.Click += (s, e) => act();
            return b;
        }

        /// <summary>Lights a button up while its format is on.</summary>
        public static void Lit(Button b, bool on)
        {
            if (on) b.SetResourceReference(Control.BackgroundProperty, "AccD"); else b.ClearValue(Control.BackgroundProperty);
            if (b.Content is TextBlock t) t.SetResourceReference(TextBlock.ForegroundProperty, on ? "AccHi" : "Muted");
            else if (b.Content is Icon i) i.SetResourceReference(Icon.ForegroundProperty, on ? "AccHi" : "Muted");
        }

        public static Border Divider() =>
            new Border { Width = 1, Height = 16, Margin = new Thickness(5, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "LineHi");

        /// <summary>A floating card: used for menus and for the board's toolbars.</summary>
        public static Border Card(UIElement child, double pad = 4) =>
            new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(pad), Child = child }
                .Themed(Border.BackgroundProperty, "Surf2").Themed(Border.BorderBrushProperty, "LineHi");

        /// <summary>A small menu that opens under a button. The content is made each time it opens.</summary>
        public static Popup Menu(FrameworkElement under, Func<Popup, UIElement> content)
        {
            var pop = new Popup { PlacementTarget = under, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
            var card = Card(content(pop));
            card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.35 };
            card.Margin = new Thickness(0, 0, 10, 12);
            pop.Child = card;
            pop.IsOpen = true;
            return pop;
        }

        public static Button MenuRow(object content, Action act, bool current = false)
        {
            var b = new Button { Content = content, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 14, 5), MinWidth = 120 }.Themed(FrameworkElement.StyleProperty, "BtnGhost");
            b.SetResourceReference(Control.ForegroundProperty, current ? "AccHi" : "Text");
            if (current) b.SetResourceReference(Control.BackgroundProperty, "AccD");
            b.Click += (s, e) => act();
            return b;
        }

        public static Button Swatch(Brush fill, string tip, Action act, bool ring = false)
        {
            var dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = fill ?? Brushes.Transparent };
            if (ring) { dot.BorderThickness = new Thickness(2); dot.SetResourceReference(Border.BorderBrushProperty, "Muted"); }
            return Flat(dot, tip, act, 28, 28);
        }

        /// <summary>Windows' own colour picker. Null when cancelled.</summary>
        public static Color? PickColor()
        {
            using var d = new System.Windows.Forms.ColorDialog { FullOpen = true };
            return d.ShowDialog() == System.Windows.Forms.DialogResult.OK ? Color.FromRgb(d.Color.R, d.Color.G, d.Color.B) : null;
        }
    }

    /// <summary>
    /// Lets the only item in a file use the whole page: tells it how tall the visible page is, now and when the window changes.
    /// </summary>
    internal static class PageFill
    {
        public static void Track(FrameworkElement e, Action<double> changed)
        {
            ScrollViewer sv = null; ItemsControl list = null;
            void Update() { if (sv != null) changed(list?.Items.Count == 1 ? sv.ViewportHeight : 0); }
            void OnScroll(object s, ScrollChangedEventArgs a) { if (a.OriginalSource == sv && a.ViewportHeightChange != 0) Update(); }
            void OnItems(object s, System.Collections.Specialized.NotifyCollectionChangedEventArgs a) => Update();
            e.Loaded += (s, a) =>
            {
                if (sv != null) return;
                for (DependencyObject d = VisualTreeHelper.GetParent(e); d != null; d = VisualTreeHelper.GetParent(d))
                {
                    if (d is ItemsControl ic && list == null) list = ic;
                    if (d is ScrollViewer v) { sv = v; break; }
                }
                if (sv == null) return;
                sv.ScrollChanged += OnScroll;
                if (list != null) ((System.Collections.Specialized.INotifyCollectionChanged)list.Items).CollectionChanged += OnItems;
                Update();
            };
            e.Unloaded += (s, a) =>
            {
                if (sv != null) sv.ScrollChanged -= OnScroll;
                if (list != null) ((System.Collections.Specialized.INotifyCollectionChanged)list.Items).CollectionChanged -= OnItems;
                sv = null; list = null;
            };
        }
    }
}

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Tempo.Views
{
    /// <summary>Line icon drawn from a 24x24 path (same artwork as the Figma design).</summary>
    public class Icon : FrameworkElement
    {
        public static readonly DependencyProperty ForegroundProperty = System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(Icon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits));
        public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Icon), new PropertyMetadata(null, (d, e) => ((Icon)d).Rebuild()));
        public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(Icon), new PropertyMetadata(16.0, (d, e) => ((Icon)d).Rebuild()));
        public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(nameof(Filled), typeof(bool), typeof(Icon), new PropertyMetadata(false, (d, e) => ((Icon)d).Rebuild()));
        public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(Icon), new PropertyMetadata(1.8, (d, e) => ((Icon)d).Rebuild()));

        public Geometry Data { get => (Geometry)GetValue(DataProperty); set => SetValue(DataProperty, value); }
        public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
        public bool Filled { get => (bool)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }
        public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

        static Icon()
        {
            FocusableProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(false));
        }

        public Icon()
        {
            Rebuild();
        }

        private void Rebuild()
        {
            var path = new Path
            {
                Data = Data,
                StrokeThickness = Filled ? 0 : Thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                SnapsToDevicePixels = false
            };
            var fg = new Binding(nameof(Foreground)) { Source = this };
            if (Filled) path.SetBinding(Shape.FillProperty, fg);
            else path.SetBinding(Shape.StrokeProperty, fg);
            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(path);
            var vb = new Viewbox { Width = Size, Height = Size, Child = canvas, Stretch = Stretch.Uniform };
            AddVisual(vb);
        }

        private Viewbox _child;
        private void AddVisual(Viewbox vb)
        {
            if (_child != null) RemoveVisualChild(_child);
            _child = vb;
            AddVisualChild(vb);
            InvalidateMeasure();
        }

        protected override int VisualChildrenCount => _child == null ? 0 : 1;
        protected override Visual GetVisualChild(int index) => _child;
        protected override Size MeasureOverride(Size constraint) { _child?.Measure(constraint); return new Size(Size, Size); }
        protected override Size ArrangeOverride(Size arrangeBounds) { _child?.Arrange(new Rect(0, 0, Size, Size)); return new Size(Size, Size); }
    }

    /// <summary>Binds a RadioButton/segment to one value of an enum: IsChecked="{Binding Mode, Converter={StaticResource Eq}, ConverterParameter=Hold}".</summary>
    public class EnumEqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value != null && parameter != null && string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is true && parameter != null)
            {
                if (targetType.IsEnum) return Enum.Parse(targetType, parameter.ToString(), true);
                if (targetType == typeof(bool) || targetType == typeof(bool?)) return bool.Parse(parameter.ToString());
                if (targetType == typeof(int)) return int.Parse(parameter.ToString());
            }
            return Binding.DoNothing;
        }
    }

    public class InverseBoolConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
    }

    public class BoolToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool b = value is bool v ? v : value != null && !(value is string s && s.Length == 0);
            if (value is int i) b = i != 0;
            if (Invert) b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Shows an element only when an enum value equals the parameter (or one of "A|B").</summary>
    public class EnumVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool match = false;
            if (value != null && parameter != null)
                foreach (var p in parameter.ToString().Split('|'))
                    if (string.Equals(value.ToString(), p, StringComparison.OrdinalIgnoreCase)) match = true;
            if (Invert) match = !match;
            return match ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>Maps a step type / macro kind to its icon geometry and accent colors.</summary>
    public class StepVisualConverter : IValueConverter
    {
        public string Part { get; set; } = "Icon"; // Icon | Fg | Bg
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string key = value?.ToString() ?? "Click";
            string icon, fg, bg;
            switch (key)
            {
                case "Key": icon = "I.Key"; fg = "#F0A030"; bg = "#3A2C12"; break;
                case "Move": icon = "I.Target"; fg = "#17B5A2"; bg = "#0F3330"; break;
                case "Drag": icon = "I.Drag"; fg = "#E86BB8"; bg = "#3A1730"; break;
                case "Scroll": icon = "I.Scroll"; fg = "#22B573"; bg = "#163A2C"; break;
                case "Text": icon = "I.Text"; fg = "#A78BFA"; bg = "#2A2140"; break;
                case "Wait": icon = "I.Clock"; fg = "#7D8697"; bg = "#1E232C"; break;
                case "Clicker": icon = "I.Mouse"; fg = "#3D8FF5"; bg = "#1E232C"; break;
                case "Sequence": icon = "I.Key"; fg = "#3D8FF5"; bg = "#1E232C"; break;
                default: icon = "I.Mouse"; fg = "#3D8FF5"; bg = "#132A47"; break;
            }
            return Part switch
            {
                "Fg" => new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg)),
                "Bg" => new SolidColorBrush((Color)ColorConverter.ConvertFromString(fg)) { Opacity = 0.16 },
                _ => Application.Current.FindResource(icon)
            };
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}

namespace Tempo.Views
{
    /// <summary>Turns a saved note picture name into an image (null when missing).</summary>
    public class NoteImageConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => Tempo.Core.NotesStore.LoadBitmap(value as string);
        public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new System.NotSupportedException();
    }
}

namespace Tempo.Views
{
    public class NullToVisibilityConverter : System.Windows.Data.IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            bool has = value != null && !(value is string s && s.Length == 0);
            if (parameter as string == "invert") has = !has;
            return has ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }
        public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new System.NotSupportedException();
    }

    /// <summary>The Macros / Notes / Timers switch at the top of each sidebar.</summary>
    public class ModeSwitch : System.Windows.Controls.Border
    {
        public ModeSwitch()
        {
            SetResourceReference(StyleProperty, "SegHost");
            Padding = new System.Windows.Thickness(2);
            VerticalAlignment = System.Windows.VerticalAlignment.Center;
            var sp = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            string[] names = { "Macros", "Notes", "Timers" };
            for (int i = 0; i < names.Length; i++)
            {
                var rb = new System.Windows.Controls.RadioButton { Content = names[i] };
                rb.SetResourceReference(StyleProperty, "SegSmall");
                rb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding("DataContext.Mode")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(System.Windows.Window), 1),
                    Converter = new EnumEqualsConverter(),
                    ConverterParameter = i.ToString()
                });
                sp.Children.Add(rb);
            }
            Child = sp;
        }
    }

    /// <summary>Multiplies its numeric inputs (used for progress bar widths).</summary>
    public class MulConverter : System.Windows.Data.IMultiValueConverter
    {
        public object Convert(object[] values, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            double r = 1;
            foreach (var v in values) { if (v is double d && !double.IsNaN(d)) r *= d; else if (v is int i) r *= i; else return 0.0; }
            return r;
        }
        public object[] ConvertBack(object value, System.Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture) => null;
    }

    public class NonZeroToVisibilityConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => value is int i && i != 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        public object ConvertBack(object value, System.Type targetType, object parameter, System.Globalization.CultureInfo culture) => null;
    }
}

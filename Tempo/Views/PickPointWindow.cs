using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>
    /// Full-screen point picker. Shows a frozen screenshot of your screen (your game included), a crosshair
    /// and a zoom loupe, so you can click exactly the pixel you want. Esc or right-click cancels.
    /// </summary>
    public class PickPointWindow : Window
    {
        public (int X, int Y) Result { get; private set; }

        private readonly int _vx, _vy, _vw, _vh;
        private readonly BitmapSource _shot;
        private readonly Canvas _canvas = new();
        private readonly Line _h = new(), _v = new();
        private readonly Border _loupe;
        private readonly Rectangle _loupeImg;
        private readonly ImageBrush _loupeBrush;
        private readonly TextBlock _coords;
        private const int Zoom = 8, LoupeSize = 168;

        public PickPointWindow()
        {
            _vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN);
            _vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            _vw = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
            _vh = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            _shot = Capture();

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            Title = "Pick a point";
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = 0; Top = 0; Width = 800; Height = 600; // real size set in SourceInitialized (physical pixels)

            var root = new Grid();
            var img = new Image { Source = _shot, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            root.Children.Add(img);
            root.Children.Add(_canvas);

            foreach (var l in new[] { _h, _v })
            {
                l.Stroke = new SolidColorBrush(Color.FromArgb(200, 90, 162, 255));
                l.StrokeThickness = 1;
                l.IsHitTestVisible = false;
                _canvas.Children.Add(l);
            }

            _loupeBrush = new ImageBrush(_shot) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_loupeBrush, BitmapScalingMode.NearestNeighbor);
            _loupeImg = new Rectangle { Width = LoupeSize, Height = LoupeSize, Fill = _loupeBrush };
            var loupeGrid = new Grid();
            loupeGrid.Children.Add(_loupeImg);
            // center pixel marker
            loupeGrid.Children.Add(new Rectangle { Width = Zoom + 2, Height = Zoom + 2, Stroke = Brushes.White, StrokeThickness = 1.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            _coords = new TextBlock { Foreground = Brushes.White, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2), HorizontalAlignment = HorizontalAlignment.Center };
            var stack = new StackPanel();
            stack.Children.Add(new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = loupeGrid });
            stack.Children.Add(_coords);
            _loupe = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 14, 16, 20)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(90, 162, 255)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(6),
                Child = stack,
                IsHitTestVisible = false
            };
            _canvas.Children.Add(_loupe);

            var banner = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 23, 27, 34)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(58, 65, 80)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 10, 16, 10),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 24, 0, 0),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "Click the exact spot you want.   Esc or right-click to cancel.",
                    Foreground = Brushes.White,
                    FontSize = 14,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI")
                }
            };
            root.Children.Add(banner);
            Content = root;

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _vx, _vy, _vw, _vh, Native.SWP_SHOWWINDOW);
            };
            Loaded += (s, e) => { Activate(); Focus(); UpdateCursor(Mouse.GetPosition(this)); };
            MouseMove += (s, e) => UpdateCursor(e.GetPosition(this));
            MouseLeftButtonDown += (s, e) =>
            {
                var p = ToScreen(e.GetPosition(this));
                Result = p;
                DialogResult = true;
            };
            MouseRightButtonDown += (s, e) => DialogResult = false;
            KeyDown += (s, e) => { if (e.Key == Key.Escape) DialogResult = false; };
        }

        private (int X, int Y) ToScreen(Point p)
        {
            double sx = ActualWidth > 0 ? _shot.PixelWidth / ActualWidth : 1;
            double sy = ActualHeight > 0 ? _shot.PixelHeight / ActualHeight : 1;
            return (_vx + (int)Math.Floor(p.X * sx), _vy + (int)Math.Floor(p.Y * sy));
        }

        private void UpdateCursor(Point p)
        {
            _h.X1 = 0; _h.X2 = ActualWidth; _h.Y1 = _h.Y2 = p.Y;
            _v.Y1 = 0; _v.Y2 = ActualHeight; _v.X1 = _v.X2 = p.X;

            var (x, y) = ToScreen(p);
            int px = x - _vx, py = y - _vy;
            double half = LoupeSize / (double)Zoom / 2.0;
            _loupeBrush.Viewbox = new Rect(px + 0.5 - half, py + 0.5 - half, LoupeSize / (double)Zoom, LoupeSize / (double)Zoom);
            _coords.Text = $"{x}, {y}";

            // keep the loupe next to the cursor but on screen
            double lw = LoupeSize + 16, lh = LoupeSize + 40;
            double lx = p.X + 24, ly = p.Y + 24;
            if (lx + lw > ActualWidth) lx = p.X - lw - 24;
            if (ly + lh > ActualHeight) ly = p.Y - lh - 24;
            Canvas.SetLeft(_loupe, lx);
            Canvas.SetTop(_loupe, ly);
        }

        private BitmapSource Capture()
        {
            using var bmp = new System.Drawing.Bitmap(Math.Max(1, _vw), Math.Max(1, _vh), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
                g.CopyFromScreen(_vx, _vy, 0, 0, new System.Drawing.Size(_vw, _vh), System.Drawing.CopyPixelOperation.SourceCopy);
            var hbm = bmp.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DeleteObject(hbm); }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}

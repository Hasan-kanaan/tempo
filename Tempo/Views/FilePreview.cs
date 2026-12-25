using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>A file shown on its folder page: name on top, then its real content, scaled down where needed.</summary>
    public class FilePreview : Border
    {
        private const double MaxBody = 420;

        public FilePreview()
        {
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(18, 14, 18, 16);
            Margin = new Thickness(0, 0, 0, 14);
            Cursor = Cursors.Hand;
            SetResourceReference(BackgroundProperty, "Surf");
            SetResourceReference(BorderBrushProperty, "Line");
            MouseEnter += (s, e) => SetResourceReference(BorderBrushProperty, "Acc");
            MouseLeave += (s, e) => SetResourceReference(BorderBrushProperty, "Line");
            DataContextChanged += (s, e) => Build();
            IsVisibleChanged += (s, e) => { if (IsVisible) Build(); };
        }

        private void Build()
        {
            if (DataContext is not NoteFile file) { Child = null; return; }
            var dock = new DockPanel();

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(head, Dock.Top);
            var icon = new Icon { Size = 16, Margin = new Thickness(0, 0, 10, 0) };
            icon.SetResourceReference(Icon.DataProperty, "I.File");
            icon.SetResourceReference(Icon.ForegroundProperty, "AccHi");
            DockPanel.SetDock(icon, Dock.Left);
            head.Children.Add(icon);
            var open = new TextBlock { Text = "Open  ›", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            open.SetResourceReference(TextBlock.ForegroundProperty, "AccHi");
            DockPanel.SetDock(open, Dock.Right);
            head.Children.Add(open);
            var name = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            name.SetBinding(TextBlock.TextProperty, new Binding(nameof(NoteFile.Name)) { Source = file });
            head.Children.Add(name);
            dock.Children.Add(head);

            var body = new StackPanel();
            if (file.Items.Count == 0)
            {
                var empty = new TextBlock { Text = "Empty", FontSize = 12 };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
                body.Children.Add(empty);
            }
            foreach (var item in file.Items)
            {
                {
                    // coloured kind icon + title: text blue, picture green, board orange
                    var (ic, fg) = item.Kind switch { NoteKind.Image => ("I.Image", "KPic"), NoteKind.Board => ("I.Board", "KBoard"), _ => ("I.Note", "KText") };
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
                    var k = new Icon { Size = 13, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                    k.SetResourceReference(Icon.DataProperty, ic);
                    k.SetResourceReference(Icon.ForegroundProperty, fg);
                    row.Children.Add(k);
                    var t = new TextBlock { Text = string.IsNullOrWhiteSpace(item.Title) ? item.Kind switch { NoteKind.Image => "Picture", NoteKind.Board => "Board", _ => "Text" } : item.Title,
                        FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                    t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                    row.Children.Add(t);
                    body.Children.Add(row);
                }
                body.Children.Add(Content(item));
            }

            // long files are cut off with a fade; open the file to see it all
            var clip = new Grid { MaxHeight = MaxBody, ClipToBounds = true };
            clip.Children.Add(body);
            var fade = new Border { Height = 60, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            fade.SetResourceReference(BackgroundProperty, "FadeSurf");
            clip.Children.Add(fade);
            body.SizeChanged += (s, e) => fade.Visibility = body.ActualHeight > MaxBody ? Visibility.Visible : Visibility.Collapsed;
            dock.Children.Add(clip);
            Child = dock;
        }

        internal static FrameworkElement Content(NoteItem item)
        {
            switch (item.Kind)
            {
                case NoteKind.Image:
                    var bmp = NotesStore.LoadBitmap(item.Image);
                    if (bmp == null) return Muted("No picture yet");
                    return new Image { Source = bmp, MaxHeight = 220, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
                case NoteKind.Board:
                    return item.Blocks.Count == 0 ? Muted("Empty board") : BoardView.Thumbnail(item);
                default:
                    if (string.IsNullOrWhiteSpace(item.Text)) return Muted("No text yet");
                    var v = RichText.ReadOnlyView(item);
                    v.Margin = new Thickness(0, 0, 0, 10);
                    return v;
            }
        }

        private static TextBlock Muted(string s)
        {
            var t = new TextBlock { Text = s, FontSize = 12, Margin = new Thickness(0, 0, 0, 12) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            return t;
        }
    }
}

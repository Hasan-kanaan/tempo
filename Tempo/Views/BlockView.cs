using System;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Tempo.Core;
using static Tempo.Views.Tools;

namespace Tempo.Views
{
    /// <summary>
    /// One block on a board: a card with its name above it (text or picture), a bare heading, or a section.
    /// It only draws and edits; dragging, selecting and resizing are done by <see cref="BoardView"/>.
    /// </summary>
    public class BlockView : Grid
    {
        /// <summary>Space above a card for its name.</summary>
        public const double Head = 30;

        public BoardBlock Block { get; }
        public TextBox Editor { get; private set; }
        private readonly bool _live;
        private readonly Border _card = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1) };
        private readonly Border _tint = new() { CornerRadius = new CornerRadius(11), IsHitTestVisible = false };
        private readonly ContentControl _body = new() { Focusable = false };
        private readonly Grid _nameHost = new() { Height = Head };
        private Icon _icon;
        private TextBlock _name;

        public BlockView(BoardBlock block, bool live)
        {
            Block = block; _live = live;
            Background = Brushes.Transparent;
            Draw();
            Place();
            if (!live) return;
            PropertyChangedEventManager.AddHandler(block, OnChanged, "");
            SizeChanged += (s, e) => KeepHeight();
        }

        public static Rect RectOf(BoardBlock b) => new(b.X, b.Y, Math.Max(20, b.W), Math.Max(20, b.H) + (b.Shape == BlockShape.Card ? Head : 0));
        /// <summary>The part lines connect to: the card without its name.</summary>
        public static Rect BodyOf(BoardBlock b) => b.Shape == BlockShape.Card ? new Rect(b.X, b.Y + Head, Math.Max(20, b.W), Math.Max(20, b.H)) : RectOf(b);

        public static Color? ColorOf(BoardBlock b) => RichText.Palette.Where(p => p.Name == b.Color).Select(p => (Color?)p.Color).FirstOrDefault();

        private bool GrowsWithText => Block.Shape == BlockShape.Heading || Block.Shape == BlockShape.Card && !Block.IsImage;

        // Text is never cut off: the block is at least as tall as its words, and remembers that height.
        private void KeepHeight()
        {
            if (!GrowsWithText || ActualHeight < 1) return;
            double h = Block.Shape == BlockShape.Card ? _card.ActualHeight : ActualHeight;
            if (Math.Abs(h - Block.H) > 0.6) Block.H = Math.Round(h, 1);
        }

        private void OnChanged(object s, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(BoardBlock.X): case nameof(BoardBlock.Y): case nameof(BoardBlock.W): case nameof(BoardBlock.H): Place(); break;
                case nameof(BoardBlock.Title): if (_name != null) _name.Text = Block.Title; break;
                case nameof(BoardBlock.Text): if (Editor == null) DrawBody(); break;
                default: Draw(); break;
            }
        }

        private void Place()
        {
            Canvas.SetLeft(this, Block.X); Canvas.SetTop(this, Block.Y);
            Width = Math.Max(20, Block.W);
            switch (Block.Shape)
            {
                case BlockShape.Card when Block.IsImage: _card.Height = Math.Max(20, Block.H); break;
                // while live, the height follows the text; MinHeight is what the user dragged it to
                case BlockShape.Card: _card.MinHeight = Math.Max(20, _live ? MinTall : Block.H); break;
                case BlockShape.Section: Height = Math.Max(20, Block.H); break;
            }
        }

        /// <summary>How tall the user made a text card. Text can push it taller, never shorter.</summary>
        public double MinTall { get => _minTall ?? Block.H; set { _minTall = Math.Max(40, value); Place(); } }
        private double? _minTall;

        private void Draw()
        {
            // let go of the parts that are used again below
            if (_card.Child is Panel used) used.Children.Clear();
            Children.Clear(); RowDefinitions.Clear(); _nameHost.Children.Clear(); _card.Child = null;
            var color = ColorOf(Block);

            if (Block.Shape == BlockShape.Heading) { Children.Add(_body); DrawBody(); return; }

            _name = new TextBlock { Text = Block.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            if (Block.Shape == BlockShape.Section)
            {
                var c = color ?? RichText.Palette.First(p => p.Name == "Blue").Color;
                _card.Background = RichText.Solid(Color.FromArgb(0x12, c.R, c.G, c.B));
                _card.BorderBrush = RichText.Solid(Color.FromArgb(0x66, c.R, c.G, c.B));
                _card.CornerRadius = new CornerRadius(16);
                _name.FontSize = 14; _name.FontWeight = FontWeights.Bold; _name.Foreground = RichText.Solid(c);
                _nameHost.VerticalAlignment = VerticalAlignment.Top; _nameHost.Margin = new Thickness(16, 6, 16, 0);
                _nameHost.Children.Add(_name);
                Children.Add(_card); Children.Add(_nameHost);
                return;
            }

            RowDefinitions.Add(new RowDefinition { Height = new GridLength(Head) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = new DockPanel { Margin = new Thickness(2, 0, 2, 0) };
            _icon = Glyph(Block.IsImage ? "I.Image" : "I.Note", 13, Block.IsImage ? "KPic" : "KText");
            if (color != null) _icon.Foreground = RichText.Solid(color.Value);
            _icon.Margin = new Thickness(0, 0, 7, 0);
            DockPanel.SetDock(_icon, Dock.Left);
            row.Children.Add(_icon);
            _name.FontSize = 12.5; _name.FontWeight = FontWeights.SemiBold; _name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            row.Children.Add(_name);
            _nameHost.Children.Add(row);
            Children.Add(_nameHost);

            _card.SetResourceReference(Border.BackgroundProperty, "Surf");
            if (color is Color cc) { _card.BorderBrush = RichText.Solid(Color.FromArgb(0x99, cc.R, cc.G, cc.B)); _tint.Background = RichText.Solid(Color.FromArgb(0x1C, cc.R, cc.G, cc.B)); }
            else { _card.SetResourceReference(Border.BorderBrushProperty, "LineHi"); _tint.Background = null; }
            var inner = new Grid();
            inner.Children.Add(_tint);
            inner.Children.Add(_body);
            _card.Child = inner;
            SetRow(_card, 1);
            Children.Add(_card);
            DrawBody();
        }

        private void DrawBody()
        {
            if (Block.Shape == BlockShape.Heading)
            {
                var t = new TextBlock { Text = string.IsNullOrWhiteSpace(Block.Text) ? "Heading" : Block.Text, FontSize = Block.TextSize, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 2, 4, 2) };
                if (ColorOf(Block) is Color c && !string.IsNullOrWhiteSpace(Block.Text)) t.Foreground = RichText.Solid(c);
                else t.SetResourceReference(TextBlock.ForegroundProperty, string.IsNullOrWhiteSpace(Block.Text) ? "Dim" : "Text");
                _body.Content = t;
            }
            else if (Block.IsImage)
            {
                var bmp = NotesStore.LoadBitmap(Block.Image);
                if (bmp != null)
                {
                    var brush = new ImageBrush(bmp) { Stretch = Stretch.Uniform };
                    RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                    _body.Content = new Border { Background = brush, CornerRadius = new CornerRadius(11) };
                }
                else
                {
                    var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    sp.Children.Add(Glyph("I.Image", 22, "Dim"));
                    var t = Label("Double-click to choose, or Ctrl+V", 11.5, "Dim"); t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(8, 6, 8, 0);
                    sp.Children.Add(t);
                    _body.Content = sp;
                }
            }
            else if (Block.Shape == BlockShape.Card) _body.Content = TextLines();
        }

        // ---------------- text in a card: light Markdown ----------------

        private static readonly Regex Task = new(@"^(\s*)(?:[-*]\s+)?(?:\[( |x|X)?\]|(☐|☑))\s*(.*)$");
        private static readonly Regex Bullet = new(@"^(\s*)[-*•]\s+(.*)$");
        private static readonly Regex Heading = new(@"^(#{1,3})\s+(.*)$");

        private FrameworkElement TextLines()
        {
            var sp = new StackPanel { Margin = new Thickness(13, 11, 13, 12) };
            if (string.IsNullOrWhiteSpace(Block.Text))
            {
                if (_live) { var hint = Label("Double-click to write", Block.TextSize, "Dim"); hint.HorizontalAlignment = HorizontalAlignment.Left; sp.Children.Add(hint); }
                return sp;
            }
            var lines = Block.Text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var t = new TextBlock { FontSize = Block.TextSize, TextWrapping = TextWrapping.Wrap, LineHeight = Block.TextSize * 1.45 }.Themed(TextBlock.ForegroundProperty, "Text");
                Match m;
                if ((m = Task.Match(lines[i])).Success)
                {
                    bool done = m.Groups[2].Value is "x" or "X" || m.Groups[3].Value == Markdown.Checked;
                    var box = new Border { Width = Block.TextSize + 1, Height = Block.TextSize + 1, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.4), Margin = new Thickness(0, Block.TextSize * 0.22, 8, 0), VerticalAlignment = VerticalAlignment.Top, Tag = new TickBox(i), Cursor = System.Windows.Input.Cursors.Hand };
                    box.SetResourceReference(Border.BorderBrushProperty, done ? "Acc" : "Muted");
                    box.SetResourceReference(Border.BackgroundProperty, done ? "Acc" : "Bg");
                    if (done) box.Child = Glyph("I.Check", Block.TextSize - 2, "Bg");
                    Markdown.AddInlines(t.Inlines, m.Groups[4].Value, false);
                    if (done) { t.TextDecorations = TextDecorations.Strikethrough; t.SetResourceReference(TextBlock.ForegroundProperty, "Dim"); }
                    sp.Children.Add(Lead(box, t, m.Groups[1].Length));
                }
                else if ((m = Bullet.Match(lines[i])).Success)
                {
                    var dot = new TextBlock { Text = "•", FontSize = Block.TextSize, LineHeight = Block.TextSize * 1.45, Margin = new Thickness(2, 0, 8, 0) }.Themed(TextBlock.ForegroundProperty, "AccHi");
                    Markdown.AddInlines(t.Inlines, m.Groups[2].Value, false);
                    sp.Children.Add(Lead(dot, t, m.Groups[1].Length));
                }
                else if ((m = Heading.Match(lines[i])).Success)
                {
                    double size = Block.TextSize * (m.Groups[1].Length == 1 ? 1.5 : m.Groups[1].Length == 2 ? 1.28 : 1.12);
                    t.FontSize = size; t.LineHeight = size * 1.4; t.FontWeight = FontWeights.Bold;
                    Markdown.AddInlines(t.Inlines, m.Groups[2].Value, false);
                    sp.Children.Add(t);
                }
                else { Markdown.AddInlines(t.Inlines, lines[i], false); sp.Children.Add(t); }
            }
            return sp;
        }

        /// <summary>Marks a tick box in a card with the line it belongs to.</summary>
        public record TickBox(int Line);

        private static DockPanel Lead(FrameworkElement mark, TextBlock text, int indent)
        {
            var d = new DockPanel { Margin = new Thickness(Math.Min(indent, 8) * 7, 0, 0, 0) };
            DockPanel.SetDock(mark, Dock.Left);
            d.Children.Add(mark); d.Children.Add(text);
            return d;
        }

        public void Tick(int line)
        {
            var lines = Block.Text.Replace("\r\n", "\n").Split('\n');
            if (line >= lines.Length) return;
            var m = Task.Match(lines[line]);
            if (!m.Success) return;
            bool done = m.Groups[2].Value is "x" or "X" || m.Groups[3].Value == Markdown.Checked;
            lines[line] = $"{m.Groups[1].Value}[{(done ? " " : "x")}] {m.Groups[4].Value}";
            Block.Text = string.Join("\n", lines);
        }

        // ---------------- editing ----------------

        /// <summary>Is this point (in block coordinates) on the block's name?</summary>
        public bool OnName(Point p) => Block.Shape != BlockShape.Heading && p.Y < (Block.Shape == BlockShape.Section ? Head + 8 : Head);

        public void BeginEdit(bool name)
        {
            if (Editor != null) return;
            name = Block.Shape == BlockShape.Section || name && Block.Shape == BlockShape.Card;
            if (!name && Block.IsImage) return;
            Editor = new TextBox { AcceptsReturn = !name, AcceptsTab = false, TextWrapping = name ? TextWrapping.NoWrap : TextWrapping.Wrap, UndoLimit = 200 }.Themed(StyleProperty, "BareInput");
            Editor.SetBinding(TextBox.TextProperty, new Binding(name ? nameof(BoardBlock.Title) : nameof(BoardBlock.Text)) { Source = Block, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            if (name)
            {
                Editor.FontSize = _name.FontSize; Editor.FontWeight = _name.FontWeight; Editor.VerticalAlignment = VerticalAlignment.Center;
                Editor.Margin = new Thickness(Block.Shape == BlockShape.Section ? -2 : 20, 0, 0, 0);
                _name.Visibility = Visibility.Hidden;
                _nameHost.Children.Add(Editor);
            }
            else
            {
                bool heading = Block.Shape == BlockShape.Heading;
                Editor.FontSize = Block.TextSize;
                if (heading) Editor.FontWeight = FontWeights.Bold;
                Editor.Padding = heading ? new Thickness(2, 2, 2, 2) : new Thickness(11, 11, 11, 12);
                _body.Content = Editor;
            }
            // the box may not be in the window yet when a block was just added
            var box = Editor;
            Dispatcher.BeginInvoke(new Action(() => { box.Focus(); if (name) box.SelectAll(); else box.CaretIndex = box.Text.Length; }), System.Windows.Threading.DispatcherPriority.Input);
        }

        public void EndEdit()
        {
            if (Editor == null) return;
            BindingOperations.ClearBinding(Editor, TextBox.TextProperty);
            Editor = null;
            Draw();
        }
    }
}

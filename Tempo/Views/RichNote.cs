using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using System.Windows.Threading;
using Tempo.Core;
using static Tempo.Views.Tools;

namespace Tempo.Views
{
    /// <summary>
    /// The text editor for a note: Windows' own rich text box with a full formatting bar, tables, pictures, links,
    /// find, and Markdown shortcuts. DataContext is a NoteItem.
    /// </summary>
    public class RichNoteEditor : Border
    {
        private readonly RichTextBox _box;
        private readonly DispatcherTimer _saveTimer;
        private readonly TextBlock _styleText, _fontText, _sizeText, _count;
        private readonly List<(Button Btn, Func<bool> IsOn)> _toggles = new();
        private readonly StackPanel _tableBar, _pictureBar;
        private readonly Border _findBar;
        private readonly TextBox _findBox;
        private readonly TextBlock _findCount;
        private InlineUIContainer _picture;
        private NoteItem _item;
        private bool _loading, _dirty;
        /// <summary>Marks text copied from a Tempo note, so pasting it keeps every bit of formatting.</summary>
        private const string OwnFormat = "TempoNoteText";

        private static readonly (LineKind Kind, string Name)[] Kinds =
        {
            (LineKind.Text, "Normal text"), (LineKind.H1, "Heading 1"), (LineKind.H2, "Heading 2"), (LineKind.H3, "Heading 3"), (LineKind.Quote, "Quote"), (LineKind.Code, "Code block"),
        };

        public RichNoteEditor()
        {
            CornerRadius = new CornerRadius(8);
            BorderThickness = new Thickness(1);
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(BorderBrushProperty, "Line");

            _box = new RichTextBox
            {
                AcceptsReturn = true, AcceptsTab = true, MinHeight = 120, MaxHeight = 640, Padding = new Thickness(14, 8, 14, 12), AllowDrop = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsDocumentEnabled = true, IsInactiveSelectionHighlightEnabled = true, UndoLimit = 300
            };
            _box.SetResourceReference(StyleProperty, "BareRich");
            _box.Document = RichText.NewDocument();
            SpellCheck.SetIsEnabled(_box, false);

            // ---------------- formatting bar ----------------
            var bar = new WrapPanel { Margin = new Thickness(6, 5, 6, 2) };
            Group(bar,
                Btn("I.Undo", "Undo (Ctrl+Z)", () => { if (_box.CanUndo) _box.Undo(); }),
                Btn("I.Redo", "Redo (Ctrl+Y)", () => { if (_box.CanRedo) _box.Redo(); }));

            _styleText = Label("Normal text", 12, "Text");
            var style = Drop(_styleText, 104, "Line style");
            style.Click += (s, e) => Menu(style, pop => Rows(pop, Kinds.Select(k => ((object)KindSample(k.Kind, k.Name), (Action)(() => SetKind(k.Kind)), CurrentKind() == k.Kind))));
            _fontText = Label("Default", 12, "Text");
            var font = Drop(_fontText, 104, "Font");
            font.Click += (s, e) => Menu(font, FontMenu);
            _sizeText = Label("13", 12, "Text");
            var size = Drop(_sizeText, 46, "Text size");
            size.Click += (s, e) => Menu(size, pop => Rows(pop, RichText.Sizes.Select(z => ((object)z.ToString(), (Action)(() => SetSize(z)), CurrentSize() == z)), 70));
            Group(bar, style, font, Btn("I.Minus", "Smaller (Ctrl+Shift+,)", () => StepSize(-1), 13), size, Btn("I.Plus", "Bigger (Ctrl+Shift+.)", () => StepSize(1), 13));

            Group(bar,
                Toggle("B", "Bold (Ctrl+B)", t => t.FontWeight = FontWeights.Bold, () => EditingCommands.ToggleBold.Execute(null, _box), () => Has(TextElement.FontWeightProperty, FontWeights.Bold)),
                Toggle("I", "Italic (Ctrl+I)", t => t.FontStyle = FontStyles.Italic, () => EditingCommands.ToggleItalic.Execute(null, _box), () => Has(TextElement.FontStyleProperty, FontStyles.Italic)),
                Toggle("U", "Underline (Ctrl+U)", t => t.TextDecorations = TextDecorations.Underline, () => ToggleDecoration(TextDecorations.Underline[0]), () => HasDecoration(TextDecorationLocation.Underline)),
                Toggle("S", "Strikethrough (Ctrl+Shift+X)", t => t.TextDecorations = TextDecorations.Strikethrough, () => ToggleDecoration(TextDecorations.Strikethrough[0]), () => HasDecoration(TextDecorationLocation.Strikethrough)),
                Toggle("x²", "Superscript", t => t.FontSize = 11.5, () => ToggleBaseline(BaselineAlignment.Superscript), () => Has(Inline.BaselineAlignmentProperty, BaselineAlignment.Superscript)),
                Toggle("x₂", "Subscript", t => t.FontSize = 11.5, () => ToggleBaseline(BaselineAlignment.Subscript), () => Has(Inline.BaselineAlignmentProperty, BaselineAlignment.Subscript)),
                ToggleIcon("I.Code", "Inline code (Ctrl+E)", ToggleCode, () => RichText.IsMono(Get(TextElement.FontFamilyProperty)) && CurrentKind() != LineKind.Code),
                ColorButton("Text colour", new TextBlock { Text = "A", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Muted"), RichText.Palette, SetColor),
                ColorButton("Highlight", Glyph("I.Highlight", 14), RichText.Highlights, c => _box.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, RichText.Solid(c == null ? Colors.Transparent : c.Value.A == 255 ? Color.FromArgb(0x59, c.Value.R, c.Value.G, c.Value.B) : c.Value))));

            Group(bar,
                ToggleIcon("I.AlignL", "Align left (Ctrl+L)", () => EditingCommands.AlignLeft.Execute(null, _box), () => Has(Block.TextAlignmentProperty, TextAlignment.Left)),
                ToggleIcon("I.AlignC", "Center (Ctrl+T)", () => EditingCommands.AlignCenter.Execute(null, _box), () => Has(Block.TextAlignmentProperty, TextAlignment.Center)),
                ToggleIcon("I.AlignR", "Align right (Ctrl+R)", () => EditingCommands.AlignRight.Execute(null, _box), () => Has(Block.TextAlignmentProperty, TextAlignment.Right)));

            Group(bar,
                ToggleIcon("I.Bullets", "Bullet list (or type - and a space)", () => EditingCommands.ToggleBullets.Execute(null, _box), () => ListStyle() is TextMarkerStyle.Disc or TextMarkerStyle.Circle or TextMarkerStyle.Square),
                ToggleIcon("I.Numbers", "Numbered list (or type 1. and a space)", () => EditingCommands.ToggleNumbering.Execute(null, _box), () => ListStyle() is TextMarkerStyle.Decimal),
                Btn("I.Checkbox", "Checkbox (or type [] and a space). Click a box to tick it.", ToggleCheckbox),
                Btn("I.Outdent", "Outdent (Shift+Tab)", () => EditingCommands.DecreaseIndentation.Execute(null, _box)),
                Btn("I.Indent", "Indent (Tab)", () => EditingCommands.IncreaseIndentation.Execute(null, _box)));

            var link = Btn("I.Link", "Link (Ctrl+K)", null); link.Click += (s, e) => LinkMenu(link);
            _linkBtn = link;
            var table = Btn("I.Table", "Table", null); table.Click += (s, e) => Menu(table, TableMenu);
            Group(bar, link,
                Btn("I.Image", "Picture (or paste a screenshot)", InsertPictureFile), table,
                Btn("I.Rule", "Divider line (or type --- and Enter)", InsertRule));
            Group(bar,
                Btn("I.Search", "Find (Ctrl+F)", () => ShowFind(true)),
                Btn("I.ClearFormat", "Clear formatting", ClearFormatting));

            // ---------------- extra bars: find, table, picture ----------------
            _findBox = new TextBox { Width = 200, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 4, 8, 4) }.Themed(StyleProperty, "Input");
            _findCount = Label("", 12); _findCount.Margin = new Thickness(8, 0, 8, 0);
            _findBar = Extra(_findBox, _findCount, Btn("I.Up", "Previous (Shift+Enter)", () => FindNext(-1), 13), Btn("I.Down", "Next (Enter)", () => FindNext(1), 13), Btn("I.Close", "Close (Esc)", () => ShowFind(false), 12));
            _findBox.TextChanged += (s, e) => { _findAt = -1; FindNext(1); };
            _findBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { FindNext(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1); e.Handled = true; }
                else if (e.Key == Key.Escape) { ShowFind(false); e.Handled = true; }
            };
            var tableBar = Extra(Label("Table", 12), Word("+ Row", () => EditTable(AddRow)), Word("+ Column", () => EditTable(AddColumn)),
                Word("− Row", () => EditTable(RemoveRow)), Word("− Column", () => EditTable(RemoveColumn)), Word("Delete table", () => EditTable((t, r, c) => RemoveBlock(t)), "Red"));
            var picBar = Extra(Label("Picture", 12), Word("Small", () => SizePicture(200)), Word("Medium", () => SizePicture(420)), Word("Large", () => SizePicture(700)), Word("Actual size", () => SizePicture(0)),
                Word("View", () => { if (_picture?.Child is Image { Tag: string n }) ImageViewer.Show(Window.GetWindow(this), n); }), Word("Remove", RemovePicture, "Red"));
            _tableBar = (StackPanel)tableBar.Child; _pictureBar = (StackPanel)picBar.Child;

            _count = Label("", 11, "Dim");
            _count.HorizontalAlignment = HorizontalAlignment.Right; _count.Margin = new Thickness(0, 0, 14, 6);

            var dock = new DockPanel();
            void Top(UIElement e) { DockPanel.SetDock(e, Dock.Top); dock.Children.Add(e); }
            Top(bar);
            Top(new Border { Height = 1, Margin = new Thickness(8, 1, 8, 0) }.Themed(BackgroundProperty, "Line"));
            Top(_findBar); Top(tableBar); Top(picBar);
            DockPanel.SetDock(_count, Dock.Bottom); dock.Children.Add(_count);
            var body = new Grid(); body.Children.Add(_box); body.Children.Add(_found);
            dock.Children.Add(body);
            Child = dock;

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); Flush(); };
            _box.TextChanged += (s, e) => { if (!_loading) { _dirty = true; _saveTimer.Stop(); _saveTimer.Start(); } };
            _box.LostKeyboardFocus += (s, e) => { Flush(); SetResourceReference(BorderBrushProperty, "Line"); };
            _box.GotKeyboardFocus += (s, e) => { SetResourceReference(BorderBrushProperty, "Acc"); UpdateBar(); };
            _box.SelectionChanged += (s, e) => UpdateBar();
            _box.GotKeyboardFocus += (s, e) => MarkFound(null);
            _findBox.LostKeyboardFocus += (s, e) => MarkFound(null);
            _box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => { if (e.VerticalChange != 0) MarkFound(null); }));
            _box.PreviewKeyDown += OnKey;
            _box.PreviewTextInput += OnText;
            _box.PreviewMouseLeftButtonDown += OnMouseDown;
            _box.PreviewMouseLeftButtonUp += OnClickBox;
            _box.PreviewDragOver += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            _box.PreviewDrop += OnDropFiles;
            _box.AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler((s, e) => { OpenLink(e.Uri); e.Handled = true; }));
            DataObject.AddCopyingHandler(_box, (s, e) => { if (!e.IsDragDrop) e.DataObject.SetData(OwnFormat, "1"); });
            DataObject.AddPastingHandler(_box, OnPaste);
            DataContextChanged += (s, e) => Attach(e.NewValue as NoteItem);
            Unloaded += (s, e) => Flush();
            PageFill.Track(this, h => { _box.MinHeight = h > 0 ? Math.Max(120, h - 182) : 120; _box.MaxHeight = h > 0 ? Math.Max(200, h - 182) : 640; });
        }

        private readonly Button _linkBtn;

        // ---------------- building the bar ----------------

        private static void Group(Panel bar, params UIElement[] items)
        {
            // a group wraps to the next row as one piece
            var g = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 3) };
            foreach (var i in items) g.Children.Add(i);
            bar.Children.Add(g);
        }

        private static Button Btn(string icon, string tip, Action act, double size = 15) => Flat(Glyph(icon, size), tip, act);

        private Button Toggle(string label, string tip, Action<TextBlock> look, Action act, Func<bool> isOn)
        {
            var t = Label(label); look(t);
            var b = Flat(t, tip, () => { act(); _box.Focus(); UpdateBar(); });
            _toggles.Add((b, isOn));
            return b;
        }

        private Button ToggleIcon(string icon, string tip, Action act, Func<bool> isOn)
        {
            var b = Flat(Glyph(icon), tip, () => { act(); _box.Focus(); UpdateBar(); });
            _toggles.Add((b, isOn));
            return b;
        }

        private static Button Word(string text, Action act, string color = "Text")
        {
            var b = Flat(Label(text, 12, color), null, act, double.NaN, 24);
            b.Padding = new Thickness(8, 0, 8, 0);
            return b;
        }

        private static Button Drop(TextBlock label, double width, string tip)
        {
            var d = new DockPanel { Width = width - 14, LastChildFill = true };
            var arrow = Glyph("I.Down", 11, "Dim");
            DockPanel.SetDock(arrow, Dock.Right);
            d.Children.Add(arrow);
            label.HorizontalAlignment = HorizontalAlignment.Left; label.TextTrimming = TextTrimming.CharacterEllipsis;
            d.Children.Add(label);
            var b = Flat(d, tip, null, width);
            b.SetResourceReference(Control.BackgroundProperty, "Surf2");
            return b;
        }

        private static Border Extra(params UIElement[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) sp.Children.Add(i);
            ((FrameworkElement)items[0]).Margin = new Thickness(4, 0, 6, 0);
            return new Border { Child = sp, CornerRadius = new CornerRadius(7), Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(8, 6, 8, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed }
                .Themed(BackgroundProperty, "Surf2");
        }

        private UIElement Rows(Popup pop, IEnumerable<(object Content, Action Act, bool Current)> rows, double minWidth = 130)
        {
            var sp = new StackPanel();
            foreach (var r in rows)
            {
                var b = MenuRow(r.Content, () => { pop.IsOpen = false; r.Act(); _box.Focus(); UpdateBar(); }, r.Current);
                b.MinWidth = minWidth;
                sp.Children.Add(b);
                if (r.Current) b.Loaded += (s, e) => b.BringIntoView();
            }
            return new ScrollViewer { Content = sp, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private static TextBlock KindSample(LineKind k, string name)
        {
            var t = new TextBlock { Text = name, FontSize = k switch { LineKind.H1 => 19, LineKind.H2 => 16, LineKind.H3 => 14, _ => 12.5 } };
            if (k is LineKind.H1 or LineKind.H2 or LineKind.H3) t.FontWeight = FontWeights.Bold;
            if (k == LineKind.Code) t.FontFamily = Markdown.Mono;
            if (k == LineKind.Quote) t.Text = "│ " + name;
            return t;
        }

        private static string[] _fonts;
        private UIElement FontMenu(Popup pop)
        {
            _fonts ??= RichText.Fonts.Where(f => Fonts.SystemFontFamilies.Any(x => x.Source == f)).ToArray();
            var now = _fontText.Text;
            var rows = new List<(object, Action, bool)> { ("Default", () => SetFont(_box.Document.FontFamily), now == "Default") };
            rows.AddRange(_fonts.Select(f => ((object)new TextBlock { Text = f, FontFamily = new FontFamily(f), FontSize = 13.5 }, (Action)(() => SetFont(new FontFamily(f))), now == f)));
            return Rows(pop, rows, 180);
        }

        private Button ColorButton(string tip, FrameworkElement icon, (string Name, Color Color)[] colors, Action<Color?> set)
        {
            var stripe = new Border { Height = 3, Width = 14, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 0, 0),
                Background = new LinearGradientBrush(new GradientStopCollection(colors.Select((p, i) => new GradientStop(Color.FromRgb(p.Color.R, p.Color.G, p.Color.B), i / (double)(colors.Length - 1)))), 0) };
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; sp.Children.Add(icon); sp.Children.Add(stripe);
            var btn = Flat(sp, tip, null);
            btn.Click += (s, e) => Menu(btn, pop =>
            {
                void Use(Color? c) { pop.IsOpen = false; set(c); _box.Focus(); UpdateBar(); }
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Swatch(null, "None", () => Use(null), true));
                foreach (var p in colors) row.Children.Add(Swatch(RichText.Solid(Color.FromRgb(p.Color.R, p.Color.G, p.Color.B)), p.Name, () => Use(p.Color)));
                row.Children.Add(Flat(Glyph("I.Plus", 13), "Any colour…", () => { pop.IsOpen = false; if (PickColor() is Color c) Use(c); }, 28, 28));
                return row;
            });
            return btn;
        }

        // ---------------- what the selection looks like now ----------------

        private object Get(DependencyProperty dp) => _box.Selection.GetPropertyValue(dp);
        private bool Has(DependencyProperty dp, object value) => Equals(Get(dp), value);
        private bool HasDecoration(TextDecorationLocation l) => Get(Inline.TextDecorationsProperty) is TextDecorationCollection c && c.Any(x => x.Location == l);
        private LineKind CurrentKind() => RichText.KindOf(_box.Selection.Start.Paragraph);
        private double? CurrentSize() => Get(TextElement.FontSizeProperty) is double d ? Math.Round(d, 1) : null;
        private TextMarkerStyle? ListStyle() => (_box.Selection.Start.Paragraph?.Parent as ListItem)?.List?.MarkerStyle;

        private void UpdateBar()
        {
            foreach (var t in _toggles) Lit(t.Btn, t.IsOn());
            var kind = CurrentKind();
            _styleText.Text = Kinds.FirstOrDefault(k => k.Kind == kind).Name ?? "Divider";
            _sizeText.Text = CurrentSize()?.ToString() ?? "–";
            var ff = Get(TextElement.FontFamilyProperty) as FontFamily;
            _fontText.Text = ff == null ? "Mixed" : ff.Source == _box.Document.FontFamily.Source || ff.Source == Markdown.BoxFont.Source ? "Default" : RichText.IsMono(ff) ? "Code" : ff.Source;
            ((Border)_tableBar.Parent).Visibility = CellAtCaret() != null && _box.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Collapsed;
            if (_picture != null && _box.Selection.Start.CompareTo(_picture.ElementStart) > 0 | _box.Selection.End.CompareTo(_picture.ElementEnd) < 0) _picture = null;
            ((Border)_pictureBar.Parent).Visibility = _picture != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateCount()
        {
            int n = Regex.Matches(RichText.Plain(_box.Document), @"[\p{L}\p{N}][\p{L}\p{N}'’\-]*").Count;
            _count.Text = n == 1 ? "1 word" : $"{n} words";
        }

        // ---------------- character formatting ----------------

        private void ToggleDecoration(TextDecoration d)
        {
            var now = Get(Inline.TextDecorationsProperty) as TextDecorationCollection ?? new TextDecorationCollection();
            bool on = now.Any(x => x.Location == d.Location);
            var next = new TextDecorationCollection(now.Where(x => x.Location != d.Location));
            if (!on) next.Add(d);
            _box.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
        }

        private void ToggleBaseline(BaselineAlignment to)
        {
            bool on = Has(Inline.BaselineAlignmentProperty, to);
            _box.Selection.ApplyPropertyValue(Inline.BaselineAlignmentProperty, on ? BaselineAlignment.Baseline : to);
            _box.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, on ? RichText.BaseSize : 10.0);
        }

        private void ToggleCode() => SetFont(RichText.IsMono(Get(TextElement.FontFamilyProperty)) ? _box.Document.FontFamily : Markdown.Mono);
        private void SetFont(FontFamily f) => _box.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, f);
        private void SetSize(double d) => _box.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, d);

        private void StepSize(int dir)
        {
            double now = CurrentSize() ?? (_box.Selection.Start.Parent as TextElement)?.FontSize ?? RichText.BaseSize;
            double next = dir > 0 ? RichText.Sizes.FirstOrDefault(z => z > now + 0.1) : RichText.Sizes.LastOrDefault(z => z < now - 0.1);
            if (next > 0) SetSize(next);
            _box.Focus(); UpdateBar();
        }

        private void SetColor(Color? c)
        {
            if (c != null) { _box.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, RichText.Solid(c.Value)); return; }
            if (_box.Selection.IsEmpty) { _box.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, _box.Foreground); return; }
            // back to the theme colour: mark exactly the selected text, then take the mark off
            var mark = Color.FromArgb(0, 1, 2, 3);
            _box.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, RichText.Solid(mark));
            foreach (var i in RichText.Paragraphs(_box.Document.Blocks).SelectMany(p => RichText.Inlines(p.Inlines)))
                if (i.ReadLocalValue(TextElement.ForegroundProperty) is SolidColorBrush b && b.Color == mark) i.ClearValue(TextElement.ForegroundProperty);
        }

        private void ClearFormatting()
        {
            _box.BeginChange();
            try
            {
                var lines = SelectedLines();
                var r = _box.Selection.IsEmpty && lines.Count > 0 ? new TextRange(lines[0].ContentStart, lines[0].ContentEnd) : new TextRange(_box.Selection.Start, _box.Selection.End);
                r.ClearAllProperties();
                foreach (var p in lines) { RichText.SetKind(p, LineKind.Text); p.ClearValue(Block.TextAlignmentProperty); }
            }
            finally { _box.EndChange(); }
            _box.Focus(); UpdateBar();
        }

        // ---------------- line formatting ----------------

        private List<Paragraph> SelectedLines()
        {
            var sel = _box.Selection;
            var list = RichText.Paragraphs(_box.Document.Blocks).Where(p => p.ContentEnd.CompareTo(sel.Start) >= 0 && p.ContentStart.CompareTo(sel.End) <= 0).ToList();
            // a selection that stops at the very start of the next line doesn't include it
            if (list.Count > 1 && list[^1].ContentStart.GetInsertionPosition(LogicalDirection.Forward).CompareTo(sel.End) >= 0) list.RemoveAt(list.Count - 1);
            return list;
        }

        private void SetKind(LineKind kind)
        {
            _box.BeginChange();
            try
            {
                foreach (var p in SelectedLines())
                {
                    // the line's look wins over sizes and bold set on its words before
                    if (kind != LineKind.Quote)
                        foreach (var i in RichText.Inlines(p.Inlines)) { i.ClearValue(TextElement.FontSizeProperty); i.ClearValue(TextElement.FontWeightProperty); if (RichText.IsMono(i.ReadLocalValue(TextElement.FontFamilyProperty))) i.ClearValue(TextElement.FontFamilyProperty); }
                    RichText.SetKind(p, kind);
                }
            }
            finally { _box.EndChange(); }
            _box.Focus(); UpdateBar();
        }

        private static BlockCollection Siblings(Block b) => b.Parent switch
        {
            FlowDocument d => d.Blocks, ListItem li => li.Blocks, TableCell c => c.Blocks, Section s => s.Blocks, _ => null
        };

        private Paragraph AddLineAfter(Block b)
        {
            var p = new Paragraph();
            Siblings(b)?.InsertAfter(b, p);
            _box.CaretPosition = p.ContentStart;
            return p;
        }

        private void RemoveBlock(Block b)
        {
            var home = Siblings(b); if (home == null) return;
            if (b.NextBlock == null) home.InsertAfter(b, new Paragraph());
            var next = b.NextBlock;
            home.Remove(b);
            _box.CaretPosition = next.ContentStart.GetInsertionPosition(LogicalDirection.Forward) ?? _box.Document.ContentStart;
        }

        private static bool IsEmpty(Paragraph p) => !p.Inlines.Any() || p.Inlines.All(i => i is Run { Text: "" });

        /// <summary>Puts ready-made blocks where the caret is, splitting the line if needed. One undo step. Returns the last block added.</summary>
        private Block InsertBlocks(IEnumerable<Block> made)
        {
            // rebuilt in place rather than moved, see RichText.ReadBlocks
            var xml = RichText.ToXml(made);
            var parts = xml.Elements().ToList();
            if (parts.Count == 0) return null;
            _box.BeginChange();
            try
            {
                if (!_box.Selection.IsEmpty) _box.Selection.Text = "";
                var at = _box.CaretPosition;
                if (at.Paragraph == null) at = at.GetInsertionPosition(LogicalDirection.Forward);
                var line = at.Paragraph;
                if (line == null) { line = new Paragraph(); _box.Document.Blocks.Add(line); at = line.ContentStart; }
                TextPointer End() => line.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);

                // plain words go straight into the line being typed
                if (parts.Count == 1 && parts[0].Name == "p" && parts[0].Attribute("k") == null && !IsEmpty(line))
                {
                    var tail = at.CompareTo(End()) >= 0 ? null : FollowingInline(at);
                    Inline last = null;
                    RichText.ReadInlines(i => { if (tail == null) line.Inlines.Add(i); else line.Inlines.InsertBefore(tail, i); last = i; }, parts[0]);
                    if (last != null) _box.CaretPosition = last.ElementEnd.GetInsertionPosition(LogicalDirection.Backward);
                    return line;
                }

                bool wasEmpty = IsEmpty(line);
                Block after = line;
                if (!wasEmpty && at.CompareTo(End()) < 0) at.InsertParagraphBreak();
                var home = Siblings(line);
                RichText.ReadBlocks(b => { home.InsertAfter(after, b); after = b; }, xml);
                if (wasEmpty) home.Remove(line);
                if (after is not Paragraph && after.NextBlock == null) home.InsertAfter(after, new Paragraph());
                _box.CaretPosition = after is Paragraph ? after.ContentEnd.GetInsertionPosition(LogicalDirection.Backward) : after.NextBlock.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                return after;
            }
            finally { _box.EndChange(); _box.Focus(); }
        }

        // Splits the run at a position and returns the inline that starts there (null at the end of the line).
        private static Inline FollowingInline(TextPointer at)
        {
            if (at.Parent is Run r)
            {
                var rest = new TextRange(at, r.ContentEnd).Text;
                if (rest.Length == 0) return r.NextInline;
                if (at.CompareTo(r.ContentStart) == 0) return r;
                var tail = new Run(rest);
                r.SiblingInlines.InsertAfter(r, tail);
                foreach (var dp in new[] { TextElement.FontSizeProperty, TextElement.FontWeightProperty, TextElement.FontStyleProperty, TextElement.FontFamilyProperty, TextElement.ForegroundProperty, TextElement.BackgroundProperty, Inline.TextDecorationsProperty, Inline.BaselineAlignmentProperty })
                    if (r.ReadLocalValue(dp) is object v && v != DependencyProperty.UnsetValue) tail.SetValue(dp, r.GetValue(dp));
                new TextRange(at, r.ContentEnd).Text = "";
                return tail;
            }
            return at.GetAdjacentElement(LogicalDirection.Forward) as Inline;
        }

        private void InsertRule()
        {
            var hr = new Paragraph(); RichText.SetKind(hr, LineKind.Rule);
            InsertBlocks(new List<Block> { hr, new Paragraph() });
        }

        // ---------------- checkboxes: a ☐ or ☑ at the start of a line, ticked by clicking it ----------------

        private static void StyleBox(Paragraph p)
        {
            var start = p.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            var end = start.GetPositionAtOffset(1);
            if (end != null) new TextRange(start, end).ApplyPropertyValue(TextElement.FontFamilyProperty, Markdown.BoxFont);
        }

        private static string LineText(Paragraph p) => new TextRange(p.ContentStart, p.ContentEnd).Text;
        private static bool HasBox(string line) => line.StartsWith(Markdown.Unchecked) || line.StartsWith(Markdown.Checked);

        private void ToggleCheckbox()
        {
            var lines = SelectedLines();
            if (lines.Count == 0) return;
            bool remove = lines.All(p => HasBox(LineText(p)));
            _box.BeginChange();
            try
            {
                foreach (var p in lines)
                {
                    var text = LineText(p);
                    if (remove)
                    {
                        var start = p.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                        var end = start;
                        for (int i = 0; i < (text.Length > 1 && text[1] == ' ' ? 2 : 1); i++) end = end.GetNextInsertionPosition(LogicalDirection.Forward) ?? p.ContentEnd;
                        new TextRange(start, end).Text = "";
                    }
                    else if (!HasBox(text)) AddBox(p);
                }
            }
            finally { _box.EndChange(); }
            if (lines.Count == 1 && !remove) _box.CaretPosition = lines[0].ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
            _box.Focus();
        }

        private static void AddBox(Paragraph p)
        {
            var box = new Run(Markdown.Unchecked);
            if (p.Inlines.FirstInline is Inline first && !IsEmpty(p)) { p.Inlines.InsertBefore(first, box); p.Inlines.InsertAfter(box, new Run(" ")); }
            else { p.Inlines.Clear(); p.Inlines.Add(box); p.Inlines.Add(new Run(" ")); }
            box.FontFamily = Markdown.BoxFont;
        }

        private void OnClickBox(object sender, MouseButtonEventArgs e)
        {
            if (!_box.Selection.IsEmpty) return;
            var pos = _box.GetPositionFromPoint(e.GetPosition(_box), false);
            if (pos?.Paragraph is not Paragraph p) return;
            // only the box at the very start of the line counts
            var start = p.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            var boxEnd = start.GetPositionAtOffset(1);
            if (boxEnd == null) return;
            var first = new TextRange(start, boxEnd).Text;
            if (first != Markdown.Unchecked && first != Markdown.Checked) return;
            var r = new Rect(start.GetCharacterRect(LogicalDirection.Forward).TopLeft, boxEnd.GetCharacterRect(LogicalDirection.Backward).BottomRight);
            r.Inflate(3, 2);
            if (!r.Contains(e.GetPosition(_box))) return;
            bool ticking = first == Markdown.Unchecked;
            _box.BeginChange();
            try
            {
                var range = new TextRange(start, boxEnd);
                range.Text = ticking ? Markdown.Checked : Markdown.Unchecked;
                StyleBox(p);
                // a ticked line is struck through
                new TextRange(range.End, p.ContentEnd).ApplyPropertyValue(Inline.TextDecorationsProperty, ticking ? TextDecorations.Strikethrough : new TextDecorationCollection());
            }
            finally { _box.EndChange(); }
            e.Handled = true;
        }

        // ---------------- links ----------------

        private static void OpenLink(Uri u)
        {
            if (RichText.SafeLink(u?.ToString()) is not Uri ok) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ok.AbsoluteUri) { UseShellExecute = true }); } catch { }
        }

        private Hyperlink LinkAtCaret()
        {
            for (DependencyObject d = _box.Selection.Start.Parent; d is TextElement t; d = t.Parent) if (d is Hyperlink h) return h;
            return _box.Selection.IsEmpty ? null : _box.Selection.Start.GetAdjacentElement(LogicalDirection.Forward) as Hyperlink;
        }

        private void LinkMenu(FrameworkElement under)
        {
            var now = LinkAtCaret();
            TextBox url = null;
            var menu = Menu(under, pop =>
            {
                url = new TextBox { Width = 260, Padding = new Thickness(8, 5, 8, 5), Text = now?.NavigateUri?.ToString() ?? "" }.Themed(StyleProperty, "Input");
                void Done() { if (SetLink(now, url.Text)) pop.IsOpen = false; else url.SetResourceReference(Control.BorderBrushProperty, "Red"); }
                url.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Done(); e.Handled = true; } else if (e.Key == Key.Escape) { pop.IsOpen = false; _box.Focus(); } };
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(url);
                row.Children.Add(Word(now == null ? "Add link" : "Save", Done, "AccHi"));
                if (now != null)
                {
                    row.Children.Add(Word("Open", () => { pop.IsOpen = false; OpenLink(now.NavigateUri); }));
                    row.Children.Add(Word("Remove", () => { pop.IsOpen = false; Unlink(now); _box.Focus(); }, "Red"));
                }
                return row;
            });
            url.Dispatcher.BeginInvoke(new Action(() => { url.Focus(); url.SelectAll(); }), DispatcherPriority.Input);
        }

        private bool SetLink(Hyperlink now, string address)
        {
            var uri = RichText.SafeLink(address);
            if (uri == null) return false;
            var tip = uri + "\nCtrl+click to open";
            _box.BeginChange();
            try
            {
                if (now != null) { now.NavigateUri = uri; now.ToolTip = tip; }
                else if (_box.Selection.IsEmpty)
                {
                    var p = new Paragraph(new Hyperlink(new Run(address.Trim())) { NavigateUri = uri, ToolTip = tip });
                    InsertBlocks(new List<Block> { p });
                }
                else
                {
                    var start = _box.Selection.Start; var end = _box.Selection.End;
                    if (start.Paragraph != end.Paragraph) end = start.Paragraph.ContentEnd;
                    _ = new Hyperlink(start, end) { NavigateUri = uri, ToolTip = tip };
                }
            }
            catch (InvalidOperationException) { return false; } // e.g. the selection cuts through another link
            finally { _box.EndChange(); }
            _dirty = true; _saveTimer.Start();
            _box.Focus();
            return true;
        }

        private void Unlink(Hyperlink h)
        {
            _box.BeginChange();
            try
            {
                var home = h.SiblingInlines;
                foreach (var i in h.Inlines.ToList()) { h.Inlines.Remove(i); home.InsertBefore(h, i); }
                home.Remove(h);
            }
            finally { _box.EndChange(); }
        }

        // A web address followed by a space or Enter becomes a link.
        private void AutoLink()
        {
            if (_box.CaretPosition.Parent is not Run r || LinkAtCaret() != null) return;
            var before = new TextRange(r.ContentStart, _box.CaretPosition).Text;
            var m = Regex.Match(before, @"(?:^|[\s(])((?:https?://|www\.)[^\s()]+[^\s().,;:!?])$");
            if (!m.Success || RichText.SafeLink(m.Groups[1].Value) is not Uri uri) return;
            var start = r.ContentStart.GetPositionAtOffset(m.Groups[1].Index);
            try { var h = new Hyperlink(start, _box.CaretPosition) { NavigateUri = uri, ToolTip = uri + "\nCtrl+click to open" }; _box.CaretPosition = h.ElementEnd; } catch (InvalidOperationException) { }
        }

        // ---------------- pictures ----------------

        private void InsertPicture(string name)
        {
            var pic = RichText.NewImage(name);
            if (pic != null) InsertBlocks(new List<Block> { new Paragraph(pic) });
        }

        private void InsertPictureFile()
        {
            var name = NotesViewModel.PickImageFile();
            if (name != null) InsertPicture(name);
        }

        private void OnDropFiles(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            e.Handled = true;
            if (_box.GetPositionFromPoint(e.GetPosition(_box), true) is TextPointer at) _box.CaretPosition = at;
            foreach (var f in files.Where(NotesViewModel.IsImageFile)) { try { InsertPicture(NotesStore.ImportImage(f)); } catch (IOException) { } }
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is Image { Parent: InlineUIContainer c } && e.ClickCount == 1)
            {
                _box.Focus();
                _picture = null;
                _box.Selection.Select(c.ElementStart, c.ElementEnd);
                _picture = c;
                UpdateBar();
                e.Handled = true;
            }
            else if (e.OriginalSource is Image { Tag: string name }) { ImageViewer.Show(Window.GetWindow(this), name); e.Handled = true; }
        }

        private void SizePicture(double w)
        {
            if (_picture?.Child is not Image img || img.Source is not System.Windows.Media.Imaging.BitmapSource src) return;
            img.Width = w == 0 ? src.PixelWidth : w;
            _dirty = true; _saveTimer.Start();
        }

        private void RemovePicture()
        {
            if (_picture == null) return;
            var p = _picture; _picture = null;
            _box.CaretPosition = p.ElementStart;
            p.SiblingInlines.Remove(p);
            _box.Focus(); UpdateBar();
        }

        // ---------------- tables ----------------

        private UIElement TableMenu(Popup pop)
        {
            // point at the size you want, like in Word
            const int rows = 6, cols = 6;
            var label = Label("Pick a size", 11.5); label.Margin = new Thickness(0, 2, 0, 6);
            var grid = new UniformGrid { Rows = rows, Columns = cols, Background = Brushes.Transparent };
            var cells = new Border[rows * cols];
            for (int i = 0; i < cells.Length; i++)
            {
                int r = i / cols + 1, c = i % cols + 1;
                var cell = cells[i] = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(2) }.Themed(BackgroundProperty, "Surf").Themed(BorderBrushProperty, "LineHi");
                cell.MouseEnter += (s, e) =>
                {
                    label.Text = $"{c} × {r}";
                    for (int k = 0; k < cells.Length; k++) cells[k].SetResourceReference(BackgroundProperty, k / cols < r && k % cols < c ? "Acc" : "Surf");
                };
                cell.MouseLeftButtonUp += (s, e) =>
                {
                    pop.IsOpen = false;
                    if (InsertBlocks(new List<Block> { RichText.NewTable(r, c) }) is Table t) _box.CaretPosition = t.RowGroups[0].Rows[0].Cells[0].ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                };
                grid.Children.Add(cell);
            }
            var sp = new StackPanel { Margin = new Thickness(6) };
            sp.Children.Add(label); sp.Children.Add(grid);
            return sp;
        }

        private TableCell CellAtCaret()
        {
            for (DependencyObject d = _box.CaretPosition.Parent; d is TextElement t; d = t.Parent) if (d is TableCell c) return c;
            return null;
        }

        private void EditTable(Action<Table, TableRow, TableCell> edit)
        {
            if (CellAtCaret() is not TableCell c || c.Parent is not TableRow r || r.Parent is not TableRowGroup g || g.Parent is not Table t) return;
            _box.BeginChange();
            try { edit(t, r, c); if (t.Parent != null) RichText.StyleTable(t); }
            finally { _box.EndChange(); }
            _box.Focus(); UpdateBar();
        }

        private static void AddRow(Table t, TableRow r, TableCell c)
        {
            var n = new TableRow();
            foreach (var _ in r.Cells) n.Cells.Add(new TableCell(new Paragraph()));
            var rows = ((TableRowGroup)r.Parent).Rows;
            rows.Insert(rows.IndexOf(r) + 1, n);
        }
        private static void AddColumn(Table t, TableRow r, TableCell c)
        {
            int i = r.Cells.IndexOf(c) + 1;
            foreach (var row in t.RowGroups.SelectMany(g => g.Rows)) row.Cells.Insert(Math.Min(i, row.Cells.Count), new TableCell(new Paragraph()));
        }
        private void RemoveRow(Table t, TableRow r, TableCell c)
        {
            var rows = ((TableRowGroup)r.Parent).Rows;
            if (rows.Count == 1) { RemoveBlock(t); return; }
            int i = rows.IndexOf(r);
            rows.Remove(r);
            _box.CaretPosition = rows[Math.Min(i, rows.Count - 1)].Cells[0].ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        }
        private void RemoveColumn(Table t, TableRow r, TableCell c)
        {
            int i = r.Cells.IndexOf(c);
            if (r.Cells.Count == 1) { RemoveBlock(t); return; }
            foreach (var row in t.RowGroups.SelectMany(g => g.Rows).ToList()) if (row.Cells.Count > i && row.Cells.Count > 1) row.Cells.RemoveAt(i);
            _box.CaretPosition = r.Cells[Math.Min(i, r.Cells.Count - 1)].ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        }

        // ---------------- find ----------------

        private int _findAt = -1;
        // the found word, marked while the keyboard is in the find box (the text box hides its selection then)
        private readonly Canvas _found = new() { IsHitTestVisible = false, ClipToBounds = true };

        private void MarkFound(TextRange hit)
        {
            _found.Children.Clear();
            if (hit == null) return;
            _box.UpdateLayout();
            Rect a = hit.Start.GetCharacterRect(LogicalDirection.Forward), b = hit.End.GetCharacterRect(LogicalDirection.Backward);
            if (a.IsEmpty || b.IsEmpty) return;
            double right = Math.Abs(a.Top - b.Top) < 4 || b.Top < a.Bottom ? b.Right : _box.ActualWidth - 14; // a word that wraps: mark to the end of its line
            var m = new Border { Width = Math.Max(4, right - a.Left + 4), Height = a.Height + 2, CornerRadius = new CornerRadius(3), Background = RichText.Solid(Color.FromArgb(0x80, 0xE8, 0xB9, 0x31)) };
            Canvas.SetLeft(m, a.Left - 2); Canvas.SetTop(m, a.Top - 1);
            _found.Children.Add(m);
        }

        private void ShowFind(bool on)
        {
            _findBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            MarkFound(null);
            if (!on) { _box.Focus(); return; }
            if (!_box.Selection.IsEmpty && _box.Selection.Text is var t && t.Length < 60 && !t.Contains('\n')) _findBox.Text = t;
            Dispatcher.BeginInvoke(new Action(() => { _findBox.Focus(); _findBox.SelectAll(); }), DispatcherPriority.Input);
        }

        private List<TextRange> Matches(string q)
        {
            var hits = new List<TextRange>();
            foreach (var p in RichText.Paragraphs(_box.Document.Blocks))
            {
                // words can be split over runs (half bold, say), so search the whole line and map back
                var runs = RichText.Inlines(p.Inlines).OfType<Run>().ToList();
                var line = string.Concat(runs.Select(r => r.Text));
                TextPointer At(int i, bool end)
                {
                    foreach (var r in runs) { if (i < r.Text.Length || end && i == r.Text.Length) return r.ContentStart.GetPositionAtOffset(i); i -= r.Text.Length; }
                    return p.ContentEnd;
                }
                for (int i = line.IndexOf(q, StringComparison.CurrentCultureIgnoreCase); i >= 0; i = line.IndexOf(q, i + q.Length, StringComparison.CurrentCultureIgnoreCase))
                    hits.Add(new TextRange(At(i, false), At(i + q.Length, true)));
            }
            return hits;
        }

        private void FindNext(int dir)
        {
            var q = _findBox.Text;
            MarkFound(null);
            if (q.Length == 0) { _findCount.Text = ""; return; }
            var hits = Matches(q);
            if (hits.Count == 0) { _findCount.Text = "No matches"; return; }
            _findAt = _findAt < 0 ? 0 : ((_findAt + dir) % hits.Count + hits.Count) % hits.Count;
            var hit = hits[_findAt];
            _box.Selection.Select(hit.Start, hit.End);
            _findCount.Text = $"{_findAt + 1} of {hits.Count}";
            var y = hit.Start.GetCharacterRect(LogicalDirection.Forward);
            if (y.Top < 0 || y.Bottom > _box.ActualHeight) _box.ScrollToVerticalOffset(_box.VerticalOffset + y.Top - _box.ActualHeight / 3);
            MarkFound(hit);
        }

        // ---------------- paste ----------------

        private void OnPaste(object sender, DataObjectPastingEventArgs e)
        {
            var data = e.DataObject;
            if (e.IsDragDrop && data.GetDataPresent(OwnFormat)) return;
            var text = data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) as string : null;
            bool rich = data.GetDataPresent(DataFormats.Rtf) || data.GetDataPresent(DataFormats.XamlPackage) || data.GetDataPresent(DataFormats.Xaml);
            if (string.IsNullOrEmpty(text) && !data.GetDataPresent(OwnFormat))
            {
                // a screenshot, or picture files copied in Explorer
                if (NotesViewModel.TryClipboardImage() is { } img) { e.CancelCommand(); InsertPicture(NotesStore.SaveImage(img)); }
                return;
            }
            if (!rich)
            {
                if (text != null && Markdown.Looks(text)) { e.CancelCommand(); InsertBlocks(Markdown.ToBlocks(text)); }
                return;
            }
            e.CancelCommand();
            var format = data.GetDataPresent(DataFormats.XamlPackage) ? DataFormats.XamlPackage : data.GetDataPresent(DataFormats.Rtf) ? DataFormats.Rtf : null;
            var temp = RichText.NewDocument();
            try
            {
                using var ms = data.GetData(format) switch { MemoryStream m => m, string s => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(s)), _ => null };
                new TextRange(temp.ContentStart, temp.ContentEnd).Load(ms, format);
                if (!data.GetDataPresent(OwnFormat)) RichText.Tidy(temp);
                InsertBlocks(temp.Blocks);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or System.Windows.Markup.XamlParseException)
            {
                _box.Selection.Text = text ?? ""; // odd formatting: keep at least the words
                _box.CaretPosition = _box.Selection.End;
            }
        }

        // ---------------- keyboard ----------------

        private void OnKey(object sender, KeyEventArgs e)
        {
            var mods = Keyboard.Modifiers;
            const ModifierKeys CtrlShift = ModifierKeys.Control | ModifierKeys.Shift, CtrlAlt = ModifierKeys.Control | ModifierKeys.Alt;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            Action act = (key, mods) switch
            {
                (Key.E, ModifierKeys.Control) => ToggleCode,
                (Key.T, ModifierKeys.Control) => () => EditingCommands.AlignCenter.Execute(null, _box),
                (Key.U, ModifierKeys.Control) => () => ToggleDecoration(TextDecorations.Underline[0]),
                (Key.X, CtrlShift) => () => ToggleDecoration(TextDecorations.Strikethrough[0]),
                (Key.K, ModifierKeys.Control) => () => LinkMenu(_linkBtn),
                (Key.F, ModifierKeys.Control) => () => ShowFind(true),
                (Key.OemPeriod, CtrlShift) => () => StepSize(1),
                (Key.OemComma, CtrlShift) => () => StepSize(-1),
                (Key.D0, CtrlAlt) => () => SetKind(LineKind.Text),
                (Key.D1, CtrlAlt) => () => SetKind(LineKind.H1),
                (Key.D2, CtrlAlt) => () => SetKind(LineKind.H2),
                (Key.D3, CtrlAlt) => () => SetKind(LineKind.H3),
                (Key.V, CtrlShift) => PastePlain,
                _ => null
            };
            if (act != null) { act(); e.Handled = true; UpdateBar(); return; }
            if (key == Key.V && mods == ModifierKeys.Control && !Clipboard.ContainsText() && NotesViewModel.TryClipboardImage() is { } img)
            {
                InsertPicture(NotesStore.SaveImage(img)); e.Handled = true; return;
            }
            if (mods == ModifierKeys.None && key is Key.Enter or Key.Space or Key.Back) FinishTyping();
            if (key == Key.Enter && mods == ModifierKeys.None) { AutoLink(); if (OnEnter()) e.Handled = true; return; }
            if (key == Key.Back && mods == ModifierKeys.None && _box.Selection.IsEmpty && OnBackspace()) { e.Handled = true; return; }
            if (key == Key.Space && mods == ModifierKeys.None) { if (TryShortcut()) e.Handled = true; else AutoLink(); }
        }

        // The text box adds typed letters a moment later, in batches. Its commands add the waiting ones first,
        // so running one (and undoing its effect) makes sure the line is complete before it's looked at.
        private void FinishTyping()
        {
            if (!_box.Selection.IsEmpty) return;
            EditingCommands.SelectRightByCharacter.Execute(null, _box);
            _box.CaretPosition = _box.Selection.Start;
        }

        private void PastePlain()
        {
            if (!Clipboard.ContainsText()) return;
            _box.Selection.Text = Clipboard.GetText();
            _box.CaretPosition = _box.Selection.End;
        }

        private void OnText(object sender, TextCompositionEventArgs e)
        {
            // some keyboards and IMEs send the space as text only, so check there too
            if (e.Text == " " && Keyboard.Modifiers == ModifierKeys.None && TryShortcut()) { e.Handled = true; return; }
            // typing on a divider turns it back into a normal line
            if (_box.CaretPosition.Paragraph is Paragraph p && RichText.KindOf(p) == LineKind.Rule) RichText.SetKind(p, LineKind.Text);
        }

        // Backspace at the start of a heading, quote or code line first turns it into normal text.
        private bool OnBackspace()
        {
            var p = _box.CaretPosition.Paragraph;
            if (p == null || RichText.KindOf(p) is var k && k == LineKind.Text) return false;
            if (_box.CaretPosition.CompareTo(p.ContentStart.GetInsertionPosition(LogicalDirection.Forward)) > 0) return false;
            if (k == LineKind.Rule) RemoveBlock(p); else RichText.SetKind(p, LineKind.Text);
            UpdateBar();
            return true;
        }

        private bool TryShortcut()
        {
            var p = _box.CaretPosition.Paragraph;
            if (p == null || p.Parent is ListItem || !_box.Selection.IsEmpty || RichText.KindOf(p) == LineKind.Code) return false;
            var before = new TextRange(p.ContentStart, _box.CaretPosition).Text;
            if (before != LineText(p)) return false;
            Action act = before switch
            {
                "#" => () => SetKind(LineKind.H1),
                "##" => () => SetKind(LineKind.H2),
                "###" => () => SetKind(LineKind.H3),
                ">" => () => SetKind(LineKind.Quote),
                "```" => () => SetKind(LineKind.Code),
                "[]" or "[ ]" => ToggleCheckbox,
                "-" or "*" => () => EditingCommands.ToggleBullets.Execute(null, _box),
                "1." => () => EditingCommands.ToggleNumbering.Execute(null, _box),
                _ => null
            };
            if (act == null) return false;
            new TextRange(p.ContentStart, p.ContentEnd).Text = "";
            act();
            return true;
        }

        private bool OnEnter()
        {
            var p = _box.CaretPosition.Paragraph;
            if (p == null || !_box.Selection.IsEmpty) return false;
            var text = LineText(p);
            bool atEnd = _box.CaretPosition.CompareTo(p.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)) >= 0;
            var kind = RichText.KindOf(p);

            if (text == "---") { new TextRange(p.ContentStart, p.ContentEnd).Text = ""; InsertRule(); return true; }
            if (text == "```") { new TextRange(p.ContentStart, p.ContentEnd).Text = ""; SetKind(LineKind.Code); return true; }
            switch (kind)
            {
                case LineKind.H1: case LineKind.H2: case LineKind.H3: case LineKind.Rule:
                    if (!atEnd) return false;
                    AddLineAfter(p); return true; // a heading is one line
                case LineKind.Quote:
                    if (text.Length > 0) return false;
                    SetKind(LineKind.Text); return true; // Enter on an empty quote line leaves the quote
                case LineKind.Code:
                    // code keeps going; two empty lines at the end leave the block
                    var last = p.Inlines.LastInline is Run { Text: "" } empty ? empty.PreviousInline : p.Inlines.LastInline;
                    if (atEnd && last is LineBreak lb && lb.PreviousInline is LineBreak or Run { Text: "" }) { p.Inlines.Remove(lb); AddLineAfter(p); return true; }
                    EditingCommands.EnterLineBreak.Execute(null, _box); return true;
            }

            // a checkbox line continues with a new box; an empty one ends the list
            if (!HasBox(text)) return false;
            if (text.Trim().Length <= 1) { p.Inlines.Clear(); return true; }
            if (!atEnd) return false;
            _box.BeginChange();
            try { var n = AddLineAfter(p); AddBox(n); _box.CaretPosition = n.ContentEnd.GetInsertionPosition(LogicalDirection.Backward); }
            finally { _box.EndChange(); }
            return true;
        }

        // ---------------- load and save ----------------

        private void Attach(NoteItem item)
        {
            Flush();
            _item = item;
            _picture = null;
            if (_item == null || _item.Kind != NoteKind.Text) return;
            _loading = true;
            _box.IsUndoEnabled = false; // undo must not go back past what was opened
            RichText.Load(_box.Document, _item);
            _box.IsUndoEnabled = true;
            _loading = false;
            _dirty = false;
            UpdateBar(); UpdateCount();
        }

        private void Flush()
        {
            _saveTimer?.Stop();
            if (_item == null || _loading || !_dirty) return;
            _item.Rich = RichText.Save(_box.Document);
            _item.Text = RichText.Plain(_box.Document);
            _dirty = false;
            UpdateCount();
        }
    }
}

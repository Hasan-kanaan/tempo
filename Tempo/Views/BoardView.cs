using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using IOException = System.IO.IOException;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Tempo.Core;
using static Tempo.Views.Tools;

namespace Tempo.Views
{
    /// <summary>
    /// An endless canvas of blocks. Wheel zooms, dragging empty space moves around, blocks are dragged from anywhere,
    /// and lines connect them. DataContext is a NoteItem of kind Board.
    /// </summary>
    public class BoardView : Border
    {
        private const double MinZoom = 0.1, MaxZoom = 4;

        private readonly Grid _stage = new() { ClipToBounds = true, Background = Brushes.Transparent };
        private readonly DotGrid _dots = new();
        private readonly Canvas _world = new();
        private readonly Canvas _lineLayer = new(), _sectionLayer = new(), _blockLayer = new();
        private readonly Canvas _hud = new();
        private readonly ScaleTransform _scale = new(1, 1);
        private readonly TranslateTransform _move = new();
        private readonly TextBlock _zoomText;
        private readonly MiniMap _map;
        private readonly StackPanel _empty;
        private readonly Border _dock;
        private readonly List<TextBlock> _dockWords = new();
        private readonly Thumb _grow;
        private readonly Button _undoBtn, _redoBtn, _expandBtn;

        private NoteItem _item;
        private readonly Dictionary<BoardBlock, BlockView> _views = new();
        private readonly List<(BoardLink Link, Path Line, Path Hit, Ellipse End)> _lines = new();
        private readonly HashSet<BoardBlock> _picked = new();
        private BoardLink _pickedLink;
        private BoardBlock _hover;
        private double _fill;
        private static bool _showMap = true;

        /// <summary>True for the big version that covers the notes pane.</summary>
        public bool IsFull { get; init; }
        /// <summary>Asks the notes page to open this board big, or to close the big one.</summary>
        public event Action<NoteItem> ExpandClicked;

        public BoardView()
        {
            Focusable = true;
            FocusVisualStyle = null;
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(1);
            SetResourceReference(BorderBrushProperty, "Line");
            SetResourceReference(BackgroundProperty, "Bg");
            AllowDrop = true;

            _world.RenderTransformOrigin = new Point(0, 0);
            _world.RenderTransform = new TransformGroup { Children = { _scale, _move } };
            _world.Children.Add(_sectionLayer); _world.Children.Add(_lineLayer); _world.Children.Add(_blockLayer);
            _stage.Children.Add(_dots);
            _stage.Children.Add(_world);
            _stage.Children.Add(_hud);

            _empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var big = Label("Double-click anywhere to add a block", 15, "Text"); big.FontWeight = FontWeights.SemiBold;
            var small = Label("Scroll to zoom. Drag to move around. Paste a screenshot with Ctrl+V.", 12); small.Margin = new Thickness(0, 6, 0, 0);
            _empty.Children.Add(big); _empty.Children.Add(small);
            _stage.Children.Add(_empty);

            // ---------------- what you can add, bottom left ----------------
            var add = new StackPanel { Orientation = Orientation.Horizontal };
            add.Children.Add(DockButton("I.Note", "KText", "Text", "Text block (T)", () => AddText()));
            add.Children.Add(DockButton("I.Image", "KPic", "Picture", "Picture block (P). Ctrl+V pastes a screenshot.", () => AddPicture()));
            add.Children.Add(DockButton("I.Text", "Text", "Heading", "Big text without a card (H)", () => AddHeading()));
            add.Children.Add(DockButton("I.Section", "KBoard", "Section", "A named area. Moving it moves the blocks inside (S)", () => AddSection()));
            var d = Divider(); d.Margin = new Thickness(4, 0, 6, 0); add.Children.Add(d);
            _undoBtn = Flat(Glyph("I.Undo"), "Undo (Ctrl+Z)", Undo, 30, 30); _redoBtn = Flat(Glyph("I.Redo"), "Redo (Ctrl+Y)", Redo, 30, 30);
            add.Children.Add(_undoBtn); add.Children.Add(_redoBtn);
            _dock = Card(add); _dock.HorizontalAlignment = HorizontalAlignment.Left; _dock.VerticalAlignment = VerticalAlignment.Bottom; _dock.Margin = new Thickness(12);

            // ---------------- zoom, bottom right ----------------
            var zoom = new StackPanel { Orientation = Orientation.Horizontal };
            zoom.Children.Add(Flat(Glyph("I.Minus", 14), "Zoom out (Ctrl+-)", () => ZoomBy(1 / 1.25), 28, 30));
            _zoomText = Label("100%", 12, "Text");
            zoom.Children.Add(Flat(_zoomText, "Back to 100% (Ctrl+0)", () => ZoomBy(1 / _tz), 46, 30));
            zoom.Children.Add(Flat(Glyph("I.Plus", 14), "Zoom in (Ctrl++)", () => ZoomBy(1.25), 28, 30));
            zoom.Children.Add(Flat(Glyph("I.Fit"), "Show everything (F)", () => Fit(true), 30, 30));
            zoom.Children.Add(Flat(Glyph("I.Map"), "Map, shown when blocks are out of view (M)", ToggleMap, 30, 30));
            _expandBtn = Flat(Glyph("I.Expand"), "Bigger", () => ExpandClicked?.Invoke(_item), 30, 30);
            zoom.Children.Add(_expandBtn);
            var zoomCard = Card(zoom);
            _map = new MiniMap(this) { Width = 168, Height = 110 };
            var mapCard = Card(_map, 5); mapCard.Margin = new Thickness(0, 0, 0, 8); mapCard.HorizontalAlignment = HorizontalAlignment.Right;
            _map.Tag = mapCard;
            var corner = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12) };
            corner.Children.Add(mapCard); corner.Children.Add(zoomCard);

            // drag the bottom edge to make the board taller
            _grow = new Thumb { Height = 7, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNS, Opacity = 0, ToolTip = "Drag to make the board taller" };
            _grow.DragDelta += (s, e) => { if (_item != null) { _item.BoardHeight = Math.Clamp(ActualHeight + e.VerticalChange, 300, 3000); ApplyHeight(); } };

            var root = new Grid();
            root.Children.Add(_stage); root.Children.Add(_dock); root.Children.Add(corner); root.Children.Add(_grow);
            Child = root;

            _stage.MouseDown += OnDown;
            _stage.MouseMove += OnMove;
            _stage.MouseUp += OnUp;
            _stage.MouseLeave += (s, e) => { if (_mode == Mode.None && _hover != null) { _hover = null; Refresh(); } };
            _stage.LostMouseCapture += (s, e) => { if (_mode != Mode.None) Finish(false); };
            PreviewMouseWheel += OnWheel;
            PreviewKeyDown += OnKey;
            PreviewKeyUp += (s, e) => { if (e.Key == Key.Space && _mode == Mode.None) _stage.Cursor = null; };
            LostKeyboardFocus += (s, e) => { if (_editing != null && e.NewFocus != _editing.Editor && e.NewFocus is not System.Windows.Controls.ContextMenu && e.NewFocus is not System.Windows.Controls.MenuItem) EndEdit(); };
            DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += OnDrop;
            SizeChanged += (s, e) =>
            {
                foreach (var w in _dockWords) w.Visibility = ActualWidth < 720 ? Visibility.Collapsed : Visibility.Visible;
                Child.Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, ActualWidth - 2), Math.Max(0, ActualHeight - 2)), 11, 11);
                if (_item != null && _needFit && _stage.ActualWidth > 50) { _needFit = false; Fit(false); }
                Refresh();
            };
            DataContextChanged += (s, e) => Attach(e.NewValue as NoteItem);
            Unloaded += (s, e) => { EndEdit(); StopGlide(); };
            PageFill.Track(this, h => { _fill = h; ApplyHeight(); });
        }

        private Button DockButton(string icon, string color, string text, string tip, Action act)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(Glyph(icon, 15, color));
            var t = Label(text, 12, "Text"); t.Margin = new Thickness(7, 0, 0, 0);
            _dockWords.Add(t);
            sp.Children.Add(t);
            var b = Flat(sp, tip, () => { act(); }, double.NaN, 30);
            b.Padding = new Thickness(9, 0, 10, 0);
            return b;
        }

        private void ApplyHeight()
        {
            if (IsFull || _item == null) return;
            // alone in its file, the board uses the whole page
            bool alone = _fill > 0;
            Height = alone ? Math.Max(320, _fill - 102) : Math.Max(300, _item.BoardHeight);
            _grow.Visibility = alone ? Visibility.Collapsed : Visibility.Visible;
        }

        // ================ the board's data ================

        private void Attach(NoteItem item)
        {
            EndEdit();
            if (_item != null) { _item.Blocks.CollectionChanged -= OnBlocks; _item.Links.CollectionChanged -= OnLinks; _item.PropertyChanged -= OnItem; }
            _item = item?.Kind == NoteKind.Board ? item : null;
            _picked.Clear(); _pickedLink = null; _hover = null;
            if (_item != null)
            {
                var history = Histories.GetOrCreateValue(_item);
                (_undo, _redo) = (history.Undo, history.Redo);
                _item.Blocks.CollectionChanged += OnBlocks; _item.Links.CollectionChanged += OnLinks; _item.PropertyChanged += OnItem;
                if (IsFull) { _grow.Visibility = Visibility.Collapsed; _expandBtn.Content = Glyph("I.Collapse"); _expandBtn.ToolTip = "Back to the page (Esc)"; }
                ApplyHeight();
                OpenView();
            }
            Rebuild();
        }

        private void OpenView()
        {
            _needFit = _item.BoardZoom <= 0;
            if (_needFit && _stage.ActualWidth > 50) { _needFit = false; Fit(false); }
            else if (!_needFit) SetView(_item.BoardZoom, _item.BoardX, _item.BoardY);
        }
        private bool _needFit;

        private void OnItem(object s, PropertyChangedEventArgs e)
        {
            // the page's copy rests while the big one is open, then picks up where that left off
            if (e.PropertyName != nameof(NoteItem.IsBoardOpen) || IsFull) return;
            if (!_item.IsBoardOpen) { OpenView(); Dispatcher.BeginInvoke(() => Focus(), DispatcherPriority.Input); }
            Rebuild();
        }

        private bool _quiet;
        private void OnBlocks(object s, NotifyCollectionChangedEventArgs e) { if (!_quiet) Rebuild(); }
        private void OnLinks(object s, NotifyCollectionChangedEventArgs e) { if (!_quiet) RebuildLines(); }

        private void Rebuild()
        {
            var blocks = _item == null || _item.IsBoardOpen && !IsFull ? new List<BoardBlock>() : _item.Blocks.ToList();
            foreach (var gone in _views.Keys.Except(blocks).ToList())
            {
                PropertyChangedEventManager.RemoveHandler(gone, OnBlockChanged, "");
                (_views[gone].Parent as Panel)?.Children.Remove(_views[gone]);
                if (_editing == _views[gone]) _editing = null;
                _views.Remove(gone); _picked.Remove(gone);
                if (_hover == gone) _hover = null;
            }
            for (int i = 0; i < blocks.Count; i++)
            {
                if (!_views.TryGetValue(blocks[i], out var v))
                {
                    v = _views[blocks[i]] = new BlockView(blocks[i], true);
                    PropertyChangedEventManager.AddHandler(blocks[i], OnBlockChanged, "");
                    (blocks[i].Shape == BlockShape.Section ? _sectionLayer : _blockLayer).Children.Add(v);
                }
                Panel.SetZIndex(v, i); // later blocks are on top
            }
            _empty.Visibility = blocks.Count == 0 && _item != null && !_item.IsBoardOpen | IsFull ? Visibility.Visible : Visibility.Collapsed;
            RebuildLines();
        }

        private void OnBlockChanged(object s, PropertyChangedEventArgs e) => Refresh();

        private BoardBlock Find(Guid id) => _item?.Blocks.FirstOrDefault(b => b.Id == id);

        // ================ view: zoom and position ================

        private double _z = 1, _x, _y;      // shown now: zoom, and the canvas point at the top-left corner
        private double _tz = 1, _tx, _ty;   // gliding towards this
        private bool _gliding;

        private Point ToWorld(Point p) => new(p.X / _z + _x, p.Y / _z + _y);
        private Point ToScreen(Point p) => new((p.X - _x) * _z, (p.Y - _y) * _z);
        private Rect ToScreen(Rect r) => new(ToScreen(r.TopLeft), new Size(r.Width * _z, r.Height * _z));
        internal Rect VisibleWorld => new(_x, _y, _stage.ActualWidth / _z, _stage.ActualHeight / _z);

        internal void SetView(double z, double x, double y, bool glide = false)
        {
            _tz = Math.Clamp(z, MinZoom, MaxZoom); _tx = x; _ty = y;
            if (!double.IsFinite(_tx) || !double.IsFinite(_ty)) { _tx = 0; _ty = 0; }
            if (glide && IsLoaded) { if (!_gliding) { _gliding = true; CompositionTarget.Rendering += Glide; } }
            else { StopGlide(); (_z, _x, _y) = (_tz, _tx, _ty); Show(); }
            if (_item != null) { _item.BoardZoom = Math.Round(_tz, 4); _item.BoardX = Math.Round(_tx, 1); _item.BoardY = Math.Round(_ty, 1); }
        }

        private void Glide(object s, EventArgs e)
        {
            const double k = 0.32;
            // keep the zoom anchor still: move the corner in step with 1/zoom
            double z = _z + (_tz - _z) * k;
            double p = Math.Abs(1 / _tz - 1 / _z) < 1e-9 ? k : (1 / z - 1 / _z) / (1 / _tz - 1 / _z);
            _x += (_tx - _x) * p; _y += (_ty - _y) * p; _z = z;
            if (Math.Abs(_z - _tz) < 0.001 * _tz && Math.Abs(_x - _tx) * _z < 0.4 && Math.Abs(_y - _ty) * _z < 0.4) { StopGlide(); (_z, _x, _y) = (_tz, _tx, _ty); }
            Show();
        }

        private void StopGlide() { if (_gliding) { _gliding = false; CompositionTarget.Rendering -= Glide; } }

        private void Show()
        {
            _scale.ScaleX = _scale.ScaleY = _z;
            _move.X = -_x * _z; _move.Y = -_y * _z;
            _dots.Set(_z, _x, _y);
            _zoomText.Text = $"{Math.Round(_z * 100)}%";
            Refresh();
        }

        private void ZoomAt(double factor, Point at)
        {
            double z = Math.Clamp(_tz * factor, MinZoom, MaxZoom);
            if (Math.Abs(z - 1) < 0.02) z = 1;
            // the canvas point under the mouse stays under the mouse
            double wx = at.X / _tz + _tx, wy = at.Y / _tz + _ty;
            SetView(z, wx - at.X / z, wy - at.Y / z, true);
        }

        private void ZoomBy(double factor) => ZoomAt(factor, new Point(_stage.ActualWidth / 2, _stage.ActualHeight / 2));

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (_item == null) return;
            e.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift) SetView(_tz, _tx - e.Delta / _tz * 0.8, _ty, true);
            else ZoomAt(Math.Pow(1.16, e.Delta / 120.0), e.GetPosition(_stage));
        }

        private static Rect Bounds(IEnumerable<BoardBlock> blocks)
        {
            var r = Rect.Empty;
            foreach (var b in blocks) r.Union(BlockView.RectOf(b));
            return r;
        }

        private void Fit(bool glide)
        {
            if (_item == null) return;
            var r = Bounds(_picked.Count > 1 ? _picked : _item.Blocks);
            double w = _stage.ActualWidth, h = _stage.ActualHeight;
            if (r.IsEmpty) { SetView(1, -w / 2, -h / 2, glide); return; }
            const double side = 40, top = 40, bottom = 80; // room for the toolbars
            double z = Math.Clamp(Math.Min((w - 2 * side) / r.Width, (h - top - bottom) / r.Height), MinZoom, 1);
            SetView(z, r.X + r.Width / 2 - w / 2 / z, r.Y + r.Height / 2 - (top + (h - top - bottom) / 2) / z, glide);
        }

        // The map only takes up room when there is something to find with it.
        private bool SomeOutOfView()
        {
            var all = Bounds(_item.Blocks);
            return !all.IsEmpty && !new Rect(_tx - 1, _ty - 1, _stage.ActualWidth / _tz + 2, _stage.ActualHeight / _tz + 2).Contains(all);
        }

        private void ToggleMap() { _showMap = !_showMap; Refresh(); }

        // ================ lines between blocks ================

        private void RebuildLines()
        {
            _lineLayer.Children.Clear(); _lines.Clear();
            if (_item != null && (IsFull || !_item.IsBoardOpen))
                foreach (var l in _item.Links)
                {
                    var hit = new Path { Stroke = Brushes.Transparent, StrokeThickness = 16, Tag = l, Cursor = Cursors.Hand };
                    var line = new Path { StrokeThickness = 2, IsHitTestVisible = false };
                    var end = new Ellipse { Width = 8, Height = 8, IsHitTestVisible = false };
                    _lineLayer.Children.Add(hit); _lineLayer.Children.Add(line); _lineLayer.Children.Add(end);
                    _lines.Add((l, line, hit, end));
                }
            if (_pickedLink != null && !_lines.Any(x => x.Link == _pickedLink)) _pickedLink = null;
            Refresh();
        }

        private static (Point P, Vector Out) Anchor(Rect r, Vector towards)
        {
            // leave from the side that faces the other block
            bool across = Math.Abs(towards.X) * r.Height >= Math.Abs(towards.Y) * r.Width || Math.Abs(towards.X) > Math.Abs(towards.Y);
            if (across) return towards.X >= 0 ? (new Point(r.Right, r.Y + r.Height / 2), new Vector(1, 0)) : (new Point(r.Left, r.Y + r.Height / 2), new Vector(-1, 0));
            return towards.Y >= 0 ? (new Point(r.X + r.Width / 2, r.Bottom), new Vector(0, 1)) : (new Point(r.X + r.Width / 2, r.Top), new Vector(0, -1));
        }

        private static Geometry Curve(Point a, Vector ao, Point b, Vector bo)
        {
            double pull = Math.Clamp((b - a).Length * 0.45, 24, 220);
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(a, false, false); c.BezierTo(a + ao * pull, b + bo * pull, b, true, true); }
            g.Freeze();
            return g;
        }

        private static (Geometry Line, Point End) Route(BoardBlock from, BoardBlock to)
        {
            Rect a = BlockView.BodyOf(from), b = BlockView.BodyOf(to);
            var v = new Vector(b.X + b.Width / 2 - a.X - a.Width / 2, b.Y + b.Height / 2 - a.Y - a.Height / 2);
            var (p, po) = Anchor(a, v); var (q, qo) = Anchor(b, -v);
            return (Curve(p, po, q, qo), q);
        }

        private void AddLink(BoardBlock from, BoardBlock to)
        {
            if (from == null || to == null || from == to || _item.Links.Any(l => l.From == from.Id && l.To == to.Id || l.From == to.Id && l.To == from.Id)) return;
            _item.Links.Add(new BoardLink { From = from.Id, To = to.Id });
        }

        // ================ everything drawn over the canvas ================

        private bool _refreshing;
        /// <summary>Redraws lines, selection and mini map once, just before the next frame.</summary>
        private void Refresh()
        {
            if (_refreshing) return;
            _refreshing = true;
            Dispatcher.BeginInvoke(new Action(() => { _refreshing = false; RefreshNow(); }), DispatcherPriority.Render);
        }

        private void RefreshNow()
        {
            _hud.Children.Clear();
            var card = (Border)_map.Tag;
            if (_item == null) return;

            foreach (var (link, line, hit, end) in _lines)
            {
                BoardBlock a = Find(link.From), b = Find(link.To);
                var vis = a != null && b != null ? Visibility.Visible : Visibility.Collapsed;
                line.Visibility = hit.Visibility = end.Visibility = vis;
                if (vis != Visibility.Visible) continue;
                var (g, q) = Route(a, b);
                line.Data = hit.Data = g;
                bool on = link == _pickedLink;
                line.StrokeThickness = on ? 3 : 2;
                if (on) { line.SetResourceReference(Shape.StrokeProperty, "Acc"); end.SetResourceReference(Shape.FillProperty, "Acc"); }
                else if (BlockView.ColorOf(a) is Color c) { line.Stroke = end.Fill = RichText.Solid(Color.FromArgb(0xCC, c.R, c.G, c.B)); }
                else { line.SetResourceReference(Shape.StrokeProperty, "Dim"); end.SetResourceReference(Shape.FillProperty, "Dim"); }
                Canvas.SetLeft(end, q.X - 4); Canvas.SetTop(end, q.Y - 4);
            }

            foreach (var b in _picked) Outline(ToScreen(OutlineOf(b)), 2);
            if (_mode == Mode.Link && _linkOver != null) Outline(ToScreen(OutlineOf(_linkOver)), 2);

            bool busy = _mode is Mode.Move or Mode.Resize or Mode.Link or Mode.Marquee || _editing != null;
            if (_picked.Count == 1 && _mode is Mode.None or Mode.Resize or Mode.Press && _editing == null) Handles(_picked.First());
            if (!busy)
            {
                var ported = _hover ?? (_picked.Count == 1 ? _picked.First() : null);
                if (ported != null && ported.Shape != BlockShape.Section) Ports(ported);
            }
            if (!busy && _picked.Count > 0) ToolbarFor(ToScreen(Bounds(_picked)));
            if (!busy && _pickedLink != null) LinkToolbar();

            foreach (var (a, b) in _guides)
            {
                Point p = ToScreen(a), q = ToScreen(b);
                _hud.Children.Add(new Line { X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y, StrokeThickness = 1, StrokeDashArray = { 4, 3 }, IsHitTestVisible = false }.Themed(Shape.StrokeProperty, "Acc"));
            }
            if (_mode == Mode.Marquee)
            {
                var r = new Rect(_start, _last);
                var m = new Rectangle { Width = r.Width, Height = r.Height, StrokeThickness = 1, RadiusX = 4, RadiusY = 4, Fill = RichText.Solid(Color.FromArgb(0x22, 0x5A, 0xA2, 0xFF)), IsHitTestVisible = false }.Themed(Shape.StrokeProperty, "Acc");
                At(m, r.X, r.Y);
            }
            if (_mode == Mode.Link)
            {
                var from = BlockView.BodyOf(_linkFrom); var to = ToWorld(_last);
                var (p, po) = Anchor(from, new Vector(_linkSide, 0));
                var g = Curve(ToScreen(p), po, _last, _linkOver == null ? new Vector(-_linkSide, 0) : -po);
                _hud.Children.Add(new Path { Data = g, StrokeThickness = 2.5, IsHitTestVisible = false }.Themed(Shape.StrokeProperty, "Acc"));
                At(new Ellipse { Width = 10, Height = 10, IsHitTestVisible = false }.Themed(Shape.FillProperty, "Acc"), _last.X - 5, _last.Y - 5);
            }

            _undoBtn.Opacity = _undo.Count > 0 ? 1 : 0.35; _redoBtn.Opacity = _redo.Count > 0 ? 1 : 0.35;
            card.Visibility = _showMap && SomeOutOfView() && ActualHeight > 380 && ActualWidth > 560 ? Visibility.Visible : Visibility.Collapsed;
            _map.InvalidateVisual();
        }

        private static Rect OutlineOf(BoardBlock b) => b.Shape == BlockShape.Card ? BlockView.BodyOf(b) : BlockView.RectOf(b);
        private void At(FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); _hud.Children.Add(e); }

        private void Outline(Rect r, double pad) =>
            At(new Rectangle { Width = r.Width + 2 * pad, Height = r.Height + 2 * pad, StrokeThickness = 2, RadiusX = Math.Max(4, 13 * _z), RadiusY = Math.Max(4, 13 * _z), IsHitTestVisible = false }.Themed(Shape.StrokeProperty, "Acc"), r.X - pad, r.Y - pad);

        private record HandleTag(int Dx, int Dy);
        private record PortTag(BoardBlock Block, int Side);

        private void Handles(BoardBlock b)
        {
            var r = ToScreen(OutlineOf(b));
            (int, int)[] spots = b.Shape == BlockShape.Heading ? new[] { (1, 0), (-1, 0) } : new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) };
            // the edges can be dragged too, not only the corners
            if (b.Shape != BlockShape.Heading && !b.IsImage)
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var edge = new Border { Background = Brushes.Transparent, Tag = new HandleTag(dx, dy), Cursor = dx != 0 ? Cursors.SizeWE : Cursors.SizeNS, Width = dx != 0 ? 8 : r.Width, Height = dx != 0 ? r.Height : 8 };
                    At(edge, dx > 0 ? r.Right - 3 : dx < 0 ? r.X - 5 : r.X, dy > 0 ? r.Bottom - 3 : dy < 0 ? r.Y - 5 : r.Y);
                }
            foreach (var (dx, dy) in spots)
            {
                var h = new Border { Width = 11, Height = 11, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2), Tag = new HandleTag(dx, dy), Cursor = dy == 0 ? Cursors.SizeWE : dx == dy ? Cursors.SizeNWSE : Cursors.SizeNESW }
                    .Themed(BackgroundProperty, "Bg").Themed(BorderBrushProperty, "Acc");
                At(h, (dx > 0 ? r.Right + 2 : r.X - 2) - 5.5, (dy > 0 ? r.Bottom + 2 : dy < 0 ? r.Y - 2 : r.Y + r.Height / 2) - 5.5);
            }
        }

        private void Ports(BoardBlock b)
        {
            var r = ToScreen(BlockView.BodyOf(b));
            foreach (int side in new[] { -1, 1 })
            {
                var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.5), Child = Glyph("I.Plus", 12, "AccHi"), Tag = new PortTag(b, side), Cursor = Cursors.Cross, ToolTip = "Drag to another block to connect them. Drop on empty space to add a connected block." }
                    .Themed(BackgroundProperty, "Surf2").Themed(BorderBrushProperty, "Acc");
                At(dot, (side > 0 ? r.Right + 24 : r.X - 24) - 11, r.Y + r.Height / 2 - 11);
            }
        }

        private void ToolbarFor(Rect r)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            void Add(UIElement e) => row.Children.Add(e);
            var one = _picked.Count == 1 ? _picked.First() : null;

            var color = one == null ? null : BlockView.ColorOf(one);
            var dot = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), Background = color == null ? Brushes.Transparent : RichText.Solid(color.Value) };
            if (color == null) dot.SetResourceReference(BorderBrushProperty, "Muted"); else dot.BorderBrush = dot.Background;
            var colorBtn = Flat(dot, "Colour", null, 28, 28);
            colorBtn.Click += (s, e) => Menu(colorBtn, pop =>
            {
                var sw = new StackPanel { Orientation = Orientation.Horizontal };
                void Use(string name) { pop.IsOpen = false; Mark(); foreach (var b in _picked) b.Color = name; }
                sw.Children.Add(Swatch(null, "None", () => Use(null), true));
                foreach (var p in RichText.Palette) sw.Children.Add(Swatch(RichText.Solid(p.Color), p.Name, () => Use(p.Name)));
                return sw;
            });
            Add(colorBtn);

            var texts = _picked.Where(b => !b.IsImage && b.Shape != BlockShape.Section).ToList();
            if (texts.Count > 0)
            {
                Add(Flat(Glyph("I.Minus", 12), "Smaller text", () => StepText(texts, -1), 24, 28));
                Add(Label(texts.All(b => b.TextSize == texts[0].TextSize) ? texts[0].TextSize.ToString() : "–", 12, "Text"));
                Add(Flat(Glyph("I.Plus", 12), "Bigger text", () => StepText(texts, 1), 24, 28));
            }
            if (one is { IsImage: true })
            {
                Add(Flat(Glyph("I.Folder"), one.Image == null ? "Choose a picture" : "Change the picture", () => ChoosePicture(one), 28, 28));
                if (one.Image != null) Add(Flat(Glyph("I.Expand", 14), "View full size", () => ImageViewer.Show(Window.GetWindow(this), one.Image), 28, 28));
            }
            Add(Divider());
            if (_picked.Count > 1) Add(Flat(Glyph("I.Board", 14), "Tidy up into a grid", TidyUp, 28, 28));
            Add(Flat(Glyph("I.Copy", 14), "Duplicate (Ctrl+D)", Duplicate, 28, 28));
            Add(Flat(Glyph("I.Front", 14), "Bring to front (])", () => Reorder(true), 28, 28));
            Add(Flat(Glyph("I.Back", 14), "Send to back ([)", () => Reorder(false), 28, 28));
            Add(Flat(Glyph("I.Trash", 14, "Red"), "Delete (Del)", DeletePicked, 28, 28));
            Float(row, r);
        }

        private void LinkToolbar()
        {
            BoardBlock a = Find(_pickedLink.From), b = Find(_pickedLink.To);
            if (a == null || b == null) return;
            var (g, _) = Route(a, b);
            PathGeometry.CreateFromGeometry(g).GetPointAtFractionLength(0.5, out var mid, out var _);
            mid = ToScreen(mid);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Flat(Glyph("I.Trash", 14, "Red"), "Remove this line (Del)", DeletePicked, 28, 28));
            Float(row, new Rect(mid.X, mid.Y - 4, 0, 8));
        }

        // above the selection; below it when there is no room
        private void Float(UIElement content, Rect r)
        {
            if (r.Right < 0 || r.Bottom < 0 || r.X > _stage.ActualWidth || r.Y > _stage.ActualHeight) return;
            var card = Card(content, 3);
            card.Cursor = Cursors.Arrow;
            card.Tag = "tools";
            card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var s = card.DesiredSize;
            double y = r.Y - s.Height - 10;
            if (y < 6) y = Math.Min(r.Bottom + 12, _stage.ActualHeight - s.Height - 64);
            At(card, Math.Clamp(r.X + r.Width / 2 - s.Width / 2, 6, Math.Max(6, _stage.ActualWidth - s.Width - 6)), Math.Max(6, y));
        }

        // ================ mouse ================

        private enum Mode { None, Press, Move, Pan, Resize, Link, Marquee }
        private Mode _mode;
        private Point _start, _last;                 // on screen
        private MouseButton _button;
        private BoardBlock _pressed;
        private bool _pressedWasPicked;
        private int _tick = -1;
        private Dictionary<BoardBlock, Point> _from; // where the dragged blocks started
        private Rect _fromRect;
        private HandleTag _handle;
        private BoardBlock _linkFrom, _linkOver;
        private int _linkSide;
        private readonly List<(Point, Point)> _guides = new();
        private bool _marked;

        private T Hit<T>(object source) where T : class
        {
            for (var d = source as DependencyObject; d != null && d != _stage; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            {
                if (d is T t) return t;
                if (d is FrameworkElement { Tag: T tag }) return tag;
            }
            return null;
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            if (_item == null || _mode != Mode.None) return;
            if (Hit<string>(e.OriginalSource) == "tools") { e.Handled = true; return; }
            var over = Hit<BlockView>(e.OriginalSource);
            if (_editing != null && over == _editing && e.ChangedButton == MouseButton.Left && Hit<TextBox>(e.OriginalSource) != null) return; // placing the caret
            EndEdit();
            Focus();
            e.Handled = true;
            _button = e.ChangedButton;
            _start = _last = e.GetPosition(_stage);
            _marked = false; _tick = -1; _pressed = null;
            bool extend = (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;

            if (_button != MouseButton.Left || Keyboard.IsKeyDown(Key.Space)) { _pressed = over?.Block; Begin(Mode.Pan); return; }
            if (Hit<HandleTag>(e.OriginalSource) is HandleTag h && _picked.Count == 1)
            {
                _handle = h; var b = _picked.First(); _fromRect = new Rect(b.X, b.Y, b.W, b.H); Begin(Mode.Resize); return;
            }
            if (Hit<PortTag>(e.OriginalSource) is PortTag port) { _linkFrom = port.Block; _linkSide = port.Side; _linkOver = null; Begin(Mode.Link); return; }
            if (over != null)
            {
                var b = over.Block;
                if (e.ClickCount == 2) { Pick(b); Open(over, e.GetPosition(over)); return; }
                _pressed = b; _pressedWasPicked = _picked.Contains(b);
                if (Hit<BlockView.TickBox>(e.OriginalSource) is { } box) _tick = box.Line;
                _pickedLink = null;
                if (!_pressedWasPicked) { if (!extend) _picked.Clear(); _picked.Add(b); }
                Begin(Mode.Press);
                return;
            }
            if (Hit<BoardLink>(e.OriginalSource) is BoardLink link) { _picked.Clear(); _pickedLink = link; Refresh(); return; }
            if (e.ClickCount == 2) { AddMenu(ToWorld(_start), null); return; }
            if (extend) { Begin(Mode.Marquee); return; }
            _picked.Clear(); _pickedLink = null;
            Begin(Mode.Pan);
        }

        private void Begin(Mode m)
        {
            _mode = m;
            StopGlide(); (_tz, _tx, _ty) = (_z, _x, _y);
            _stage.CaptureMouse();
            Refresh();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            var now = e.GetPosition(_stage);
            if (_mode == Mode.None)
            {
                // the + buttons stay while the mouse is on its way to them
                var over = Hit<BlockView>(e.OriginalSource)?.Block;
                if (over == null && _hover != null) { var near = ToScreen(BlockView.RectOf(_hover)); near.Inflate(40, 12); if (near.Contains(now)) over = _hover; }
                if (over != _hover) { _hover = over; Refresh(); }
                _stage.Cursor = Keyboard.IsKeyDown(Key.Space) ? Cursors.Hand : null;
                return;
            }
            var step = now - _last;
            var total = now - _start;
            _last = now;
            switch (_mode)
            {
                case Mode.Pan:
                    if (total.Length > 3) _stage.Cursor = Cursors.SizeAll;
                    SetView(_z, _x - step.X / _z, _y - step.Y / _z);
                    break;
                case Mode.Press:
                    if (total.Length < 4) return;
                    // a section takes along the blocks that sit inside it
                    var set = new HashSet<BoardBlock>(_picked);
                    foreach (var s in _picked.Where(b => b.Shape == BlockShape.Section))
                        foreach (var b in _item.Blocks) { var r = BlockView.RectOf(b); if (b != s && BlockView.RectOf(s).Contains(new Point(r.X + r.Width / 2, r.Y + r.Height / 2))) set.Add(b); }
                    _from = set.ToDictionary(b => b, b => new Point(b.X, b.Y));
                    _fromRect = Bounds(_picked);
                    Mark();
                    _mode = Mode.Move;
                    goto case Mode.Move;
                case Mode.Move: Drag(total / _z); break;
                case Mode.Resize: Resize(total / _z); break;
                case Mode.Link:
                    _linkOver = _item.Blocks.LastOrDefault(b => b != _linkFrom && b.Shape != BlockShape.Section && Near(b, now));
                    Refresh();
                    break;
                case Mode.Marquee: Refresh(); break;
            }
        }

        private bool Near(BoardBlock b, Point p) { var r = ToScreen(BlockView.RectOf(b)); r.Inflate(8, 8); return r.Contains(p); }

        private void Drag(Vector v)
        {
            _guides.Clear();
            var moved = Rect.Offset(_fromRect, v);
            if (Keyboard.Modifiers != ModifierKeys.Alt) // Alt: no snapping
            {
                double reach = 6 / _z, dx = reach, dy = reach; (Point, Point)? gx = null, gy = null;
                foreach (var b in _item.Blocks)
                {
                    if (_from.ContainsKey(b)) continue;
                    var r = BlockView.RectOf(b);
                    if (!r.IntersectsWith(Rect.Inflate(VisibleWorld, 100, 100))) continue;
                    foreach (var (mine, his) in new[] { (moved.Left, r.Left), (moved.Right, r.Right), (moved.Left + moved.Width / 2, r.Left + r.Width / 2), (moved.Left, r.Right), (moved.Right, r.Left) })
                        if (Math.Abs(his - mine) < Math.Abs(dx)) { dx = his - mine; gx = (new Point(his, Math.Min(r.Top, moved.Top) - 12), new Point(his, Math.Max(r.Bottom, moved.Bottom) + 12)); }
                    foreach (var (mine, his) in new[] { (moved.Top, r.Top), (moved.Bottom, r.Bottom), (moved.Top + moved.Height / 2, r.Top + r.Height / 2), (moved.Top, r.Bottom), (moved.Bottom, r.Top) })
                        if (Math.Abs(his - mine) < Math.Abs(dy)) { dy = his - mine; gy = (new Point(Math.Min(r.Left, moved.Left) - 12, his), new Point(Math.Max(r.Right, moved.Right) + 12, his)); }
                }
                if (gx != null) { v.X += dx; _guides.Add(gx.Value); }
                if (gy != null) { v.Y += dy; _guides.Add(gy.Value); }
            }
            foreach (var (b, p) in _from) { b.X = Math.Round(p.X + v.X, 1); b.Y = Math.Round(p.Y + v.Y, 1); }
        }

        private void Resize(Vector v)
        {
            var b = _picked.FirstOrDefault(); if (b == null) return;
            if (!_marked) { Mark(); _marked = true; }
            double minW = b.Shape == BlockShape.Heading ? 60 : 90, minH = 40;
            double w = Math.Max(minW, _fromRect.Width + v.X * _handle.Dx), h = Math.Max(minH, _fromRect.Height + v.Y * _handle.Dy);
            if (b.IsImage && NotesStore.LoadBitmap(b.Image) != null && _fromRect.Height > 0)
            {
                // pictures keep their shape
                double k = Math.Max(w / _fromRect.Width, h / _fromRect.Height);
                w = _fromRect.Width * k; h = _fromRect.Height * k;
            }
            if (_handle.Dx != 0) { b.W = Math.Round(w, 1); if (_handle.Dx < 0) b.X = Math.Round(_fromRect.Right - w, 1); }
            if (_handle.Dy == 0) return;
            if (b.Shape == BlockShape.Card && !b.IsImage) _views[b].MinTall = h; else b.H = Math.Round(h, 1);
            if (_handle.Dy < 0) b.Y = Math.Round(_fromRect.Bottom - Math.Max(h, b.Shape == BlockShape.Card && !b.IsImage ? 40 : h), 1);
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (_mode == Mode.None || e.ChangedButton != _button) return;
            e.Handled = true;
            Finish(true);
        }

        private void Finish(bool done)
        {
            var mode = _mode; _mode = Mode.None;
            if (_stage.IsMouseCaptured) _stage.ReleaseMouseCapture();
            _stage.Cursor = null;
            _guides.Clear();
            bool still = (_last - _start).Length < 4;
            if (done)
                switch (mode)
                {
                    case Mode.Press:
                        if (_tick >= 0 && _views.TryGetValue(_pressed, out var v)) { Mark(); v.Tick(_tick); }
                        else if (_pressedWasPicked)
                        {
                            if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0) _picked.Remove(_pressed);
                            else { _picked.Clear(); _picked.Add(_pressed); }
                        }
                        break;
                    case Mode.Pan when still && _button == MouseButton.Right: RightClick(); break;
                    case Mode.Marquee:
                        var area = new Rect(ToWorld(_start), ToWorld(_last));
                        foreach (var b in _item.Blocks)
                            if (b.Shape == BlockShape.Section ? area.Contains(BlockView.RectOf(b)) : area.IntersectsWith(BlockView.RectOf(b))) _picked.Add(b);
                        break;
                    case Mode.Link:
                        if (_linkOver != null) { Mark(); AddLink(_linkFrom, _linkOver); }
                        else if (!still) AddMenu(ToWorld(_last), _linkFrom);
                        break;
                }
            _linkOver = null;
            Refresh();
        }

        private void Pick(BoardBlock b) { _picked.Clear(); _pickedLink = null; if (b != null) _picked.Add(b); Refresh(); }

        // ================ typing in a block ================

        private BlockView _editing;
        private string _beforeEdit;

        private void Open(BlockView v, Point at)
        {
            bool name = v.OnName(at);
            if (v.Block.IsImage && !name)
            {
                if (NotesStore.LoadBitmap(v.Block.Image) != null) ImageViewer.Show(Window.GetWindow(this), v.Block.Image);
                else ChoosePicture(v.Block);
                return;
            }
            Edit(v.Block, name);
        }

        private void Edit(BoardBlock b, bool name = false)
        {
            EndEdit();
            if (!_views.TryGetValue(b, out var v)) return;
            _beforeEdit = Snapshot();
            v.BeginEdit(name);
            _editing = v.Editor != null ? v : null;
            Refresh();
        }

        private void EndEdit()
        {
            if (_editing == null) return;
            var v = _editing; _editing = null;
            v.EndEdit();
            if (_beforeEdit != null && _item != null && Snapshot() != _beforeEdit) { _undo.Push(_beforeEdit); _redo.Clear(); }
            _beforeEdit = null;
            Refresh();
        }

        private static void Wrap(TextBox t, string mark)
        {
            int s = t.SelectionStart; var text = t.SelectedText;
            t.SelectedText = mark + text + mark;
            t.Select(s + mark.Length, text.Length);
        }

        // ================ adding ================

        private Point Middle() => new(_x + _stage.ActualWidth / 2 / _z, _y + _stage.ActualHeight / 2 / _z);

        private BoardBlock Place(BoardBlock b, Point? at, BoardBlock from)
        {
            Mark();
            var r = BlockView.RectOf(b);
            var p = at ?? Middle();
            // dropped from a line: its end meets the block's left (or right) side
            double x = from == null ? p.X - r.Width / 2 : _linkSide > 0 ? p.X : p.X - r.Width;
            double y = p.Y - r.Height / 2;
            while (_item.Blocks.Any(o => Math.Abs(o.X - x) < 8 && Math.Abs(o.Y - y) < 8)) { x += 28; y += 28; }
            b.X = Math.Round(x); b.Y = Math.Round(y);
            _item.Blocks.Add(b);
            if (from != null) AddLink(from, b);
            Pick(b);
            Focus();
            return b;
        }

        private string NextName(string word) => $"{word} {_item.Blocks.Count(b => b.Title.StartsWith(word)) + 1}";

        private void AddText(Point? at = null, BoardBlock from = null, string text = "")
        {
            var b = Place(new BoardBlock { Title = NextName("Block"), Text = text, W = 240, H = 110 }, at, from);
            if (text.Length == 0) Edit(b);
        }
        private void AddHeading(Point? at = null, BoardBlock from = null) => Edit(Place(new BoardBlock { Shape = BlockShape.Heading, Title = "Heading", TextSize = 28, W = 320, H = 42 }, at, from));
        private void AddSection(Point? at = null)
        {
            // around the selected blocks, if there are any
            var r = Bounds(_picked.Where(b => b.Shape != BlockShape.Section));
            var s = new BoardBlock { Shape = BlockShape.Section, Title = NextName("Section"), W = 460, H = 320 };
            if (at == null && !r.IsEmpty)
            {
                s.W = r.Width + 48; s.H = r.Height + 72;
                at = new Point(r.X + r.Width / 2, r.Y + r.Height / 2 - 12);
            }
            Edit(Place(s, at, null), true);
        }

        private void AddPicture(Point? at = null, BoardBlock from = null)
        {
            var name = NotesViewModel.PickImageFile();
            if (name != null) AddPictureNamed(name, at, from);
        }

        private void AddPictureNamed(string image, Point? at = null, BoardBlock from = null)
        {
            var b = new BoardBlock { Title = "Picture", IsImage = true, Image = image, W = 320 };
            FitToPicture(b);
            Place(b, at, from);
        }

        private static void FitToPicture(BoardBlock b)
        {
            var bmp = NotesStore.LoadBitmap(b.Image);
            if (bmp == null || bmp.PixelWidth == 0) return;
            b.H = Math.Round(b.W * bmp.PixelHeight / bmp.PixelWidth, 1);
            if (b.H > 520) { b.W = Math.Round(b.W * 520 / b.H, 1); b.H = 520; }
        }

        private void ChoosePicture(BoardBlock b)
        {
            var n = NotesViewModel.PickImageFile();
            if (n != null) { Mark(); b.Image = n; FitToPicture(b); }
        }

        private ContextMenu MenuOf(params (string Text, string Icon, Action Act)[] items)
        {
            var m = new ContextMenu { PlacementTarget = this };
            foreach (var (text, icon, act) in items)
            {
                if (text == null) { m.Items.Add(new Separator()); continue; }
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var g = Glyph(icon, 14, icon == "I.Trash" ? "Red" : "Muted"); g.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(g);
                row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                var mi = new MenuItem { Header = row };
                mi.Click += (s, e) => Dispatcher.BeginInvoke(act, DispatcherPriority.Input); // after the menu has given the keyboard back
                m.Items.Add(mi);
            }
            m.IsOpen = true;
            return m;
        }

        private void AddMenu(Point at, BoardBlock from)
        {
            var items = new List<(string, string, Action)>
            {
                ("Text", "I.Note", () => AddText(at, from)), ("Picture", "I.Image", () => AddPicture(at, from)), ("Heading", "I.Text", () => AddHeading(at, from)),
            };
            if (from == null) { items.Add(("Section", "I.Section", () => AddSection(at))); items.Add((null, null, null)); items.Add(("Paste", "I.Copy", () => Paste(at))); items.Add(("Show everything", "I.Fit", () => Fit(true))); }
            MenuOf(items.ToArray());
        }

        private void RightClick()
        {
            if (_pressed == null) { AddMenu(ToWorld(_start), null); return; }
            if (!_picked.Contains(_pressed)) Pick(_pressed);
            var b = _pressed;
            var items = new List<(string, string, Action)>();
            if (b.Shape == BlockShape.Card) items.Add(("Rename", "I.Text", () => Edit(b, true)));
            if (!b.IsImage) items.Add((b.Shape == BlockShape.Section ? "Rename" : "Edit text", "I.Note", () => Edit(b)));
            else items.Add(("Change picture", "I.Image", () => ChoosePicture(b)));
            items.Add((null, null, null));
            items.Add(("Copy", "I.Copy", CopyPicked)); items.Add(("Duplicate", "I.Copy", Duplicate));
            items.Add(("Bring to front", "I.Front", () => Reorder(true))); items.Add(("Send to back", "I.Back", () => Reorder(false)));
            if (_picked.Any(x => x.Shape != BlockShape.Section)) items.Add(("Put in a section", "I.Section", () => AddSection()));
            items.Add((null, null, null));
            items.Add(("Delete", "I.Trash", DeletePicked));
            MenuOf(items.ToArray());
        }

        // ================ changing the picked blocks ================

        private static readonly double[] TextSizes = { 10, 11, 12, 13, 14, 16, 18, 20, 24, 28, 36, 48, 64, 96 };
        private void StepText(List<BoardBlock> blocks, int dir)
        {
            Mark();
            foreach (var b in blocks)
            {
                double next = dir > 0 ? TextSizes.FirstOrDefault(z => z > b.TextSize + 0.1) : TextSizes.LastOrDefault(z => z < b.TextSize - 0.1);
                if (next > 0) b.TextSize = next;
            }
        }

        private void DeletePicked()
        {
            if (_pickedLink != null) { Mark(); var l = _pickedLink; _pickedLink = null; _item.Links.Remove(l); return; }
            if (_picked.Count == 0) return;
            Mark();
            Quietly(() =>
            {
                foreach (var b in _picked.ToList())
                {
                    foreach (var l in _item.Links.Where(l => l.From == b.Id || l.To == b.Id).ToList()) _item.Links.Remove(l);
                    _item.Blocks.Remove(b);
                }
            });
            _picked.Clear();
        }

        private void Quietly(Action act) { _quiet = true; try { act(); } finally { _quiet = false; } Rebuild(); }

        private void Reorder(bool front)
        {
            Mark();
            Quietly(() =>
            {
                var set = _item.Blocks.Where(_picked.Contains).ToList();
                if (!front) set.Reverse();
                foreach (var b in set) _item.Blocks.Move(_item.Blocks.IndexOf(b), front ? _item.Blocks.Count - 1 : 0);
            });
        }

        private void TidyUp()
        {
            Mark();
            var set = _picked.Where(b => b.Shape != BlockShape.Section).ToList();
            if (set.Count < 2) return;
            var area = Bounds(set);
            // reading order: rows by height on the board, then left to right
            double rowH = set.Average(b => BlockView.RectOf(b).Height) * 0.7;
            set = set.OrderBy(b => Math.Round((b.Y - area.Y) / rowH)).ThenBy(b => b.X).ToList();
            int cols = (int)Math.Ceiling(Math.Sqrt(set.Count));
            const double gap = 36;
            double[] widths = Enumerable.Range(0, cols).Select(c => set.Where((_, i) => i % cols == c).Select(b => b.W).DefaultIfEmpty(0).Max()).ToArray();
            double y = area.Y;
            for (int r = 0; r * cols < set.Count; r++)
            {
                double x = area.X, tall = 0;
                for (int c = 0; c < cols && r * cols + c < set.Count; c++)
                {
                    var b = set[r * cols + c];
                    b.X = Math.Round(x); b.Y = Math.Round(y);
                    x += widths[c] + gap; tall = Math.Max(tall, BlockView.RectOf(b).Height);
                }
                y += tall + gap;
            }
        }

        // ================ copy, paste, undo ================

        private class Content { public List<BoardBlock> Blocks { get; set; } = new(); public List<BoardLink> Links { get; set; } = new(); }
        private const string BlocksFormat = "TempoBoardBlocks";
        // Undo belongs to the board, so it is still there after opening it full size or visiting another file.
        private class History { public readonly LimitedStack Undo = new(), Redo = new(); }
        private static readonly ConditionalWeakTable<NoteItem, History> Histories = new();
        private LimitedStack _undo = new(), _redo = new();

        private string Snapshot() => JsonSerializer.Serialize(new Content { Blocks = _item.Blocks.ToList(), Links = _item.Links.ToList() });
        private void Mark() { _undo.Push(Snapshot()); _redo.Clear(); }
        private void Undo() => Travel(_undo, _redo);
        private void Redo() => Travel(_redo, _undo);

        private void Travel(LimitedStack from, LimitedStack to)
        {
            if (_item == null) return;
            EndEdit();
            if (from.Count == 0) return;
            to.Push(Snapshot());
            var c = JsonSerializer.Deserialize<Content>(from.Pop());
            var picked = _picked.Select(b => b.Id).ToHashSet();
            Quietly(() => { _item.Blocks.Clear(); _item.Links.Clear(); foreach (var b in c.Blocks) _item.Blocks.Add(b); foreach (var l in c.Links) _item.Links.Add(l); });
            _picked.Clear();
            foreach (var b in _item.Blocks) if (picked.Contains(b.Id)) _picked.Add(b);
            Refresh();
        }

        private class LimitedStack
        {
            private readonly LinkedList<string> _list = new();
            public int Count => _list.Count;
            public void Push(string s) { _list.AddLast(s); if (_list.Count > 100) _list.RemoveFirst(); }
            public string Pop() { var s = _list.Last.Value; _list.RemoveLast(); return s; }
            public void Clear() => _list.Clear();
        }

        private string PickedAsJson()
        {
            var ids = _picked.Select(b => b.Id).ToHashSet();
            return JsonSerializer.Serialize(new Content { Blocks = _item.Blocks.Where(_picked.Contains).ToList(), Links = _item.Links.Where(l => ids.Contains(l.From) && ids.Contains(l.To)).ToList() });
        }

        private void CopyPicked()
        {
            if (_picked.Count == 0) return;
            var d = new DataObject();
            d.SetData(BlocksFormat, PickedAsJson());
            d.SetText(string.Join("\n\n", _item.Blocks.Where(_picked.Contains).Select(b => string.IsNullOrWhiteSpace(b.Text) ? b.Title : b.Text)));
            try { Clipboard.SetDataObject(d, true); } catch (System.Runtime.InteropServices.COMException) { } // another app is holding the clipboard
        }

        private void Insert(string json, Vector by, Point? center)
        {
            Content c;
            try { c = JsonSerializer.Deserialize<Content>(json); } catch (JsonException) { return; }
            if (c == null || c.Blocks.Count == 0) return;
            Mark();
            if (center is Point p) { var r = Bounds(c.Blocks); by = new Vector(p.X - r.X - r.Width / 2, p.Y - r.Y - r.Height / 2); }
            var ids = c.Blocks.ToDictionary(b => b.Id, _ => Guid.NewGuid());
            Quietly(() =>
            {
                foreach (var b in c.Blocks) { b.Id = ids[b.Id]; b.X = Math.Round(b.X + by.X); b.Y = Math.Round(b.Y + by.Y); _item.Blocks.Add(b); }
                foreach (var l in c.Links) if (ids.ContainsKey(l.From) && ids.ContainsKey(l.To)) _item.Links.Add(new BoardLink { From = ids[l.From], To = ids[l.To] });
            });
            _picked.Clear(); _pickedLink = null;
            foreach (var b in c.Blocks) _picked.Add(b);
            Refresh();
        }

        private void Duplicate() { if (_picked.Count > 0) Insert(PickedAsJson(), new Vector(28, 28), null); }

        private void Paste(Point? at = null)
        {
            try
            {
                if (Clipboard.GetDataObject()?.GetData(BlocksFormat) is string json) { Insert(json, default, at ?? Middle()); return; }
                if (NotesViewModel.TryClipboardImage() is { } img)
                {
                    var name = NotesStore.SaveImage(img);
                    // into the empty picture block that is picked, or a new one
                    if (_picked.Count == 1 && _picked.First() is { IsImage: true, Image: null } b) { Mark(); b.Image = name; FitToPicture(b); }
                    else AddPictureNamed(name, at);
                }
                else if (Clipboard.ContainsText()) AddText(at, null, Clipboard.GetText().Trim());
            }
            catch (System.Runtime.InteropServices.COMException) { }
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (_item == null || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            e.Handled = true;
            var p = ToWorld(e.GetPosition(_stage));
            foreach (var f in files.Where(NotesViewModel.IsImageFile)) { try { AddPictureNamed(NotesStore.ImportImage(f), p); p.Offset(36, 36); } catch (IOException) { } }
        }

        // ================ keyboard ================

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (_item == null) return;
            var mods = Keyboard.Modifiers; bool ctrl = mods == ModifierKeys.Control;
            if (_editing != null)
            {
                bool name = !_editing.Editor.AcceptsReturn;
                if (e.Key == Key.Escape || e.Key == Key.Enter && (name || ctrl)) { EndEdit(); Focus(); e.Handled = true; }
                else if (e.Key == Key.B && ctrl && !name) { Wrap(_editing.Editor, "**"); e.Handled = true; }
                else if (e.Key == Key.I && ctrl && !name) { Wrap(_editing.Editor, "*"); e.Handled = true; }
                return;
            }
            if (Keyboard.FocusedElement is TextBoxBase) return;
            double far = mods == ModifierKeys.Shift ? 24 : 4;
            Action act = (e.Key, mods) switch
            {
                (Key.Z, ModifierKeys.Control) => Undo,
                (Key.Y, ModifierKeys.Control) or (Key.Z, ModifierKeys.Control | ModifierKeys.Shift) => Redo,
                (Key.C, ModifierKeys.Control) => CopyPicked,
                (Key.X, ModifierKeys.Control) => () => { CopyPicked(); DeletePicked(); },
                (Key.V, ModifierKeys.Control) => () => Paste(_stage.IsMouseOver ? ToWorld(Mouse.GetPosition(_stage)) : null),
                (Key.D, ModifierKeys.Control) => Duplicate,
                (Key.A, ModifierKeys.Control) => () => { foreach (var b in _item.Blocks) _picked.Add(b); Refresh(); },
                (Key.OemPlus or Key.Add, ModifierKeys.Control) => () => ZoomBy(1.25),
                (Key.OemMinus or Key.Subtract, ModifierKeys.Control) => () => ZoomBy(1 / 1.25),
                (Key.D0 or Key.NumPad0, ModifierKeys.Control) => () => ZoomBy(1 / _tz),
                (Key.Delete or Key.Back, ModifierKeys.None) => DeletePicked,
                (Key.Enter, ModifierKeys.None) when _picked.Count == 1 => () => Edit(_picked.First(), _picked.First().IsImage),
                (Key.Left, _) => () => Nudge(-far, 0), (Key.Right, _) => () => Nudge(far, 0), (Key.Up, _) => () => Nudge(0, -far), (Key.Down, _) => () => Nudge(0, far),
                (Key.T, ModifierKeys.None) => () => AddText(), (Key.P, ModifierKeys.None) => () => AddPicture(), (Key.H, ModifierKeys.None) => () => AddHeading(), (Key.S, ModifierKeys.None) => () => AddSection(),
                (Key.F, ModifierKeys.None) => () => Fit(true), (Key.M, ModifierKeys.None) => ToggleMap,
                (Key.OemCloseBrackets, ModifierKeys.None) when _picked.Count > 0 => () => Reorder(true),
                (Key.OemOpenBrackets, ModifierKeys.None) when _picked.Count > 0 => () => Reorder(false),
                (Key.Escape, _) when _picked.Count > 0 || _pickedLink != null => () => Pick(null),
                (Key.Escape, _) when IsFull => () => ExpandClicked?.Invoke(_item),
                (Key.Space, _) => () => _stage.Cursor = Cursors.Hand,
                _ => null
            };
            if (act == null) return;
            act();
            e.Handled = true;
        }

        private void Nudge(double dx, double dy)
        {
            if (_picked.Count == 0) { SetView(_tz, _tx + dx * 15 / _tz, _ty + dy * 15 / _tz, true); return; }
            Mark();
            foreach (var b in _picked) { b.X += dx; b.Y += dy; }
        }

        // ================ small pieces ================

        /// <summary>The dots behind the board. They move and zoom with it.</summary>
        private class DotGrid : FrameworkElement
        {
            private static readonly DependencyProperty DotProperty = DependencyProperty.Register("Dot", typeof(Brush), typeof(DotGrid), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
            private double _z = 1, _x, _y;
            public DotGrid() { IsHitTestVisible = false; SetResourceReference(DotProperty, "LineHi"); }
            public void Set(double z, double x, double y) { (_z, _x, _y) = (z, x, y); InvalidateVisual(); }
            protected override void OnRender(DrawingContext dc)
            {
                if (GetValue(DotProperty) is not SolidColorBrush dot) return;
                double step = 24 * _z;
                while (step < 16) step *= 2; // far out: fewer dots, never a grey mush
                double r = Math.Clamp(1.1 * Math.Sqrt(_z), 0.8, 1.8);
                var tile = new DrawingBrush(new GeometryDrawing(new SolidColorBrush(dot.Color) { Opacity = 0.75 }, null, new EllipseGeometry(new Point(r, r), r, r)))
                {
                    TileMode = TileMode.Tile, Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewportUnits = BrushMappingMode.Absolute, ViewboxUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(-_x * _z % step - r, -_y * _z % step - r, step, step), Viewbox = new Rect(0, 0, step, step)
                };
                tile.Freeze();
                dc.DrawRectangle(tile, null, new Rect(RenderSize));
            }
        }

        /// <summary>The whole board, tiny. Click or drag in it to jump there.</summary>
        private class MiniMap : FrameworkElement
        {
            private readonly BoardView _board;
            private Rect _area; private double _k = 1;
            public MiniMap(BoardView board)
            {
                _board = board; Cursor = Cursors.Hand; ClipToBounds = true;
                MouseLeftButtonDown += (s, e) => { CaptureMouse(); Jump(e.GetPosition(this)); e.Handled = true; };
                MouseMove += (s, e) => { if (IsMouseCaptured) Jump(e.GetPosition(this)); };
                MouseLeftButtonUp += (s, e) => ReleaseMouseCapture();
            }
            private void Jump(Point p)
            {
                var v = _board.VisibleWorld;
                _board.SetView(_board._z, _area.X + p.X / _k - v.Width / 2, _area.Y + p.Y / _k - v.Height / 2);
            }
            protected override void OnRender(DrawingContext dc)
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
                if (_board._item == null || _board._item.Blocks.Count == 0) return;
                var seen = _board.VisibleWorld;
                if (!IsMouseCaptured) // hold still while dragging in it
                {
                    var all = Bounds(_board._item.Blocks);
                    var r = Rect.Union(all, Rect.Intersect(seen, Rect.Inflate(all, all.Width / 2 + 200, all.Height / 2 + 200)));
                    r.Inflate(r.Width * 0.04 + 10, r.Height * 0.04 + 10);
                    _k = Math.Min(ActualWidth / r.Width, ActualHeight / r.Height);
                    _area = new Rect(r.X - (ActualWidth / _k - r.Width) / 2, r.Y - (ActualHeight / _k - r.Height) / 2, ActualWidth / _k, ActualHeight / _k);
                }
                Rect Small(Rect r) => new((r.X - _area.X) * _k, (r.Y - _area.Y) * _k, r.Width * _k, r.Height * _k);
                foreach (var b in _board._item.Blocks.OrderBy(b => b.Shape != BlockShape.Section))
                {
                    Brush fill = BlockView.ColorOf(b) is Color c ? RichText.Solid(c) : (Brush)TryFindResource(b.IsImage ? "KPic" : b.Shape == BlockShape.Section ? "LineHi" : "Dim");
                    dc.PushOpacity(b.Shape == BlockShape.Section ? 0.35 : 0.85);
                    dc.DrawRoundedRectangle(fill, null, Small(BlockView.BodyOf(b)), 1.5, 1.5);
                    dc.Pop();
                }
                dc.DrawRoundedRectangle(null, new Pen((Brush)TryFindResource("Acc"), 1.5), Small(seen), 3, 3);
            }
        }

        /// <summary>A still, scaled-down picture of a board, for folder pages and the overlay.</summary>
        public static FrameworkElement Thumbnail(NoteItem item)
        {
            var area = Bounds(item.Blocks); area.Inflate(16, 12);
            var canvas = new Canvas { Width = area.Width, Height = area.Height };
            var world = new Canvas { RenderTransform = new TranslateTransform(-area.X, -area.Y) };
            canvas.Children.Add(world);
            foreach (var b in item.Blocks.Where(b => b.Shape == BlockShape.Section)) world.Children.Add(new BlockView(b, false));
            foreach (var l in item.Links)
            {
                BoardBlock a = item.Blocks.FirstOrDefault(b => b.Id == l.From), z = item.Blocks.FirstOrDefault(b => b.Id == l.To);
                if (a == null || z == null) continue;
                var line = new Path { Data = Route(a, z).Line, StrokeThickness = 2 }.Themed(Shape.StrokeProperty, "Dim");
                if (BlockView.ColorOf(a) is Color c) line.Stroke = RichText.Solid(c);
                world.Children.Add(line);
            }
            foreach (var b in item.Blocks.Where(b => b.Shape != BlockShape.Section)) world.Children.Add(new BlockView(b, false));
            var frame = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 12), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false }
                .Themed(BackgroundProperty, "Bg").Themed(BorderBrushProperty, "Line");
            frame.Child = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = 300 };
            return frame;
        }
    }

    /// <summary>Full-size picture viewer. Click, Esc or right-click closes it.</summary>
    public static class ImageViewer
    {
        public static void Show(Window owner, string imageName)
        {
            var bmp = NotesStore.LoadBitmap(imageName);
            if (bmp == null) return;
            var w = new Window
            {
                Owner = owner, WindowStyle = WindowStyle.None, AllowsTransparency = true, ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0, 0, 0)), WindowState = WindowState.Maximized,
                Content = new Image { Source = bmp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(40) }
            };
            w.MouseDown += (s, e) => w.Close();
            w.KeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            w.ShowDialog();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using Tempo.Core;

namespace Tempo.Views
{
    /// <summary>The kinds of line a note can have. Each one is recognised by its look, so undo and splitting lines keep working.</summary>
    public enum LineKind { Text, H1, H2, H3, Quote, Code, Rule }

    /// <summary>
    /// The look of formatted notes, and how they are saved. A note is stored as a small XML text that only knows
    /// words, formatting and picture names, so a shared note can't contain anything that runs. Notes from
    /// Tempo 1.2 and older are RTF; they still open and switch to the new format when edited.
    /// </summary>
    public static class RichText
    {
        public const double BaseSize = 13;
        public const double H1Size = 22, H2Size = 18, H3Size = 15.5;
        public static readonly double[] Sizes = { 10, 11, 12, 13, 14, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64 };

        public static readonly (string Name, Color Color)[] Palette =
        {
            ("Red", Color.FromRgb(0xFF, 0x5C, 0x74)), ("Orange", Color.FromRgb(0xF0, 0x96, 0x2E)), ("Yellow", Color.FromRgb(0xE8, 0xB9, 0x31)),
            ("Green", Color.FromRgb(0x22, 0xB5, 0x73)), ("Teal", Color.FromRgb(0x22, 0xB8, 0xC4)), ("Blue", Color.FromRgb(0x4B, 0x93, 0xF5)), ("Grey", Color.FromRgb(0x8B, 0x93, 0xA3)),
        };
        /// <summary>Highlighter colours: see-through, so they work on the dark and the light theme.</summary>
        public static readonly (string Name, Color Color)[] Highlights = Palette.Where(p => p.Name != "Grey").Select(p => (p.Name, Color.FromArgb(0x59, p.Color.R, p.Color.G, p.Color.B))).ToArray();

        /// <summary>Fonts that ship with Windows. Ones missing on this PC aren't offered.</summary>
        public static readonly string[] Fonts = { "Arial", "Bahnschrift", "Calibri", "Cambria", "Comic Sans MS", "Consolas", "Courier New", "Georgia", "Impact", "Ink Free", "Segoe Print", "Segoe Script", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana" };

        internal static bool IsMono(object v) => v is FontFamily f && f.Source.StartsWith("Cascadia Mono");

        // ---------------- document look ----------------

        public static FlowDocument NewDocument()
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), FontSize = BaseSize, TextAlignment = TextAlignment.Left };
            doc.SetResourceReference(FlowDocument.FontFamilyProperty, "Ui");
            var para = new Style(typeof(Paragraph));
            para.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0, 0, 0, 4)));
            doc.Resources.Add(typeof(Paragraph), para);
            var list = new Style(typeof(List));
            list.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0, 0, 0, 4)));
            list.Setters.Add(new Setter(Block.PaddingProperty, new Thickness(22, 0, 0, 0)));
            doc.Resources.Add(typeof(List), list);
            var link = new Style(typeof(Hyperlink));
            link.Setters.Add(new Setter(TextElement.ForegroundProperty, new DynamicResourceExtension("AccHi")));
            link.Setters.Add(new Setter(Inline.TextDecorationsProperty, TextDecorations.Underline));
            doc.Resources.Add(typeof(Hyperlink), link);
            return doc;
        }

        public static LineKind KindOf(Paragraph p)
        {
            if (p == null) return LineKind.Text;
            var b = p.BorderThickness;
            if (b.Left >= 3) return LineKind.Quote;
            if (b.Left > 0) return LineKind.Code;
            if (b.Bottom > 0) return LineKind.Rule;
            if (p.ReadLocalValue(TextElement.FontSizeProperty) is double d)
            {
                if (Math.Abs(d - H1Size) < 0.6) return LineKind.H1;
                if (Math.Abs(d - H2Size) < 0.6) return LineKind.H2;
                if (Math.Abs(d - H3Size) < 0.6) return LineKind.H3;
            }
            return LineKind.Text;
        }

        public static void SetKind(Paragraph p, LineKind kind)
        {
            foreach (var dp in new[] { TextElement.FontSizeProperty, TextElement.FontWeightProperty, TextElement.FontFamilyProperty, TextElement.BackgroundProperty,
                                       Block.BorderThicknessProperty, Block.BorderBrushProperty, Block.PaddingProperty, Block.MarginProperty })
                p.ClearValue(dp);
            switch (kind)
            {
                case LineKind.H1: case LineKind.H2: case LineKind.H3:
                    p.FontSize = kind == LineKind.H1 ? H1Size : kind == LineKind.H2 ? H2Size : H3Size;
                    p.FontWeight = FontWeights.Bold;
                    p.Margin = new Thickness(0, 6, 0, 5);
                    break;
                case LineKind.Quote:
                    p.BorderThickness = new Thickness(3, 0, 0, 0);
                    p.SetResourceReference(Block.BorderBrushProperty, "Acc");
                    p.Padding = new Thickness(12, 2, 0, 2);
                    break;
                case LineKind.Code:
                    p.FontFamily = Markdown.Mono;
                    p.FontSize = 12;
                    p.SetResourceReference(TextElement.BackgroundProperty, "Surf2");
                    p.SetResourceReference(Block.BorderBrushProperty, "Line");
                    p.BorderThickness = new Thickness(1);
                    p.Padding = new Thickness(12, 8, 12, 8);
                    p.Margin = new Thickness(0, 4, 0, 8);
                    break;
                case LineKind.Rule:
                    p.FontSize = 4;
                    p.BorderThickness = new Thickness(0, 0, 0, 1);
                    p.SetResourceReference(Block.BorderBrushProperty, "LineHi");
                    p.Margin = new Thickness(0, 4, 0, 12);
                    break;
            }
        }

        public static Table NewTable(int rows, int cols)
        {
            var t = new Table(); var g = new TableRowGroup(); t.RowGroups.Add(g);
            for (int r = 0; r < rows; r++)
            {
                var row = new TableRow(); g.Rows.Add(row);
                for (int c = 0; c < cols; c++) row.Cells.Add(new TableCell(new Paragraph()));
            }
            StyleTable(t);
            return t;
        }

        /// <summary>Grid lines, padding and a shaded first row, in the theme's colours.</summary>
        public static void StyleTable(Table t)
        {
            t.CellSpacing = 0;
            t.Margin = new Thickness(0, 4, 0, 10);
            t.BorderThickness = new Thickness(1, 1, 0, 0);
            t.SetResourceReference(Block.BorderBrushProperty, "LineHi");
            bool first = true;
            foreach (var row in t.RowGroups.SelectMany(g => g.Rows))
            {
                foreach (var c in row.Cells)
                {
                    c.BorderThickness = new Thickness(0, 0, 1, 1);
                    c.Padding = new Thickness(8, 5, 8, 2);
                    c.SetResourceReference(TableCell.BorderBrushProperty, "LineHi");
                    if (first) c.SetResourceReference(TextElement.BackgroundProperty, "Surf2"); else c.ClearValue(TextElement.BackgroundProperty);
                }
                first = false;
            }
        }

        public static InlineUIContainer NewImage(string name, double width = 0)
        {
            var bmp = NotesStore.LoadBitmap(name);
            if (bmp == null) return null;
            var img = new Image { Source = bmp, Tag = name, Stretch = Stretch.Uniform, Width = width > 0 ? width : Math.Min(420, bmp.PixelWidth) };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return new InlineUIContainer(img) { BaselineAlignment = BaselineAlignment.Bottom };
        }

        /// <summary>A web address safe to open, or null. Only http and https links are kept.</summary>
        public static Uri SafeLink(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0 || s.Any(char.IsWhiteSpace)) return null;
            if (!s.Contains("://")) s = "https://" + s;
            return Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") && u.Host.Contains('.') ? u : null;
        }

        // ---------------- load ----------------

        public static void Load(FlowDocument doc, NoteItem item)
        {
            doc.Blocks.Clear();
            var rich = item.Rich;
            bool loaded = false;
            if (!string.IsNullOrEmpty(rich))
            {
                try
                {
                    if (rich.StartsWith("<note")) ReadBlocks(doc.Blocks.Add, XElement.Parse(rich, LoadOptions.PreserveWhitespace));
                    else LoadOld(doc, rich);
                    loaded = true;
                }
                catch { doc.Blocks.Clear(); }
            }
            if (!loaded)
                foreach (var line in (item.Text ?? "").Replace("\r\n", "\n").Split('\n'))
                    doc.Blocks.Add(new Paragraph(new Run(line)));
            if (doc.Blocks.Count == 0) doc.Blocks.Add(new Paragraph());
        }

        // Every element is put in the document first and formatted after. The other way round, WPF leaves
        // elements with their own size or font without the document's text colour, and they turn black.
        internal static void ReadBlocks(Action<Block> add, XElement parent)
        {
            foreach (var x in parent.Elements())
            {
                switch (x.Name.LocalName)
                {
                    case "p":
                        var p = new Paragraph();
                        add(p);
                        SetKind(p, Enum.TryParse<LineKind>((string)x.Attribute("k"), out var kind) ? kind : LineKind.Text);
                        switch ((string)x.Attribute("a")) { case "c": p.TextAlignment = TextAlignment.Center; break; case "r": p.TextAlignment = TextAlignment.Right; break; case "j": p.TextAlignment = TextAlignment.Justify; break; }
                        double indent = Num(x, "in");
                        if (indent > 0) { var m = p.Margin; if (double.IsNaN(m.Top)) m = new Thickness(0, 0, 0, 4); p.Margin = new Thickness(Math.Min(indent, 400), m.Top, m.Right, m.Bottom); }
                        ReadInlines(p.Inlines.Add, x);
                        break;
                    case "list":
                        if (!x.Elements("li").Any()) break;
                        var l = new List();
                        add(l);
                        l.MarkerStyle = Enum.TryParse<TextMarkerStyle>((string)x.Attribute("m"), out var ms) ? ms : TextMarkerStyle.Disc;
                        if (Num(x, "start") is > 1 and < 100000 and var st) l.StartIndex = (int)st;
                        foreach (var li in x.Elements("li")) { var it = new ListItem(); l.ListItems.Add(it); ReadBlocks(it.Blocks.Add, li); if (it.Blocks.Count == 0) it.Blocks.Add(new Paragraph()); }
                        break;
                    case "table":
                        if (!x.Elements("tr").Elements("td").Any()) break;
                        var t = new Table(); add(t);
                        var g = new TableRowGroup(); t.RowGroups.Add(g);
                        foreach (var tr in x.Elements("tr").Where(q => q.Elements("td").Any()))
                        {
                            var row = new TableRow(); g.Rows.Add(row);
                            foreach (var td in tr.Elements("td")) { var c = new TableCell(); row.Cells.Add(c); ReadBlocks(c.Blocks.Add, td); if (c.Blocks.Count == 0) c.Blocks.Add(new Paragraph()); }
                        }
                        StyleTable(t);
                        break;
                }
            }
        }

        private static double Num(XElement x, string name) => double.TryParse((string)x.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : 0;

        internal static void ReadInlines(Action<Inline> add, XElement parent)
        {
            foreach (var x in parent.Elements())
            {
                switch (x.Name.LocalName)
                {
                    case "br": add(new LineBreak()); break;
                    case "img":
                        var pic = NewImage((string)x.Attribute("src"), Math.Clamp(Num(x, "w"), 0, 4000));
                        if (pic != null) add(pic);
                        break;
                    case "a":
                        var uri = SafeLink((string)x.Attribute("href"));
                        if (uri == null) { ReadInlines(add, x); break; }
                        var h = new Hyperlink { NavigateUri = uri, ToolTip = uri + "\nCtrl+click to open" };
                        add(h);
                        ReadInlines(h.Inlines.Add, x);
                        break;
                    case "r":
                        var r = new Run(x.Value);
                        add(r);
                        if ((string)x.Attribute("b") is string b) r.FontWeight = b == "1" ? FontWeights.Bold : FontWeights.Normal;
                        if ((string)x.Attribute("i") == "1") r.FontStyle = FontStyles.Italic;
                        bool u = (string)x.Attribute("u") == "1", s = (string)x.Attribute("s") == "1";
                        if (u && s) r.TextDecorations = new TextDecorationCollection(TextDecorations.Underline.Concat(TextDecorations.Strikethrough));
                        else if (u) r.TextDecorations = TextDecorations.Underline;
                        else if (s) r.TextDecorations = TextDecorations.Strikethrough;
                        if (Num(x, "sz") is >= 6 and <= 200 and var sz) r.FontSize = sz;
                        if (SafeFont((string)x.Attribute("f")) is FontFamily ff) r.FontFamily = ff;
                        if (ParseColor((string)x.Attribute("c")) is Color c) r.Foreground = Solid(c);
                        if (ParseColor((string)x.Attribute("h")) is Color hl) r.Background = Solid(hl);
                        switch ((string)x.Attribute("v")) { case "sup": r.BaselineAlignment = BaselineAlignment.Superscript; break; case "sub": r.BaselineAlignment = BaselineAlignment.Subscript; break; }
                        break;
                }
            }
        }

        internal static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static Color? ParseColor(string s) => s != null && Regex.IsMatch(s, "^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$") ? (Color)ColorConverter.ConvertFromString(s) : null;
        // names only: a font "name" could otherwise point at a file or a server
        private static FontFamily SafeFont(string s) => s == "mono" ? Markdown.Mono : s == "box" ? Markdown.BoxFont : s != null && Regex.IsMatch(s, @"^[\w \-]{1,60}$") ? new FontFamily(s) : null;

        // ---------------- save ----------------

        public static string Save(FlowDocument doc)
        {
            var root = new XElement("note", new XAttribute("v", 1));
            WriteBlocks(root, doc.Blocks);
            return root.ToString(SaveOptions.DisableFormatting);
        }

        private static void WriteBlocks(XElement target, IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case Paragraph p:
                        var x = new XElement("p");
                        var k = KindOf(p);
                        if (k != LineKind.Text) x.SetAttributeValue("k", k.ToString());
                        if (p.TextAlignment is TextAlignment.Center) x.SetAttributeValue("a", "c");
                        else if (p.TextAlignment is TextAlignment.Right) x.SetAttributeValue("a", "r");
                        else if (p.TextAlignment is TextAlignment.Justify) x.SetAttributeValue("a", "j");
                        if (p.Margin.Left > 0) x.SetAttributeValue("in", F(p.Margin.Left));
                        WriteInlines(x, p.Inlines, p);
                        target.Add(x);
                        break;
                    case List l:
                        var lx = new XElement("list", new XAttribute("m", l.MarkerStyle.ToString()));
                        if (l.StartIndex > 1) lx.SetAttributeValue("start", l.StartIndex);
                        foreach (var li in l.ListItems) { var lix = new XElement("li"); WriteBlocks(lix, li.Blocks); lx.Add(lix); }
                        target.Add(lx);
                        break;
                    case Table t:
                        var tx = new XElement("table");
                        foreach (var row in t.RowGroups.SelectMany(g => g.Rows))
                        {
                            var trx = new XElement("tr");
                            foreach (var c in row.Cells) { var td = new XElement("td"); WriteBlocks(td, c.Blocks); trx.Add(td); }
                            tx.Add(trx);
                        }
                        target.Add(tx);
                        break;
                    case Section s: WriteBlocks(target, s.Blocks); break;
                }
            }
        }

        private static string F(double d) => Math.Round(d, 2).ToString(CultureInfo.InvariantCulture);
        // characters XML can't hold (control codes, half an emoji) are dropped
        private static string Clean(string s)
        {
            if (s.All(XmlConvert.IsXmlChar)) return s;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (XmlConvert.IsXmlChar(s[i])) sb.Append(s[i]);
                else if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) sb.Append(s[i]).Append(s[++i]);
            }
            return sb.ToString();
        }

        private static void WriteInlines(XElement target, IEnumerable<Inline> inlines, Paragraph p)
        {
            var kind = KindOf(p);
            foreach (var n in inlines)
            {
                switch (n)
                {
                    case Run r:
                        if (r.Text.Length == 0) break;
                        var x = new XElement("r", Clean(r.Text));
                        bool pbold = kind is LineKind.H1 or LineKind.H2 or LineKind.H3;
                        bool bold = Local(r, TextElement.FontWeightProperty, kind) is FontWeight w ? w.ToOpenTypeWeight() >= 600 : pbold;
                        if (bold != pbold) x.SetAttributeValue("b", bold ? 1 : 0);
                        if (Local(r, TextElement.FontStyleProperty, kind) is FontStyle st && st != FontStyles.Normal) x.SetAttributeValue("i", 1);
                        bool u = false, s = false; var v = r.BaselineAlignment;
                        for (DependencyObject d = r; d is Inline inl; d = inl.Parent)
                        {
                            if (v == BaselineAlignment.Baseline) v = inl.BaselineAlignment;
                            if (d is Hyperlink) continue;
                            if (inl.TextDecorations == null) continue;
                            u |= inl.TextDecorations.Any(q => q.Location == TextDecorationLocation.Underline);
                            s |= inl.TextDecorations.Any(q => q.Location == TextDecorationLocation.Strikethrough);
                        }
                        if (u) x.SetAttributeValue("u", 1);
                        if (s) x.SetAttributeValue("s", 1);
                        if (v == BaselineAlignment.Superscript) x.SetAttributeValue("v", "sup");
                        if (v == BaselineAlignment.Subscript) x.SetAttributeValue("v", "sub");
                        double psize = kind == LineKind.Text || p.ReadLocalValue(TextElement.FontSizeProperty) is not double pz ? BaseSize : pz;
                        if (Local(r, TextElement.FontSizeProperty, kind) is double z && Math.Abs(z - psize) > 0.05) x.SetAttributeValue("sz", F(z));
                        if (Local(r, TextElement.FontFamilyProperty, kind) is FontFamily ff && !ff.Source.StartsWith("Segoe UI Variable") && !(kind == LineKind.Code && IsMono(ff)))
                            x.SetAttributeValue("f", IsMono(ff) ? "mono" : ff.Source == Markdown.BoxFont.Source ? "box" : ff.Source);
                        if (Own(r, TextElement.ForegroundProperty) is Color c && !IsThemeText(c)) x.SetAttributeValue("c", Hex(c));
                        if (Own(r, TextElement.BackgroundProperty) is Color hl && hl.A > 0) x.SetAttributeValue("h", Hex(Color.FromArgb(0x59, hl.R, hl.G, hl.B))); // copying drops the see-through part
                        target.Add(x);
                        break;
                    case LineBreak: target.Add(new XElement("br")); break;
                    case InlineUIContainer { Child: Image { Tag: string name } img }:
                        target.Add(new XElement("img", new XAttribute("src", name), new XAttribute("w", F(double.IsNaN(img.Width) ? 0 : img.Width))));
                        break;
                    case Hyperlink h:
                        var a = new XElement("a", new XAttribute("href", h.NavigateUri?.ToString() ?? ""));
                        WriteInlines(a, h.Inlines, p);
                        target.Add(a);
                        break;
                    case Span sp: WriteInlines(target, sp.Inlines, p); break;
                }
            }
        }

        // The value set on this bit of text or something around it, up to its line. A plain line's own value counts too (pasted text has those).
        private static object Local(Run r, DependencyProperty dp, LineKind kind)
        {
            for (DependencyObject d = r; d is Inline || d is Paragraph && kind == LineKind.Text; d = ((TextElement)d).Parent)
            {
                var v = d.ReadLocalValue(dp);
                if (v != DependencyProperty.UnsetValue) return d.GetValue(dp);
                if (d is Bold && dp == TextElement.FontWeightProperty) return FontWeights.Bold;
                if (d is Italic && dp == TextElement.FontStyleProperty) return FontStyles.Italic;
                if (d is Paragraph) break;
            }
            return null;
        }

        private static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : c.ToString();
        private static bool IsThemeText(Color c) => c == Color.FromRgb(0xE9, 0xEC, 0xF2) || c == Color.FromRgb(0x16, 0x1A, 0x21);

        // The colour someone picked for this bit of text, looking up to (not including) its line. Null when it just follows the theme.
        private static Color? Own(Run r, DependencyProperty dp)
        {
            for (DependencyObject d = r; d is Inline i; d = i.Parent)
            {
                var v = i.ReadLocalValue(dp);
                if (v is SolidColorBrush b) return b.Color;
                if (v != DependencyProperty.UnsetValue) return null;
            }
            return null;
        }

        public static string Plain(FlowDocument doc) =>
            new TextRange(doc.ContentStart, doc.ContentEnd).Text.TrimEnd('\r', '\n');

        /// <summary>Blocks in the saved format, to build again somewhere else with ReadBlocks.</summary>
        public static XElement ToXml(IEnumerable<Block> blocks)
        {
            var root = new XElement("note");
            WriteBlocks(root, blocks);
            return root;
        }

        // ---------------- pasted text and old RTF notes ----------------

        private static void LoadOld(FlowDocument doc, string rtf)
        {
            var temp = NewDocument();
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(rtf))) new TextRange(temp.ContentStart, temp.ContentEnd).Load(ms, DataFormats.Rtf);
            Tidy(temp);
            // the RTF reader leaves its own black colour and spacing behind; copying keeps only what notes know
            ReadBlocks(doc.Blocks.Add, ToXml(temp.Blocks));
        }

        /// <summary>
        /// Makes text from elsewhere fit in: keeps bold, lists, tables, links and heading sizes, drops foreign
        /// fonts, odd sizes and colours that aren't Tempo's own (a web page's black text would vanish on the dark theme).
        /// </summary>
        public static void Tidy(FlowDocument doc)
        {
            foreach (var b in doc.Blocks.ToList()) Tidy(b);
            foreach (var p in Paragraphs(doc.Blocks).ToList())
            {
                // headings: every word in the line has the same large size
                var words = Inlines(p.Inlines).OfType<Run>().Where(r => !string.IsNullOrWhiteSpace(r.Text)).ToList();
                if (words.Count == 0) continue;
                double size = words[0].FontSize;
                if (size < 14.9 || words.Any(r => Math.Abs(r.FontSize - size) > 0.6)) continue;
                var kind = size >= 21 ? LineKind.H1 : size >= 17 ? LineKind.H2 : LineKind.H3;
                foreach (var i in Inlines(p.Inlines)) { i.ClearValue(TextElement.FontSizeProperty); i.ClearValue(TextElement.FontWeightProperty); }
                SetKind(p, kind);
            }
            foreach (var t in Tables(doc.Blocks).ToList()) StyleTable(t);
        }

        private static void Tidy(DependencyObject node)
        {
            if (node is TextElement el)
            {
                if (!InPalette(el.ReadLocalValue(TextElement.ForegroundProperty), Palette)) el.ClearValue(TextElement.ForegroundProperty);
                if (!InPalette(el.ReadLocalValue(TextElement.BackgroundProperty), Highlights)) el.ClearValue(TextElement.BackgroundProperty);
                var ff = (el.ReadLocalValue(TextElement.FontFamilyProperty) as FontFamily)?.Source ?? "";
                if (ff.Contains("Consolas") || ff.Contains("Cascadia") || ff.Contains("Courier")) el.FontFamily = Markdown.Mono;
                else if (el is Run { Text: Markdown.Checked or Markdown.Unchecked }) el.FontFamily = Markdown.BoxFont;
                else el.ClearValue(TextElement.FontFamilyProperty);
                if (el.ReadLocalValue(TextElement.FontSizeProperty) is double d && d < 14.9) el.ClearValue(TextElement.FontSizeProperty);
                if (el is Block b) foreach (var dp in new[] { Block.MarginProperty, Block.PaddingProperty, Block.LineHeightProperty, Block.BorderBrushProperty, Block.BorderThicknessProperty, Paragraph.TextIndentProperty }) b.ClearValue(dp);
                if (el is InlineUIContainer { Child: Image { Tag: not string } img } ui)
                {
                    // a picture that came with pasted text: keep a copy with the other note pictures
                    if (img.Source is System.Windows.Media.Imaging.BitmapSource src) { try { img.Tag = NotesStore.SaveImage(src); if (double.IsNaN(img.Width)) img.Width = Math.Min(420, src.PixelWidth); } catch { } }
                }
            }
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().ToList()) Tidy(child);
        }

        private static bool InPalette(object v, (string, Color Color)[] pal) => v is SolidColorBrush b && pal.Any(p => p.Color == b.Color);

        public static IEnumerable<Paragraph> Paragraphs(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                if (b is Paragraph p) yield return p;
                else foreach (var inner in Children(b)) foreach (var x in Paragraphs(inner)) yield return x;
            }
        }
        private static IEnumerable<Table> Tables(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                if (b is Table t) yield return t;
                foreach (var inner in Children(b)) foreach (var x in Tables(inner)) yield return x;
            }
        }
        private static IEnumerable<BlockCollection> Children(Block b) => b switch
        {
            Section s => new[] { s.Blocks },
            List l => l.ListItems.Select(i => i.Blocks),
            Table t => t.RowGroups.SelectMany(g => g.Rows).SelectMany(r => r.Cells).Select(c => c.Blocks),
            _ => Enumerable.Empty<BlockCollection>()
        };
        public static IEnumerable<Inline> Inlines(InlineCollection c)
        {
            foreach (var i in c.ToList()) { yield return i; if (i is Span s) foreach (var x in Inlines(s.Inlines)) yield return x; }
        }

        public static RichTextBox ReadOnlyView(NoteItem item)
        {
            var doc = NewDocument();
            Load(doc, item);
            var rtb = new RichTextBox { Document = doc, IsReadOnly = true, Focusable = false, IsHitTestVisible = false, Padding = new Thickness(0) };
            rtb.SetResourceReference(FrameworkElement.StyleProperty, "BareRich");
            return rtb;
        }
    }
}

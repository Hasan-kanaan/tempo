using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Tempo.Views
{
    /// <summary>
    /// Turns pasted Markdown (from ChatGPT, Discord, GitHub, a wiki...) into formatted note text.
    /// Covers headings, bold/italic/strike, inline code and code blocks, bullet / numbered lists,
    /// checkboxes, quotes, tables, dividers and links. Nothing is ever run or opened.
    /// </summary>
    public static class Markdown
    {
        public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
        public const string Unchecked = "☐", Checked = "☑";
        /// <summary>Font for the boxes, so ☑ doesn't turn into a colour emoji next to a plain ☐.</summary>
        public static readonly FontFamily BoxFont = new("Segoe UI Symbol");

        private static readonly Regex Heading = new(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$");
        private static readonly Regex Bullet = new(@"^(\s*)[-*+]\s+(.*)$");
        private static readonly Regex Number = new(@"^(\s*)\d{1,3}[.)]\s+(.*)$");
        private static readonly Regex Task = new(@"^\[( |x|X)\]\s+(.*)$");
        private static readonly Regex Quote = new(@"^\s{0,3}>\s?(.*)$");
        private static readonly Regex Rule = new(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$");
        private static readonly Regex Fence = new(@"^\s{0,3}(```|~~~)");

        private static readonly Regex TableRule = new(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$");
        private static string[] Cells(string line)
        {
            line = line.Trim();
            if (line.StartsWith("|")) line = line[1..];
            if (line.EndsWith("|")) line = line[..^1];
            return line.Split('|').Select(c => c.Trim()).ToArray();
        }

        /// <summary>True when the text has enough Markdown in it to be worth converting.</summary>
        public static bool Looks(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Any(l => Heading.IsMatch(l) || Fence.IsMatch(l) || Quote.IsMatch(l) && l.TrimStart().StartsWith(">") || l.Contains('|') && TableRule.IsMatch(l))) return true;
            if (lines.Count(l => Bullet.IsMatch(l) || Number.IsMatch(l)) >= 1 && lines.Length > 1) return true;
            return Regex.IsMatch(text, @"\*\*[^*\n]+\*\*|__[^_\n]+__|~~[^~\n]+~~|`[^`\n]+`|\[[^\]\n]+\]\([^)\n]+\)");
        }

        public static List<Block> ToBlocks(string md)
        {
            var blocks = new List<Block>();
            var lines = md.Replace("\r\n", "\n").Replace('\t', ' ').Split('\n');
            List list = null; bool listNumbered = false; int listIndent = 0;
            bool lastBlank = false;

            void EndList() { list = null; }

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];

                if (Fence.IsMatch(line))
                {
                    EndList();
                    var p = new Paragraph(); RichText.SetKind(p, LineKind.Code);
                    bool first = true;
                    for (i++; i < lines.Length && !Fence.IsMatch(lines[i]); i++)
                    {
                        if (!first) p.Inlines.Add(new LineBreak());
                        p.Inlines.Add(new Run(lines[i]));
                        first = false;
                    }
                    blocks.Add(p); lastBlank = false; continue;
                }
                if (string.IsNullOrWhiteSpace(line))
                {
                    EndList();
                    if (!lastBlank && blocks.Count > 0) blocks.Add(new Paragraph());
                    lastBlank = true; continue;
                }
                lastBlank = false;

                Match m;
                if (Rule.IsMatch(line)) { EndList(); var hr = new Paragraph(); RichText.SetKind(hr, LineKind.Rule); blocks.Add(hr); continue; }
                if (line.Contains('|') && i + 1 < lines.Length && TableRule.IsMatch(lines[i + 1]))
                {
                    EndList();
                    var rows = new List<string[]> { Cells(line) };
                    for (i += 2; i < lines.Length && lines[i].Contains('|'); i++) rows.Add(Cells(lines[i]));
                    i--;
                    int cols = rows.Max(c => c.Length);
                    var table = RichText.NewTable(rows.Count, cols);
                    for (int y = 0; y < rows.Count; y++)
                        for (int x = 0; x < rows[y].Length; x++)
                        {
                            var cell = (Paragraph)table.RowGroups[0].Rows[y].Cells[x].Blocks.FirstBlock;
                            if (y == 0) { var head = new Bold(); AddInlines(head.Inlines, rows[y][x]); cell.Inlines.Add(head); }
                            else AddInlines(cell.Inlines, rows[y][x]);
                        }
                    blocks.Add(table); continue;
                }
                if ((m = Heading.Match(line)).Success)
                {
                    EndList();
                    var p = new Paragraph(); RichText.SetKind(p, m.Groups[1].Length switch { 1 => LineKind.H1, 2 => LineKind.H2, _ => LineKind.H3 });
                    AddInlines(p.Inlines, m.Groups[2].Value);
                    blocks.Add(p); continue;
                }
                if ((m = Quote.Match(line)).Success && line.TrimStart().StartsWith(">"))
                {
                    EndList();
                    var p = new Paragraph(); RichText.SetKind(p, LineKind.Quote);
                    AddInlines(p.Inlines, m.Groups[1].Value);
                    blocks.Add(p); continue;
                }
                var bm = Bullet.Match(line); var nm = Number.Match(line);
                if (bm.Success || nm.Success)
                {
                    var mm = bm.Success ? bm : nm;
                    string body = mm.Groups[2].Value;
                    int indent = mm.Groups[1].Value.Length;
                    var tm = Task.Match(body);
                    if (bm.Success && tm.Success)
                    {
                        // checklist line: a plain paragraph that starts with a box you can click
                        EndList();
                        var p = new Paragraph();
                        bool done = tm.Groups[1].Value != " ";
                        p.Inlines.Add(new Run(done ? Checked : Unchecked) { FontFamily = BoxFont });
                        var rest = new Span();
                        rest.Inlines.Add(new Run(" "));
                        AddInlines(rest.Inlines, tm.Groups[2].Value);
                        if (done) rest.TextDecorations = TextDecorations.Strikethrough;
                        p.Inlines.Add(rest);
                        blocks.Add(p); continue;
                    }
                    bool numbered = nm.Success && !bm.Success;
                    var item = new ListItem();
                    var ip = new Paragraph(); AddInlines(ip.Inlines, body); item.Blocks.Add(ip);
                    if (list != null && indent >= listIndent + 2 && list.ListItems.LastListItem != null)
                    {
                        // one level of nesting
                        var parent = list.ListItems.LastListItem;
                        if (parent.Blocks.LastBlock is not List sub)
                        {
                            sub = new List { MarkerStyle = numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Circle };
                            parent.Blocks.Add(sub);
                        }
                        sub.ListItems.Add(item); continue;
                    }
                    if (list == null || listNumbered != numbered)
                    {
                        list = new List { MarkerStyle = numbered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc };
                        listNumbered = numbered; listIndent = indent;
                        blocks.Add(list);
                    }
                    list.ListItems.Add(item); continue;
                }
                // a wrapped line that belongs to the list item above
                if (list != null && line.StartsWith("  ") && list.ListItems.LastListItem?.Blocks.FirstBlock is Paragraph lp)
                {
                    lp.Inlines.Add(new Run(" ")); AddInlines(lp.Inlines, line.Trim()); continue;
                }
                EndList();
                var para = new Paragraph();
                AddInlines(para.Inlines, line.TrimEnd());
                blocks.Add(para);
            }
            while (blocks.Count > 0 && blocks[^1] is Paragraph last && !last.Inlines.Any()) blocks.RemoveAt(blocks.Count - 1);
            return blocks;
        }

        // **bold**  __bold__  *italic*  _italic_  ~~strike~~  `code`  [text](link)
        private static readonly Regex InlineRx = new(
            @"(?<code>`[^`]+`)|(?<link>\[(?<lt>[^\]]+)\]\((?<lu>[^)\s]+)[^)]*\))|(?<b>\*\*(?<bt>.+?)\*\*|__(?<bt2>.+?)__)|(?<s>~~(?<st>.+?)~~)|(?<i>\*(?<it>[^*\s][^*]*?)\*|(?<![\w])_(?<it2>[^_\s][^_]*?)_(?![\w]))");

        public static void AddInlines(InlineCollection target, string text, bool links = true)
        {
            int pos = 0;
            foreach (Match m in InlineRx.Matches(text))
            {
                if (m.Index > pos) target.Add(new Run(text[pos..m.Index]));
                if (m.Groups["code"].Success) target.Add(new Run(m.Value[1..^1]) { FontFamily = Mono });
                else if (m.Groups["link"].Success) 
                {
                    var uri = RichText.SafeLink(m.Groups["lu"].Value);
                    target.Add(links && uri != null ? new Hyperlink(new Run(m.Groups["lt"].Value)) { NavigateUri = uri, ToolTip = uri + "\nCtrl+click to open" }
                                                    : new Run(m.Groups["lt"].Value) { TextDecorations = TextDecorations.Underline });
                }
                else if (m.Groups["b"].Success) { var b = new Bold(); AddInlines(b.Inlines, m.Groups["bt"].Success ? m.Groups["bt"].Value : m.Groups["bt2"].Value, links); target.Add(b); }
                else if (m.Groups["s"].Success) { var s = new Span { TextDecorations = TextDecorations.Strikethrough }; AddInlines(s.Inlines, m.Groups["st"].Value, links); target.Add(s); }
                else if (m.Groups["i"].Success) { var it = new Italic(); AddInlines(it.Inlines, m.Groups["it"].Success ? m.Groups["it"].Value : m.Groups["it2"].Value, links); target.Add(it); }
                pos = m.Index + m.Length;
            }
            if (pos < text.Length) target.Add(new Run(text[pos..]));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Reportman.Drawing;
using Reportman.Reporting;

namespace Reportman.Reporting.Markdown
{
    /// <summary>
    /// Walks the Markdig syntax tree and asks the <see cref="ReportBuilder"/> for the sections and items of
    /// every block. All the layout rules live here, as constants: the same Markdown always gives the same report.
    /// </summary>
    internal sealed class MarkdownRenderer
    {
        // Vertical gaps and indents, in twips (20 per point).
        const int ParagraphGap = 140;
        const int HeadingGapAfter = 100;
        const int TightItemGap = 50;
        const int LooseItemGap = 120;
        const int ListIndent = 400;
        const int QuoteIndent = 420;
        const int CodePadding = 160;
        const int CodeTop = 110;
        const int CellPaddingX = 90;
        const int CellPaddingTop = 90;
        const int TableGapAfter = 180;
        const int RuleGap = 70;
        const int LogoHeight = 540;
        const int ImageDpi = 96;

        /// <summary>A small last line: the bottom padding of boxes (code, cells), which have no padding of their own.</summary>
        const string BottomPadding = "<br><span style=\"font-size:3pt\"> </span>";

        static readonly int MutedColor = Colors.FromRgb(0x5F, 0x63, 0x68);
        static readonly int RuleColor = Colors.FromRgb(0xC4, 0xC8, 0xCE);
        static readonly int CodeBackground = Colors.FromRgb(0xF4, 0xF5, 0xF7);
        static readonly int CodeBorder = Colors.FromRgb(0xE1, 0xE4, 0xE8);
        static readonly int QuoteBar = Colors.FromRgb(0xC9, 0xCE, 0xD6);
        static readonly int CellBorder = Colors.FromRgb(0xBF, 0xC5, 0xCD);

        readonly ReportBuilder b;
        readonly DocumentSettings s;
        readonly MarkdownConversionOptions options;
        readonly List<MarkdownWarning> warnings;
        int pendingGap;
        Section lastSection;
        int bodyHeight;

        /// <summary>Where the content goes: its left indent, and the x of the bar of every quote it is inside.</summary>
        struct Context
        {
            public int Indent;
            public int Color;
            public int[] Bars;
        }

        public MarkdownRenderer(ReportBuilder builder, DocumentSettings settings, MarkdownConversionOptions options,
            List<MarkdownWarning> warnings)
        {
            b = builder;
            s = settings;
            this.options = options;
            this.warnings = warnings;
        }

        int Width => b.ContentWidth;

        public void Render(MarkdownDocument document)
        {
            int headerHeight = PageHeader();
            int footerHeight = PageFooter();
            bodyHeight = Math.Max(1440, s.ContentHeight - headerHeight - footerHeight);
            var ctx = new Context { Indent = 0, Color = s.TextColor, Bars = Array.Empty<int>() };
            RenderBlocks(document, ctx);
        }

        void RenderBlocks(ContainerBlock container, Context ctx)
        {
            for (int i = 0; i < container.Count; i++)
                RenderBlock(container[i], ctx, i + 1 < container.Count ? container[i + 1] : null);
        }

        void Warn(Block block, string message)
        {
            warnings.Add(new MarkdownWarning(block == null ? 0 : block.Line + 1, message));
        }

        // ---------------------------------------------------------------- page header and footer

        TextStyle SmallMuted(TextAlignType align)
        {
            return b.Body.With((short)Math.Max(6, s.FontSize - 2), 0, MutedColor, align);
        }

        int PageHeader()
        {
            byte[] logo = null;
            int logoW = 0, logoH = 0;
            if (s.Logo.Length > 0)
            {
                logo = LoadImage(s.Logo, null, out string why);
                if (logo == null || !ImageInfo.TryRead(logo, out _, out int pw, out int ph))
                {
                    warnings.Add(new MarkdownWarning(0, "logo \"" + s.Logo + "\" " + (why ?? "is not a PNG, JPEG, GIF or BMP image") + ", no logo"));
                    logo = null;
                }
                else
                {
                    logoH = LogoHeight;
                    logoW = (int)Math.Round((double)logoH * pw / ph);
                    if (logoW > Width / 3)
                    {
                        logoW = Width / 3;
                        logoH = (int)Math.Round((double)logoW * ph / pw);
                    }
                }
            }
            if (logo == null && s.Header.Length == 0)
                return 0;
            TextStyle style = SmallMuted(TextAlignType.Right);
            int line = ReportBuilder.LineHeight(style.Size);
            int height = Math.Max(logoH, line) + 280;
            Section header = b.PageHeader(height);
            if (logo != null)
                b.AddImage(header, logo, 0, 0, logoW, logoH);
            if (s.Header.Length > 0)
            {
                string w = b.AddPageTemplate(header, s.Header, style, Math.Max(0, (logoH - line) / 2), TextAlignType.Right);
                if (w != null)
                    warnings.Add(new MarkdownWarning(0, w));
            }
            return height;
        }

        int PageFooter()
        {
            if (s.Footer.Length == 0)
                return 0;
            TextStyle style = SmallMuted(TextAlignType.Center);
            int line = ReportBuilder.LineHeight(style.Size);
            int height = line + 320;
            Section footer = b.PageFooter(height);
            string w = b.AddPageTemplate(footer, s.Footer, style, 320, TextAlignType.Center);
            if (w != null)
                warnings.Add(new MarkdownWarning(0, w));
            return height;
        }

        // ---------------------------------------------------------------- sections

        /// <summary>
        /// The section of the next block. A boxed block (code, a table) has a background that covers its whole
        /// section, so the gap above it is a spacer section of its own; other blocks start lower in their section.
        /// </summary>
        Section Content(Context ctx, bool boxed, out int y)
        {
            if (boxed)
            {
                if (pendingGap > 0)
                    Bars(b.Spacer(pendingGap), ctx);
                y = 0;
            }
            else
                y = lastSection == null ? 0 : pendingGap;
            pendingGap = 0;
            Section sec = b.NewSection();
            Bars(sec, ctx);
            lastSection = sec;
            return sec;
        }

        void Bars(Section sec, Context ctx)
        {
            foreach (int x in ctx.Bars)
                b.AddRectangle(sec, x, 0, 45, 0, QuoteBar, null, 0, PrintItemAlign.TopBottom);
        }

        void PageBreak()
        {
            if (lastSection != null)
                lastSection.SkipPage = true;
            pendingGap = 0;
        }

        // ---------------------------------------------------------------- blocks

        void RenderBlock(Block block, Context ctx, Block next = null)
        {
            switch (block)
            {
                case HeadingBlock h:
                    Heading(h, ctx, next);
                    break;
                case ParagraphBlock p:
                    Paragraph(p, ctx);
                    break;
                case ListBlock list:
                    List(list, ctx, 0);
                    pendingGap = Math.Max(pendingGap, ParagraphGap);
                    break;
                case QuoteBlock quote:
                    Quote(quote, ctx);
                    break;
                case Table table:
                    TableBlock(table, ctx);
                    break;
                case CodeBlock code: // fenced and indented
                    Code(code, ctx);
                    break;
                case ThematicBreakBlock _:
                    Rule(ctx);
                    break;
                case HtmlBlock html:
                    HtmlBlock(html, ctx);
                    break;
                case LinkReferenceDefinitionGroup _:
                case BlankLineBlock _:
                    break;
                case ContainerBlock container:
                    Warn(block, "unsupported block (" + block.GetType().Name + "), its content is shown as plain blocks");
                    RenderBlocks(container, ctx);
                    break;
                case LeafBlock leaf:
                    Warn(block, "unsupported block (" + block.GetType().Name + "), shown as text");
                    if (leaf.Lines.Count > 0)
                        TextBlock(Html.Escape(leaf.Lines.ToString(), keepSpaces: false), b.Body.With(s.FontSize, 0, ctx.Color, b.Body.Align),
                            ctx, new List<string>(), ParagraphGap, multiPage: true);
                    break;
            }
        }

        void Heading(HeadingBlock h, Context ctx, Block next)
        {
            int level = Math.Min(6, Math.Max(1, h.Level));
            double[] factor = { 2.0, 1.6, 1.3, 1.1, 1.0, 1.0 };
            int[] before = { 360, 320, 260, 220, 180, 180 };
            short size = (short)Math.Max(s.FontSize, Math.Round(s.FontSize * factor[level - 1]));
            int color = level <= 2 ? s.AccentColor : ctx.Color;
            int style = ReportBuilder.Bold | (level == 6 ? ReportBuilder.Italic : 0);
            var writer = new InlineWriter(b, s, this, h);
            writer.WriteChildren(h.Inline);
            if (lastSection != null)
                pendingGap = Math.Max(pendingGap, before[level - 1]);
            Section sec = Content(ctx, false, out int y);
            ExpressionItem e = b.AddHtml(sec, writer.Html, b.Body.With(size, style, color, TextAlignType.Left), ctx.Indent, y,
                Width - ctx.Indent, multiPage: false);
            LinkAnnotation(e, writer.Links);
            // Keep with next: when the heading and the first part of what follows (the part that cannot be split:
            // two lines of a paragraph, a table header and its first row, a whole image) do not fit, a new page.
            int need = y + ReportBuilder.LineHeight(size) + HeadingGapAfter + MinimumHeight(next, ctx);
            sec.BeginPageExpression = "FREE_SPACE_TWIPS<" + need.ToString(CultureInfo.InvariantCulture);
            pendingGap = HeadingGapAfter;
        }

        /// <summary>The height of the part of a block that has to stay with the heading above it.</summary>
        int MinimumHeight(Block next, Context ctx)
        {
            int line = ReportBuilder.LineHeight(s.FontSize);
            switch (next)
            {
                case null:
                    return 0;
                case ParagraphBlock p when p.Inline?.FirstChild is LinkInline img && img.IsImage:
                    {
                        byte[] data = LoadImage(img.Url ?? "", null, out _);
                        if (data != null && ImageInfo.TryRead(data, out _, out int pw, out int ph))
                        {
                            var box = ImageBox(img, pw, ph, ctx, null);
                            return box.Height + box.CaptionHeight;
                        }
                        return line;
                    }
                case Table _:
                    return 2 * (CellPaddingTop + line + 120) + 40;
                case CodeBlock _:
                    return CodeTop + 2 * ReportBuilder.LineHeight(b.Mono.Size) + 120;
                case HeadingBlock h:
                    return ReportBuilder.LineHeight((short)Math.Round(s.FontSize * 1.3)) + HeadingGapAfter + 2 * line;
                case ThematicBreakBlock _:
                    return 2 * RuleGap;
                default:
                    return 2 * line;
            }
        }

        void Paragraph(ParagraphBlock p, Context ctx)
        {
            if (p.Inline == null)
                return;
            string plain = InlineWriter.PlainText(p.Inline).Trim();
            if (plain == "\\pagebreak" || plain == "\\newpage")
            {
                PageBreak();
                return;
            }
            // Images are blocks of their own: the text before and after them are paragraphs.
            var segment = new List<Inline>();
            foreach (Inline inline in p.Inline)
            {
                if (inline is LinkInline img && img.IsImage)
                {
                    TextSegment(segment, p, ctx);
                    Image(img, null, ctx, p);
                }
                else if (inline is LinkInline link && !link.IsImage && link.FirstChild is LinkInline inner && inner.IsImage
                    && inner.NextSibling == null)
                {
                    TextSegment(segment, p, ctx);
                    Image(inner, link.Url, ctx, p);
                }
                else
                    segment.Add(inline);
            }
            TextSegment(segment, p, ctx);
        }

        void TextSegment(List<Inline> segment, ParagraphBlock p, Context ctx)
        {
            if (segment.Count == 0)
                return;
            var writer = new InlineWriter(b, s, this, p);
            foreach (Inline inline in segment)
                writer.Write(inline);
            segment.Clear();
            string plain = writer.Plain.ToString();
            if (plain.Trim().Length == 0)
                return;
            if (System.Text.RegularExpressions.Regex.IsMatch(plain, @"!\[[^\]]*\]\("))
                Warn(p, "this looks like an image that Markdown did not recognize, it is printed as text: " + plain.Trim());
            TextBlock(writer.Html, b.Body.With(s.FontSize, 0, ctx.Color, b.Body.Align), ctx, writer.Links, ParagraphGap, multiPage: true);
        }

        ExpressionItem TextBlock(string html, TextStyle style, Context ctx, List<string> links, int gapAfter, bool multiPage)
        {
            Section sec = Content(ctx, false, out int y);
            ExpressionItem e = b.AddHtml(sec, html, style, ctx.Indent, y, Width - ctx.Indent, multiPage);
            LinkAnnotation(e, links);
            pendingGap = gapAfter;
            return e;
        }

        /// <summary>The engine has no per-word links: a block with exactly one link is clickable as a whole.</summary>
        static void LinkAnnotation(PrintPosItem item, List<string> links)
        {
            var urls = links.Where(IsExternalUrl).Distinct(StringComparer.Ordinal).ToList();
            if (urls.Count == 1)
                item.AnnotationExpression = ReportBuilder.Literal("URL:" + urls[0]);
        }

        static bool IsExternalUrl(string url)
        {
            return url != null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase));
        }

        void List(ListBlock list, Context ctx, int depth)
        {
            int number = 1;
            if (list.IsOrdered && !int.TryParse(list.OrderedStart, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                number = 1;
            string[] bullets = { "•", "◦", "▪" };
            int itemGap = list.IsLoose ? LooseItemGap : TightItemGap;
            bool firstItem = true;
            foreach (Block itemBlock in list)
            {
                if (!(itemBlock is ListItemBlock item))
                    continue;
                if (!firstItem)
                    pendingGap = Math.Max(pendingGap, itemGap);
                firstItem = false;
                var inner = ctx;
                inner.Indent = ctx.Indent + ListIndent;
                string marker = list.IsOrdered
                    ? number.ToString(CultureInfo.InvariantCulture) + (list.OrderedDelimiter == ')' ? ")" : ".")
                    : bullets[depth % bullets.Length];
                bool first = true;
                foreach (Block child in item)
                {
                    if (first && child is ParagraphBlock p && p.Inline != null)
                    {
                        string m = marker;
                        if (p.Inline.FirstChild is TaskList task)
                            m = task.Checked ? "☑" : "☐";
                        ListParagraph(p, m, list.IsOrdered, ctx, inner);
                    }
                    else
                    {
                        if (first)
                            MarkerOnly(marker, ctx, inner);
                        if (child is ListBlock sub)
                        {
                            pendingGap = Math.Max(pendingGap, TightItemGap);
                            List(sub, inner, depth + 1);
                        }
                        else
                        {
                            if (!first)
                                pendingGap = Math.Max(pendingGap, itemGap);
                            RenderBlock(child, inner);
                        }
                    }
                    first = false;
                }
                number++;
            }
        }

        void ListParagraph(ParagraphBlock p, string marker, bool ordered, Context outer, Context inner)
        {
            var writer = new InlineWriter(b, s, this, p);
            writer.WriteChildren(p.Inline);
            Section sec = Content(inner, false, out int y);
            TextStyle style = b.Body.With(s.FontSize, 0, inner.Color, b.Body.Align);
            TextStyle markerStyle = b.Body.With(s.FontSize, 0, inner.Color, TextAlignType.Right);
            b.AddLabel(sec, marker, markerStyle, outer.Indent, y, ListIndent - 110);
            ExpressionItem e = b.AddHtml(sec, writer.Html, style, inner.Indent, y, Width - inner.Indent, multiPage: true);
            LinkAnnotation(e, writer.Links);
            pendingGap = 0;
        }

        void MarkerOnly(string marker, Context outer, Context inner)
        {
            Section sec = Content(inner, false, out int y);
            b.AddLabel(sec, marker, b.Body.With(s.FontSize, 0, inner.Color, TextAlignType.Right), outer.Indent, y, ListIndent - 110);
            pendingGap = 0;
        }

        void Quote(QuoteBlock quote, Context ctx)
        {
            if (pendingGap > 0 && lastSection != null)
                Bars(b.Spacer(pendingGap), ctx);
            pendingGap = 0;
            var inner = ctx;
            inner.Bars = ctx.Bars.Concat(new[] { ctx.Indent + 100 }).ToArray();
            inner.Indent = ctx.Indent + QuoteIndent;
            inner.Color = MutedColor;
            RenderBlocks(quote, inner);
            pendingGap = ParagraphGap;
        }

        void Code(CodeBlock code, Context ctx)
        {
            string text = code.Lines.ToString().Replace("\r\n", "\n").Replace("\t", "    ").TrimEnd('\n', ' ');
            Section sec = Content(ctx, true, out _);
            b.AddRectangle(sec, ctx.Indent, 0, Width - ctx.Indent, 0, CodeBackground, CodeBorder, 10, PrintItemAlign.TopBottom);
            string html = Html.Escape(text, keepSpaces: true) + BottomPadding;
            b.AddHtml(sec, html, b.Mono.With(b.Mono.Size, 0, ctx.Color, TextAlignType.Left), ctx.Indent + CodePadding, CodeTop,
                Width - ctx.Indent - 2 * CodePadding, multiPage: true);
            pendingGap = ParagraphGap;
        }

        void Rule(Context ctx)
        {
            Section sec = Content(ctx, false, out int y);
            b.AddHorizontalLine(sec, ctx.Indent, y + RuleGap, Width - ctx.Indent, RuleColor, 15);
            pendingGap = RuleGap + ParagraphGap;
        }

        void HtmlBlock(HtmlBlock html, Context ctx)
        {
            string text = html.Lines.ToString().Trim();
            string compact = new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
            if (compact == "<!--pagebreak-->" || compact == "<!--newpage-->")
            {
                PageBreak();
                return;
            }
            if (compact.StartsWith("<!--") && compact.EndsWith("-->"))
                return; // a comment
            Warn(html, "raw HTML is not rendered, it is shown as text");
            TextBlock(Html.Escape(text, keepSpaces: false), b.Body.With(s.FontSize, 0, ctx.Color, b.Body.Align), ctx, new List<string>(),
                ParagraphGap, multiPage: true);
        }

        // ---------------------------------------------------------------- tables

        void TableBlock(Table table, Context ctx)
        {
            var rows = table.OfType<TableRow>().ToList();
            int columns = Math.Max(rows.Count == 0 ? 0 : rows.Max(r => r.Count), 0);
            if (columns == 0)
                return;
            if (pendingGap > 0 && lastSection != null)
                Bars(b.Spacer(pendingGap), ctx);
            pendingGap = 0;

            // Widths: proportional to the longest text of each column, clamped, so that short columns stay readable.
            int available = Width - ctx.Indent;
            var weight = new double[columns];
            for (int c = 0; c < columns; c++)
                weight[c] = 4;
            foreach (TableRow row in rows)
            {
                int c = 0;
                foreach (Block cellBlock in row)
                {
                    if (c >= columns)
                        break;
                    if (cellBlock is TableCell cell)
                        weight[c] = Math.Max(weight[c], Math.Min(40, CellPlainText(cell).Length + (row.IsHeader ? 1 : 0)));
                    c++;
                }
            }
            double total = weight.Sum();
            var xs = new int[columns];
            var ws = new int[columns];
            int x = ctx.Indent;
            for (int c = 0; c < columns; c++)
            {
                ws[c] = c == columns - 1 ? ctx.Indent + available - x : (int)Math.Floor(available * weight[c] / total);
                xs[c] = x;
                x += ws[c];
            }
            var aligns = new TextAlignType[columns];
            for (int c = 0; c < columns; c++)
            {
                TableColumnAlign? a = c < table.ColumnDefinitions.Count ? table.ColumnDefinitions[c].Alignment : null;
                aligns[c] = a == TableColumnAlign.Center ? TextAlignType.Center
                    : a == TableColumnAlign.Right ? TextAlignType.Right : TextAlignType.Left;
            }

            Section header = b.BeginTable();
            foreach (TableRow row in rows.Where(r => r.IsHeader))
            {
                // Several header rows would need several sections; the engine repeats one group header.
                Row(header, row, xs, ws, aligns, true, ctx);
                break;
            }
            if (rows.Count(r => r.IsHeader) > 1)
                Warn(table, "only the first header row of a table is repeated on each page");
            lastSection = header;
            foreach (TableRow row in rows.Where(r => !r.IsHeader))
            {
                Section sec = b.NewSection();
                Bars(sec, ctx);
                Row(sec, row, xs, ws, aligns, false, ctx);
                lastSection = sec;
            }
            b.EndTable(); // what follows goes into a new subreport, on the same page
            pendingGap = TableGapAfter;
        }

        void Row(Section sec, TableRow row, int[] xs, int[] ws, TextAlignType[] aligns, bool header, Context ctx)
        {
            int columns = xs.Length;
            int fill = Colors.Tint(s.AccentColor, 0.86);
            for (int c = 0; c < columns; c++)
                b.AddRectangle(sec, xs[c], 0, ws[c], 0, header ? fill : (int?)null, CellBorder, 10, PrintItemAlign.TopBottom);
            int i = 0;
            foreach (Block cellBlock in row)
            {
                if (i >= columns)
                    break;
                if (cellBlock is TableCell cell)
                {
                    var writer = new InlineWriter(b, s, this, cell);
                    bool firstParagraph = true;
                    foreach (Block inner in cell)
                    {
                        if (inner is LeafBlock leaf && leaf.Inline != null)
                        {
                            if (!firstParagraph)
                                writer.Raw("<br>");
                            writer.WriteChildren(leaf.Inline);
                            firstParagraph = false;
                        }
                    }
                    TextStyle style = b.Body.With(s.FontSize, header ? ReportBuilder.Bold : 0, ctx.Color, aligns[i]);
                    ExpressionItem e = b.AddHtml(sec, writer.Html + BottomPadding, style, xs[i] + CellPaddingX, CellPaddingTop,
                        ws[i] - 2 * CellPaddingX, multiPage: false);
                    LinkAnnotation(e, writer.Links);
                }
                i++;
            }
        }

        static string CellPlainText(TableCell cell)
        {
            var sb = new StringBuilder();
            foreach (Block inner in cell)
                if (inner is LeafBlock leaf && leaf.Inline != null)
                    sb.Append(InlineWriter.PlainText(leaf.Inline));
            return sb.ToString().Trim();
        }

        // ---------------------------------------------------------------- images

        void Image(LinkInline img, string linkUrl, Context ctx, Block block)
        {
            string alt = InlineWriter.PlainText(img).Trim();
            byte[] data = LoadImage(img.Url ?? "", block, out string why);
            if (data == null || !ImageInfo.TryRead(data, out _, out int pw, out int ph))
            {
                Warn(block, "image \"" + img.Url + "\" " + (why ?? "is not a PNG, JPEG, GIF or BMP image") + ", its alternative text is shown");
                TextBlock("<i>[" + Html.Escape(alt.Length > 0 ? alt : (img.Url ?? "image"), false) + "]</i>",
                    b.Body.With(s.FontSize, 0, MutedColor, TextAlignType.Left), ctx, new List<string>(), ParagraphGap, multiPage: false);
                return;
            }
            var box = ImageBox(img, pw, ph, ctx, block);
            int maxW = Width - ctx.Indent;
            Section sec = Content(ctx, false, out int y);
            int x = ctx.Indent + (maxW - box.Width) / 2;
            ImageItem item = b.AddImage(sec, data, x, y, box.Width, box.Height);
            if (IsExternalUrl(linkUrl))
                item.AnnotationExpression = ReportBuilder.Literal("URL:" + linkUrl);
            if (box.CaptionHeight > 0)
                b.AddHtml(sec, Html.Escape(img.Title, false), CaptionStyle, ctx.Indent, y + box.Height + 80, maxW, multiPage: false);
            pendingGap = ParagraphGap;
        }

        TextStyle CaptionStyle => b.Body.With((short)Math.Max(6, s.FontSize - 1), ReportBuilder.Italic, MutedColor, TextAlignType.Center);

        /// <summary>
        /// The box of an image: its natural size at 96 dpi, or the width attribute ({width=50%}, 300px, 5cm), never
        /// wider than the column nor taller than the page (with its caption); the aspect of the image is kept.
        /// Warnings go to block; a null block stays silent (when only measuring).
        /// </summary>
        (int Width, int Height, int CaptionHeight) ImageBox(LinkInline img, int pw, int ph, Context ctx, Block block)
        {
            int maxW = Width - ctx.Indent;
            int w = (int)Math.Round(pw * 1440.0 / ImageDpi);
            HtmlAttributes attributes = img.TryGetAttributes();
            if (attributes?.Properties != null)
            {
                foreach (var kv in attributes.Properties)
                {
                    if (!kv.Key.Equals("width", StringComparison.OrdinalIgnoreCase) || kv.Value == null)
                        continue;
                    string v = kv.Value.Trim();
                    if (v.EndsWith("%") && double.TryParse(v.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) && pct > 0)
                        w = (int)Math.Round(maxW * Math.Min(100, pct) / 100.0);
                    else if (v.EndsWith("px") && double.TryParse(v.Substring(0, v.Length - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out double px) && px > 0)
                        w = (int)Math.Round(px * 1440.0 / ImageDpi);
                    else if (Lengths.TryParse(v, out int twips) && twips > 0)
                        w = twips;
                    else if (block != null)
                        Warn(block, "image width \"" + v + "\" is not a percentage or a length, ignored");
                }
            }
            if (w > maxW)
                w = maxW;
            int h = (int)Math.Round((double)w * ph / pw);
            int captionHeight = string.IsNullOrEmpty(img.Title) ? 0 : 80 + ReportBuilder.LineHeight(CaptionStyle.Size) * 2;
            int maxH = bodyHeight - 300 - captionHeight;
            if (h > maxH)
            {
                h = maxH;
                w = (int)Math.Round((double)h * pw / ph);
            }
            return (Math.Max(1, w), Math.Max(1, h), captionHeight);
        }

        /// <summary>The bytes of an image: a data: URI, the resolver of the options, or a file of the base directory.</summary>
        byte[] LoadImage(string url, Block block, out string why)
        {
            why = null;
            url = url.Trim();
            if (url.Length == 0)
            {
                why = "has no address";
                return null;
            }
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = url.IndexOf(',');
                if (comma < 0 || url.Substring(0, comma).IndexOf(";base64", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    why = "is a data URI that is not base64";
                    return null;
                }
                try
                {
                    return Convert.FromBase64String(url.Substring(comma + 1));
                }
                catch (FormatException)
                {
                    why = "is a data URI with invalid base64";
                    return null;
                }
            }
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                why = "is on the internet and is not downloaded";
                return null;
            }
            string path = Uri.UnescapeDataString(url);
            if (options.ResourceResolver != null)
            {
                byte[] resolved;
                try
                {
                    resolved = options.ResourceResolver(path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    why = "could not be read (" + ex.Message + ")";
                    return null;
                }
                if (resolved != null)
                    return resolved;
            }
            if (!options.ReadFiles)
            {
                why = "was not found";
                return null;
            }
            try
            {
                string full = Path.IsPathRooted(path) ? path
                    : Path.Combine(string.IsNullOrEmpty(options.BaseDirectory) ? Directory.GetCurrentDirectory() : options.BaseDirectory, path);
                if (File.Exists(full))
                    return File.ReadAllBytes(full);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                why = "could not be read (" + ex.Message + ")";
                return null;
            }
            why = "was not found";
            return null;
        }

        // ---------------------------------------------------------------- inlines

        /// <summary>Inline content to the engine's HTML subset (b, i, u, s, font, span, br), and its plain text.</summary>
        internal sealed class InlineWriter
        {
            readonly ReportBuilder b;
            readonly DocumentSettings s;
            readonly MarkdownRenderer owner;
            readonly Block block;
            readonly StringBuilder html = new StringBuilder();

            public InlineWriter(ReportBuilder builder, DocumentSettings settings, MarkdownRenderer owner, Block block)
            {
                b = builder;
                s = settings;
                this.owner = owner;
                this.block = block;
            }

            public List<string> Links { get; } = new List<string>();

            public StringBuilder Plain { get; } = new StringBuilder();

            /// <summary>The HTML, trimmed, with "{{" broken up (the engine evaluates {{expression}} in HTML items).</summary>
            public string Html => Reportman.Reporting.Markdown.Html.BreakBraces(html.ToString().Trim(' '));

            public void Raw(string text)
            {
                html.Append(text);
            }

            public void WriteChildren(ContainerInline container)
            {
                if (container == null)
                    return;
                foreach (Inline child in container)
                    Write(child);
            }

            public void Write(Inline inline)
            {
                switch (inline)
                {
                    case LiteralInline literal:
                        Text(literal.Content.ToString());
                        break;
                    case EmphasisInline em:
                        {
                            string open = "", close = "";
                            if (em.DelimiterChar == '*' || em.DelimiterChar == '_')
                            {
                                if (em.DelimiterCount >= 2) { open += "<b>"; close = "</b>" + close; }
                                if (em.DelimiterCount % 2 == 1) { open += "<i>"; close = "</i>" + close; }
                            }
                            else if (em.DelimiterChar == '~')
                            {
                                open = "<s>";
                                close = "</s>";
                            }
                            else if (em.DelimiterChar == '+')
                            {
                                open = "<u>";
                                close = "</u>";
                            }
                            html.Append(open);
                            WriteChildren(em);
                            html.Append(close);
                        }
                        break;
                    case CodeInline code:
                        html.Append("<font face=\"").Append(Reportman.Reporting.Markdown.Html.Escape(b.MonoFace, false)).Append("\">")
                            .Append(Reportman.Reporting.Markdown.Html.Escape(code.Content, keepSpaces: true)).Append("</font>");
                        Plain.Append(code.Content);
                        break;
                    case LinkInline link when link.IsImage:
                        owner.Warn(block, "an image inside text or a link is not drawn, its alternative text is shown");
                        Text("[" + PlainText(link) + "]");
                        break;
                    case LinkInline link:
                        Links.Add(link.Url);
                        html.Append("<u><font color=\"").Append(Colors.ToHtml(s.AccentColor)).Append("\">");
                        WriteChildren(link);
                        html.Append("</font></u>");
                        break;
                    case AutolinkInline auto:
                        Links.Add(auto.IsEmail ? "mailto:" + auto.Url : auto.Url);
                        html.Append("<u><font color=\"").Append(Colors.ToHtml(s.AccentColor)).Append("\">");
                        Text(auto.Url);
                        html.Append("</font></u>");
                        break;
                    case LineBreakInline br:
                        if (br.IsHard)
                        {
                            html.Append("<br>");
                            Plain.Append('\n');
                        }
                        else
                            Text(" ");
                        break;
                    case HtmlEntityInline entity:
                        Text(entity.Transcoded.ToString());
                        break;
                    case HtmlInline tag:
                        {
                            string t = new string(tag.Tag.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
                            if (t == "<br>" || t == "<br/>")
                            {
                                html.Append("<br>");
                                Plain.Append('\n');
                            }
                            else if (!t.StartsWith("<!--"))
                            {
                                owner.Warn(block, "raw HTML (" + tag.Tag + ") is not rendered, it is shown as text");
                                Text(tag.Tag);
                            }
                        }
                        break;
                    case TaskList _:
                        break;
                    case ContainerInline container:
                        WriteChildren(container);
                        break;
                    default:
                        Text(inline.ToString());
                        break;
                }
            }

            void Text(string text)
            {
                string collapsed = Reportman.Reporting.Markdown.Html.CollapseWhitespace(text);
                html.Append(Reportman.Reporting.Markdown.Html.Escape(collapsed, keepSpaces: true));
                Plain.Append(collapsed);
            }

            /// <summary>The text of inline content, without formatting.</summary>
            public static string PlainText(ContainerInline container)
            {
                var sb = new StringBuilder();
                Append(sb, container);
                return sb.ToString();
            }

            static void Append(StringBuilder sb, Inline inline)
            {
                switch (inline)
                {
                    case LiteralInline literal: sb.Append(literal.Content.ToString()); break;
                    case CodeInline code: sb.Append(code.Content); break;
                    case AutolinkInline auto: sb.Append(auto.Url); break;
                    case LineBreakInline _: sb.Append(' '); break;
                    case HtmlEntityInline entity: sb.Append(entity.Transcoded.ToString()); break;
                    case HtmlInline tag: sb.Append(tag.Tag); break;
                    case ContainerInline container:
                        foreach (Inline child in container)
                            Append(sb, child);
                        break;
                }
            }
        }
    }

    /// <summary>Text to the engine's HTML.</summary>
    internal static class Html
    {
        /// <summary>Escapes &amp;, &lt; and &gt;; without keepSpaces, runs of white space become one space.</summary>
        public static string Escape(string text, bool keepSpaces)
        {
            if (string.IsNullOrEmpty(text))
                return "";
            if (!keepSpaces)
                text = CollapseWhitespace(text);
            var sb = new StringBuilder(text.Length + 16);
            foreach (char c in text)
            {
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '\r': break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>Runs of spaces, tabs and line feeds become one space (the engine does not collapse them).</summary>
        public static string CollapseWhitespace(string text)
        {
            var sb = new StringBuilder(text.Length);
            bool space = false;
            foreach (char c in text)
            {
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
                {
                    if (!space)
                        sb.Append(' ');
                    space = true;
                }
                else
                {
                    sb.Append(c);
                    space = false;
                }
            }
            return sb.ToString();
        }

        /// <summary>"{{" would be evaluated as an expression by the engine: an empty span between the braces.</summary>
        public static string BreakBraces(string html)
        {
            if (html.IndexOf("{{", StringComparison.Ordinal) < 0)
                return html;
            var sb = new StringBuilder(html.Length + 32);
            for (int i = 0; i < html.Length; i++)
            {
                sb.Append(html[i]);
                if (html[i] == '{' && i + 1 < html.Length && html[i + 1] == '{')
                    sb.Append("<span></span>");
            }
            return sb.ToString();
        }
    }
}

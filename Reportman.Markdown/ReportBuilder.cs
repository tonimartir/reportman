using System;
using System.Collections.Generic;
using System.Text;
using Reportman.Drawing;
using Reportman.Reporting;

namespace Reportman.Markdown
{
    /// <summary>The font, size, style, color and alignment of a text item.</summary>
    internal struct TextStyle
    {
        public string FontWindows;
        public string FontLinux;
        public short Size;
        /// <summary>1 bold, 2 italic, 4 underline, 8 strike-out.</summary>
        public int Style;
        public int Color;
        public TextAlignType Align;

        public TextStyle With(short size, int style, int color, TextAlignType align)
        {
            TextStyle t = this;
            t.Size = size;
            t.Style = style;
            t.Color = color;
            t.Align = align;
            return t;
        }
    }

    /// <summary>
    /// The engine side: builds the report the renderer asks for. Every content section grows and shrinks with
    /// its content (AutoExpand and AutoContract, always both); sections are appended in document order; tables
    /// get their own subreport so their header row can repeat on every page.
    /// </summary>
    internal sealed class ReportBuilder
    {
        public const int Bold = 1, Italic = 2, Underline = 4, StrikeOut = 8;

        readonly DocumentSettings settings;
        SubReport body;
        bool bodyFirstUsed;
        int tableCount;

        public ReportBuilder(DocumentSettings settings)
        {
            this.settings = settings;
            Report = new Report();
            Report.CreateNew();
            Report.PageSize = PageSizeType.User;
            Report.CustomPageWidth = settings.PageWidth;
            Report.CustomPageHeight = settings.PageHeight;
            Report.PageOrientation = settings.Landscape ? OrientationType.Landscape : OrientationType.Portrait;
            Report.LeftMargin = settings.MarginLeft;
            Report.TopMargin = settings.MarginTop;
            Report.RightMargin = settings.MarginRight;
            Report.BottomMargin = settings.MarginBottom;
            Report.TwoPass = true; // PAGECOUNT is only known once every page is computed
            Report.AsyncExecution = false;
            Report.DocTitle = settings.Title;
            Report.DocAuthor = settings.Author;
            Report.DocSubject = settings.Subject;
            Report.DocKeywords = settings.Keywords;
            Report.DocCreationDate = settings.PdfDate;
            Report.DocModificationDate = settings.PdfDate;
            body = Report.SubReports[0];
            PrepareFirstDetail(body);
            var text = new TextStyle
            {
                FontWindows = settings.FontWindows,
                FontLinux = settings.FontLinux,
                Size = settings.FontSize,
                Style = 0,
                Color = settings.TextColor,
                Align = settings.Justify ? TextAlignType.Justify : TextAlignType.Left,
            };
            Body = text;
            var mono = text;
            mono.FontWindows = settings.MonoFontWindows;
            mono.FontLinux = settings.MonoFontLinux;
            mono.Size = (short)Math.Max(6, settings.FontSize - 1);
            mono.Align = TextAlignType.Left;
            Mono = mono;
        }

        public Report Report { get; }

        /// <summary>The body text style.</summary>
        public TextStyle Body { get; }

        /// <summary>The code style.</summary>
        public TextStyle Mono { get; }

        /// <summary>The width every section and item is laid out in (the layout ignores the right margin).</summary>
        public int ContentWidth => settings.ContentWidth;

        /// <summary>The monospaced family for the running platform, for HTML runs (they carry one face only).</summary>
        public string MonoFace => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? settings.MonoFontWindows : settings.MonoFontLinux;

        /// <summary>An approximate line height in twips, for the design height of items.</summary>
        public static int LineHeight(short size)
        {
            return (int)Math.Round(size * 20 * 1.25);
        }

        static void PrepareFirstDetail(SubReport sub)
        {
            Section first = sub.Sections[sub.FirstDetail];
            first.Height = 0;
            first.AutoExpand = true;
            first.AutoContract = true;
        }

        /// <summary>A new detail section at the end of the current body subreport.</summary>
        /// <param name="fixedHeight">-1 for a section that fits its content, else a fixed height (a spacer).</param>
        public Section NewSection(int fixedHeight = -1)
        {
            Section sec;
            if (!bodyFirstUsed)
            {
                sec = body.Sections[body.FirstDetail];
                bodyFirstUsed = true;
            }
            else
            {
                // AddDetail inserts before the first detail: move it after the last one (before any group footer).
                sec = body.AddDetail();
                body.Sections.Remove(sec);
                body.Sections.Insert(body.LastDetail + 1, sec);
            }
            sec.Width = ContentWidth;
            if (fixedHeight >= 0)
            {
                sec.Height = fixedHeight;
                sec.AutoExpand = false;
                sec.AutoContract = false;
            }
            else
            {
                sec.Height = 0;
                sec.AutoExpand = true;
                sec.AutoContract = true;
            }
            return sec;
        }

        /// <summary>An empty section of a fixed height.</summary>
        public Section Spacer(int height)
        {
            return NewSection(height);
        }

        /// <summary>
        /// Starts a table: a subreport of its own whose group header (the header row) repeats on every page.
        /// Returns the group header; rows are added with <see cref="NewSection"/>.
        /// </summary>
        public Section BeginTable()
        {
            body = Report.AddSubReport();
            PrepareFirstDetail(body);
            bodyFirstUsed = false;
            tableCount++;
            string group = "MDTABLE" + tableCount;
            Section header = body.AddGroup(group);
            header.PageRepeat = true;
            header.ChangeExpression = ""; // a constant: the group never breaks
            header.Width = ContentWidth;
            header.Height = 0;
            header.AutoExpand = true;
            header.AutoContract = true;
            foreach (Section s in body.Sections)
            {
                if (s.SectionType == SectionType.GroupFooter && s.GroupName == group)
                {
                    s.Width = ContentWidth;
                    s.Height = 0;
                    s.AutoExpand = true;
                    s.AutoContract = true;
                }
            }
            return header;
        }

        /// <summary>Ends a table: what follows goes into a new body subreport, on the same page.</summary>
        public void EndTable()
        {
            body = Report.AddSubReport();
            PrepareFirstDetail(body);
            bodyFirstUsed = false;
        }

        /// <summary>The page header, printed on every page.</summary>
        public Section PageHeader(int height)
        {
            Section sec = Report.SubReports[0].AddPageHeader();
            sec.Global = true;
            sec.Width = ContentWidth;
            sec.Height = height;
            sec.AutoExpand = false;
            sec.AutoContract = false;
            return sec;
        }

        /// <summary>The page footer, printed on every page, the last one too.</summary>
        public Section PageFooter(int height)
        {
            Section sec = Report.SubReports[0].AddPageFooter();
            sec.Global = true;
            sec.ForcePrint = true;
            sec.Width = ContentWidth;
            sec.Height = height;
            sec.AutoExpand = false;
            sec.AutoContract = false;
            return sec;
        }

        /// <summary>A text item whose text is HTML (the engine's subset), split across pages when it does not fit.</summary>
        /// <param name="multiPage">True for blocks that may continue on the next page (paragraphs, code); false for
        /// what must stay whole (headings, table cells: their borders are not repeated on a continuation page).</param>
        public ExpressionItem AddHtml(Section sec, string html, TextStyle style, int x, int y, int width, bool multiPage)
        {
            return AddExpression(sec, Literal(html), style, x, y, width, isHtml: true, multiPage: multiPage);
        }

        /// <summary>A text item with an expression (page numbers in headers and footers).</summary>
        public ExpressionItem AddExpression(Section sec, string expression, TextStyle style, int x, int y, int width, bool isHtml,
            bool multiPage = false)
        {
            var e = new ExpressionItem
            {
                Report = Report,
                Section = sec,
                PosX = x,
                PosY = y,
                Width = Math.Max(1, width),
                Height = LineHeight(style.Size),
                WFontName = style.FontWindows,
                LFontName = style.FontLinux,
                FontSize = style.Size,
                FontStyle = style.Style,
                FontColor = style.Color,
                Alignment = style.Align,
                VAlignment = TextAlignVerticalType.Top,
                WordWrap = true,
                CutText = false,
                Transparent = true,
                IsHtml = isHtml,
                MultiPage = multiPage,
                Type1Font = PDFFontType.Embedded,
                Expression = expression,
            };
            Report.GenerateNewName(e);
            sec.Components.Add(e);
            return e;
        }

        /// <summary>A fixed text (list markers).</summary>
        public LabelItem AddLabel(Section sec, string text, TextStyle style, int x, int y, int width)
        {
            var l = new LabelItem
            {
                Report = Report,
                Section = sec,
                PosX = x,
                PosY = y,
                Width = Math.Max(1, width),
                Height = LineHeight(style.Size),
                WFontName = style.FontWindows,
                LFontName = style.FontLinux,
                FontSize = style.Size,
                FontStyle = style.Style,
                FontColor = style.Color,
                Alignment = style.Align,
                VAlignment = TextAlignVerticalType.Top,
                WordWrap = false,
                CutText = false,
                Transparent = true,
                Type1Font = PDFFontType.Embedded,
            };
            Report.GenerateNewName(l);
            l.Text = text;
            sec.Components.Add(l);
            return l;
        }

        /// <summary>An embedded image drawn stretched into its box (the box keeps the image aspect).</summary>
        public ImageItem AddImage(Section sec, byte[] data, int x, int y, int width, int height)
        {
            var img = new ImageItem
            {
                Report = Report,
                Section = sec,
                PosX = x,
                PosY = y,
                Width = Math.Max(1, width),
                Height = Math.Max(1, height),
                DrawStyle = ImageDrawStyleType.Stretch,
                dpires = 96,
            };
            Report.GenerateNewName(img);
            img.StreamBase64 = Convert.ToBase64String(data);
            sec.Components.Add(img);
            return img;
        }

        /// <summary>
        /// A rectangle. With <see cref="PrintItemAlign.TopBottom"/> it takes the height of its section once the
        /// section is measured, without making it grow (backgrounds, cell borders, quote bars).
        /// </summary>
        public ShapeItem AddRectangle(Section sec, int x, int y, int width, int height, int? fill, int? pen, int penWidth,
            PrintItemAlign align)
        {
            var s = new ShapeItem
            {
                Report = Report,
                Section = sec,
                PosX = x,
                PosY = y,
                Width = Math.Max(1, width),
                Height = Math.Max(0, height),
                Shape = ShapeType.Rectangle,
                BrushStyle = fill.HasValue ? BrushType.Solid : BrushType.Clear,
                BrushColor = fill ?? 0xFFFFFF,
                PenStyle = pen.HasValue ? PenType.Solid : PenType.Clear,
                PenColor = pen ?? 0,
                PenWidth = penWidth,
                Align = align,
            };
            Report.GenerateNewName(s);
            sec.Components.Add(s);
            return s;
        }

        /// <summary>A horizontal line; its height is the pen width.</summary>
        public ShapeItem AddHorizontalLine(Section sec, int x, int y, int width, int color, int penWidth)
        {
            var s = new ShapeItem
            {
                Report = Report,
                Section = sec,
                PosX = x,
                PosY = y,
                Width = Math.Max(1, width),
                Height = penWidth,
                Shape = ShapeType.HorzLine,
                BrushStyle = BrushType.Clear,
                PenStyle = PenType.Solid,
                PenColor = color,
                PenWidth = penWidth,
            };
            Report.GenerateNewName(s);
            sec.Components.Add(s);
            return s;
        }

        /// <summary>
        /// A page number line: "{page}" and "{pages}" in a template. PAGECOUNT is only filled in when it is the
        /// whole expression of its own item, so a template with {pages} becomes two items side by side.
        /// </summary>
        /// <returns>A warning, or null.</returns>
        public string AddPageTemplate(Section sec, string template, TextStyle style, int y, TextAlignType align)
        {
            string warning = null;
            int at = template.IndexOf("{pages}", StringComparison.Ordinal);
            int w = ContentWidth;
            if (at < 0)
            {
                style.Align = align;
                AddExpression(sec, PageExpression(template), style, 0, y, w, isHtml: false);
                return null;
            }
            string before = template.Substring(0, at);
            string after = template.Substring(at + "{pages}".Length);
            if (after.Trim().Length > 0)
                warning = "text after {pages} in a header or footer is not supported, \"" + after + "\" was dropped";
            const int countWidth = 900;
            int split = align == TextAlignType.Center ? w / 2 : align == TextAlignType.Right ? w - countWidth : w / 3;
            // A right-aligned text loses its trailing space: the space before the page count is a gap instead.
            int gap = 0;
            if (before.Length > 0 && char.IsWhiteSpace(before[before.Length - 1]))
            {
                before = before.TrimEnd();
                gap = (int)Math.Round(style.Size * 20 * 0.3);
            }
            if (before.Length > 0)
            {
                TextStyle left = style;
                left.Align = TextAlignType.Right;
                AddExpression(sec, PageExpression(before), left, 0, y, split, isHtml: false);
            }
            TextStyle right = style;
            right.Align = TextAlignType.Left;
            AddExpression(sec, "PAGECOUNT", right, split + gap, y, Math.Min(countWidth, w - split - gap), isHtml: false);
            return warning;
        }

        /// <summary>The expression of a template with {page}: literals and STR(PAGE).</summary>
        static string PageExpression(string template)
        {
            var parts = new List<string>();
            int pos = 0;
            while (pos <= template.Length)
            {
                int at = template.IndexOf("{page}", pos, StringComparison.Ordinal);
                string literal = at < 0 ? template.Substring(pos) : template.Substring(pos, at - pos);
                if (literal.Length > 0)
                    parts.Add(Literal(literal));
                if (at < 0)
                    break;
                parts.Add("STR(PAGE)");
                pos = at + "{page}".Length;
            }
            return parts.Count == 0 ? "''" : string.Join("+", parts);
        }

        /// <summary>An expression string literal: quotes doubled. Line feeds may stay inside the quotes.</summary>
        public static string Literal(string text)
        {
            var sb = new StringBuilder(text.Length + 2);
            sb.Append('\'');
            foreach (char c in text)
            {
                if (c == '\'')
                    sb.Append('\'');
                sb.Append(c);
            }
            sb.Append('\'');
            return sb.ToString();
        }
    }
}

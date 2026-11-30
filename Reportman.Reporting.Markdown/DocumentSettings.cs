using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Reportman.Reporting.Markdown
{
    /// <summary>
    /// The look of the document, read from the front matter of the Markdown (the only place it comes from).
    /// Lengths are in twips (1440 per inch), colors are BGR integers as the engine stores them.
    /// </summary>
    public sealed class DocumentSettings
    {
        /// <summary>Twips per inch.</summary>
        public const int TwipsPerInch = 1440;

        /// <summary>PDF title.</summary>
        public string Title { get; set; } = "";
        /// <summary>PDF author.</summary>
        public string Author { get; set; } = "";
        /// <summary>PDF subject.</summary>
        public string Subject { get; set; } = "";
        /// <summary>PDF keywords.</summary>
        public string Keywords { get; set; } = "";
        /// <summary>PDF creation and modification date; a fixed date by default so the output is deterministic.</summary>
        public DateTime Date { get; set; } = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>Page width in twips, portrait (A4 by default).</summary>
        public int PageWidth { get; set; } = 11906;
        /// <summary>Page height in twips, portrait (A4 by default).</summary>
        public int PageHeight { get; set; } = 16838;
        /// <summary>True to turn the page.</summary>
        public bool Landscape { get; set; }

        /// <summary>Top margin in twips.</summary>
        public int MarginTop { get; set; } = 1134;
        /// <summary>Right margin in twips.</summary>
        public int MarginRight { get; set; } = 1134;
        /// <summary>Bottom margin in twips.</summary>
        public int MarginBottom { get; set; } = 1134;
        /// <summary>Left margin in twips.</summary>
        public int MarginLeft { get; set; } = 1134;

        /// <summary>Body font for Windows (and macOS).</summary>
        public string FontWindows { get; set; } = "Arial";
        /// <summary>Body font for Linux.</summary>
        public string FontLinux { get; set; } = "Liberation Sans";
        /// <summary>Body font size in points.</summary>
        public short FontSize { get; set; } = 10;
        /// <summary>Monospaced font for Windows (and macOS).</summary>
        public string MonoFontWindows { get; set; } = "Courier New";
        /// <summary>Monospaced font for Linux.</summary>
        public string MonoFontLinux { get; set; } = "Liberation Mono";

        /// <summary>Text color (BGR).</summary>
        public int TextColor { get; set; } = 0x222222;
        /// <summary>Headings, links and table header color (BGR).</summary>
        public int AccentColor { get; set; } = Colors.FromRgb(0x1F, 0x4E, 0x79);
        /// <summary>True to justify paragraphs.</summary>
        public bool Justify { get; set; }

        /// <summary>Text at the top of every page ({page} and {pages} allowed), empty for none.</summary>
        public string Header { get; set; } = "";
        /// <summary>Image at the top left of every page, empty for none.</summary>
        public string Logo { get; set; } = "";
        /// <summary>Text at the bottom of every page ({page} and {pages} allowed), empty for none.</summary>
        public string Footer { get; set; } = "{page} / {pages}";

        /// <summary>Page width once the orientation is applied.</summary>
        public int EffectivePageWidth => Landscape ? PageHeight : PageWidth;
        /// <summary>Page height once the orientation is applied.</summary>
        public int EffectivePageHeight => Landscape ? PageWidth : PageHeight;
        /// <summary>Width available for the content.</summary>
        public int ContentWidth => EffectivePageWidth - MarginLeft - MarginRight;
        /// <summary>Height available for the content (headers and footers included).</summary>
        public int ContentHeight => EffectivePageHeight - MarginTop - MarginBottom;

        /// <summary>The date as a PDF date ("D:YYYYMMDDHHmmSSZ").</summary>
        public string PdfDate => "D:" + Date.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + "Z";
    }

    /// <summary>Colors as the engine stores them: 0x00BBGGRR.</summary>
    public static class Colors
    {
        /// <summary>The engine integer of an RGB color.</summary>
        public static int FromRgb(int r, int g, int b)
        {
            return (r & 0xFF) | ((g & 0xFF) << 8) | ((b & 0xFF) << 16);
        }

        /// <summary>The "#RRGGBB" text of an engine color.</summary>
        public static string ToHtml(int bgr)
        {
            int r = bgr & 0xFF, g = (bgr >> 8) & 0xFF, b = (bgr >> 16) & 0xFF;
            return "#" + r.ToString("X2", CultureInfo.InvariantCulture) + g.ToString("X2", CultureInfo.InvariantCulture)
                + b.ToString("X2", CultureInfo.InvariantCulture);
        }

        /// <summary>Parses "#RRGGBB" or "#RGB".</summary>
        public static bool TryParse(string text, out int bgr)
        {
            bgr = 0;
            if (string.IsNullOrEmpty(text) || text[0] != '#')
                return false;
            string hex = text.Substring(1);
            if (hex.Length == 3)
                hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
                return false;
            bgr = FromRgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            return true;
        }

        /// <summary>A color mixed with white: 0 gives the color, 1 gives white.</summary>
        public static int Tint(int bgr, double toWhite)
        {
            int r = bgr & 0xFF, g = (bgr >> 8) & 0xFF, b = (bgr >> 16) & 0xFF;
            int Mix(int c) => (int)Math.Round(c + (255 - c) * toWhite);
            return FromRgb(Mix(r), Mix(g), Mix(b));
        }
    }

    /// <summary>Lengths with units ("2cm", "20mm", "1in", "72pt") to twips.</summary>
    public static class Lengths
    {
        /// <summary>Parses a length with its unit.</summary>
        public static bool TryParse(string text, out int twips)
        {
            twips = 0;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            string t = text.Trim().ToLowerInvariant();
            double factor;
            if (t.EndsWith("mm")) factor = 1440.0 / 25.4;
            else if (t.EndsWith("cm")) factor = 1440.0 / 2.54;
            else if (t.EndsWith("in")) factor = 1440.0;
            else if (t.EndsWith("pt")) factor = 20.0;
            else return false;
            string number = t.Substring(0, t.Length - 2).Trim().Replace(',', '.');
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value < 0)
                return false;
            twips = (int)Math.Round(value * factor);
            return true;
        }
    }

    /// <summary>
    /// The front matter: an optional block at the very top, between two lines "---", with one "key: value" per
    /// line. Our own strict reader (no YAML library): values may be quoted, "#" starts a comment outside quotes.
    /// </summary>
    internal static class FrontMatter
    {
        static readonly Dictionary<string, (int Width, int Height)> PageSizes =
            new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
            {
                ["A3"] = (16838, 23811),
                ["A4"] = (11906, 16838),
                ["A5"] = (8391, 11906),
                ["Letter"] = (12240, 15840),
                ["Legal"] = (12240, 20160),
            };

        /// <summary>
        /// Reads the front matter and returns the body with the front matter lines blanked (so that line numbers
        /// of the body are those of the file).
        /// </summary>
        public static DocumentSettings Parse(string markdown, List<MarkdownWarning> warnings, out string body)
        {
            var settings = new DocumentSettings();
            string text = (markdown ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Length > 0 && text[0] == '﻿')
                text = text.Substring(1);
            body = text;
            string[] lines = text.Split('\n');
            if (lines.Length == 0 || lines[0].TrimEnd() != "---")
                return settings;
            int end = -1;
            for (int i = 1; i < lines.Length; i++)
            {
                string l = lines[i].TrimEnd();
                if (l == "---" || l == "...")
                {
                    end = i;
                    break;
                }
            }
            if (end < 0)
                return settings; // a "---" with no closing line is a thematic break, not a front matter
            for (int i = 1; i < end; i++)
                ReadLine(settings, lines[i], i + 1, warnings);
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    sb.Append('\n');
                if (i > end)
                    sb.Append(lines[i]);
            }
            body = sb.ToString();
            return settings;
        }

        static void ReadLine(DocumentSettings s, string raw, int line, List<MarkdownWarning> warnings)
        {
            string l = raw.Trim();
            if (l.Length == 0 || l[0] == '#')
                return;
            int colon = l.IndexOf(':');
            if (colon <= 0)
                throw new MarkdownFormatException(line, "front matter lines are \"key: value\", found \"" + l + "\"");
            string key = l.Substring(0, colon).Trim().ToLowerInvariant();
            string value = Value(l.Substring(colon + 1), line);
            switch (key)
            {
                case "title": s.Title = value; break;
                case "author": s.Author = value; break;
                case "subject": s.Subject = value; break;
                case "keywords": s.Keywords = value; break;
                case "date":
                    if (!DateTime.TryParse(value, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime d))
                        throw new MarkdownFormatException(line, "date must be a date such as 2026-11-30, found \"" + value + "\"");
                    s.Date = d;
                    break;
                case "page":
                    ReadPage(s, value, line);
                    break;
                case "orientation":
                    if (value.Equals("portrait", StringComparison.OrdinalIgnoreCase)) s.Landscape = false;
                    else if (value.Equals("landscape", StringComparison.OrdinalIgnoreCase)) s.Landscape = true;
                    else throw new MarkdownFormatException(line, "orientation is portrait or landscape, found \"" + value + "\"");
                    break;
                case "margin":
                    {
                        int m = Length(value, line, key);
                        s.MarginTop = s.MarginRight = s.MarginBottom = s.MarginLeft = m;
                    }
                    break;
                case "margin-top": s.MarginTop = Length(value, line, key); break;
                case "margin-right": s.MarginRight = Length(value, line, key); break;
                case "margin-bottom": s.MarginBottom = Length(value, line, key); break;
                case "margin-left": s.MarginLeft = Length(value, line, key); break;
                case "font":
                    if (value.Length == 0)
                        throw new MarkdownFormatException(line, "font needs a font family name");
                    s.FontWindows = s.FontLinux = value;
                    break;
                case "mono-font":
                    if (value.Length == 0)
                        throw new MarkdownFormatException(line, "mono-font needs a font family name");
                    s.MonoFontWindows = s.MonoFontLinux = value;
                    break;
                case "font-size":
                    {
                        string v = value.EndsWith("pt", StringComparison.OrdinalIgnoreCase) ? value.Substring(0, value.Length - 2).Trim() : value;
                        if (!short.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out short size) || size < 5 || size > 72)
                            throw new MarkdownFormatException(line, "font-size is a whole number of points between 5 and 72, found \"" + value + "\"");
                        s.FontSize = size;
                    }
                    break;
                case "accent-color":
                    {
                        if (!Colors.TryParse(value, out int c))
                            throw new MarkdownFormatException(line, "accent-color is #RRGGBB or #RGB, found \"" + value + "\"");
                        s.AccentColor = c;
                    }
                    break;
                case "text-color":
                    {
                        if (!Colors.TryParse(value, out int c))
                            throw new MarkdownFormatException(line, "text-color is #RRGGBB or #RGB, found \"" + value + "\"");
                        s.TextColor = c;
                    }
                    break;
                case "align":
                    if (value.Equals("left", StringComparison.OrdinalIgnoreCase)) s.Justify = false;
                    else if (value.Equals("justify", StringComparison.OrdinalIgnoreCase)) s.Justify = true;
                    else throw new MarkdownFormatException(line, "align is left or justify, found \"" + value + "\"");
                    break;
                case "header":
                    s.Header = IsNone(value) ? "" : value;
                    break;
                case "footer":
                    s.Footer = IsNone(value) ? "" : value;
                    break;
                case "logo":
                    s.Logo = IsNone(value) ? "" : value;
                    break;
                default:
                    warnings.Add(new MarkdownWarning(line, "unknown front matter key \"" + key + "\", ignored"));
                    break;
            }
        }

        static bool IsNone(string value)
        {
            return value.Length == 0 || value.Equals("none", StringComparison.OrdinalIgnoreCase);
        }

        static void ReadPage(DocumentSettings s, string value, int line)
        {
            if (PageSizes.TryGetValue(value, out var size))
            {
                s.PageWidth = size.Width;
                s.PageHeight = size.Height;
                return;
            }
            string[] parts = value.ToLowerInvariant().Split('x');
            if (parts.Length == 2 && Lengths.TryParse(parts[0], out int w) && Lengths.TryParse(parts[1], out int h)
                && w >= 1440 && h >= 1440)
            {
                s.PageWidth = w;
                s.PageHeight = h;
                return;
            }
            throw new MarkdownFormatException(line, "page is A3, A4, A5, Letter, Legal or a size such as 210mm x 297mm, found \"" + value + "\"");
        }

        static int Length(string value, int line, string key)
        {
            if (!Lengths.TryParse(value, out int twips))
                throw new MarkdownFormatException(line, key + " is a length with its unit (mm, cm, in, pt), found \"" + value + "\"");
            return twips;
        }

        /// <summary>The value: quoted ("…" or '…') or bare, with a trailing comment removed from bare values.</summary>
        static string Value(string raw, int line)
        {
            string v = raw.Trim();
            if (v.Length > 0 && (v[0] == '"' || v[0] == '\''))
            {
                char q = v[0];
                var sb = new StringBuilder();
                int i = 1;
                for (; i < v.Length; i++)
                {
                    char c = v[i];
                    if (q == '"' && c == '\\' && i + 1 < v.Length)
                    {
                        char n = v[++i];
                        sb.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
                        continue;
                    }
                    if (c == q)
                    {
                        if (q == '\'' && i + 1 < v.Length && v[i + 1] == '\'')
                        {
                            sb.Append('\'');
                            i++;
                            continue;
                        }
                        break;
                    }
                    sb.Append(c);
                }
                if (i >= v.Length)
                    throw new MarkdownFormatException(line, "unclosed quote in the front matter");
                string rest = v.Substring(i + 1).Trim();
                if (rest.Length > 0 && rest[0] != '#')
                    throw new MarkdownFormatException(line, "unexpected text after the quoted value: \"" + rest + "\"");
                return sb.ToString();
            }
            int hash = v.IndexOf(" #", StringComparison.Ordinal);
            if (hash >= 0)
                v = v.Substring(0, hash).TrimEnd();
            return v;
        }
    }
}

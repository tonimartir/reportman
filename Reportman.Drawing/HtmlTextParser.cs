using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace Reportman.Drawing
{
    /// <summary>The horizontal alignment that a paragraph of an HTML text says it has.</summary>
    public enum HtmlTextAlign
    {
        /// <summary>It says none: the one of the item.</summary>
        None,
        /// <summary>To the left (justify too: the HTML texts are not justified).</summary>
        Left,
        /// <summary>Centered.</summary>
        Center,
        /// <summary>To the right.</summary>
        Right,
        /// <summary>To the left, or to the right when the item is written from right to left.</summary>
        Start,
        /// <summary>To the right, or to the left when the item is written from right to left.</summary>
        End
    }

    /// <summary>
    /// A contiguous span of text together with the formatting (bold, italic, underline,
    /// strike-out, font family, font size, color and background) that applies to it, produced when
    /// parsing an HTML fragment into styled runs.
    /// </summary>
    public class HtmlFormatRun
    {
        /// <summary>The text content covered by this formatting run.</summary>
        public string Text;
        /// <summary>Whether the text in this run is rendered bold.</summary>
        public bool Bold;
        /// <summary>Whether the text in this run is rendered italic.</summary>
        public bool Italic;
        /// <summary>Whether the text in this run is underlined.</summary>
        public bool Underline;
        /// <summary>Whether the text in this run has a strike-through line.</summary>
        public bool StrikeOut;
        /// <summary>The font family applied to this run.</summary>
        public string FontFamily;
        /// <summary>The font size, in points, applied to this run; only meaningful when <see cref="HasFontSize"/> is true.</summary>
        public float FontSize;

        /// <summary>
        /// Whether an explicit font size was set for this run, so the caller knows when to
        /// override the default size.
        /// </summary>
        public bool HasFontSize;

        /// <summary>The text color as a BGR integer (Win32/TColor layout); only meaningful when <see cref="HasColor"/> is true.</summary>
        public int Color;
        /// <summary>Whether an explicit text color was set for this run.</summary>
        public bool HasColor;

        /// <summary>The color behind the text as a BGR integer; only meaningful when <see cref="HasBackColor"/> is true.</summary>
        public int BackColor;
        /// <summary>Whether the text of this run has a color behind it.</summary>
        public bool HasBackColor;

        /// <summary>The alignment of the paragraph of this run.</summary>
        public HtmlTextAlign Align;

        /// <summary>Creates a copy of this run carrying the same text and formatting attributes.</summary>
        /// <returns>A new <see cref="HtmlFormatRun"/> with identical values.</returns>
        public HtmlFormatRun Clone()
        {
            return new HtmlFormatRun
            {
                Text = this.Text,
                Bold = this.Bold,
                Italic = this.Italic,
                Underline = this.Underline,
                StrikeOut = this.StrikeOut,
                FontFamily = this.FontFamily,
                FontSize = this.FontSize,
                HasFontSize = this.HasFontSize,
                Color = this.Color,
                HasColor = this.HasColor,
                BackColor = this.BackColor,
                HasBackColor = this.HasBackColor,
                Align = this.Align
            };
        }
    }

    /// <summary>
    /// Parses a supported subset of HTML markup into a list of styled <see cref="HtmlFormatRun"/>
    /// segments, sanitizing and normalizing the input and resolving inline tags such as
    /// b/i/u/s, span and legacy font into bold, italic, font family, size, color and background attributes.
    /// Lists, headings, links and tables are printed as lines of text (see <see cref="HtmlBlockRewriter"/>).
    /// </summary>
    public static class HtmlTextParser
    {
        private static readonly Regex TagRegex = new Regex(@"<(/?)(\w+)([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex StyleAttribute = AttributeRegex("style");
        private static readonly Regex FaceAttribute = AttributeRegex("face");
        private static readonly Regex ColorAttribute = AttributeRegex("color");
        private static readonly Regex FontFamilyProperty = StylePropertyRegex("font-family");
        private static readonly Regex FontSizeProperty = StylePropertyRegex("font-size");
        private static readonly Regex ColorProperty = StylePropertyRegex("color");
        private static readonly Regex TextAlignProperty = StylePropertyRegex("text-align");
        private static readonly Regex AlignAttribute = AttributeRegex("align");
        private static readonly Regex BackgroundProperty = StylePropertyRegex("background(?:-color)?");
        // The parts of the value of background: colors, images, positions...
        private static readonly Regex BackgroundPartRegex = new Regex(@"[^\s(]+(?:\([^)]*\))?", RegexOptions.Compiled);
        private static readonly Regex SizeRegex = new Regex(@"^(\d*\.?\d+)\s*(pt|px)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ColorFunctionRegex = new Regex(@"^(rgb|hsl)a?\(([^)]*)\)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NonBreakingSpaceRegex = new Regex("&(nbsp|#160|#xa0);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex MetaCharsetRegex = new Regex(@"<meta\b[^>]*(charset\s*=|http-equiv\s*=\s*[""']?content-type[""']?)[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // The sizes of the CSS keywords, in points, for the usual medium size of 16 pixels
        private static readonly Dictionary<string, float> KeywordSizes = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { "xx-small", 6.75f }, { "x-small", 7.5f }, { "small", 9.75f }, { "medium", 12f },
            { "large", 13.5f }, { "x-large", 18f }, { "xx-large", 24f }
        };

        // Names that are not a font: the text keeps the one it had
        private static readonly HashSet<string> GenericFontFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "serif", "sans-serif", "monospace", "cursive", "fantasy", "system-ui", "inherit", "initial", "unset"
        };

        private sealed class HtmlCharsetEncodingProvider : EncodingProvider
        {
            public override Encoding GetEncoding(string name)
            {
                if (string.Equals(name, "iso-2022-cn", StringComparison.OrdinalIgnoreCase))
                {
                    return Encoding.UTF8;
                }

                return null;
            }

            public override Encoding GetEncoding(int codepage)
            {
                return null;
            }
        }

        static HtmlTextParser()
        {
            // The HTML arrives here already decoded as a .NET string. This alias only
            // prevents AngleSharp from failing when it sees an unsupported charset name.
            Encoding.RegisterProvider(new HtmlCharsetEncodingProvider());
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        /// <summary>
        /// Parses an HTML fragment into an ordered list of styled runs, sanitizing the input and
        /// resolving inline tags (b/i/u/s, span, legacy font) into per-run bold, italic, underline,
        /// strike-out, font family, size, color and background attributes. Consecutive runs sharing the same
        /// style are merged.
        /// </summary>
        /// <param name="htmlText">The HTML fragment to parse.</param>
        /// <param name="defaultFontFamily">The font family applied to text that carries no explicit font.</param>
        /// <returns>The styled runs in document order; an empty list when the input is null or empty.</returns>
        public static List<HtmlFormatRun> Parse(string htmlText, string defaultFontFamily = "")
        {
            var runs = new List<HtmlFormatRun>();

            if (string.IsNullOrEmpty(htmlText))
                return runs;

            // Normalize broken incoming HTML into the supported subset, but fall back to
            // the original fragment if the preprocessing pipeline cannot handle it.
            string preprocessedHtml = NormalizeSupportedHtml(htmlText);

            // Normalize line endings
            string normalizedHtml = preprocessedHtml.Replace("\r\n", "\n").Replace("\r", "\n");

            var currentRun = new HtmlFormatRun
            {
                Text = "",
                Bold = false,
                Italic = false,
                Underline = false,
                StrikeOut = false,
                FontFamily = defaultFontFamily,
                FontSize = 0,
                HasFontSize = false,
                Color = 0,
                HasColor = false
            };

            int lastIndex = 0;
            var matches = TagRegex.Matches(normalizedHtml);

            // The format outside each open tag, to go back to it when the tag closes
            var openTags = new Stack<KeyValuePair<string, HtmlFormatRun>>();

            void AddSpecialText(string text)
            {
                var runToAdd = currentRun.Clone();
                runToAdd.Text = text;
                runs.Add(runToAdd);
            }

            foreach (Match match in matches)
            {
                // Add text before the tag
                if (match.Index > lastIndex)
                {
                    string textPart = normalizedHtml.Substring(lastIndex, match.Index - lastIndex);
                    // Decode common HTML entities
                    textPart = DecodeHtmlEntities(textPart);
                    if (!string.IsNullOrEmpty(textPart))
                    {
                        var runToAdd = currentRun.Clone();
                        runToAdd.Text = textPart;
                        runs.Add(runToAdd);
                    }
                }

                // Process the tag
                bool isClosing = match.Groups[1].Value == "/";
                string tagName = match.Groups[2].Value.ToLowerInvariant();
                string tagAttributes = match.Groups[3].Value;

                if (!isClosing)
                {
                    if (tagName == "br")
                    {
                        AddSpecialText("\n");
                    }
                    else
                    {
                        openTags.Push(new KeyValuePair<string, HtmlFormatRun>(tagName, currentRun.Clone()));
                        ApplyFormat(currentRun, tagName, tagAttributes);
                    }
                }
                else
                {
                    if (openTags.Any(tag => tag.Key == tagName))
                    {
                        KeyValuePair<string, HtmlFormatRun> openTag;
                        do
                        {
                            openTag = openTags.Pop();
                        }
                        while (openTag.Key != tagName);
                        currentRun = openTag.Value;
                    }
                    switch (tagName)
                    {
                        case "p":
                        case "div":
                        case "tr":
                            AddSpecialText("\n");
                            break;
                        case "td":
                        case "th":
                            AddSpecialText(" ");
                            break;
                    }
                }

                lastIndex = match.Index + match.Length;
            }

            // Add remaining text
            if (lastIndex < normalizedHtml.Length)
            {
                string textPart = normalizedHtml.Substring(lastIndex);
                textPart = DecodeHtmlEntities(textPart);
                if (!string.IsNullOrEmpty(textPart))
                {
                    var runToAdd = currentRun.Clone();
                    runToAdd.Text = textPart;
                    runs.Add(runToAdd);
                }
            }

            return MergeConsecutiveRunsWithSameStyle(runs);
        }

        private static void ApplyFormat(HtmlFormatRun run, string tagName, string attributes)
        {
            switch (tagName)
            {
                case "b":
                case "strong":
                    run.Bold = true;
                    break;
                case "i":
                case "em":
                    run.Italic = true;
                    break;
                case "u":
                    run.Underline = true;
                    break;
                case "s":
                case "del":
                case "strike":
                    run.StrikeOut = true;
                    break;
            }

            string style = GetValue(StyleAttribute, attributes);
            string family = ParseFontFamily(GetValue(FontFamilyProperty, style));
            float size = ParseFontSize(GetValue(FontSizeProperty, style));
            if (tagName == "font") // Legacy <font face="Arial" size="3"> support
            {
                if (family.Length == 0)
                    family = ParseFontFamily(GetValue(FaceAttribute, attributes));
                if (size <= 0)
                    size = ExtractLegacyFontSize(attributes);
            }

            if (family.Length > 0)
                run.FontFamily = family;
            if (size > 0)
            {
                run.FontSize = size;
                run.HasFontSize = true;
            }
            if (TryParseColor(GetValue(ColorProperty, style), out int color) ||
                TryParseColor(GetValue(ColorAttribute, attributes), out color))
            {
                run.Color = color;
                run.HasColor = true;
            }
            if (TryParseBackground(GetValue(BackgroundProperty, style), out int backColor))
            {
                run.BackColor = backColor;
                run.HasBackColor = true;
            }

            // Only the lines have it (see HtmlBlockRewriter)
            if (tagName == "p" || tagName == "div")
            {
                HtmlTextAlign align = ParseTextAlign(GetValue(AlignAttribute, attributes));
                if (align != HtmlTextAlign.None)
                    run.Align = align;
            }
        }

        private static List<HtmlFormatRun> MergeConsecutiveRunsWithSameStyle(List<HtmlFormatRun> runs)
        {
            if (runs.Count <= 1) return runs;

            var merged = new List<HtmlFormatRun>();
            var current = runs[0];

            for (int i = 1; i < runs.Count; i++)
            {
                var next = runs[i];
                if (current.Bold == next.Bold &&
                    current.Italic == next.Italic &&
                    current.Underline == next.Underline &&
                    current.StrikeOut == next.StrikeOut &&
                    current.FontFamily == next.FontFamily &&
                    current.FontSize == next.FontSize &&
                    current.HasFontSize == next.HasFontSize &&
                    current.Color == next.Color &&
                    current.HasColor == next.HasColor &&
                    current.BackColor == next.BackColor &&
                    current.HasBackColor == next.HasBackColor &&
                    current.Align == next.Align)
                {
                    current.Text += next.Text;
                }
                else
                {
                    merged.Add(current);
                    current = next;
                }
            }
            merged.Add(current);

            return merged;
        }

        private static string NormalizeSupportedHtml(string htmlText)
        {
            if (string.IsNullOrWhiteSpace(htmlText) || htmlText.IndexOf('<') < 0)
            {
                return htmlText;
            }

            try
            {
                string htmlWithoutCharsetDeclarations = MetaCharsetRegex.Replace(htmlText, string.Empty);
                var parser = new HtmlParser();
                var document = parser.ParseDocument(htmlWithoutCharsetDeclarations);
                HtmlBlockRewriter.Rewrite(document);
                string normalizedHtml = document.Body?.InnerHtml;

                if (string.IsNullOrEmpty(normalizedHtml))
                {
                    normalizedHtml = document.DocumentElement?.InnerHtml;
                }

                if (string.IsNullOrEmpty(normalizedHtml))
                {
                    normalizedHtml = htmlText;
                }

                var sanitizer = CreateSupportedHtmlSanitizer();
                return sanitizer.Sanitize(normalizedHtml);
            }
            catch
            {
                return htmlText;
            }
        }

        private static HtmlSanitizer CreateSupportedHtmlSanitizer()
        {
            var sanitizer = new HtmlSanitizer();

            sanitizer.AllowedTags.Clear();
            foreach (string tag in new[]
            {
                "b", "strong", "i", "em", "u", "s", "del", "strike",
                "span", "font", "br", "p", "div",
                "table", "tbody", "thead", "tfoot", "tr", "td", "th"
            })
            {
                sanitizer.AllowedTags.Add(tag);
            }

            sanitizer.AllowedAttributes.Clear();
            foreach (string attribute in new[]
            {
                "style", "face", "size", "color", "align", "colspan", "rowspan"
            })
            {
                sanitizer.AllowedAttributes.Add(attribute);
            }

            sanitizer.AllowedCssProperties.Clear();
            foreach (string cssProperty in new[]
            {
                "color", "background-color", "font-family", "font-size"
            })
            {
                sanitizer.AllowedCssProperties.Add(cssProperty);
            }

            return sanitizer;
        }

        private static Regex AttributeRegex(string name)
        {
            return new Regex(@"(?<![-\w])" + name + @"\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s>]+))",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }

        private static Regex StylePropertyRegex(string name)
        {
            return new Regex(@"(?:^|;)\s*" + name + @"\s*:\s*(?<value>[^;!]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }

        private static string GetValue(Regex regex, string text)
        {
            // The last declaration of a property is the one in force, as in CSS
            var matches = regex.Matches(text);
            return matches.Count == 0 ? string.Empty : DecodeHtmlEntities(matches[matches.Count - 1].Groups["value"].Value).Trim();
        }

        /// <summary>
        /// Takes out of a style the declarations that say nothing here (a relative size, a generic font,
        /// an inherited color), for them not to hide the ones of its container when both are joined.
        /// </summary>
        internal static string RemoveUnknownFormat(string style)
        {
            if (ParseFontFamily(GetValue(FontFamilyProperty, style)).Length == 0)
                style = FontFamilyProperty.Replace(style, string.Empty);
            if (ParseFontSize(GetValue(FontSizeProperty, style)) <= 0)
                style = FontSizeProperty.Replace(style, string.Empty);
            if (!TryParseColor(GetValue(ColorProperty, style), out _))
                style = ColorProperty.Replace(style, string.Empty);
            return style;
        }

        /// <summary>
        /// The color behind a text as a single background-color declaration, or none: the last one that
        /// says a color is the one in force. A transparent one, an image or a value that is not known say
        /// nothing here: the text keeps the background of its container.
        /// </summary>
        internal static string NormalizeBackground(string style)
        {
            string color = string.Empty;
            foreach (Match match in BackgroundProperty.Matches(style))
            {
                if (TryParseBackground(DecodeHtmlEntities(match.Groups["value"].Value).Trim(), out int bgr))
                    color = ToHtmlColor(bgr);
            }
            style = BackgroundProperty.Replace(style, string.Empty);
            return color.Length == 0 ? style : style.Length == 0 ? "background-color:" + color : style + ";background-color:" + color;
        }

        /// <summary>
        /// The alignment that a style says, or the align attribute when it says none. Of several
        /// declarations, the last one with a known value is the one in force.
        /// </summary>
        internal static HtmlTextAlign GetTextAlign(string style, string attribute)
        {
            HtmlTextAlign align = HtmlTextAlign.None;
            foreach (Match match in TextAlignProperty.Matches(style))
            {
                HtmlTextAlign value = ParseTextAlign(match.Groups["value"].Value);
                if (value != HtmlTextAlign.None)
                    align = value;
            }
            return align != HtmlTextAlign.None ? align : ParseTextAlign(attribute);
        }

        /// <summary>A style with an alignment and no other, or without any.</summary>
        internal static string SetTextAlign(string style, HtmlTextAlign align)
        {
            style = TextAlignProperty.Replace(style, string.Empty);
            if (align == HtmlTextAlign.None)
                return style;
            return (style.Length == 0 ? string.Empty : style + ";") + "text-align:" + ToHtmlAlign(align);
        }

        /// <summary>The alignment of a paragraph as HTML writes it.</summary>
        /// <param name="align">The alignment.</param>
        /// <returns>The value of text-align.</returns>
        public static string ToHtmlAlign(HtmlTextAlign align)
        {
            return align.ToString().ToLowerInvariant();
        }

        private static HtmlTextAlign ParseTextAlign(string value)
        {
            switch ((value ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "left":
                case "justify":
                    return HtmlTextAlign.Left;
                case "center":
                    return HtmlTextAlign.Center;
                case "right":
                    return HtmlTextAlign.Right;
                case "start":
                    return HtmlTextAlign.Start;
                case "end":
                    return HtmlTextAlign.End;
                default:
                    return HtmlTextAlign.None;
            }
        }

        /// <summary>A color of a run as HTML writes it.</summary>
        /// <param name="bgr">The color as a BGR integer.</param>
        /// <returns>The color as #RRGGBB.</returns>
        public static string ToHtmlColor(int bgr)
        {
            return "#" + (((bgr & 0xFF) << 16) | (bgr & 0xFF00) | ((bgr >> 16) & 0xFF)).ToString("X6", CultureInfo.InvariantCulture);
        }

        private static bool TryParseBackground(string value, out int color)
        {
            if (TryParseOpaqueColor(value, out color))
                return true;
            foreach (Match part in BackgroundPartRegex.Matches(value))
            {
                if (TryParseOpaqueColor(part.Value, out color))
                    return true;
            }
            return false;
        }

        private static bool TryParseOpaqueColor(string value, out int color)
        {
            // #RGBA and #RRGGBBAA with no opacity
            if (value.Length > 0 && value[0] == '#' &&
                ((value.Length == 5 && value[4] == '0') || (value.Length == 9 && value.EndsWith("00", StringComparison.Ordinal))))
            {
                color = 0;
                return false;
            }
            return TryParseColor(value, out color);
        }

        private static string ParseFontFamily(string families)
        {
            foreach (string family in families.Split(','))
            {
                string name = family.Trim(' ', '"', '\'');
                if (name.Length > 0 && !GenericFontFamilies.Contains(name))
                    return name;
            }
            return string.Empty;
        }

        private static float ParseFontSize(string value)
        {
            if (KeywordSizes.TryGetValue(value, out float size))
                return size;
            // Sizes relative to the one of the item (em, %) are not known here: the text keeps its size.
            // A pixel is a point, as it has always been in the reports and in the Delphi engine.
            var match = SizeRegex.Match(value.Trim('\''));
            if (!match.Success || !float.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out size))
                return 0f;
            return size;
        }

        private static bool TryParseColor(string value, out int color)
        {
            color = 0;
            if (value.Length == 0)
                return false;

            if (value[0] == '#')
                return TryParseHexColor(value.Substring(1), out color);

            var function = ColorFunctionRegex.Match(value);
            if (function.Success)
                return TryParseColorFunction(function.Groups[1].Value, function.Groups[2].Value, out color);

            var named = System.Drawing.Color.FromName(value.ToLowerInvariant().Replace("grey", "gray"));
            if (!named.IsKnownColor || named.IsSystemColor || named.A == 0)
                return false;
            color = ToBgr(named.R, named.G, named.B);
            return true;
        }

        private static bool TryParseHexColor(string digits, out int color)
        {
            color = 0;
            if (digits.Length == 3 || digits.Length == 4)
                digits = string.Concat(digits.Select(digit => new string(digit, 2)));
            if ((digits.Length != 6 && digits.Length != 8) ||
                !int.TryParse(digits.Substring(0, 6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
                return false;
            color = ToBgr(rgb >> 16, (rgb >> 8) & 0xFF, rgb & 0xFF);
            return true;
        }

        private static bool TryParseColorFunction(string name, string arguments, out int color)
        {
            color = 0;
            bool hsl = string.Equals(name, "hsl", StringComparison.OrdinalIgnoreCase);
            var values = new List<double>();
            foreach (string argument in arguments.Split(new[] { ',', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                bool percent = argument.EndsWith("%", StringComparison.Ordinal);
                string number = percent ? argument.TrimEnd('%') : argument.Replace("deg", string.Empty);
                if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    return false;
                // Only the red, green and blue of rgb go from 0 to 255: not the opacity, nor hsl
                values.Add(!percent ? value : hsl || values.Count >= 3 ? value / 100 : value * 255 / 100);
            }
            // The fourth value is the opacity: a transparent color is no color
            if (values.Count < 3 || (values.Count > 3 && values[3] <= 0))
                return false;

            if (hsl)
            {
                double amplitude = values[1] * Math.Min(values[2], 1 - values[2]);
                double Channel(double offset)
                {
                    double k = (((offset + values[0] / 30) % 12) + 12) % 12;
                    return 255 * (values[2] - amplitude * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)));
                }
                color = ToBgr(Channel(0), Channel(8), Channel(4));
            }
            else
            {
                color = ToBgr(values[0], values[1], values[2]);
            }
            return true;
        }

        // BGR integer (matches TColor/Win32)
        private static int ToBgr(double red, double green, double blue)
        {
            int Channel(double value) => Math.Max(0, Math.Min(255, (int)Math.Round(value)));
            return Channel(red) | (Channel(green) << 8) | (Channel(blue) << 16);
        }

        private static float ExtractLegacyFontSize(string attributes)
        {
            var match = Regex.Match(attributes, @"size\s*=\s*""?(\d+)""?", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                if (float.TryParse(match.Groups[1].Value, out float size))
                {
                    var hasPtSuffix = match.Index + match.Length + 1 < attributes.Length &&
                        string.Compare(attributes, match.Index + match.Length, "pt", 0, 2, StringComparison.OrdinalIgnoreCase) == 0;
                    if (hasPtSuffix)
                        return size;

                    // Convert legacy HTML sizes (1-7) to approximate point sizes
                    switch ((int)size)
                    {
                        case 1: return 8f;
                        case 2: return 10f;
                        case 3: return 12f;
                        case 4: return 14f;
                        case 5: return 18f;
                        case 6: return 24f;
                        case 7: return 36f;
                        default: return size; // Assume it's already a point size or fallback
                    }
                }
            }
            return 0f;
        }

        private static string DecodeHtmlEntities(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            // The ampersand is the last one: the text of "&amp;quot;" is "&quot;", not a quote
            return text.Replace("&nbsp;", " ")
                       .Replace("&lt;", "<")
                       .Replace("&gt;", ">")
                       .Replace("&quot;", "\"")
                       .Replace("&#39;", "'")
                       .Replace("&amp;", "&");
        }

        /// <summary>
        /// A text as HTML, for it to be printed as it is. The characters are the same ones in every
        /// engine, and no others: a library would encode the accented letters too.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The HTML of the text.</returns>
        public static string EncodeText(string text)
        {
            return (text ?? string.Empty).Replace("&", "&amp;")
                                         .Replace("<", "&lt;")
                                         .Replace(">", "&gt;")
                                         .Replace("\"", "&quot;")
                                         .Replace("'", "&#39;");
        }

        /// <summary>
        /// An expression written in an HTML text without the entities that an HTML editor puts in it
        /// (&amp;gt; for &gt;). One written by hand, without them, is left as it is. The strings can be
        /// between double quotes too, which the evaluator does not know.
        /// </summary>
        /// <param name="expression">The expression, as it is in the HTML.</param>
        /// <returns>The expression to evaluate.</returns>
        public static string DecodeExpression(string expression)
        {
            // The non breaking spaces are the blanks that the editor does not want to lose
            expression = WebUtility.HtmlDecode(NonBreakingSpaceRegex.Replace(expression, " "));
            if (expression.IndexOf('"') < 0)
                return expression;
            var result = new StringBuilder(expression.Length);
            char quote = '\0';
            foreach (char c in expression)
            {
                bool isQuote = quote == '\0' ? c == '\'' || c == '"' : c == quote;
                if (isQuote)
                    quote = quote == '\0' ? c : '\0';
                else if (c == '\'')
                    result.Append('\''); // An apostrophe inside double quotes
                result.Append(isQuote ? '\'' : c);
            }
            return result.ToString();
        }
    }

    /// <summary>
    /// Rewrites, in the parsed document, the elements that <see cref="HtmlTextParser"/> cannot turn into
    /// runs (lists, headings, links, tables...) with the ones it can. A run only knows about text and its
    /// format, not about columns or margins, so an item of a list is a line with its marker and a row of
    /// a table is a line with its cells one after another. The sanitizer deletes whatever is left outside
    /// the supported subset together with its text.
    /// </summary>
    internal sealed class HtmlBlockRewriter
    {
        private const string CellSeparator = " | ";
        private const char NonBreakingSpace = '\u00A0';

        private static readonly char[] Blanks = { ' ', '\t', '\r', '\n' };
        private static readonly Regex BlanksRegex = new Regex(@"[ \t\r\n]+", RegexOptions.Compiled);

        // Sizes in points of h1 to h6
        private static readonly string[] HeadingSizes = { "18", "16", "14", "12", "11", "10" };

        private static readonly HashSet<string> SupportedInlineTags = new HashSet<string>
        {
            "b", "strong", "i", "em", "u", "s", "del", "strike", "span", "font", "br"
        };

        private static readonly HashSet<string> BlockTags = new HashSet<string>
        {
            "address", "article", "aside", "blockquote", "center", "dd", "details", "dl", "dt", "fieldset", "figcaption",
            "figure", "footer", "form", "header", "legend", "li", "main", "nav", "pre", "section", "summary"
        };

        // Their content is not text of the document
        private static readonly HashSet<string> DiscardedTags = new HashSet<string>
        {
            "audio", "button", "canvas", "hr", "iframe", "img", "input", "math", "noscript", "object", "script", "select",
            "style", "svg", "template", "textarea", "title", "video"
        };

        private readonly IDocument document;
        // Lines made here, and which of them come from a list or a table
        private readonly HashSet<INode> newLines = new HashSet<INode>();
        private readonly HashSet<INode> listOrTableLines = new HashSet<INode>();

        private HtmlBlockRewriter(IDocument document)
        {
            this.document = document;
        }

        /// <summary>Rewrites the unsupported elements of the body of the document, in place.</summary>
        /// <param name="document">The parsed document to change.</param>
        public static void Rewrite(IDocument document)
        {
            if (document.Body == null)
                return;
            NormalizeFormat(document.Body);
            new HtmlBlockRewriter(document).RewriteChildren(document.Body, 0);
            // The library of CSS does not know every alignment: the lines take it as an attribute
            foreach (IElement line in document.Body.QuerySelectorAll("p[style], div[style]"))
            {
                HtmlTextAlign align = HtmlTextParser.GetTextAlign(GetStyle(line), null);
                if (align != HtmlTextAlign.None)
                    line.SetAttribute("align", HtmlTextParser.ToHtmlAlign(align));
            }
        }

        // The formats that the library of CSS does not keep as they are written, before it reads them
        private static void NormalizeFormat(IElement body)
        {
            foreach (IElement element in body.QuerySelectorAll("mark, center, [style], [align]"))
            {
                string style = GetStyle(element);
                string normalized = style;
                if (style.IndexOf("background", StringComparison.OrdinalIgnoreCase) >= 0)
                    normalized = HtmlTextParser.NormalizeBackground(normalized);
                if (element.LocalName == "mark" && normalized.IndexOf("background-color:#", StringComparison.Ordinal) < 0)
                    normalized = JoinStyles("background-color:#FFFF00", normalized);
                // Only the blocks have an alignment, and it goes in the style for their lines to inherit it.
                // Not the parts of a table: a row is one line, without columns
                HtmlTextAlign align = HtmlTextAlign.None;
                if (IsLine(element) || IsList(element) || IsHeading(element) || BlockTags.Contains(element.LocalName))
                {
                    align = HtmlTextParser.GetTextAlign(style, element.GetAttribute("align"));
                    if (align == HtmlTextAlign.None && element.LocalName == "center")
                        align = HtmlTextAlign.Center;
                }
                if (align != HtmlTextAlign.None || style.IndexOf("text-align", StringComparison.OrdinalIgnoreCase) >= 0)
                    normalized = HtmlTextParser.SetTextAlign(normalized, align);
                element.RemoveAttribute("align");
                if (normalized != style)
                    element.SetAttribute("style", normalized);
            }
        }

        private void RewriteChildren(IElement parent, int listLevel)
        {
            foreach (IElement element in parent.Children.ToArray())
                RewriteElement(element, listLevel);
        }

        private void RewriteElement(IElement element, int listLevel)
        {
            string name = element.LocalName;
            if (DiscardedTags.Contains(name))
            {
                element.Remove();
                return;
            }
            if (IsList(element) || name == "table")
            {
                CollapseBlanks(element);
                ReplaceWithLines(element, IsList(element) ? ListLines(element, listLevel) : TableLines(element, listLevel));
                return;
            }

            RewriteChildren(element, listLevel);
            if (IsHeading(element))
            {
                string size = "font-size: " + HeadingSizes[name[1] - '1'] + "pt";
                IElement line = MoveChildren(element, "p", JoinStyles(size, GetStyle(element)));
                WrapChildren(line, "b");
                ReplaceWithLines(element, new List<IElement> { line });
            }
            else if (IsLine(element) || BlockTags.Contains(name))
            {
                // A div with only supported content is left as it is
                if (!IsLine(element) || element.Children.Any(newLines.Contains))
                    ReplaceWithLines(element, SplitIntoLines(element));
            }
            else if (!SupportedInlineTags.Contains(name))
            {
                element.Replace(MoveChildren(element, name == "ins" ? "u" : "span", GetStyle(element)));
            }
        }

        private List<IElement> ListLines(IElement list, int level)
        {
            var lines = new List<IElement>();
            bool ordered = list.LocalName == "ol";
            if (!int.TryParse(list.GetAttribute("start"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
                number = 1;
            string margin = new string(NonBreakingSpace, 2 + 4 * level);

            foreach (IElement item in list.Children.ToArray())
            {
                InheritStyle(item, GetStyle(list));
                if (IsList(item))
                {
                    lines.AddRange(ListLines(item, level + 1));
                    continue;
                }

                RewriteChildren(item, level + 1);
                string marker = ordered ? (number++).ToString(CultureInfo.InvariantCulture) + ". " : "\u2022 ";
                List<IElement> itemLines = SplitIntoLines(item);
                if (itemLines.Count == 0)
                    itemLines.Add(CreateElement("div", GetStyle(item)));
                foreach (IElement line in itemLines)
                {
                    // Nested lists and tables have their own margin
                    if (!listOrTableLines.Contains(line))
                        line.InsertBefore(document.CreateTextNode(margin + marker), line.FirstChild);
                    marker = new string(NonBreakingSpace, marker.Length);
                }
                lines.AddRange(itemLines);
            }

            listOrTableLines.UnionWith(lines);
            return lines;
        }

        private List<IElement> TableLines(IElement table, int listLevel)
        {
            var lines = new List<IElement>();
            IElement[] rows = table.QuerySelectorAll("caption, tr").Where(row => row.Closest("table") == table).ToArray();
            // A table without two texts in the same row arranges the page: it is not data to read in one line
            bool isData = rows.Any(row => row.Children.Count(HasText) > 1 && row.LocalName == "tr");
            foreach (IElement row in rows)
            {
                InheritStyle(row, JoinStyles(GetStyle(table), row.ParentElement == table ? string.Empty : GetStyle(row.ParentElement)));
                IElement[] cells = row.LocalName == "caption" ? new[] { row } : row.Children.ToArray();
                foreach (IElement cell in cells)
                    RewriteChildren(cell, listLevel);

                int count = cells.Length;
                while (count > 0 && !HasText(cells[count - 1]))
                    count--;
                if (count == 0)
                    continue;

                if (!isData || row.LocalName == "caption" || cells.Any(cell => cell.Children.Any(listOrTableLines.Contains)))
                {
                    foreach (IElement cell in cells.Where(HasText))
                    {
                        if (cell != row)
                            InheritStyle(cell, GetStyle(row));
                        List<IElement> cellLines = SplitIntoLines(cell);
                        if (cell.LocalName == "th")
                            cellLines.ForEach(line => WrapChildren(line, "b"));
                        lines.AddRange(cellLines);
                    }
                    continue;
                }

                IElement rowLine = CreateElement("div", GetStyle(row));
                for (int index = 0; index < count; index++)
                {
                    if (index > 0)
                        rowLine.AppendChild(document.CreateTextNode(CellSeparator));
                    rowLine.AppendChild(CellText(cells[index]));
                }
                lines.Add(rowLine);
            }

            listOrTableLines.UnionWith(lines);
            return lines;
        }

        // The content of a cell in one line
        private IElement CellText(IElement cell)
        {
            IElement text = CreateElement("span", GetStyle(cell));
            foreach (IElement lineBreak in cell.QuerySelectorAll("br").ToArray())
                lineBreak.Replace(document.CreateTextNode(" "));
            foreach (IElement line in SplitIntoLines(cell))
            {
                if (text.HasChildNodes)
                    text.AppendChild(document.CreateTextNode(" "));
                text.AppendChild(MoveChildren(line, "span", GetStyle(line)));
            }
            if (cell.LocalName == "th")
                WrapChildren(text, "b");
            return text;
        }

        // The content of a block as lines: its paragraphs, and one more for each text outside them
        private List<IElement> SplitIntoLines(IElement block)
        {
            string style = GetStyle(block);
            var lines = new List<IElement>();
            IElement textLine = null;
            foreach (INode node in block.ChildNodes.ToArray())
            {
                if (node is IElement element && IsLine(element))
                {
                    InheritStyle(element, style);
                    lines.Add(element);
                    textLine = null;
                }
                else if (textLine != null || !IsBlank(node))
                {
                    if (textLine == null)
                    {
                        textLine = CreateElement("div", style);
                        lines.Add(textLine);
                    }
                    textLine.AppendChild(node);
                }
            }

            foreach (IElement line in lines.Where(line => !listOrTableLines.Contains(line)))
                TrimLine(line);
            return lines;
        }

        private void ReplaceWithLines(IElement element, List<IElement> lines)
        {
            newLines.UnionWith(lines);
            var nodes = new List<INode>(lines);
            if (nodes.Count > 0 && FollowsText(element))
                nodes.Insert(0, document.CreateElement("br"));
            foreach (INode node in nodes)
                element.Parent.InsertBefore(node, element);
            element.Remove();
        }

        // Whether there is text before the node in its line
        private static bool FollowsText(INode node)
        {
            INode previous = node.PreviousSibling;
            while (previous != null && IsBlank(previous))
                previous = previous.PreviousSibling;
            if (previous == null)
                return node.Parent is IElement parent && SupportedInlineTags.Contains(parent.LocalName) && FollowsText(parent);

            while (previous is IElement element)
            {
                if (IsLine(element) || element.LocalName == "br")
                    return false;
                previous = element.ChildNodes.LastOrDefault(child => !IsBlank(child));
            }
            return true;
        }

        private static void CollapseBlanks(IElement element)
        {
            foreach (IText text in element.GetDescendants().OfType<IText>().ToArray())
                text.Data = BlanksRegex.Replace(text.Data, " ");
        }

        private static void TrimLine(IElement line)
        {
            if (line.LastChild is IElement last && last.LocalName == "br" && line.ChildNodes.Length > 1)
                last.Remove();
            IText[] texts = line.GetDescendants().OfType<IText>().ToArray();
            if (texts.Length > 0)
            {
                texts[0].Data = texts[0].Data.TrimStart(Blanks);
                texts[texts.Length - 1].Data = texts[texts.Length - 1].Data.TrimEnd(Blanks);
            }
        }

        private static bool IsList(IElement element)
        {
            return element.LocalName == "ul" || element.LocalName == "ol";
        }

        private static bool IsLine(IElement element)
        {
            return element.LocalName == "p" || element.LocalName == "div";
        }

        private static bool IsHeading(IElement element)
        {
            string name = element.LocalName;
            return name.Length == 2 && name[0] == 'h' && name[1] >= '1' && name[1] <= '6';
        }

        private static bool IsBlank(INode node)
        {
            if (node is IElement element && (element.LocalName == "br" || element.QuerySelector("br") != null))
                return false;
            return node is IComment || node.TextContent.Trim(Blanks).Length == 0;
        }

        private static bool HasText(INode node)
        {
            return !string.IsNullOrWhiteSpace(node.TextContent);
        }

        private IElement CreateElement(string name, string style)
        {
            IElement element = document.CreateElement(name);
            if (style.Length > 0)
                element.SetAttribute("style", style);
            return element;
        }

        private IElement MoveChildren(IElement source, string name, string style)
        {
            IElement target = CreateElement(name, style);
            foreach (INode child in source.ChildNodes.ToArray())
                target.AppendChild(child);
            return target;
        }

        private void WrapChildren(IElement element, string name)
        {
            element.AppendChild(MoveChildren(element, name, string.Empty));
        }

        private static string GetStyle(IElement element)
        {
            return element.GetAttribute("style") ?? string.Empty;
        }

        // The style of the container goes first: the last declaration is the one in force
        private static void InheritStyle(IElement element, string containerStyle)
        {
            if (containerStyle.Length > 0)
                element.SetAttribute("style", JoinStyles(containerStyle, GetStyle(element)));
        }

        private static string JoinStyles(string first, string second)
        {
            if (first.Length > 0)
                second = HtmlTextParser.RemoveUnknownFormat(second);
            return first.Length == 0 || second.Length == 0 ? first + second : first + ";" + second;
        }
    }

    /// <summary>
    /// Identifies a single line within a larger text by its start position and length,
    /// as produced when splitting text on line breaks for layout.
    /// </summary>
    public class LineSubText
    {
        /// <summary>The zero-based start index of the line within the source text.</summary>
        public int Position;
        /// <summary>The number of characters in the line, excluding any trailing line break.</summary>
        public int Length;
    }

    /// <summary>
    /// Holds the shaped glyph positions for a single line of text, indexed from a base
    /// text offset, along with a cluster map that links each logical text cluster to the
    /// glyphs that render it.
    /// </summary>
    public class LineGlyphs
    {
        /// <summary>The index in the source text at which this line's glyphs begin.</summary>
        public int TextOffset;
        /// <summary>The shaped glyph positions that make up this line.</summary>
        public List<TGlyphPos> Glyphs = new List<TGlyphPos>();
        /// <summary>Maps each logical text cluster index to the list of glyph indices that render it.</summary>
        public Dictionary<int, List<int>> ClusterMap = new Dictionary<int, List<int>>();

        /// <summary>Initializes a new instance for a line whose glyphs start at the given text offset.</summary>
        /// <param name="textOffset">The index in the source text where this line begins.</param>
        public LineGlyphs(int textOffset)
        {
            TextOffset = textOffset;
        }

        /// <summary>Appends a shaped glyph to the line and records it in the cluster map by its cluster index.</summary>
        /// <param name="g">The shaped glyph position to add.</param>
        /// <param name="logicalStart">The logical start index of the glyph in the source text.</param>
        public void AddGlyph(TGlyphPos g, int logicalStart)
        {
            Glyphs.Add(g);
            int idx = Glyphs.Count - 1;
            int cluster = g.LineCluster;
            if (!ClusterMap.ContainsKey(cluster))
                ClusterMap[cluster] = new List<int>();
            ClusterMap[cluster].Add(idx);
        }

        /// <summary>The smallest logical cluster index among the line's glyphs, or 0 when the line has no glyphs.</summary>
        public int MinClusterText
        {
            get
            {
                if (Glyphs.Count == 0) return 0;
                return Glyphs.Min(g => g.LineCluster);
            }
        }
        /// <summary>The largest logical cluster index among the line's glyphs, or 0 when the line has no glyphs.</summary>
        public int MaxClusterText
        {
            get
            {
                if (Glyphs.Count == 0) return 0;
                return Glyphs.Max(g => g.LineCluster);
            }
        }
    }

    /// <summary>
    /// Helper routines for laying out HTML text: splitting text into lines, locating
    /// possible line-break positions, and breaking shaped glyph runs into chunks that fit
    /// a given width for both left-to-right and right-to-left text.
    /// </summary>
    public static class HtmlLayoutUtils
    {
        /// <summary>Splits the text into lines on newline characters, excluding a trailing carriage return from each line's length.</summary>
        /// <param name="text">The text to divide into lines.</param>
        /// <returns>One <see cref="LineSubText"/> per line, each giving the line's start position and length.</returns>
        public static List<LineSubText> DividesIntoLines(string text)
        {
            var result = new List<LineSubText>();
            int pos = 0;
            while (pos < text.Length)
            {
                int nextPos = text.IndexOf('\n', pos);
                if (nextPos == -1)
                {
                    result.Add(new LineSubText { Position = pos, Length = text.Length - pos });
                    break;
                }
                int len = nextPos - pos;
                if (nextPos > pos && text[nextPos - 1] == '\r') len--;
                result.Add(new LineSubText { Position = pos, Length = len });
                pos = nextPos + 1;
            }
            return result;
        }

        /// <summary>
        /// Gives each line of an HTML text the alignment of its paragraph. The lines are measured
        /// without it: only their position changes.
        /// </summary>
        /// <param name="lines">The lines, with their position in the text of the runs.</param>
        /// <param name="runs">The runs of the text.</param>
        public static void AlignLines(List<LineInfo> lines, List<HtmlFormatRun> runs)
        {
            if (runs == null || !runs.Exists(run => run.Align != HtmlTextAlign.None))
                return;
            for (int i = 0; i < lines.Count; i++)
            {
                LineInfo line = lines[i];
                int end = 0;
                foreach (HtmlFormatRun run in runs)
                {
                    end += run.Text.Length;
                    if (line.Position < end)
                    {
                        line.Align = run.Align;
                        break;
                    }
                }
                lines[i] = line;
            }
        }

        /// <summary>Finds the character positions in the line where a soft line break is allowed (after spaces and hyphens).</summary>
        /// <param name="line">The line of text to inspect.</param>
        /// <returns>The set of character indices at which the line may be broken.</returns>
        public static HashSet<int> FillPossibleLineBreaksString(string line)
        {
            var breaks = new HashSet<int>();
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == ' ' || line[i] == '-')
                    breaks.Add(i);
            }
            return breaks;
        }

        /// <summary>
        /// Breaks a left-to-right run of shaped glyphs into chunks that each fit within the
        /// remaining width, preferring word boundaries and only splitting mid-word when a single
        /// run is the sole content on its line.
        /// </summary>
        /// <param name="positions">The shaped glyph positions to break, in logical order.</param>
        /// <param name="remaining">The width still available on the current line; updated to the full line width after each break.</param>
        /// <param name="lineWidthLimit">The full width of a line, used once the current line is flushed.</param>
        /// <param name="possibleBreaks">Character indices where a break is allowed, or null to rely on spaces and newlines.</param>
        /// <param name="line">The source text, used to test characters at glyph cluster positions.</param>
        /// <param name="lineHasContent">Whether the current line already holds content, so an unbreakable run is pushed to the next line instead of split.</param>
        /// <returns>The glyph chunks in order; an empty chunk signals the caller to flush the current line first.</returns>
        public static List<List<TGlyphPos>> BreakChunksLTR(
            List<TGlyphPos> positions,
            ref double remaining,
            double lineWidthLimit,
            HashSet<int> possibleBreaks,
            string line,
            bool lineHasContent = false)
        {
            var chunks = new List<List<TGlyphPos>>();
            if (positions.Count == 0) return chunks;

            int startIdx = 0;
            bool firstChunk = true;
            while (startIdx < positions.Count)
            {
                double acc = 0.0;
                int lastBreakGlyphIdx = -1;
                int j = startIdx;
                
                while (j < positions.Count)
                {
                    acc += positions[j].XAdvance;
                    int charIdx = positions[j].LineCluster; 
                    
                    bool hasBreak = possibleBreaks != null && possibleBreaks.Contains(charIdx);
                    if (!hasBreak && charIdx >= 0 && charIdx < line.Length)
                    {
                        hasBreak = (line[charIdx] == ' ' || line[charIdx] == '\n');
                    }
                    
                    // A break at glyph j only when it fits, or is a blank (trimmed at the end
                    // of the line): a hyphen that did not fit stayed on the line past its edge.
                    if (hasBreak && (acc <= remaining || positions[j].CharCode == ' ' || positions[j].CharCode == '\n'))
                        lastBreakGlyphIdx = j;
                        
                    if (acc > remaining)
                        break;
                    j++;
                }

                int chunkEnd;
                if (j >= positions.Count)
                {
                    // Everything fits
                    chunkEnd = positions.Count - 1;
                }
                else
                {
                    if (lastBreakGlyphIdx != -1)
                    {
                        // Break at last word boundary
                        chunkEnd = lastBreakGlyphIdx;
                    }
                    else if (firstChunk && lineHasContent)
                    {
                        // No word break found, but the line already has content.
                        // Don't break the word - push the entire run to the next line.
                        // Return empty first chunk (signals caller to flush current line)
                        // then the full run as second chunk.
                        chunks.Add(new List<TGlyphPos>()); // empty = flush current line
                        var fullRun = new List<TGlyphPos>();
                        for (int k = startIdx; k < positions.Count; k++)
                            fullRun.Add(positions[k]);
                        chunks.Add(fullRun);
                        return chunks;
                    }
                    else
                    {
                        // No word break and this IS the only content on the line.
                        // Force break mid-word.
                        if (j == startIdx)
                            chunkEnd = j;
                        else
                            chunkEnd = j - 1;
                    }
                }

                var chunk = new List<TGlyphPos>(chunkEnd - startIdx + 1);
                for (int k = startIdx; k <= chunkEnd; k++)
                    chunk.Add(positions[k]);
                
                chunks.Add(chunk);
                remaining = lineWidthLimit;
                firstChunk = false;

                startIdx = chunkEnd + 1;
            }
            return chunks;
        }

        /// <summary>
        /// Breaks a right-to-left run of shaped glyphs into chunks that each fit within the
        /// remaining width, walking from the end of the run and preferring word boundaries, only
        /// splitting mid-word when a single run is the sole content on its line.
        /// </summary>
        /// <param name="positions">The shaped glyph positions to break, in logical order.</param>
        /// <param name="remaining">The width still available on the current line; updated to the full line width after each break.</param>
        /// <param name="lineWidthLimit">The full width of a line, used once the current line is flushed.</param>
        /// <param name="possibleBreaks">Character indices where a break is allowed, or null to rely on spaces and newlines.</param>
        /// <param name="line">The source text, used to test characters at glyph cluster positions.</param>
        /// <param name="lineHasContent">Whether the current line already holds content, so an unbreakable run is pushed to the next line instead of split.</param>
        /// <returns>The glyph chunks in order; an empty chunk signals the caller to flush the current line first.</returns>
        public static List<List<TGlyphPos>> BreakChunksRTL(
            List<TGlyphPos> positions,
            ref double remaining,
            double lineWidthLimit,
            HashSet<int> possibleBreaks,
            string line,
            bool lineHasContent = false)
        {
            var chunks = new List<List<TGlyphPos>>();
            if (positions.Count == 0) return chunks;

            int endIdx = positions.Count - 1;
            bool firstChunk = true;
            while (endIdx >= 0)
            {
                double acc = 0.0;
                int lastBreakGlyphIdx = -1;
                int j = endIdx;
                
                while (j >= 0)
                {
                    acc += positions[j].XAdvance;
                    int charIdx = positions[j].LineCluster; 
                    
                    bool hasBreak = possibleBreaks != null && possibleBreaks.Contains(charIdx);
                    if (!hasBreak && charIdx >= 0 && charIdx < line.Length)
                    {
                        hasBreak = (line[charIdx] == ' ' || line[charIdx] == '\n');
                    }
                    
                    // A break at glyph j only when it fits, or is a blank (trimmed at the end
                    // of the line): a hyphen that did not fit stayed on the line past its edge.
                    if (hasBreak && (acc <= remaining || positions[j].CharCode == ' ' || positions[j].CharCode == '\n'))
                        lastBreakGlyphIdx = j;
                        
                    if (acc > remaining)
                        break;
                    j--;
                }

                int chunkStart;
                if (j < 0)
                {
                    chunkStart = 0;
                }
                else
                {
                    if (lastBreakGlyphIdx != -1)
                    {
                        chunkStart = lastBreakGlyphIdx;
                    }
                    else if (firstChunk && lineHasContent)
                    {
                        // No word break found, but line already has content.
                        // Push entire run to next line.
                        chunks.Add(new List<TGlyphPos>()); // empty = flush current line
                        var fullRun = new List<TGlyphPos>();
                        for (int k = 0; k <= endIdx; k++)
                            fullRun.Add(positions[k]);
                        chunks.Add(fullRun);
                        return chunks;
                    }
                    else
                    {
                        if (j == endIdx)
                            chunkStart = j;
                        else
                            chunkStart = j + 1;
                    }
                }

                var chunk = new List<TGlyphPos>(endIdx - chunkStart + 1);
                for (int k = chunkStart; k <= endIdx; k++)
                    chunk.Add(positions[k]);
                
                chunks.Add(chunk);
                remaining = lineWidthLimit;
                firstChunk = false;

                endIdx = chunkStart - 1;
            }
            return chunks;
        }
    }
}

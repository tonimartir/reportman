using System.Diagnostics;
using System.Text;
using MdToPDF;
using Newtonsoft.Json.Linq;
using Reportman.Drawing;
using Reportman.Drawing.Json;
using Reportman.Reporting.Markdown;
using SkiaSharp;
using UglyToad.PdfPig;

// MARKDOWN TO PDF (30-11-2026).
//
// Reportman.Reporting.Markdown turns a Markdown document into a report built in code (one section per block, sections that
// grow and shrink with their content), the engine paginates it and the FreeType driver writes the PDF. Checked
// here, on the PDF text (PdfPig) and on the metafile:
//  - the front matter (page size, orientation, errors with their line, unknown keys as warnings);
//  - every block (paragraphs, headings, lists, quotes, code, rules, tables, images, page breaks, links);
//  - pagination: a heading is never the last thing on a page, a long paragraph and a long table continue on the next
//    page with nothing lost, the table header repeats, "page X of N" is right on every page;
//  - escaping: quotes, "<", "&", and "{{" (the engine evaluates {{expression}} in HTML texts);
//  - determinism: the same Markdown gives the same PDF bytes and the same JSON;
//  - the MdToPDF command line (pdf, metafile, json, exit codes).

namespace MdToPDFTest
{
    static class Program
    {
        static int failures;
        static string temp;

        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) Console.WriteLine("[PASS] " + name);
            else { Console.WriteLine("[FAIL] " + name + (detail.Length > 0 ? " -> " + detail : "")); failures++; }
        }

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            temp = Path.Combine(Path.GetTempPath(), "MdToPDFTest-" + Environment.ProcessId);
            Directory.CreateDirectory(temp);
            var tests = new (string Name, Action Run)[]
            {
                ("front matter", FrontMatterTests),
                ("blocks", BlockTests),
                ("escaping", EscapingTests),
                ("headings keep with next", HeadingKeepWithNext),
                ("long paragraph", LongParagraph),
                ("long table", LongTable),
                ("page numbers", PageNumbers),
                ("page breaks", PageBreaks),
                ("images", ImageTests),
                ("links", LinkTests),
                ("unicode", UnicodeTests),
                ("determinism", Determinism),
                ("big code block", BigCodeBlock),
                ("command line", CommandLine),
            };
            foreach (var t in tests)
            {
                try
                {
                    t.Run();
                }
                catch (Exception ex)
                {
                    Check(false, t.Name + ": exception", ex.ToString());
                }
            }
            try { Directory.Delete(temp, true); } catch { }
            Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILURE(S)");
            return failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ helpers

        sealed class Result
        {
            public MarkdownConversion Conversion;
            public byte[] Pdf;
            public string[] PageTexts;
            public IReadOnlyList<MarkdownWarning> Warnings => Conversion.Warnings;
            public int Pages => PageTexts.Length;
            public string All => string.Join("\n", PageTexts);
        }

        static Result Convert(string markdown, MarkdownConversionOptions options = null)
        {
            var conversion = MarkdownConverter.Convert(markdown, options);
            byte[] pdf = conversion.RenderPdf();
            using var doc = PdfDocument.Open(new MemoryStream(pdf));
            return new Result
            {
                Conversion = conversion,
                Pdf = pdf,
                PageTexts = doc.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))).ToArray(),
            };
        }

        /// <summary>The texts of the metafile objects of a page.</summary>
        static List<string> MetaTexts(MarkdownConversion c, int page)
        {
            var mp = c.MetaFile.Pages[page];
            var list = new List<string>();
            for (int i = 0; i < mp.Objects.Count; i++)
                if (mp.Objects[i] is MetaObjectText t)
                    list.Add(mp.GetText(t));
            return list;
        }

        /// <summary>The page of the metafile where a text object contains the given text, -1 if none.</summary>
        static int PageOf(MarkdownConversion c, string text)
        {
            for (int p = 0; p < c.MetaFile.Pages.CurrentCount; p++)
                if (MetaTexts(c, p).Any(t => t.Contains(text)))
                    return p;
            return -1;
        }

        static string Lorem(int words, string prefix = "word")
        {
            var sb = new StringBuilder();
            for (int i = 1; i <= words; i++)
                sb.Append(prefix).Append(i).Append(' ');
            return sb.ToString().TrimEnd();
        }

        static byte[] Png(int width, int height, SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
        {
            using var bmp = new SKBitmap(width, height);
            using (var canvas = new SKCanvas(bmp))
                canvas.Clear(color);
            using var image = SKImage.FromBitmap(bmp);
            using var data = image.Encode(format, 90);
            return data.ToArray();
        }

        // ------------------------------------------------------------------ tests

        static void FrontMatterTests()
        {
            var r = Convert("---\npage: A5\norientation: landscape\nmargin: 1cm\ntitle: \"The title\"\nfooter: none\n---\n\nHello.");
            using (var doc = PdfDocument.Open(new MemoryStream(r.Pdf)))
            {
                var page = doc.GetPage(1);
                Check(Math.Abs(page.Width - 595) < 2 && Math.Abs(page.Height - 420) < 2, "A5 landscape page size",
                    $"{page.Width}x{page.Height}");
                Check(doc.Information.Title == "The title", "the title reaches the PDF information", doc.Information.Title ?? "");
            }
            Check(r.All.Contains("Hello."), "the body after the front matter is rendered");
            Check(!r.All.Contains("page: A5"), "the front matter is not printed");

            try
            {
                MarkdownConverter.Convert("---\ntitle: x\nmargin: wide\n---\nText");
                Check(false, "an invalid margin is an error");
            }
            catch (MarkdownFormatException ex)
            {
                Check(ex.Line == 3, "an invalid value is reported with its line", "line=" + ex.Line + " " + ex.Message);
            }
            var w = MarkdownConverter.Convert("---\ncolour: red\n---\nText");
            Check(w.Warnings.Any(x => x.Line == 2 && x.Message.Contains("colour")), "an unknown key is a warning with its line",
                string.Join("; ", w.Warnings));
            var noFront = Convert("---\n\nText after a rule");
            Check(noFront.All.Contains("Text after a rule"), "a lone --- is a thematic break, not a front matter");
        }

        static void BlockTests()
        {
            string md = "# Title one\n\nA paragraph with **bold**, *italic*, ~~strike~~ and `code`.\n\n" +
                        "- bullet a\n- bullet b\n  - nested c\n\n1. first\n2. second\n\n- [x] done\n- [ ] todo\n\n" +
                        "> quoted text\n\n```\nline one\n    indented line\n```\n\n---\n\n" +
                        "| H1 | H2 |\n|---|--:|\n| a | 1 |\n| b | 2 |\n";
            var r = Convert(md);
            string all = r.All;
            Check(all.Contains("Title one"), "heading");
            Check(all.Contains("bold") && all.Contains("italic") && all.Contains("strike") && all.Contains("code"), "inline formatting");
            Check(all.Contains("•") && all.Contains("bullet a") && all.Contains("nested c"), "bullet list");
            Check(all.Contains("◦"), "nested bullets use the second marker");
            Check(all.Contains("1.") && all.Contains("2.") && all.Contains("second"), "ordered list");
            Check(all.Contains("☑") && all.Contains("☐"), "task list markers");
            Check(all.Contains("quoted text"), "quote");
            Check(all.Contains("line one") && all.Contains("indented line"), "code block");
            var texts = MetaTexts(r.Conversion, 0);
            Check(texts.Any(t => t.Contains("\n    indented line")), "code keeps its line breaks and leading spaces");
            Check(all.Contains("H1") && all.Contains("H2") && all.Contains("a") && all.Contains("2"), "table");
            Check(texts.Any(t => t.Contains("<b>bold</b>")), "bold is an HTML run of the text item");
            Check(r.Warnings.Count == 0, "no warnings for supported syntax", string.Join("; ", r.Warnings));

            var html = Convert("Before\n\n<div>raw html</div>\n\nAfter <span>inline</span> text");
            Check(html.All.Contains("<div>raw html</div>"), "raw HTML blocks are shown as text");
            Check(html.Warnings.Count(x => x.Message.Contains("raw HTML")) >= 2, "raw HTML gives warnings", string.Join("; ", html.Warnings));

            var empty = Convert("");
            Check(empty.Pages == 1, "an empty document is one page", "pages=" + empty.Pages);
        }

        static void EscapingTests()
        {
            var r = Convert("O'Brien said a < b && c > d, 5 &amp; 6, and {{PAGE}} is not evaluated.\n\n`{{x}}` in code, 'quotes'.");
            string all = r.All;
            Check(all.Contains("O'Brien"), "a quote in the text");
            Check(all.Contains("a < b && c > d"), "< > & are text", all);
            Check(all.Contains("5 & 6"), "an entity is decoded once");
            Check(all.Contains("{{PAGE}}"), "{{...}} is not evaluated", all);
            Check(all.Contains("{{x}}") && all.Contains("'quotes'"), "braces and quotes in code");
        }

        static void HeadingKeepWithNext()
        {
            // Fill the page with one-line paragraphs, more each time, so that at some point the heading would be the
            // last line of the page: it must always share its page with the paragraph that follows it.
            // Followed by a paragraph (which splits), a table (whose rows do not) and an image (which does not).
            string dir = Path.Combine(temp, "keep");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "chart.png"), Png(600, 300, SKColors.SteelBlue));
            var followers = new (string Name, string Markdown, bool NeedsControl)[]
            {
                ("paragraph", "THE PARAGRAPH after the heading, long enough to wrap over two lines of text in the page width of A4 with the default margins.\n", false),
                ("table", "| THE PARAGRAPH | B |\n|---|---|\n| 1 | 2 |\n| 3 | 4 |\n", true),
                ("image", "![THE PARAGRAPH](chart.png \"THE PARAGRAPH caption\")\n", true),
            };
            var options = new MarkdownConversionOptions { BaseDirectory = dir };
            foreach (var f in followers)
            {
                int checkedCount = 0, wrong = 0, wrongWithoutRule = 0;
                string detail = "";
                for (int fill = 30; fill <= 62; fill++)
                {
                    var sb = new StringBuilder("---\nfooter: none\n---\n");
                    for (int i = 0; i < fill; i++)
                        sb.Append("Filler line ").Append(i).Append(".\n\n");
                    sb.Append("## THE HEADING\n\n").Append(f.Markdown);
                    var r = Convert(sb.ToString(), options);
                    int h = PageOf(r.Conversion, "THE HEADING"), p = PageOf(r.Conversion, "THE PARAGRAPH");
                    checkedCount++;
                    if (h != p)
                    {
                        wrong++;
                        detail += $" fill={fill}: heading page {h}, next page {p};";
                    }
                    // The control: the same layout without the rule leaves the heading alone in some of them,
                    // or this test proves nothing.
                    var control = MarkdownConverter.Convert(sb.ToString(), options);
                    foreach (var sub in control.Report.SubReports)
                        foreach (var sec in sub.Sections)
                            sec.BeginPageExpression = "";
                    control.RenderPdf();
                    if (PageOf(control, "THE HEADING") != PageOf(control, "THE PARAGRAPH"))
                        wrongWithoutRule++;
                }
                Check(wrong == 0, $"a heading followed by a {f.Name} always shares its page with it ({checkedCount} layouts)", detail);
                if (f.NeedsControl)
                    Check(wrongWithoutRule > 0, $"control: without the rule a heading followed by a {f.Name} is left alone in some layouts",
                        "wrong without the rule=" + wrongWithoutRule);
            }
        }

        static void LongParagraph()
        {
            var r = Convert("Start.\n\n" + Lorem(2500) + "\n\nTHE END.");
            Check(r.Pages >= 3, "a long paragraph takes several pages", "pages=" + r.Pages);
            var words = string.Join(" ", r.PageTexts).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            int missing = Enumerable.Range(1, 2500).Count(i => !words.Contains("word" + i));
            Check(missing == 0, "nothing of a long paragraph is lost", missing + " words missing");
            Check(r.PageTexts.Last().Contains("THE END."), "what follows comes after it");
        }

        static void LongTable()
        {
            var sb = new StringBuilder("Intro.\n\n| COLHEAD | Value |\n|---|---:|\n");
            for (int i = 1; i <= 150; i++)
                sb.Append("| row").Append(i).Append(" | ").Append(i * 10).Append(" |\n");
            sb.Append("\nAfter the table.");
            var r = Convert(sb.ToString());
            Check(r.Pages >= 3, "a long table takes several pages", "pages=" + r.Pages);
            bool headerEverywhere = r.PageTexts.Where(t => t.Contains("row")).All(t => t.Contains("COLHEAD"));
            Check(headerEverywhere, "the table header repeats on every page with rows");
            var words = string.Join(" ", r.PageTexts).Split(' ').ToHashSet();
            int missing = Enumerable.Range(1, 150).Count(i => !words.Contains("row" + i));
            Check(missing == 0, "no table row is lost", missing + " missing");
            Check(r.PageTexts.Last().Contains("After the table."), "the text after the table follows it");
        }

        static void PageNumbers()
        {
            var r = Convert("---\nfooter: \"Page {page} of {pages}\"\nheader: \"Doc {page}\"\n---\nOne\n\n\\pagebreak\n\nTwo\n\n<!-- pagebreak -->\n\nThree");
            Check(r.Pages == 3, "three pages", "pages=" + r.Pages);
            for (int i = 0; i < r.Pages; i++)
            {
                Check(r.PageTexts[i].Contains($"Page {i + 1} of {r.Pages}"), $"footer of page {i + 1}", r.PageTexts[i]);
                Check(r.PageTexts[i].Contains($"Doc {i + 1}"), $"header of page {i + 1}", r.PageTexts[i]);
            }
        }

        static void PageBreaks()
        {
            var r = Convert("Page one\n\n\\pagebreak\n\nPage two\n\n<!-- pagebreak -->\n\nPage three\n\n| A |\n|---|\n| cell |\n\n\\newpage\n\nPage four");
            Check(r.Pages == 4, "four pages", "pages=" + r.Pages);
            Check(r.Pages == 4 && r.PageTexts[1].Contains("Page two") && r.PageTexts[2].Contains("Page three") && r.PageTexts[3].Contains("Page four"),
                "each break starts a page, also after a table");
            Check(!r.All.Contains("pagebreak") && !r.All.Contains("newpage"), "the break markers are not printed");
        }

        static void ImageTests()
        {
            string dir = Path.Combine(temp, "images");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "wide.png"), Png(400, 200, SKColors.SteelBlue));
            File.WriteAllBytes(Path.Combine(dir, "photo.jpg"), Png(300, 300, SKColors.OrangeRed, SKEncodedImageFormat.Jpeg));
            File.WriteAllBytes(Path.Combine(dir, "tall.png"), Png(50, 4000, SKColors.Green));
            string dataUri = "data:image/png;base64," + System.Convert.ToBase64String(Png(100, 50, SKColors.Black));
            string md = "![wide](wide.png \"Caption one\")\n\n![photo](photo.jpg){width=25%}\n\n![tall](tall.png)\n\n" +
                        "![inline](" + dataUri + ")\n\n![missing](nowhere.png)\n\n![remote](https://example.com/x.png)\n\nEnd.";
            var r = Convert(md, new MarkdownConversionOptions { BaseDirectory = dir });
            var images = new List<MetaObjectImage>();
            for (int p = 0; p < r.Conversion.MetaFile.Pages.CurrentCount; p++)
            {
                var mp = r.Conversion.MetaFile.Pages[p];
                for (int i = 0; i < mp.Objects.Count; i++)
                    if (mp.Objects[i] is MetaObjectImage im)
                        images.Add(im);
            }
            Check(images.Count == 4, "four images drawn (png, jpeg, tall png, data URI)", "count=" + images.Count);
            if (images.Count == 4)
            {
                Check(Math.Abs((double)images[0].Width / images[0].Height - 2.0) < 0.02, "a PNG keeps its aspect",
                    images[0].Width + "x" + images[0].Height);
                int content = r.Conversion.Settings.ContentWidth;
                Check(Math.Abs(images[1].Width - content / 4) < 20, "width=25% is a quarter of the content width",
                    images[1].Width + " of " + content);
                Check(images[2].Height < r.Conversion.Settings.ContentHeight, "a very tall image is clamped to the page",
                    "height=" + images[2].Height);
            }
            Check(r.All.Contains("Caption one"), "the title of an image is its caption");
            Check(r.All.Contains("[missing]") && r.All.Contains("[remote]"), "a missing or remote image shows its alternative text");
            Check(r.Warnings.Any(w => w.Message.Contains("nowhere.png") && w.Message.Contains("not found")), "a missing image is a warning",
                string.Join("; ", r.Warnings));
            Check(r.Warnings.Any(w => w.Message.Contains("internet")), "a remote image is a warning");

            var resolved = Convert("![x](conversation-file.png)", new MarkdownConversionOptions
            {
                ResourceResolver = name => name == "conversation-file.png" ? Png(10, 10, SKColors.Red) : null,
            });
            bool hasImage = false;
            var page0 = resolved.Conversion.MetaFile.Pages[0];
            for (int i = 0; i < page0.Objects.Count; i++)
                hasImage |= page0.Objects[i] is MetaObjectImage;
            Check(hasImage && resolved.Warnings.Count == 0, "the resource resolver supplies images", string.Join("; ", resolved.Warnings));

            // A file name with spaces, as people and models write it, with and without a title; untouched inside code.
            File.WriteAllBytes(Path.Combine(dir, "Sales of May.png"), Png(40, 20, SKColors.Gold));
            var spaced = Convert("![Chart](Sales of May.png)\n\n![Chart](Sales of May.png \"May\")\n\n```\n![Chart](Sales of May.png)\n```\n",
                new MarkdownConversionOptions { BaseDirectory = dir });
            int spacedImages = 0;
            var sp = spaced.Conversion.MetaFile.Pages[0];
            for (int i = 0; i < sp.Objects.Count; i++)
                if (sp.Objects[i] is MetaObjectImage)
                    spacedImages++;
            Check(spacedImages == 2 && spaced.All.Contains("May") && spaced.Warnings.Count == 0,
                "an image file name with spaces is still an image (with and without a title)", "images=" + spacedImages + " " + string.Join("; ", spaced.Warnings));
            Check(spaced.All.Contains("![Chart](Sales of May.png)"), "inside a code block the image syntax stays as written");
            var broken = Convert("![Chart](unclosed.png\n\nText");
            Check(broken.Warnings.Any(w => w.Message.Contains("did not recognize")), "an image Markdown did not recognize is a warning",
                string.Join("; ", broken.Warnings));

            // A server: images only from the resolver, never from the file system (not even an absolute path).
            string secret = Path.Combine(dir, "wide.png");
            var closed = Convert("![a](" + secret.Replace('\\', '/') + ")\n\n![b](wide.png)", new MarkdownConversionOptions
            {
                BaseDirectory = dir,
                ReadFiles = false,
                ResourceResolver = name => throw new ArgumentException("outside the conversation"),
            });
            bool anyImage = false;
            var closedPage = closed.Conversion.MetaFile.Pages[0];
            for (int i = 0; i < closedPage.Objects.Count; i++)
                anyImage |= closedPage.Objects[i] is MetaObjectImage;
            Check(!anyImage, "with ReadFiles false no file is read outside the resolver");
            Check(closed.Warnings.Count(w => w.Message.Contains("outside the conversation")) == 2, "the resolver's refusal is the warning",
                string.Join("; ", closed.Warnings));
        }

        static void LinkTests()
        {
            var r = Convert("See [the site](https://reportman.es) for more.\n\nTwo links: [a](https://a.example) and [b](https://b.example).");
            var page = r.Conversion.MetaFile.Pages[0];
            var annotations = new List<string>();
            for (int i = 0; i < page.Objects.Count; i++)
                if (page.Objects[i].AnnotationS > 0)
                    annotations.Add(page.GetAnnotationText(page.Objects[i]));
            Check(annotations.Count == 1 && annotations[0] == "URL:https://reportman.es", "a block with one link is clickable",
                string.Join(", ", annotations));
            Check(r.All.Contains("the site"), "the link text is printed");
        }

        static void UnicodeTests()
        {
            var r = Convert("Spanish: ñandú, pingüino, acción. Euro: 12,50 €. Greek: αβγ. Cyrillic: жизнь. Symbols: ✓ → ±.");
            string all = r.All;
            Check(all.Contains("ñandú") && all.Contains("pingüino") && all.Contains("acción"), "Spanish letters");
            Check(all.Contains("€"), "euro sign");
            Check(all.Contains("αβγ") && all.Contains("жизнь"), "Greek and Cyrillic");
            Check(all.Contains("→") && all.Contains("±"), "symbols", all);
        }

        static void Determinism()
        {
            string md = "---\ntitle: Same\nfooter: \"{page}/{pages}\"\n---\n# A\n\nText **b**.\n\n| x | y |\n|---|---|\n| 1 | 2 |\n\n```\ncode\n```\n";
            var a = Convert(md);
            var b = Convert(md);
            Check(a.Pdf.SequenceEqual(b.Pdf), "the same Markdown gives the same PDF bytes", a.Pdf.Length + " vs " + b.Pdf.Length);
            string ja = MetaFileJson.Serialize(a.Conversion.MetaFile), jb = MetaFileJson.Serialize(b.Conversion.MetaFile);
            Check(ja == jb, "the same Markdown gives the same JSON");
            var json = JObject.Parse(ja);
            Check(((JArray)json["pages"]).Count == a.Pages, "the JSON has one entry per page");
            Check(json["docTitle"]?.ToString() == "Same", "the JSON carries the document title");
        }

        static void BigCodeBlock()
        {
            var sb = new StringBuilder("```\n");
            for (int i = 0; i < 1500; i++)
                sb.Append("var line").Append(i).Append(" = Compute(").Append(i).Append(", \"some text here\");\n");
            sb.Append("```\n\nAfter.");
            var watch = Stopwatch.StartNew();
            var r = Convert(sb.ToString());
            watch.Stop();
            Check(r.Pages > 5, "a long code block continues over pages", "pages=" + r.Pages);
            var words = string.Join(" ", r.PageTexts);
            Check(words.Contains("line0") && words.Contains("line1499") && words.Contains("line750"), "no code line is lost");
            Check(watch.Elapsed.TotalSeconds < 20, "a long code block converts in reasonable time (" + watch.Elapsed.TotalSeconds.ToString("0.0") + " s)");
        }

        static void CommandLine()
        {
            string dir = Path.Combine(temp, "cli");
            Directory.CreateDirectory(dir);
            string md = Path.Combine(dir, "doc.md");
            File.WriteAllText(md, "# CLI\n\nHello from the command line.");
            var outw = new StringWriter();
            var errw = new StringWriter();
            int code = MdToPdfCommand.Run(new[] { md }, outw, errw);
            Check(code == 0 && File.Exists(Path.Combine(dir, "doc.pdf")), "default output: a PDF next to the input", errw.ToString());
            code = MdToPdfCommand.Run(new[] { md, "-o", Path.Combine(dir, "doc.json") }, outw, errw);
            Check(code == 0 && JObject.Parse(File.ReadAllText(Path.Combine(dir, "doc.json")))["pages"] != null, "json from the extension");
            code = MdToPdfCommand.Run(new[] { md, "-f", "metafile", "-o", Path.Combine(dir, "doc.bin") }, outw, errw);
            Check(code == 0 && new FileInfo(Path.Combine(dir, "doc.bin")).Length > 0, "metafile with --format");
            var mf = new MetaFile();
            using (var fs = File.OpenRead(Path.Combine(dir, "doc.bin")))
                mf.LoadFromStream(fs, true);
            Check(mf.Pages.CurrentCount == 1, "the metafile loads back", "pages=" + mf.Pages.CurrentCount);
            Check(MdToPdfCommand.Run(new[] { md, "--bogus" }, outw, new StringWriter()) == MdToPdfCommand.UsageError, "unknown option: usage error");
            Check(MdToPdfCommand.Run(new[] { Path.Combine(dir, "none.md") }, outw, new StringWriter()) == MdToPdfCommand.InputError, "missing input: input error");
            string bad = Path.Combine(dir, "bad.md");
            File.WriteAllText(bad, "---\npage: B7\n---\nx");
            var badErr = new StringWriter();
            Check(MdToPdfCommand.Run(new[] { bad }, outw, badErr) == MdToPdfCommand.InputError && badErr.ToString().Contains("line 2"),
                "bad front matter: input error with the line", badErr.ToString());
        }
    }
}

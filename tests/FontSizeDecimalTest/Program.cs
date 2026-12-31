using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Reportman.Drawing;
using Reportman.Reporting;

namespace FontSizeDecimalTest
{
    // Font sizes with decimals (31-12-2026):
    // 1. In an HTML text, the PDF writes the size its advances were laid out with. It was cut to whole
    //    points: 7.5 came out as 7, and the letters were apart.
    // 2. In an item, FontSizeDecimal reaches the PDF, the .rep, the metafile, the JSON and the undo.
    // 3. Without decimals, the .rep, the metafile and the JSON say nothing new: older engines read them.
    // 4. The bold and the bold italic of a family embed their own font, whichever is used first (GDI).
    class Program
    {
        static int failures = 0;

        static void Check(bool condition, string name, string detail = "")
        {
            Console.WriteLine((condition ? "[PASS] " : "[FAIL] ") + name + (condition || detail.Length == 0 ? "" : " -> " + detail));
            if (!condition)
                failures++;
        }

        static Report MakeReport(string text, double size, int style = 0, bool html = false)
        {
            var report = new Report { PageSize = PageSizeType.User, CustomPageWidth = 11906, CustomPageHeight = 16838 };
            var subreport = new SubReport { Report = report };
            report.GenerateNewName(subreport);
            report.SubReports.Add(subreport);
            Section detail = subreport.AddDetail();
            detail.Height = 3000;
            var label = new LabelItem { Report = report };
            report.GenerateNewName(label);
            label.Section = detail;
            label.Width = 10000;
            label.Height = 1200;
            label.WFontName = label.LFontName = "Arial";
            label.FontSizeDecimal = size;
            label.FontStyle = style;
            label.IsHtml = html;
            label.Transparent = true;
            label.Type1Font = PDFFontType.Embedded;
            label.AllStrings.Add(text);
            detail.Components.Add(label);
            return report;
        }

        static LabelItem Label(Report report)
        {
            return (LabelItem)report.SubReports[0].Sections.SelectMany(s => s.Components).First(c => c is LabelItem);
        }

        static string Pdf(PrintOutPDFBase driver, MetaFile meta)
        {
            string path = Path.GetTempFileName();
            using (driver)
            {
                driver.FileName = path;
                driver.Compressed = false;
                driver.Print(meta);
            }
            string pdf = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            File.Delete(path);
            return pdf;
        }

        static PrintOutPDFBase NewDriver(string kind)
        {
            return kind == "GDI" ? new PrintOutPDF() : new Reportman.Drawing.CrossPlatform.PrintOutPDFFreeType();
        }

        static string LastSize(string pdf)
        {
            MatchCollection sizes = Regex.Matches(pdf, @"/F\S+ (\S+) Tf");
            return sizes.Count == 0 ? "none" : sizes[sizes.Count - 1].Groups[1].Value;
        }

        static string Rep(Report report)
        {
            using (var stream = new MemoryStream())
            {
                new ReportWriter(report).SaveToStream(stream);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        static Report FromRep(string rep)
        {
            var report = new Report();
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(rep)))
                report.LoadFromStream(stream);
            return report;
        }

        static MetaFile Printed(Report report)
        {
            Pdf(NewDriver("FreeType"), report.MetaFile);
            return report.MetaFile;
        }

        static MetaFile RoundTrip(MetaFile meta, out byte[] bytes)
        {
            using (var stream = new MemoryStream())
            {
                meta.SaveToStream(stream, false);
                bytes = stream.ToArray();
                stream.Position = 0;
                var loaded = new MetaFile();
                loaded.LoadFromStream(stream, true);
                return loaded;
            }
        }

        static int Main()
        {
            // A comma in the numbers of the process: none can reach a file
            CultureInfo.CurrentCulture = new CultureInfo("es-ES");
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            foreach (string kind in new[] { "GDI", "FreeType" })
            {
                foreach (var size in new Dictionary<string, string> { { "7.5pt", "7.5" }, { "10.5pt", "10.5" }, { "32.5px", "32.5" },
                    { "small", "9.75" }, { "x-small", "7.5" }, { "9.96pt", "9.96" }, { "12pt", "12" } })
                {
                    string pdf = Pdf(NewDriver(kind), MakeReport("<span style=\"font-size:" + size.Key + "\">HHHHHHHH</span>", 11, 0, true).MetaFile);
                    Check(LastSize(pdf) == size.Value, kind + ": HTML text of " + size.Key, LastSize(pdf));
                    double[] x = Regex.Matches(pdf, @"1 0 0 1 (\S+) \S+ Tm").Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
                    // The H of Arial and Liberation Sans is 1479/2048 of the size
                    double advance = (x[x.Length - 1] - x[0]) / (x.Length - 1) * 2048 / 1479;
                    Check(Math.Abs(advance - double.Parse(size.Value, CultureInfo.InvariantCulture)) < 0.1, kind + ": its advances have that size", advance.ToString("0.00"));
                }
                foreach (double size in new[] { 8, 7.5, 8.25, 9.99, 0.5 })
                {
                    foreach (bool html in new[] { false, true })
                    {
                        string found = LastSize(Pdf(NewDriver(kind), MakeReport("Text", size, 0, html).MetaFile));
                        Check(found == FontSizes.ToText(size), kind + ": item of " + FontSizes.ToText(size) + (html ? " with HTML" : ""), found);
                    }
                }
            }
            string standard = LastSize(Pdf(new Reportman.Drawing.CrossPlatform.PrintOutPDFStandard(), MakeReport("Text", 7.5).MetaFile));
            Check(standard == "7.5", "Standard fonts: item of 7.5", standard);

            // The properties
            var item = new LabelItem();
            item.FontSizeDecimal = 7.5;
            Check(item.FontSize == 7 && item.FontSizeHundredths == 50, "7.5 is 7 and 50 hundredths", item.FontSize + " " + item.FontSizeHundredths);
            item.FontSize = 9;
            Check(item.FontSizeDecimal == 9, "Setting FontSize leaves no decimals", item.FontSizeDecimal.ToString());
            item.FontSizeDecimal = 7.996;
            Check(item.FontSize == 8 && item.FontSizeHundredths == 0, "7.996 is 8", item.FontSize + " " + item.FontSizeHundredths);

            // The .rep: what the item has, and nothing new without decimals
            string whole = Rep(MakeReport("Text", 7));
            Report decimals = MakeReport("Text", 7.05);
            decimals.FontSizeDecimal = 10.5;
            string rep = Rep(decimals);
            Check(!whole.Contains("hundredths"), ".rep without decimals: as always");
            Check(rep.Contains("<FONTSIZE type=\"Integer\" hundredths=\"5\">7</FONTSIZE>"), ".rep: the hundredths of the item");
            Check(rep.Replace(" hundredths=\"5\"", "").Replace(" hundredths=\"50\"", "") == whole, ".rep: nothing else changes");
            Report loaded = FromRep(rep);
            Check(Label(loaded).FontSizeDecimal == 7.05 && loaded.FontSizeDecimal == 10.5, ".rep: read again",
                Label(loaded).FontSizeDecimal + " " + loaded.FontSizeDecimal);
            Check(Rep(loaded) == rep, ".rep: written again");
            Check(Label(FromRep(rep.Replace("hundredths=\"5\"", "hundredths=\"-5\""))).FontSizeDecimal == 7, ".rep: a value that is not valid is ignored");

            // The metafile: a byte that was always zero
            byte[] wholemeta, meta;
            RoundTrip(Printed(MakeReport("Text", 7)), out wholemeta);
            MetaFile read = RoundTrip(Printed(MakeReport("Text", 7.05)), out meta);
            var text = (MetaObjectText)read.Pages[0].Objects.First(o => o is MetaObjectText);
            Check(text.FontSizeDecimal == 7.05, "Metafile: read again", text.FontSizeDecimal.ToString());
            Check(meta.Length == wholemeta.Length && meta.Where((b, i) => b != wholemeta[i]).Count() == 1, "Metafile: a single byte changes");

            // JSON, as the designers and the server send it
            string json = JsonConvert.SerializeObject(new LabelItem { FontSizeDecimal = 7.5 });
            Check(json.Contains("\"FontSize\":7,\"FontSizeHundredths\":50") && !json.Contains("FontSizeDecimal"), "JSON: the two parts", json);
            Check(JsonConvert.DeserializeObject<LabelItem>(json).FontSizeDecimal == 7.5, "JSON: read again");
            json = JsonConvert.SerializeObject(new LabelItem { FontSizeDecimal = 7 });
            Check(!json.Contains("Hundredths") && !json.Contains("FontSizeDecimal"), "JSON without decimals: as always", json);

            // Undo and redo
            Report undone = MakeReport("Text", 7.5);
            undone.UndoCue = new UndoCue();
            LabelItem label = Label(undone);
            var operation = new ChangeObjectOperation(OperationType.Modify, undone.UndoCue.GetGroupId()) { ComponentName = label.Name, ComponentClass = label.ClassName };
            operation.AddProperty("fontSize", PropertyType.Number, 7.5, 9);
            label.FontSizeDecimal = 9;
            undone.UndoCue.AddOperation(operation, undone);
            undone.UndoCue.Undo(undone);
            Check(label.FontSizeDecimal == 7.5, "Undo gives the decimals back", label.FontSizeDecimal.ToString());
            undone.UndoCue.Redo(undone);
            Check(label.FontSizeDecimal == 9, "Redo", label.FontSizeDecimal.ToString());

            // Bold and bold italic: the PDF of each one is the same in both orders. Other families than
            // Arial, already used above
            string[] families = { "Times New Roman", "Courier New" };
            var length = new Dictionary<string, int>();
            for (int i = 0; i < 2; i++)
                foreach (int style in i == 0 ? new[] { 1, 3 } : new[] { 3, 1 })
                {
                    Report report = MakeReport("Text", 12, style);
                    Label(report).WFontName = families[i];
                    string pdf = Pdf(new PrintOutPDF(), report.MetaFile);
                    length[i + " " + style] = pdf.Length;
                }
            Check(length["0 1"] != length["0 3"], "GDI: bold italic after bold has its own font");
            Check(length["1 1"] != length["1 3"], "GDI: bold after bold italic has its own font");

            Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
            return failures == 0 ? 0 : 1;
        }
    }
}

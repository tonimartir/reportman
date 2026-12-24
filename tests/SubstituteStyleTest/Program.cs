using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Reportman.Drawing;
using Reportman.Drawing.CrossPlatform;
using Reportman.Reporting;

// THE SUBSTITUTE OF A MISSING FAMILY KEEPS THE STYLE OF EACH REQUEST (24-12-2026).
//
// Without fontconfig (Windows, Android) the FreeType provider looks the family up in the list of enumerated
// fonts, and a family the machine does not have gets a substitute (Courier New -> Liberation Mono, Cousine,
// Droid Sans Mono...). That answer was stored in the very list of enumerated fonts, under the requested
// name, so the next style of the same family found it as a "similar font" and took it: a receipt whose first
// line is bold was printed bold from top to bottom on Android, which has no Courier.
//
// Checked by asking for families that are not installed, bold first, and in the PDF of a report.

namespace SubstituteStyleTest
{
    static class Program
    {
        static int failures;

        static void Check(bool ok, string name, string detail = "")
        {
            if (ok) Console.WriteLine("[PASS] " + name);
            else { Console.WriteLine("[FAIL] " + name + (detail.Length > 0 ? " -> " + detail : "")); failures++; }
        }

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            try
            {
                using var provider = new FontInfoFt();
                var enumerated = (IDictionary)typeof(FontInfoFt)
                    .GetField("fontlist", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
                if (enumerated.Count == 0)
                {
                    Console.WriteLine("[SKIP] fontconfig answers here: there is no enumerated list to search by name");
                    return 0;
                }
                int installed = enumerated.Count;

                // Metric aliases: a family of the Courier group this machine lacks
                string mono = Missing(enumerated, "Liberation Mono", "Cousine", "Droid Sans Mono", "Cutive Mono");
                Styles(provider, mono);
                // No alias either: the default font of the engine, which also has its four styles
                Styles(provider, "No Such Family");
                // The other way round, normal first
                string sans = Missing(enumerated, "Arimo", "Cantarell", "Liberation Sans", "Helvetica");
                Check(Pick(provider, sans, 0) == (false, false) && Pick(provider, sans, 1) == (true, false),
                    $"\"{sans}\": normal first, bold after");

                Check(enumerated.Count == installed, "the enumerated list only holds installed fonts",
                    $"{installed} -> {enumerated.Count}");

                InAPdf(Missing(enumerated, "Cousine", "Droid Sans Mono", "Cutive Mono", "Liberation Mono"));
            }
            catch (Exception ex)
            {
                Console.WriteLine("[FAIL] exception: " + ex);
                failures++;
            }
            Console.WriteLine(failures == 0 ? "ALL PASS" : failures + " FAILURE(S)");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>The first of these families that is not installed.</summary>
        static string Missing(IDictionary enumerated, params string[] families)
        {
            foreach (string family in families)
            {
                bool found = false;
                foreach (string key in enumerated.Keys)
                    if (key.Contains(family.ToUpper(), StringComparison.Ordinal))
                        found = true;
                if (!found)
                    return family;
            }
            throw new Exception("All of these are installed: " + string.Join(", ", families));
        }

        static void Styles(FontInfoFt provider, string family)
        {
            foreach (var (style, name) in new[] { (1, "bold"), (0, "normal"), (2, "italic"), (3, "bold italic"), (0, "normal again") })
            {
                var got = Pick(provider, family, style);
                Check(got == ((style & 1) > 0, (style & 2) > 0), $"\"{family}\", not installed: {name}",
                    $"bold={got.bold} italic={got.italic}");
            }
        }

        static (bool bold, bool italic) Pick(FontInfoFt provider, string family, int style)
        {
            var font = new PDFFont { WFontName = family, LFontName = family, Style = style, Size = 10 };
            typeof(FontInfoFt).GetMethod("SelectFontPorNombre", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(provider, new object[] { font });
            object picked = typeof(FontInfoFt).GetField("currentfont", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(provider);
            return ((bool)Get(picked, "bold"), (bool)Get(picked, "italic"));
        }

        static object Get(object o, string member)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            return o.GetType().GetField(member, all)?.GetValue(o) ?? o.GetType().GetProperty(member, all).GetValue(o);
        }

        /// <summary>
        /// The same word in bold and in normal: two different fonts embedded. The names of the PDF do not
        /// tell, because their style is the one the report asks for, not the one of the font that was found.
        /// </summary>
        static void InAPdf(string family)
        {
            var r = new Report();
            r.CreateNew();
            var s = r.SubReports[0].Sections[r.SubReports[0].FirstDetail];
            for (int i = 0; i < 2; i++)
            {
                var l = new LabelItem
                {
                    Report = r, Section = s, PosX = 0, PosY = i * 300, Width = 5000, Height = 300,
                    WFontName = family, LFontName = family, FontSize = 10, FontStyle = i == 0 ? 1 : 0,
                    Type1Font = PDFFontType.Embedded, Transparent = true,
                };
                r.GenerateNewName(l);
                l.Text = "TOTAL";
                s.Components.Add(l);
            }
            r.AsyncExecution = false;
            string file = Path.Combine(Path.GetTempPath(), "SubstituteStyleTest.pdf");
            using (var d = new PrintOutPDFFreeType { FileName = file, Compressed = false })
                d.Print(r.MetaFile);
            string pdf = Encoding.Latin1.GetString(File.ReadAllBytes(file));
            var fonts = new List<string>();
            foreach (Match m in Regex.Matches(pdf, @"/FontFile2 (\d+) 0 R"))
            {
                int begin = pdf.IndexOf("\n" + m.Groups[1].Value + " 0 obj", StringComparison.Ordinal);
                begin = pdf.IndexOf("stream", begin, StringComparison.Ordinal);
                fonts.Add(pdf.Substring(begin, pdf.IndexOf("endstream", begin, StringComparison.Ordinal) - begin));
            }
            Check(fonts.Count == 2 && fonts[0] != fonts[1], $"PDF, \"{family}\": bold and normal embed different fonts",
                "sizes: " + string.Join(", ", fonts.Select(f => f.Length)));
        }
    }
}

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Reportman.Drawing;
using Reportman.Reporting;

// THE HTML OF A TEXT, AS RUNS (22-12-2026).
//
// Lists, headings, links and tables print as lines of text, and the colors, sizes and fonts of CSS
// are read as a browser does (they used to be lost: a color in a span never got to the paper). The
// cases are in cases.txt, a file that the TypeScript and the Delphi / Lazarus engines check too, for
// the three to print the same.
//
// interpolation.txt has, in the same way, the {{expressions}} of an HTML text: the value of an expression
// is a text, whatever characters it has, and it used to be read as HTML.
//
//   dotnet run              checks the cases
//   dotnet run -- --write   writes the results of both files again: review them before keeping them

namespace HtmlTextParserTest
{
    static class Program
    {
        static string Describe(string html)
        {
            var result = new StringBuilder();
            foreach (HtmlFormatRun run in HtmlTextParser.Parse(html, "Def"))
            {
                var format = new List<string>();
                string style = (run.Bold ? "B" : "") + (run.Italic ? "I" : "") + (run.Underline ? "U" : "") + (run.StrikeOut ? "S" : "");
                if (style.Length > 0) format.Add(style);
                if (run.FontFamily != "Def") format.Add("f=" + run.FontFamily);
                if (run.HasFontSize) format.Add("z=" + run.FontSize.ToString("0.##", CultureInfo.InvariantCulture));
                if (run.HasColor) format.Add("c=" + run.Color.ToString("X6", CultureInfo.InvariantCulture));
                if (run.HasBackColor) format.Add("b=" + run.BackColor.ToString("X6", CultureInfo.InvariantCulture));
                if (run.Align != HtmlTextAlign.None) format.Add("a=" + HtmlTextParser.ToHtmlAlign(run.Align));
                result.Append('[').Append(run.Text.Replace("\n", "\\n"));
                if (format.Count > 0) result.Append('{').Append(string.Join(' ', format)).Append('}');
                result.Append(']');
            }
            return result.ToString();
        }

        /// <summary>A label with access to the evaluation of its text.</summary>
        class TestLabel : LabelItem
        {
            public string Evaluate(string text) => EvaluateHtmlExpressions(text);
        }

        static string Interpolate(string template, string value)
        {
            var report = new Report();
            report.CreateNew();
            void AddParam(string name, ParamType type, Variant paramValue) =>
                report.Params.Add(new Param { Alias = name, ParamType = type, Value = paramValue });
            AddParam("A", ParamType.String, value);
            AddParam("B", ParamType.String, "other");
            AddParam("C", ParamType.String, "#0000ff");
            AddParam("N", ParamType.Integer, 10);
            AddParam("D", ParamType.String, new Variant());
            report.InitEvaluator();
            report.InitializeParams();
            return new TestLabel { Report = report, IsHtml = true }.Evaluate(template);
        }

        static int CheckInterpolation(bool write, out int cases)
        {
            string file = CasesFile("interpolation.txt");
            string[] lines = File.ReadAllLines(file);
            int failures = 0;
            cases = 0;
            for (int i = 0; i + 3 < lines.Length; i++)
            {
                if (!lines[i].StartsWith("> ", StringComparison.Ordinal)) continue;
                cases++;
                string html = Interpolate(lines[i].Substring(2), lines[i + 1].Substring(2).Replace("\\n", "\n"));
                string[] result = { "= " + html.Replace("\n", "\\n"), "  " + Describe(html) };
                if (write)
                    result.CopyTo(lines, i + 2);
                else if (lines[i + 2] != result[0] || lines[i + 3] != result[1])
                {
                    failures++;
                    Console.WriteLine("[FAIL] " + lines[i].Substring(2) + "\n  expected " + lines[i + 2] + "\n         " + lines[i + 3]
                        + "\n  given    " + result[0] + "\n         " + result[1]);
                }
            }
            if (write)
                File.WriteAllText(file, string.Join("\n", lines) + "\n");
            return failures;
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            // A decimal comma, for the sizes of CSS (12.5pt) not to depend on the culture
            CultureInfo.CurrentCulture = new CultureInfo("es-ES");

            string file = CasesFile("cases.txt");
            string[] lines = File.ReadAllLines(file);
            int cases = 0, failures = 0;
            for (int i = 0; i + 1 < lines.Length; i++)
            {
                if (!lines[i].StartsWith("> ", StringComparison.Ordinal)) continue;
                cases++;
                string result = "= " + Describe(lines[i].Substring(2).Replace("\\n", "\n"));
                if (args.Contains("--write"))
                    lines[i + 1] = result;
                else if (lines[i + 1] != result)
                {
                    failures++;
                    Console.WriteLine("[FAIL] " + lines[i].Substring(2) + "\n  expected " + lines[i + 1] + "\n  given    " + result);
                }
            }
            if (args.Contains("--write"))
                File.WriteAllText(file, string.Join("\n", lines) + "\n");
            failures += CheckInterpolation(args.Contains("--write"), out int interpolations);
            cases += interpolations;
            Console.WriteLine(failures == 0 ? $"ALL PASS ({cases} cases)" : $"{failures} FAILURE(S) of {cases} cases");
            return failures == 0 && cases > 0 ? 0 : 1;
        }

        static string CasesFile(string name, [CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source), name);
    }
}

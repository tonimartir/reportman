using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Reportman.Drawing;

// THE HTML OF A TEXT, AS RUNS (22-12-2026).
//
// Lists, headings, links and tables print as lines of text, and the colors, sizes and fonts of CSS
// are read as a browser does (they used to be lost: a color in a span never got to the paper). The
// cases are in cases.txt, a file that the TypeScript and the Delphi / Lazarus engines check too, for
// the three to print the same.
//
//   dotnet run              checks the cases
//   dotnet run -- --write   writes the results of cases.txt again: review them before keeping them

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

        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            // A decimal comma, for the sizes of CSS (12.5pt) not to depend on the culture
            CultureInfo.CurrentCulture = new CultureInfo("es-ES");

            string file = CasesFile();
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
            Console.WriteLine(failures == 0 ? $"ALL PASS ({cases} cases)" : $"{failures} FAILURE(S) of {cases} cases");
            return failures == 0 && cases > 0 ? 0 : 1;
        }

        static string CasesFile([CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source), "cases.txt");
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Reportman.Drawing;

namespace MetafileEnginesTest
{
    // The metafiles of every engine and version (31-12-2026): the ones Delphi (.del) and this engine (.net)
    // write today, and as their older versions wrote them, without the mark that says how the records are
    // and with the records of Delphi in 2025 and before. expected.txt is what both engines read in each one.
    // The files are the ones of the TypeScript test (packages/reportman-metafile/test/engines.test.ts) and
    // of tests/metafile_engines_test in the Delphi repository.
    //
    //   MetafileEnginesTest [folder]
    class Program
    {
        static string Bit(bool value)
        {
            return value ? "1" : "0";
        }

        static List<string> Dump(MetaFile meta)
        {
            var lines = new List<string> { $"pages {meta.Pages.CurrentCount} author {meta.DocAuthor} files {meta.EmbeddedFiles.Count}" };
            for (int p = 0; p < meta.Pages.CurrentCount; p++)
            {
                MetaPage page = meta.Pages[p];
                lines.Add("page " + page.Objects.Count);
                foreach (MetaObject o in page.Objects)
                {
                    string s = $"{(int)o.MetaType} {o.Top} {o.Left} {o.Width} {o.Height}";
                    if (o is MetaObjectText t)
                        s += $" {page.GetText(t).Replace("\r", "").Replace("\n", "~")}|{page.GetWFontNameText(t)}|{page.GetLFontNameText(t)} {FontSizes.ToText(t.FontSizeDecimal)}" +
                            $" r{t.FontRotation} s{t.FontStyle} t{(int)t.Type1Font} c{t.FontColor} b{t.BackColor} tr{Bit(t.Transparent)} cut{Bit(t.CutText)} al{t.Alignment}" +
                            $" ww{Bit(t.WordWrap)} rtl{Bit(t.RightToLeft)} ps{(int)t.PrintStep} html{Bit(t.IsHtml)}";
                    else if (o is MetaObjectDraw d)
                        s += $" {(int)d.DrawStyle} {d.BrushStyle} {d.BrushColor} {d.PenStyle} {d.PenWidth} {d.PenColor}";
                    else if (o is MetaObjectImage i)
                        s += $" {i.CopyMode} {(int)i.DrawImageStyle} {i.DPIRes} {Bit(i.PreviewOnly)} {i.StreamPos} {i.StreamSize} {Bit(i.SharedImage)}";
                    if (o.AnnotationS > 0)
                        s += " note " + page.GetAnnotationText(o);
                    lines.Add(s);
                }
            }
            return lines;
        }

        static MetaFile Load(byte[] bytes)
        {
            var meta = new MetaFile();
            using (var stream = new MemoryStream(bytes))
                meta.LoadFromStream(stream, true);
            return meta;
        }

        static string Difference(List<string> expected, List<string> found)
        {
            for (int i = 0; i < Math.Max(expected.Count, found.Count); i++)
            {
                string a = i < expected.Count ? expected[i] : "(end)", b = i < found.Count ? found[i] : "(end)";
                if (a != b)
                    return $"line {i + 1}: expected {a}, found {b}";
            }
            return "";
        }

        static int Main(string[] args)
        {
            string folder = args.Length > 0 ? args[0] :
                Path.Combine(AppContext.BaseDirectory, "../../../../../typescript/packages/reportman-metafile/test/fixtures/engines");
            var expected = new Dictionary<string, List<string>>();
            string name = "";
            foreach (string line in File.ReadAllLines(Path.Combine(folder, "expected.txt")))
                if (line.StartsWith("# "))
                    expected[name = line.Substring(2)] = new List<string>();
                else
                    expected[name].Add(line);
            int failures = 0;
            foreach (string file in expected.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                string problem;
                try
                {
                    MetaFile meta = Load(File.ReadAllBytes(Path.Combine(folder, file)));
                    problem = Difference(expected[file], Dump(meta));
                    if (problem.Length == 0)
                    {
                        // Written again by this engine, compressed too, it says the same
                        foreach (bool compressed in new[] { false, true })
                            using (var stream = new MemoryStream())
                            {
                                meta.SaveToStream(stream, compressed);
                                problem += Difference(expected[file], Dump(Load(stream.ToArray())));
                            }
                    }
                }
                catch (Exception e)
                {
                    problem = e.GetType().Name + " " + e.Message;
                }
                Console.WriteLine((problem.Length == 0 ? "[PASS] " : "[FAIL] ") + file + (problem.Length == 0 ? "" : " -> " + problem));
                if (problem.Length > 0)
                    failures++;
            }
            Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
            return failures == 0 ? 0 : 1;
        }
    }
}

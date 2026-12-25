using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Reportman.Drawing;
using Reportman.Reporting;

namespace EscPosReceiptTest
{
    // The lines of the text driver (25-12-2026), with the Delphi driver (rptextdriver.pas) as the
    // reference: texts that do not fit, that overlap or that take several lines, long rolls, the
    // line spacing of the TM-88, the columns in UTF-8 and the underline and the red alone.
    static class TextLineChecks
    {
        const int Row = 240;        // one row at 6 lpi
        const int Col = 120;        // one column at 12 cpi (10 pt)
        const int Bold = 1, Underline = 4, Red = 0x0000FF;

        class Text
        {
            public int Col, Row, Width = 10, Rows = 1, Style, Color;
            public string Value = "";
            public TextAlignType Align = TextAlignType.Left;
            public bool Cut, Wrap;
        }

        static byte[] Print(string driver, int rows, short lpi, params Text[] texts)
        {
            Report report = new Report();
            report.CreateNew();
            report.PageSize = PageSizeType.User;
            report.CustomPageWidth = 38 * Col;
            report.CustomPageHeight = rows * 144000 / lpi;
            report.LeftMargin = report.RightMargin = report.TopMargin = report.BottomMargin = 0;
            report.LinesPerInch = lpi;
            SubReport subrep = report.SubReports[0];
            Section detail = subrep.Sections[subrep.FirstDetail];
            detail.Width = 38 * Col;
            detail.Height = rows * 144000 / lpi;
            foreach (Text t in texts)
            {
                LabelItem label = new LabelItem { Report = report };
                report.GenerateNewName(label);
                label.Section = detail;
                label.PosX = t.Col * Col; label.PosY = t.Row * 144000 / lpi;
                label.Width = t.Width * Col; label.Height = t.Rows * 144000 / lpi;
                label.WFontName = "Arial"; label.LFontName = "Arial";
                label.FontSize = 10; label.FontStyle = t.Style; label.FontColor = t.Color;
                label.Alignment = t.Align; label.CutText = t.Cut; label.WordWrap = t.Wrap;
                label.Transparent = true; label.Text = t.Value;
                detail.Components.Add(label);
            }
            using (PrintOutText printer = new PrintOutText())
            {
                printer.ForceDriverName = driver;
                printer.OverrideOemConvert = PrintOutText.OemConvertOverride.True;
                printer.Print(report.MetaFile);
                return printer.PrintResultStream.ToArray();
            }
        }

        // The bytes of a printed line without the line feed, the first one of the paper without the init
        static byte[][] Lines(byte[] bytes)
        {
            List<byte[]> lines = new List<byte[]>();
            List<byte> line = new List<byte>();
            foreach (byte b in bytes)
                if (b == 10) { lines.Add(line.ToArray()); line.Clear(); }
                else if (b != 13) line.Add(b);
            return lines.ToArray();
        }

        // What a line says, without its escape codes
        static string[] Said(byte[] bytes, Encoding encoding)
        {
            List<byte> clean = new List<byte>();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == 28 && bytes[i + 1] == (byte)'(') { i += 4 + bytes[i + 3]; continue; }
                if (bytes[i] != 27) { if (bytes[i] >= 32 || bytes[i] == 10) clean.Add(bytes[i]); continue; }
                char c = (char)bytes[++i];
                if ("!t3-rxUCJ".IndexOf(c) >= 0) i++;
                else if (c == 'p') i += 3;
            }
            return encoding.GetString(clean.ToArray()).Split('\n').Select(l => l.TrimEnd()).ToArray();
        }

        static string First(string driver, params Text[] texts)
        {
            return Said(Print(driver, 4, 600, texts), Encoding.GetEncoding(850))[0];
        }

        static bool Contains(byte[] bytes, params byte[] part)
        {
            for (int i = 0; i + part.Length <= bytes.Length; i++)
                if (bytes.Skip(i).Take(part.Length).SequenceEqual(part)) return true;
            return false;
        }

        public static void Run(Action<bool, string, string> check)
        {
            void Says(string name, string got, string expected) =>
                check(got == expected, name, "\"" + got + "\", expected \"" + expected + "\"");
            const string tm = "EPSONTM88II";

            // --- A text that does not fit is written whole, as Delphi does ---
            Says("Fit: 120 in two columns", First(tm, new Text { Value = "120", Width = 2 }), "120");
            Says("Fit: 120 in two columns, clipped", First(tm, new Text { Value = "120", Width = 2, Cut = true }), "120");
            Says("Fit: 120 to the right of columns 4 and 5", First(tm, new Text { Value = "120", Col = 4, Width = 2, Align = TextAlignType.Right }), "   120");
            Says("Fit: to the right, longer than all it has on its left", First(tm, new Text { Value = "1234567", Col = 1, Width = 2, Align = TextAlignType.Right }), "1234567");
            Says("Fit: several lines", string.Join("|", Said(Print(tm, 4, 600, new Text { Value = "12345\nab\n678", Width = 2, Rows = 3 }), Encoding.ASCII).Take(3)), "12345|ab|678");
            Says("Fit: the edge of the paper still cuts", First(tm, new Text { Value = "ABCDE", Col = 35, Width = 3 }), new string(' ', 35) + "ABC");
            Says("Fit: a text that fits is the same", First(tm, new Text { Value = "12", Col = 3, Width = 2 }), "   12");

            // --- Two texts one over the other: each column once ---
            Text duo = new Text { Value = " DUO DE FOIE", Col = 1, Width = 14 }, minus = new Text { Value = "-1", Width = 2 };
            Says("Overlap: DUO DE FOIE and -1", First(tm, duo, minus), "-1DUO DE FOIE");
            Text letters = new Text { Value = "ABCDEFGHIJ" }, xy = new Text { Value = "xy", Col = 3, Width = 2 };
            Says("Overlap: xy inside ABCDEFGHIJ", First(tm, letters, xy), "ABCxyFGHIJ");
            Says("Overlap: ABCDEFGHIJ over xy", First(tm, xy, letters), "ABCDEFGHIJ");
            Says("Overlap: a shorter text on the same column", First(tm, letters, new Text { Value = "xy", Width = 2 }), "xyCDEFGHIJ");
            Says("Overlap: three texts", First(tm, letters, xy, new Text { Value = "12", Col = 4, Width = 2 }), "ABCx12GHIJ");
            Says("Overlap: an empty text inside another one", First(tm, letters, xy, new Text { Value = "\n\n", Col = 5, Width = 2, Rows = 3 }), "ABCxyFGHIJ");
            byte[] styled = Lines(Print("EPSON-ESCP", 4, 600, new Text { Value = "ABCDEFGHIJ", Style = Bold }, xy))[0];
            byte[] on = { 27, (byte)'E' }, off = { 27, 45, 0, 27, (byte)'F', 27, (byte)'5' };
            byte[] expected = on.Concat(Encoding.ASCII.GetBytes("ABC")).Concat(off).Concat(Encoding.ASCII.GetBytes("xy"))
                .Concat(on).Concat(Encoding.ASCII.GetBytes("FGHIJ")).Concat(off).ToArray();
            check(styled.Skip(styled.Length - expected.Length).SequenceEqual(expected), "Overlap: the bold text keeps its style on both sides",
                BitConverter.ToString(styled));
            Says("No overlap: as always", First(tm, new Text { Value = "Cafe", Width = 5 }, new Text { Value = "1,50", Col = 20, Width = 4 }), "Cafe                1,50");

            // --- A clipped text with word wrap measures its lines ---
            using (PrintOutText printer = new PrintOutText())
            {
                printer.ForceDriverName = tm;
                MetaFile meta = new MetaFile { CustomX = 38 * Col, CustomY = 20 * Row, LinesPerInch = 600 };
                printer.NewDocument(meta);
                TextObjectStruct four = new TextObjectStruct
                {
                    Text = "aaaa bbbb cccc dddd", LFontName = "Arial", WFontName = "Arial", FontSize = 10,
                    CutText = true, WordWrap = true, PrintStep = PrintStepType.BySize
                };
                int Measure(int rows) => printer.TextExtent(four, new System.Drawing.Point(5 * Col, rows * Row)).Y;
                check(Measure(4) == 4 * Row, "Measure: four lines with room for four", Measure(4) + "");
                check(Measure(9) == 4 * Row, "Measure: four lines with room for nine", Measure(9) + "");
                check(Measure(2) == 2 * Row, "Measure: four lines with room for two", Measure(2) + "");
                four.CutText = false;
                check(Measure(2) == 4 * Row, "Measure: without clipping it is the same as before", Measure(2) + "");
            }

            // --- Long rolls ---
            Text first = new Text { Value = "PRIMERA" }, last = new Text { Value = "ULTIMA", Row = 699 };
            foreach (string driver in new[] { tm, "EPSONTM88UTF8CUT", "EPSONTMU210", "PLAIN" })
            {
                string got;
                try
                {
                    string[] rows = Said(Print(driver, 700, 600, first, last), Encoding.ASCII);
                    got = rows[0] + "|" + rows[699] + "|" + rows.Length;
                }
                catch (Exception e) { got = e.Message; }
                check(got.StartsWith("PRIMERA|ULTIMA|"), "700 lines: " + driver, got);
            }
            foreach (string driver in new[] { "EPSON", "EPSON-ESCP", "EPSON-ESCPQ", "EPSON-MASTER", "IBMPROPRINTER", "HP-PCL" })
            {
                bool raised = false;
                try { Print(driver, 700, 600, first); } catch (Exception e) { raised = e.Message.Contains("255"); }
                check(raised, "700 lines: " + driver + " sends the lines in a byte and raises the error", "");
            }

            // --- The line spacing of the TM-88: ESC 3 n, in 1/360 of an inch ---
            foreach (string driver in new[] { tm, "EPSONTM88IICUT", "EPSONTM88CP850", "EPSONTM88CP858CUT", "EPSONTM88UTF8" })
            {
                byte[] nine = Print(driver, 4, 900, first);
                check(Contains(nine, 27, (byte)'3', 40), "Line spacing: 9 lines per inch are ESC 3 40 with " + driver, BitConverter.ToString(nine.Take(20).ToArray()));
                check(!Contains(nine, 27, 3), "Line spacing: no ESC 0x03 with " + driver, "");
                check(Contains(Print(driver, 4, 600, first), 27, (byte)'2'), "Line spacing: 6 lines per inch are ESC 2 with " + driver, "");
            }

            // --- The columns count characters, not bytes ---
            foreach (var c in new[] { ("EPSONTM88UTF8", 65001), ("EPSONTM88CP858", 858) })
            {
                string line = Said(Print(c.Item1, 4, 600, new Text { Value = "CAFÉ PIÑA", Width = 12 }, new Text { Value = "1,50 €", Col = 30, Width = 8 }),
                    Encoding.GetEncoding(c.Item2))[0];
                Says("Columns: the amount at column 30 with " + c.Item1, line, "CAFÉ PIÑA".PadRight(30) + "1,50 €");
            }

            // --- The underline alone and the red alone ---
            byte[] under = Print("EPSON-ESCP", 4, 600, new Text { Value = "solo", Style = Underline });
            check(Contains(under, 27, 45, 1, (byte)'s', (byte)'o', (byte)'l', (byte)'o', 27, 45, 0), "Underline alone is underlined", BitConverter.ToString(Lines(under)[0]));
            byte[] red = Print("EPSONTMU210", 4, 600, new Text { Value = "rojo", Color = Red }, new Text { Value = "negro", Col = 20 });
            check(Contains(red, 27, (byte)'r', 1, (byte)'r', (byte)'o', (byte)'j', (byte)'o', 27, (byte)'r', 0), "Red alone is printed in red, and then black", BitConverter.ToString(Lines(red)[0]));
            byte[] plain = Print(tm, 4, 600, new Text { Value = "rojo", Color = Red });
            check(plain.SequenceEqual(Print(tm, 4, 600, new Text { Value = "rojo" })), "A printer without red prints the same bytes", "");
            byte[] blue = Print("EPSONTMU210", 4, 600, new Text { Value = "azul", Color = 0xFF0000 }, new Text { Value = "blanco", Row = 1, Color = 0xFFFFFF });
            check(!Contains(blue, 27, (byte)'r', 1), "Blue and white are not red", "");
        }
    }
}

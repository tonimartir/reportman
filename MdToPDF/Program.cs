using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Reportman.Drawing;
using Reportman.Drawing.Json;
using Reportman.Reporting.Markdown;

namespace MdToPDF
{
    /// <summary>The command line: a Markdown file to PDF, a Reportman metafile or the metafile as JSON.</summary>
    public static class MdToPdfCommand
    {
        public const int Done = 0, UsageError = 1, InputError = 2, RenderError = 3;

        const string Usage =
@"MdToPDF converts a Markdown file into a PDF with the Reportman engine.

Usage:
  MdToPDF <input.md> [-o|--output <file>] [-f|--format pdf|metafile|json] [--fonts <dir>]... [--quiet]

  -o, --output   The output file. Default: the input name with the extension of the format.
  -f, --format   pdf, metafile (.rpmf) or json. Default: from the output extension, else pdf.
  --fonts        A folder with more fonts (TrueType/OpenType). May be repeated.
  --quiet        Do not print the warnings.
  -h, --help     This help.

The look of the document comes from the front matter of the Markdown (page, margins, font,
header, footer, logo...): see Reportman.Reporting.Markdown/README.md.

Exit codes: 0 done, 1 usage, 2 input error, 3 render error.";

        /// <summary>Runs the command; returns the exit code.</summary>
        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            string input = null, outputPath = null, format = null;
            bool quiet = false;
            var fonts = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                switch (a)
                {
                    case "-h":
                    case "--help":
                    case "/?":
                        output.WriteLine(Usage);
                        return Done;
                    case "-o":
                    case "--output":
                        if (++i >= args.Length) return Fail(error, "missing file after " + a);
                        outputPath = args[i];
                        break;
                    case "-f":
                    case "--format":
                        if (++i >= args.Length) return Fail(error, "missing format after " + a);
                        format = args[i].ToLowerInvariant();
                        break;
                    case "--fonts":
                        if (++i >= args.Length) return Fail(error, "missing folder after " + a);
                        fonts.Add(args[i]);
                        break;
                    case "--quiet":
                        quiet = true;
                        break;
                    default:
                        if (a.StartsWith("-") && a.Length > 1)
                            return Fail(error, "unknown option " + a);
                        if (input != null)
                            return Fail(error, "only one input file");
                        input = a;
                        break;
                }
            }
            if (input == null)
                return Fail(error, "missing the input file");
            if (format == null)
                format = FormatOf(outputPath) ?? "pdf";
            if (format == "rpmf")
                format = "metafile";
            if (format != "pdf" && format != "metafile" && format != "json")
                return Fail(error, "the format is pdf, metafile or json, not " + format);
            if (outputPath == null)
                outputPath = Path.ChangeExtension(input, format == "pdf" ? ".pdf" : format == "json" ? ".json" : ".rpmf");
            foreach (string dir in fonts)
            {
                if (!Directory.Exists(dir))
                    return Fail(error, "the fonts folder does not exist: " + dir, InputError);
                FontInfoFt.ExtraFontDirectories.Add(Path.GetFullPath(dir));
            }

            MarkdownConversion conversion;
            try
            {
                conversion = MarkdownConverter.ConvertFile(input);
            }
            catch (MarkdownFormatException ex)
            {
                return Fail(error, input + ": " + ex.Message, InputError);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Fail(error, "cannot read " + input + ": " + ex.Message, InputError);
            }
            using (conversion)
            {
                if (!quiet)
                    foreach (MarkdownWarning w in conversion.Warnings)
                        error.WriteLine("warning: " + input + ": " + w);
                try
                {
                    byte[] pdf = conversion.RenderPdf();
                    string dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    switch (format)
                    {
                        case "pdf":
                            File.WriteAllBytes(outputPath, pdf);
                            break;
                        case "metafile":
                            using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
                                conversion.SaveMetaFile(fs);
                            break;
                        case "json":
                            File.WriteAllText(outputPath, MetaFileJson.Serialize(conversion.MetaFile, indented: true),
                                new UTF8Encoding(false));
                            break;
                    }
                }
                catch (Exception ex)
                {
                    return Fail(error, "cannot render " + input + ": " + ex.Message, RenderError);
                }
                if (!quiet)
                    output.WriteLine(outputPath + " (" + conversion.PageCount + (conversion.PageCount == 1 ? " page)" : " pages)"));
            }
            return Done;
        }

        static string FormatOf(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".pdf": return "pdf";
                case ".json": return "json";
                case ".rpmf": return "metafile";
                default: return null;
            }
        }

        static int Fail(TextWriter error, string message, int code = UsageError)
        {
            error.WriteLine("MdToPDF: " + message);
            if (code == UsageError)
                error.WriteLine("Run MdToPDF --help for the usage.");
            return code;
        }
    }

    static class Program
    {
        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            return MdToPdfCommand.Run(args, Console.Out, Console.Error);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using Markdig;
using Reportman.Drawing;
using Reportman.Drawing.CrossPlatform;
using Reportman.Reporting;

namespace Reportman.Reporting.Markdown
{
    /// <summary>Where the conversion reads the images the Markdown refers to.</summary>
    public sealed class MarkdownConversionOptions
    {
        /// <summary>The folder relative image paths are read from (the folder of the .md); the current folder when empty.</summary>
        public string BaseDirectory { get; set; } = "";

        /// <summary>
        /// Optional: returns the bytes of an image path as written in the Markdown (unescaped), or null to fall back to
        /// <see cref="BaseDirectory"/>. Hosts that keep their files elsewhere (a database, a conversation) use it.
        /// </summary>
        public Func<string, byte[]> ResourceResolver { get; set; }

        /// <summary>
        /// True (the default) to read images from the file system when the resolver has none. A server sets it to
        /// false so that images come only from <see cref="ResourceResolver"/>, which applies its own rules: a Markdown
        /// written by someone else must not read any file of the machine.
        /// </summary>
        public bool ReadFiles { get; set; } = true;
    }

    /// <summary>
    /// Markdown to a Reportman report, and from there to PDF, metafile or JSON. The conversion is deterministic:
    /// the same Markdown, images and fonts give the same report and the same PDF bytes.
    /// </summary>
    /// <example>
    /// <code>
    /// using var conversion = MarkdownConverter.ConvertFile("report.md");
    /// File.WriteAllBytes("report.pdf", conversion.RenderPdf());
    /// </code>
    /// </example>
    public static class MarkdownConverter
    {
        static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
            .UsePipeTables()
            .UseTaskLists()
            .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
            .UseAutoLinks()
            .UseGenericAttributes() // must be the last extension
            .Build();

        /// <summary>Converts Markdown text.</summary>
        /// <exception cref="MarkdownFormatException">The front matter has an invalid value.</exception>
        public static MarkdownConversion Convert(string markdown, MarkdownConversionOptions options = null)
        {
            options = options ?? new MarkdownConversionOptions();
            var warnings = new List<MarkdownWarning>();
            DocumentSettings settings = FrontMatter.Parse(markdown, warnings, out string body);
            var builder = new ReportBuilder(settings);
            var document = Markdig.Markdown.Parse(Lenient.ImageDestinations(body), Pipeline);
            new MarkdownRenderer(builder, settings, options, warnings).Render(document);
            return new MarkdownConversion(builder.Report, settings, warnings);
        }

        /// <summary>Converts a Markdown file; its images are read from its folder.</summary>
        public static MarkdownConversion ConvertFile(string path)
        {
            string full = Path.GetFullPath(path);
            return Convert(File.ReadAllText(full), new MarkdownConversionOptions { BaseDirectory = Path.GetDirectoryName(full) });
        }

        /// <summary>Markdown text straight to PDF bytes.</summary>
        public static byte[] ToPdf(string markdown, MarkdownConversionOptions options, out IReadOnlyList<MarkdownWarning> warnings)
        {
            using (MarkdownConversion conversion = Convert(markdown, options))
            {
                warnings = conversion.Warnings;
                return conversion.RenderPdf();
            }
        }
    }

    /// <summary>The report built from a Markdown document, ready to be laid out and exported.</summary>
    public sealed class MarkdownConversion : IDisposable
    {
        bool laidOut;

        internal MarkdownConversion(Report report, DocumentSettings settings, List<MarkdownWarning> warnings)
        {
            Report = report;
            Settings = settings;
            Warnings = warnings.AsReadOnly();
        }

        /// <summary>The report. It can be saved, or run with any driver.</summary>
        public Report Report { get; }

        /// <summary>The look read from the front matter.</summary>
        public DocumentSettings Settings { get; }

        /// <summary>What could not be rendered as written.</summary>
        public IReadOnlyList<MarkdownWarning> Warnings { get; }

        /// <summary>The metafile; computed by <see cref="RenderPdf"/> or <see cref="LayOut"/>.</summary>
        public MetaFile MetaFile => Report.MetaFile;

        /// <summary>The number of pages, once laid out.</summary>
        public int PageCount => laidOut ? Report.MetaFile.Pages.CurrentCount : 0;

        /// <summary>Lays the document out (with the FreeType PDF driver, which measures the text) and returns the PDF.</summary>
        /// <param name="compressed">False writes uncompressed page streams (readable, bigger).</param>
        public byte[] RenderPdf(bool compressed = true)
        {
            Report.AsyncExecution = false;
            Report.TwoPass = true;
            Report.MetaFile.Clear();
            using (var pdf = new PrintOutPDFFreeType())
            {
                pdf.FileName = "";
                pdf.Compressed = compressed;
                pdf.PDFConformance = Report.PDFConformance;
                pdf.EmptyReportThrowException = false;
                pdf.Print(Report.MetaFile);
                laidOut = true;
                using (var ms = new MemoryStream())
                {
                    pdf.PDFStream.Position = 0;
                    pdf.PDFStream.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        /// <summary>Lays the document out without keeping the PDF.</summary>
        public MetaFile LayOut()
        {
            if (!laidOut)
                RenderPdf();
            return Report.MetaFile;
        }

        /// <summary>Writes the laid out metafile (.rpmf), which the Reportman previewers open.</summary>
        public void SaveMetaFile(Stream stream, bool compressed = true)
        {
            LayOut().SaveToStream(stream, compressed);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Report.Dispose();
        }
    }
}

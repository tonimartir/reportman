using System.Text;
using System.Text.Json;
using Reportman.Drawing;
using Reportman.Drawing.CrossPlatform;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>An execution error the designer can point at: which component, which property.</summary>
public sealed class ReportExecutionException : Exception
{
    public string? ComponentName { get; }
    public string? PropertyName { get; }

    public ReportExecutionException(string message, string? componentName, string? propertyName, Exception inner)
        : base(message, inner)
    {
        ComponentName = componentName;
        PropertyName = propertyName;
    }
}

/// <summary>
/// The report printed nothing: its main datasets returned no rows (the engine's «No data available to
/// print»). Not a failure of the report: usually a parameter value or a filter that leaves nothing.
/// </summary>
public sealed class ReportNoDataException : Exception
{
    public ReportNoDataException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Runs a report in this process. This is the public execution path: the designer's preview, the
/// external callers of the execution API and, later, the scheduler all come through here.
/// </summary>
public sealed class ReportExecutionService
{
    private readonly ReportDocumentService _documents;
    private readonly ILogger<ReportExecutionService> _logger;

    public ReportExecutionService(ReportDocumentService documents, ILogger<ReportExecutionService> logger)
    {
        _documents = documents;
        _logger = logger;
    }

    /// <summary>The output formats of the execution API. PDF is the default; the rest are what repwebexe offered.</summary>
    public static readonly IReadOnlyDictionary<string, (string ContentType, string Extension)> Formats = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = ("application/pdf", "pdf"),
        ["metafile"] = ("application/x-reportman-metafile", "rpmf"),
        ["text"] = ("text/plain; charset=utf-8", "txt"),
        ["csv"] = ("text/csv; charset=utf-8", "csv"),
    };

    /// <summary>Executes to the requested format: pdf, metafile (the engine's own document, zlib), text (plain printer driver) or csv.</summary>
    public (byte[] Bytes, string ContentType, string Extension) Execute(Report report, IReadOnlyDictionary<string, JsonElement>? parameters, string? format)
    {
        format = string.IsNullOrWhiteSpace(format) ? "pdf" : format.Trim();
        if (!Formats.TryGetValue(format, out var meta)) throw new ArgumentException("Unknown format '" + format + "'. Use pdf, metafile, text or csv.");
        var bytes = format.ToLowerInvariant() switch
        {
            "pdf" => ExecuteToPdf(report, parameters),
            "metafile" => ExecuteToMetafile(report, parameters),
            "text" => ExecuteToText(report, parameters),
            "csv" => ExecuteToCsv(report, parameters),
            _ => throw new ArgumentException("Unknown format"),
        };
        return (bytes, meta.ContentType, meta.Extension);
    }

    /// <summary>The calculated metafile, saved compressed: what the Delphi/C# viewers and printreptopdf open.</summary>
    public byte[] ExecuteToMetafile(Report report, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        return Run(report, parameters, () =>
        {
            // The PDF driver drives the calculation (font metrics); the metafile is the result.
            var printer = new PrintOutPDFFreeType { FileName = "", Compressed = report.PDFCompressed, PDFConformance = report.PDFConformance, EmptyReportThrowException = true };
            printer.Print(report.MetaFile);
            using var stream = new MemoryStream();
            report.MetaFile.SaveToStream(stream, true);
            return stream.ToArray();
        });
    }

    /// <summary>Plain text through the engine's text printer driver (PLAIN).</summary>
    public byte[] ExecuteToText(Report report, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        return Run(report, parameters, () =>
        {
            var printer = new PrintOutText { ForceDriverName = "PLAIN", EmptyReportThrowException = true };
            printer.Print(report.MetaFile);
            return Encoding.UTF8.GetBytes(printer.PrintResult ?? "");
        });
    }

    /// <summary>The text of every page as CSV (semicolon separated, quoted), like repwebexe's CSV output.</summary>
    public byte[] ExecuteToCsv(Report report, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        return Run(report, parameters, () =>
        {
            var printer = new PrintOutPDFFreeType { FileName = "", Compressed = report.PDFCompressed, PDFConformance = report.PDFConformance, EmptyReportThrowException = true };
            printer.Print(report.MetaFile);
            var csv = PrintOutCSV.ExportToCSV(report.MetaFile, true, 1, 1, ";", '"');
            return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        });
    }

    private byte[] Run(Report report, IReadOnlyDictionary<string, JsonElement>? parameters, Func<byte[]> produce)
    {
        // A report of the Delphi engine runs converted (the parameters it adds for its SQL can be given)
        report.ConvertToDotNet();
        ApplyParameters(report, parameters);
        _documents.BindConnections(report);
        report.AsyncExecution = false;
        try
        {
            return produce();
        }
        catch (NoDataToPrintException ex)
        {
            throw new ReportNoDataException(ex.Message, ex);
        }
        catch (ReportException ex)
        {
            throw new ReportExecutionException(ex.Message, ex.Item?.Name, ex.PropertyName, ex);
        }
        catch (ReportNamedException ex)
        {
            throw new ReportExecutionException(ex.Message, ex.ItemName, ex.PropertyName, ex);
        }
        finally
        {
            ReportConnections.DisconnectAll(report);
        }
    }

    /// <summary>Executes to PDF with the cross-platform FreeType driver (no GDI, works in Linux).</summary>
    public byte[] ExecuteToPdf(Report report, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        report.ConvertToDotNet();
        ApplyParameters(report, parameters);
        _documents.BindConnections(report);
        report.AsyncExecution = false;

        try
        {
            var printer = new PrintOutPDFFreeType
            {
                FileName = "",
                Compressed = report.PDFCompressed,
                PDFConformance = report.PDFConformance,
                // An empty report is said, not printed: without it the driver produced no document and
                // the preview failed with «Object reference not set to an instance of an object».
                EmptyReportThrowException = true,
            };
            printer.Print(report.MetaFile);

            var stream = printer.PDFStream;
            if (stream is MemoryStream ms)
                return ms.ToArray();
            using var copy = new MemoryStream();
            stream.Position = 0;
            stream.CopyTo(copy);
            return copy.ToArray();
        }
        catch (NoDataToPrintException ex)
        {
            throw new ReportNoDataException(ex.Message, ex);
        }
        catch (ReportException ex)
        {
            throw new ReportExecutionException(ex.Message, ex.Item?.Name, ex.PropertyName, ex);
        }
        catch (ReportNamedException ex)
        {
            throw new ReportExecutionException(ex.Message, ex.ItemName, ex.PropertyName, ex);
        }
        finally
        {
            ReportConnections.DisconnectAll(report);
        }
    }

    /// <summary>Assigns parameter values by name; unknown names are ignored, like <c>printreportpdf -param</c>.</summary>
    private static void ApplyParameters(Report report, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        if (parameters == null || parameters.Count == 0) return;
        // The names in any case, as in the query: a JSON body's dictionary compared them exactly, so
        // {"parameters":{"first_order":7}} was ignored while ?first_order=7 was applied
        var byName = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, given) in parameters) byName[name] = given;
        foreach (Param param in report.Params)
        {
            if (!byName.TryGetValue(param.Alias, out var value) && !byName.TryGetValue(param.Name, out value))
                continue;
            param.Value = Variant.VariantFromObject(ToClr(value));
        }
    }

    private static object? ToClr(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => value.TryGetInt64(out var l) ? l : value.GetDouble(),
        JsonValueKind.String => DateTime.TryParse(value.GetString(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt) && value.GetString()!.Length >= 10 && value.GetString()![4] == '-'
            ? dt
            : value.GetString(),
        _ => value.GetRawText(),
    };
}

using Reportman.Reporting;

namespace Reportman.Designer.Server;

// The wire contract of the web designer: three POSTs, ReadReport with an operation enum,
// WriteReport and ExecuteReport. Serialized with Newtonsoft in camelCase (the engine's converters
// only exist for Newtonsoft).

public enum ReadReportOperation
{
    ReadReport = 0,
    ReadFunctions = 1,
    ReadColumns = 2,
    ReadFunctionsColumns = 3,
    Evaluate = 4,
    ReadAllTableColumns = 5,
    ReadDataset = 6,
    ExportSubReport = 7,
    ExportReport = 8,
    Import = 9,
    ImportEmpty = 10,
    Duplicate = 11,
    ImportName = 12,
    /// <summary>Parses <c>Expression</c> against the report without evaluating it (the editor's syntax check).</summary>
    CheckSyntax = 13,
}

public class ReportRequestProperty
{
    public string? Name { get; set; }
    public string? Value { get; set; }
}

public class ReportGenericRequest
{
    public List<ReportRequestProperty>? Properties { get; set; }

    public string? Property(string name) =>
        Properties?.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Value;
}

public class ReportGenericResponse
{
    public string? ErrorMessage { get; set; }
    public string? ErrorComponentName { get; set; }
    public string? ErrorComponentProperty { get; set; }
}

/// <summary>
/// <c>ReportName</c> is <c>ALIAS/relative/path.rep</c>: the first segment is the alias of the
/// folder store, the rest the file inside it.
/// </summary>
public class ReadReportRequest : ReportGenericRequest
{
    public ReadReportOperation Operation { get; set; } = ReadReportOperation.ReadReport;
    public string? ReportName { get; set; }
    public Report? Report { get; set; }
    public string? Expression { get; set; }
    public string? Group { get; set; }
    public string? DatasetName { get; set; }
}

public class FunctionHelp
{
    public string? Name { get; set; }
    public string? Category { get; set; }
    public string? Model { get; set; }
    public string? Hint { get; set; }
    // The engine's string numbers (RpKey_n) of the three texts above, when they are one: the
    // designer says them in its own language, the texts are in the server's.
    public int? CategoryKey { get; set; }
    public int? ModelKey { get; set; }
    public int? HintKey { get; set; }
}

public class DataSetColumn
{
    public string? DbType { get; set; }
    public string? Name { get; set; }
}

public class DataSetRow
{
    public List<object?> Values { get; set; } = new();
}

public class DataSetInformation
{
    public string? Name { get; set; }
    public List<DataSetColumn> Columns { get; set; } = new();
    public List<DataSetRow>? Rows { get; set; }
}

public class EvaluateResult
{
    public string? DataType { get; set; }
    public object? Value { get; set; }
}

public class SyntaxCheckResult
{
    public bool Valid { get; set; }
    public string? Message { get; set; }
    /// <summary>1-based line of the error, when the parser knows it.</summary>
    public int? Line { get; set; }
    /// <summary>1-based column of the error, when the parser knows it.</summary>
    public int? Position { get; set; }
    /// <summary>Datasets whose columns could not be read; their fields are unknown to the check.</summary>
    public List<string> DatasetErrors { get; set; } = new();
}

public class ReadReportResponse : ReportGenericResponse
{
    public Report? Report { get; set; }
    public List<FunctionHelp>? Functions { get; set; }
    public List<DataSetInformation>? DataSets { get; set; }
    public EvaluateResult? EvaluateResult { get; set; }
    public SyntaxCheckResult? SyntaxCheck { get; set; }
    /// <summary>Version tag of the stored file; echo it in WriteReport's "eTag" property to detect concurrent edits.</summary>
    public string? ETag { get; set; }
}

public class WriteReportRequest : ReportGenericRequest
{
    public string? ReportName { get; set; }
    public Report? Report { get; set; }
    public string? ReportJson { get; set; }
}

public class WriteReportResponse : ReportGenericResponse
{
    public string? ETag { get; set; }
}

public class ExecuteReportRequest : ReportGenericRequest
{
    public string? ReportName { get; set; }
    public Report? Report { get; set; }
    public List<int>? SubreportIndexes { get; set; }
}

public class ReportResult
{
    public string? Base64Pdf { get; set; }
    public int PageWidth { get; set; }
    public int PageHeight { get; set; }
    public int PageCount { get; set; }
    public int? PageSizeIndex { get; set; }
    public string? PageSizeName { get; set; }
    public int? PrinterSelect { get; set; }
}

public class ExecuteReportResponse : ReportGenericResponse
{
    public ReportResult? Result { get; set; }
    /// <summary>The report printed nothing: no rows (the designer says it in its own language).</summary>
    public bool NoData { get; set; }
}

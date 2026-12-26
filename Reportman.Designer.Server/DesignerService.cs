using System.Reflection;
using Reportman.Drawing;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>
/// The operations of the web designer (<see cref="ReadReportOperation"/>) over the host's report store
/// (<see cref="IReportStore"/>) and the engine, in this process.
/// </summary>
public sealed class DesignerService
{
    private readonly IReportStore _store;
    private readonly ReportDocumentService _documents;
    private readonly ReportExecutionService _execution;

    private readonly SqlSchemaService _sqlSchema;
    private readonly DatasetColumnsCache _columns;

    public DesignerService(IReportStore store, ReportDocumentService documents, ReportExecutionService execution, SqlSchemaService sqlSchema, DatasetColumnsCache columns)
    {
        _store = store;
        _documents = documents;
        _execution = execution;
        _sqlSchema = sqlSchema;
        _columns = columns;
    }

    // ---- names ----

    /// <summary>"ALIAS/path/name.rep" → (alias, path). A name without alias is refused.</summary>
    public static (string Alias, string Path) SplitName(string? reportName)
    {
        var name = (reportName ?? "").Replace('\\', '/').Trim().Trim('/');
        var slash = name.IndexOf('/');
        if (slash <= 0 || slash == name.Length - 1)
            throw new ArgumentException("The report name must be ALIAS/path.rep");
        return (name[..slash], name[(slash + 1)..]);
    }

    // ---- read / write / execute ----

    public (Report Report, string ETag) ReadStored(string reportName)
    {
        var (alias, path) = SplitName(reportName);
        var stored = _store.Open(alias, path);
        return (_documents.FromXml(stored.Content), stored.ETag);
    }

    public Report ReadFromBase64Xml(string base64)
    {
        return _documents.FromXml(Convert.FromBase64String(base64));
    }

    public string Write(string reportName, Report report, string? expectedETag)
    {
        var (alias, path) = SplitName(reportName);
        report.UpdateReferences();
        // The undo history travels inside the document; prune what is older than four years.
        report.UndoCue?.RemoveOperationsOlderThan(DateTime.Now.AddYears(-4));
        var xml = _documents.ToXml(report);
        try
        {
            return _store.Save(alias, path, xml, expectedETag ?? CurrentETagOrNull(alias, path)).ETag;
        }
        catch (ReportNotFoundException)
        {
            // Saving a name that does not exist yet creates it.
            return _store.Save(alias, path, xml, null).ETag;
        }
    }

    private string? CurrentETagOrNull(string alias, string path)
    {
        try { return _store.Open(alias, path).ETag; }
        catch (ReportNotFoundException) { return null; }
    }

    /// <summary>
    /// The connections bound and the parameters with the values the parameters form would start from, as
    /// the preview runs (<see cref="Execute"/>): the SQL editor's data and the expression tester ask for no
    /// parameters either. Without it a multiple selection filled by a lookup (none kept: «all») put an empty
    /// list in the SQL, and <c>IN ({COMPANIES})</c> reached the database as <c>IN ()</c>. The caller
    /// disconnects.
    /// </summary>
    private void BindWithDefaults(Report report)
    {
        _documents.BindConnections(report);
        ReportParameters.ApplyDefaults(report);
    }

    public ReportResult Execute(Report report, List<int>? subreportIndexes)
    {
        report.UpdateReferences();
        if (subreportIndexes != null)
            report.ExecuteSubReportIndexes = subreportIndexes;
        // The preview asks for no parameters: it runs with the values the parameters form would start
        // from. Without this, a multiple selection filled by a lookup (no selection kept: «all») put an
        // empty list in the SQL.
        _documents.BindConnections(report);
        try { ReportParameters.ApplyDefaults(report); }
        finally { ReportConnections.DisconnectAll(report); }
        var pdf = _execution.ExecuteToPdf(report, null);
        var meta = report.MetaFile;
        return new ReportResult
        {
            Base64Pdf = Convert.ToBase64String(pdf),
            PageCount = meta?.Pages?.CurrentCount ?? 0,
            PageWidth = meta?.CustomX ?? 0,
            PageHeight = meta?.CustomY ?? 0,
            PageSizeIndex = meta?.PageSizeIndex,
            PageSizeName = meta == null ? null : PageSizeName(meta.PageSizeIndex),
        };
    }

    // The engine's index (MetaFile.PageSizeArray, Qt's order as in Delphi), not Windows' DMPAPER_*:
    // read as Windows, an A4 report said «Letter».
    private static readonly string[] PageSizeNames =
    {
        "A4", "B5", "Letter", "Legal", "Executive", "A0", "A1", "A2", "A3", "A5", "A6", "A7", "A8", "A9", "B0",
        "B1", "B10", "B2", "B3", "B4", "B6", "B7", "B8", "B9", "C5E", "Comm10E", "DLE", "Folio", "Ledger", "Tabloid",
    };

    private static string PageSizeName(int index) => index >= 0 && index < PageSizeNames.Length ? PageSizeNames[index] : "Custom";

    // ---- store operations the catalog needs ----

    public void Duplicate(string reportName, string newReportName)
    {
        var (alias, path) = SplitName(reportName);
        var (newAlias, newPath) = SplitName(newReportName);
        var stored = _store.Open(alias, path);
        _store.Save(newAlias, newPath, stored.Content, null);
    }

    public void ImportName(string reportName, string base64Xml)
    {
        var (alias, path) = SplitName(reportName);
        var report = ReadFromBase64Xml(base64Xml);
        _store.Save(alias, path, _documents.ToXml(report), null);
    }

    // ---- functions, evaluation, datasets ----

    public List<FunctionHelp> ReadFunctionList(Report report, bool readColumns, bool refreshColumns = false)
    {
        var result = new List<FunctionHelp>();
        var evaluator = new Evaluator();
        var trans = EngineTranslator();
        evaluator.Language = report.Language;
        report.AddReportItemsToEvaluator(evaluator);
        // The evaluator registers some identifiers more than once (the report adds them again); one entry each.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (EvalIdentifier iden in evaluator.Identifiers)
        {
            int categoryKey = iden switch
            {
                EvalIdenExpression => 208,
                IdenFunction => 248,
                IdenVariable => 249,
                IdenConstant => 250,
                _ => 0,
            };
            if (categoryKey == 0) continue;
            var category = trans[categoryKey];
            if (!seen.Add(category + "|" + iden.Name)) continue;
            result.Add(new FunctionHelp { Category = category, CategoryKey = categoryKey, Model = iden.Model, Name = iden.Name, Hint = iden.Help });
        }

        var catOperators = trans[251];
        FunctionHelp Operator(string name, int modelKey) =>
            new() { Category = catOperators, CategoryKey = 251, Name = name, Model = trans[modelKey], ModelKey = modelKey };
        result.Add(Operator("+", 453));
        result.Add(Operator("-", 454));
        result.Add(Operator("*", 455));
        result.Add(Operator("/", 456));
        result.Add(new FunctionHelp { Category = catOperators, CategoryKey = 251, Name = ":=", Model = "Assign value to variable" });
        foreach (var op in new[] { "=", ">=", "<=", "<", ">", "<>" })
            result.Add(Operator(op, 457));
        foreach (var op in new[] { "AND", "OR", "NOT" })
            result.Add(Operator(op, 458));
        result.Add(new FunctionHelp { Name = ";", Model = trans[463], ModelKey = 463 });
        var iif = Operator("IIF", 462);
        iif.Hint = trans[463];
        iif.HintKey = 463;
        result.Add(iif);

        if (readColumns)
        {
            // Columns come from the cache: a dataset is opened once per SQL text, not on every dialog.
            var category = trans[247];
            var errors = new List<string>();
            var columns = _columns.GetAll(report, refreshColumns, errors);
            foreach (DataInfo datainfo in report.DataInfo)
            {
                if (!columns.TryGetValue(datainfo.Alias, out var list)) continue;
                foreach (var c in list)
                    result.Add(new FunctionHelp { Category = category, CategoryKey = 247, Name = datainfo.Alias + "." + c.Name, Model = datainfo.Alias + "." + c.Name, Hint = TypeLabel(c.Type) });
            }
            if (errors.Count > 0 && columns.Count == 0) throw new InvalidOperationException(string.Join("; ", errors));
        }
        return result;
    }

    /// <summary>
    /// Parses an expression against the report (identifiers, parameters and the dataset columns the
    /// cache knows) without evaluating it: the editor's syntax check, with the position of the error.
    /// </summary>
    public SyntaxCheckResult CheckSyntax(Report report, string expression)
    {
        var evaluator = new Evaluator { Language = report.Language };
        report.AddReportItemsToEvaluator(evaluator);
        evaluator.AliasList = new DatasetAlias();
        var errors = new List<string>();
        var columns = _columns.GetAll(report, refresh: false, errors);
        foreach (DataInfo dinfo in report.DataInfo)
        {
            var list = columns.TryGetValue(dinfo.Alias, out var l) ? l : Array.Empty<DatasetColumnsCache.Column>();
            evaluator.AliasList.List.Add(new AliasCollectionItem { Alias = dinfo.Alias, Data = DatasetColumnsCache.ToTable(dinfo.Alias, list) });
        }
        try
        {
            evaluator.CheckSyntax(expression ?? "");
            return new SyntaxCheckResult { Valid = true, DatasetErrors = errors };
        }
        catch (EvalException ex)
        {
            return new SyntaxCheckResult { Valid = false, Message = ex.Message, Line = ex.SourceLine, Position = ex.SourcePos, DatasetErrors = errors };
        }
        catch (Exception ex)
        {
            return new SyntaxCheckResult { Valid = false, Message = ex.Message, DatasetErrors = errors };
        }
    }

    private static string TypeLabel(string dotNetType) => dotNetType switch
    {
        "System.String" or "System.Char" => "string",
        "System.Int16" or "System.Int32" or "System.Int64" or "System.Byte" or "System.SByte" or "System.UInt16" or "System.UInt32" or "System.UInt64" => "integer",
        "System.Decimal" => "currency",
        "System.Double" or "System.Single" => "float",
        "System.DateTime" or "System.DateTimeOffset" => "datetime",
        "System.TimeSpan" or "System.TimeOnly" => "time",
        "System.DateOnly" => "date",
        "System.Boolean" => "boolean",
        "System.Byte[]" => "blob",
        _ => dotNetType,
    };

    public EvaluateResult Evaluate(Report report, string expression)
    {
        var evaluator = new Evaluator { Language = report.Language };
        try { BindWithDefaults(report); }
        catch { ReportConnections.DisconnectAll(report); throw; }
        var opening = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        evaluator.OnDatasetNeeded += args =>
        {
            if (!opening.Add(args.Dataset ?? "")) return;
            try
            {
                // An unqualified field (TOTALAMOUNT) can be in any dataset: open them all.
                var candidates = string.IsNullOrEmpty(args.Dataset)
                    ? report.DataInfo.Cast<DataInfo>().ToList()
                    : new List<DataInfo> { report.DataInfo[args.Dataset] }.Where(d => d != null).ToList();
                foreach (var dinfo in candidates)
                {
                    if (dinfo.DataReader != null || dinfo.Data?.Columns.Count > 0) continue;
                    try
                    {
                        report.UpdateParamsBeforeOpen(report.DataInfo.IndexOf(dinfo.Alias), true);
                        dinfo.Connect();
                    }
                    catch when (string.IsNullOrEmpty(args.Dataset)) { /* another dataset may hold the field */ }
                }
            }
            finally
            {
                opening.Remove(args.Dataset ?? "");
            }
        };
        report.AddReportItemsToEvaluator(evaluator);
        evaluator.AliasList = new DatasetAlias();
        foreach (DataInfo dinfo in report.DataInfo)
            evaluator.AliasList.List.Add(new AliasCollectionItem { Alias = dinfo.Alias, Data = dinfo.Data });
        evaluator.Expression = expression;
        try
        {
            var value = evaluator.Evaluate();
            return new EvaluateResult { Value = value.ToString(), DataType = value.GetDbType().ToString() };
        }
        finally
        {
            ReportConnections.DisconnectAll(report);
        }
    }

    public List<DataSetInformation> ReadDataset(Report report, string sql, string datasetName, int maxRows = 500)
    {
        var result = new List<DataSetInformation>();
        try
        {
            foreach (DataInfo dinfo in report.DataInfo)
            {
                if (!string.Equals(dinfo.Alias, datasetName, StringComparison.OrdinalIgnoreCase)) continue;
                BindWithDefaults(report);
                dinfo.SQLOverride = sql;
                dinfo.Connect();
                var info = new DataSetInformation { Name = dinfo.Alias };
                foreach (var (name, type) in ReportConnections.Columns(dinfo))
                    info.Columns.Add(new DataSetColumn { Name = name, DbType = type });
                info.Rows = ReportConnections.Rows(dinfo, maxRows).Select(values => new DataSetRow { Values = values }).ToList();
                result.Add(info);
                break;
            }
        }
        finally
        {
            ReportConnections.DisconnectAll(report);
        }
        return result;
    }

    /// <summary>
    /// The tables (with their columns) behind every connection of the report, for the SQL editor:
    /// the same schema <see cref="SqlSchemaService"/> serves per alias (Hub for Agent aliases, the
    /// provider's catalog for direct ones), flattened to datasets without rows.
    /// </summary>
    public async Task<List<DataSetInformation>> ReadAllTableColumnsAsync(Report report, CancellationToken ct)
    {
        var result = new List<DataSetInformation>();
        var errors = new List<string>();
        foreach (DatabaseInfo db in report.DatabaseInfo)
        {
            var schema = await _sqlSchema.GetAsync(db.Alias ?? "", refresh: false, ct);
            if (schema.Error != null && schema.SchemaTables.Count == 0)
            {
                if (schema.Kind != "unknown") errors.Add(schema.Error);
                continue;
            }
            foreach (var table in schema.SchemaTables)
            {
                var info = new DataSetInformation { Name = table.Name, Rows = new List<DataSetRow>() };
                foreach (var c in table.Columns)
                    info.Columns.Add(new DataSetColumn { Name = c.Name, DbType = string.IsNullOrEmpty(c.DetectedType) ? c.DataType : c.DetectedType });
                result.Add(info);
            }
        }
        if (result.Count == 0 && errors.Count > 0) throw new InvalidOperationException(string.Join("; ", errors));
        return result;
    }

    // ---- import / export ----

    public EvaluateResult ExportReport(Report report)
    {
        return new EvaluateResult { Value = Convert.ToBase64String(_documents.ToXml(report)), DataType = "System.String" };
    }

    public EvaluateResult ExportSubReport(Report report, int subreportIndex)
    {
        var subreport = report.SubReports[subreportIndex];
        using var stream = new MemoryStream();
        ExternalReport.ExportSubReport(subreport, stream);
        return new EvaluateResult { Value = Convert.ToBase64String(stream.ToArray()), DataType = "System.String" };
    }

    public Report ImportSubReport(Report target, string base64Xml)
    {
        var source = ReadFromBase64Xml(base64Xml);
        ExternalReport.ImportReport(target, source);
        return target;
    }

    // ---- helpers ----

    /// <summary>The category name ReadFunctionList gives to the constants (language of the engine resources).</summary>
    public string ConstantsCategory() => EngineTranslator()[250];

    private static Translator EngineTranslator()
    {
        var trans = new Translator
        {
            Filename = "reportmanres",
            ResourceAssembly = Assembly.GetAssembly(typeof(Translator)),
            Active = true,
        };
        return trans;
    }
}

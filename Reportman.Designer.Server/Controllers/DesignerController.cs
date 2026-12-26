using System.Text;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Reportman.Reporting;
using Reportman.Reporting.Design.Json;

namespace Reportman.Designer.Server;

/// <summary>
/// The web designer's endpoints and their wire contract (ReadReport / WriteReport /
/// ExecuteReport). Bodies are read and written with Newtonsoft and the engine's own JSON
/// settings, because the <see cref="Report"/> graph only has Newtonsoft converters.
/// </summary>
[ApiController]
[Route("api/designer")]
[DesignerApi]
public sealed class DesignerController : ControllerBase
{
    private readonly DesignerService _designer;
    private readonly IDesignerAuthorization _authorization;
    private readonly AiContextBuilder _aiContext;
    private readonly SqlSchemaService _sqlSchema;
    private readonly ReportDocumentService _documents;
    private readonly ILogger<DesignerController> _logger;
    private readonly DatasetColumnsCache _columns;

    public DesignerController(DesignerService designer, ReportDocumentService documents, IDesignerAuthorization authorization, AiContextBuilder aiContext, SqlSchemaService sqlSchema, DatasetColumnsCache columns, ILogger<DesignerController> logger)
    {
        _aiContext = aiContext;
        _columns = columns;
        _sqlSchema = sqlSchema;
        _designer = designer;
        _documents = documents;
        _authorization = authorization;
        _logger = logger;
    }

    /// <summary>
    /// The schema behind one connection alias, in the cloud's DatabaseConfig shape (dialect and
    /// schemaTables with types, keys and foreign keys): the SQL editor completes tables and columns
    /// with it and sends it inline to the AI, so autocompletion works with any driver, not only
    /// with Hub databases. Agent aliases also carry their Hub ids.
    /// </summary>
    [HttpGet("SqlSchema")]
    public async Task<IActionResult> SqlSchema([FromQuery] string alias, [FromQuery] bool refresh = false)
    {
        if (string.IsNullOrWhiteSpace(alias)) return BadRequest(new { error = "alias is required" });
        try { _authorization.RequireDesigner(); }
        catch (ForbiddenException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message }); }
        var schema = await _sqlSchema.GetAsync(alias, refresh, HttpContext.RequestAborted);
        return Ok(schema);
    }

    /// <summary>
    /// The schemas of the Hub databases behind the Agent connections the caller may use, every schema of each, with
    /// whether its Agent is connected (isOnline, the lists' red dot) and its name (agentName): the cloud is asked with
    /// each connection's key, which never reaches the page, and asked again after a minute. The page adds them to the ones its AI login lists. A host without
    /// Agent connections answers an empty list.
    /// </summary>
    [HttpGet("agent-schemas")]
    public async Task<IActionResult> AgentSchemas()
    {
        try { _authorization.RequireDesigner(); }
        catch (ForbiddenException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message }); }
        return Ok(await _sqlSchema.AgentSchemasAsync(_authorization.CanRun, HttpContext.RequestAborted));
    }

    [HttpPost("ReadReport")]
    public async Task<IActionResult> ReadReport()
    {
        var request = await ReadBodyAsync<ReadReportRequest>();
        var response = new ReadReportResponse();
        try
        {
            // Opening a stored report needs only to run its alias (saving is checked apart); every
            // other operation opens data, evaluates or writes: a designer's tool.
            if (request.Operation == ReadReportOperation.ReadReport && !string.IsNullOrWhiteSpace(request.ReportName))
                _authorization.RequireRun(DesignerService.SplitName(request.ReportName).Alias);
            else
                _authorization.RequireDesigner();
            switch (request.Operation)
            {
                case ReadReportOperation.ReadReport:
                    if (!string.IsNullOrWhiteSpace(request.ReportName))
                    {
                        var (report, etag) = _designer.ReadStored(request.ReportName);
                        response.Report = report;
                        response.ETag = etag;
                    }
                    else if (!string.IsNullOrWhiteSpace(request.Expression))
                    {
                        response.Report = _designer.ReadFromBase64Xml(request.Expression);
                    }
                    else
                    {
                        throw new ArgumentException("reportName or a base64 .rep in expression is required");
                    }
                    break;
                case ReadReportOperation.Duplicate:
                    _authorization.RequireRun(DesignerService.SplitName(request.ReportName).Alias);
                    _authorization.RequireDesign(DesignerService.SplitName(request.Expression).Alias);
                    _designer.Duplicate(request.ReportName!, request.Expression!);
                    break;
                case ReadReportOperation.ImportName:
                    _authorization.RequireDesign(DesignerService.SplitName(request.ReportName).Alias);
                    _designer.ImportName(request.ReportName!, request.Expression!);
                    break;
                case ReadReportOperation.ReadFunctions:
                    response.Functions = _designer.ReadFunctionList(RequireReport(request), false);
                    break;
                case ReadReportOperation.ReadFunctionsColumns:
                    response.Functions = _designer.ReadFunctionList(RequireReport(request), true, string.Equals(request.Property("refresh"), "true", StringComparison.OrdinalIgnoreCase));
                    break;
                case ReadReportOperation.Evaluate:
                    response.EvaluateResult = _designer.Evaluate(RequireReport(request), request.Expression ?? "");
                    break;
                case ReadReportOperation.CheckSyntax:
                    response.SyntaxCheck = _designer.CheckSyntax(RequireReport(request), request.Expression ?? "");
                    break;
                case ReadReportOperation.ReadAllTableColumns:
                    response.DataSets = await _designer.ReadAllTableColumnsAsync(RequireReport(request), HttpContext.RequestAborted);
                    break;
                case ReadReportOperation.ReadDataset:
                    response.DataSets = _designer.ReadDataset(RequireReport(request), request.Expression ?? "", request.DatasetName ?? "");
                    break;
                case ReadReportOperation.ExportReport:
                    // A stored one, as opening it: only who may run the reports of its alias
                    if (request.Report == null) _authorization.RequireRun(DesignerService.SplitName(request.ReportName).Alias);
                    response.EvaluateResult = _designer.ExportReport(request.Report ?? _designer.ReadStored(request.ReportName!).Report);
                    break;
                case ReadReportOperation.ExportSubReport:
                    response.EvaluateResult = _designer.ExportSubReport(RequireReport(request), Convert.ToInt32(request.Expression));
                    break;
                case ReadReportOperation.Import:
                    response.Report = _designer.ImportSubReport(RequireReport(request), request.Expression ?? "");
                    break;
                case ReadReportOperation.ImportEmpty:
                    if (request.Report != null) throw new ArgumentException("Import empty must have no report");
                    response.Report = _designer.ImportSubReport(new Report(), request.Expression ?? "");
                    break;
                default:
                    throw new NotSupportedException("Unknown operation " + request.Operation);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ReadReport {Operation} failed", request.Operation);
            response.ErrorMessage = ex.Message;
            FillComponent(response, ex);
        }
        return Json(response);
    }

    [HttpPost("WriteReport")]
    public async Task<IActionResult> WriteReport()
    {
        var request = await ReadBodyAsync<WriteReportRequest>();
        var response = new WriteReportResponse();
        try
        {
            var report = request.Report;
            if (report == null && !string.IsNullOrWhiteSpace(request.ReportJson))
                report = _documents.FromJson(request.ReportJson);
            if (report == null) throw new ArgumentException("No report was provided");
            if (string.IsNullOrWhiteSpace(request.ReportName)) throw new ArgumentException("reportName is required");
            _authorization.RequireDesign(DesignerService.SplitName(request.ReportName).Alias);
            response.ETag = _designer.Write(request.ReportName, report, request.Property("eTag"));
            _logger.LogInformation("{User} saved {Name}", _authorization.CallerName, request.ReportName);
        }
        catch (ReportStoreConflictException ex)
        {
            response.ErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WriteReport failed");
            response.ErrorMessage = ex.Message;
        }
        return Json(response);
    }

    [HttpPost("ExecuteReport")]
    public async Task<IActionResult> ExecuteReport()
    {
        var request = await ReadBodyAsync<ExecuteReportRequest>();
        var response = new ExecuteReportResponse();
        try
        {
            if (request.Report != null) _authorization.RequireDesigner();
            else _authorization.RequireRun(DesignerService.SplitName(request.ReportName).Alias);
            var report = request.Report ?? _designer.ReadStored(request.ReportName ?? "").Report;
            response.Result = _designer.Execute(report, request.SubreportIndexes);
        }
        catch (ReportNoDataException ex)
        {
            response.ErrorMessage = ex.Message;
            response.NoData = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ExecuteReport failed");
            response.ErrorMessage = ex.Message;
            FillComponent(response, ex);
        }
        return Json(response);
    }

    /// <summary>
    /// The live context for the copilot: columns and types of every dataset (opened here, Agent or
    /// direct), the expression functions and the parameters. The browser sends it to the cloud as
    /// existingContextJson, the way the Delphi designer does after PrepareLiveContext.
    /// </summary>
    [HttpPost("AiContext")]
    public async Task<IActionResult> AiContext()
    {
        var request = await ReadBodyAsync<WriteReportRequest>();
        var report = request.Report;
        if (report == null && !string.IsNullOrWhiteSpace(request.ReportJson)) report = _documents.FromJson(request.ReportJson);
        if (report == null) return BadRequest(new { error = "No report was provided" });
        try { _authorization.RequireDesigner(); }
        catch (ForbiddenException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message }); }
        try
        {
            var refresh = string.Equals(request.Property("refresh"), "true", StringComparison.OrdinalIgnoreCase);
            return Ok(_aiContext.Build(report, refresh));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AiContext failed");
            return BadRequest(new { error = ex.Message });
        }
    }

    public sealed class XmlDocumentRequest
    {
        public string? Xml { get; set; }
    }

    /// <summary>
    /// The columns of a SQL the copilot wrote. When the report's
    /// connection is not one the cloud reaches, the cloud asks the page for them and the page asks here: the SQL
    /// runs as one more dataset of the report the cloud gave back (its XML), with the host's connection. A SQL
    /// that does not run is an answer too (<c>error</c>): the cloud fixes it with the message.
    /// </summary>
    [HttpPost("SqlColumns")]
    public IActionResult SqlColumns([FromBody] SqlColumnsRequest request)
    {
        try { _authorization.RequireDesigner(); }
        catch (ForbiddenException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message }); }
        if (string.IsNullOrWhiteSpace(request.Xml) || string.IsNullOrWhiteSpace(request.DatabaseAlias) || string.IsNullOrWhiteSpace(request.Sql))
            return BadRequest(new { error = "xml, databaseAlias and sql are required" });
        try
        {
            var report = _documents.FromXml(Encoding.UTF8.GetBytes(request.Xml));
            var parameters = (request.Parameters ?? []).Select(p => new DatasetColumnsCache.ProbeParameter(p.Name ?? "", p.Value, p.DbType));
            var columns = _columns.Probe(report, request.DatabaseAlias, request.Sql, parameters);
            return Ok(new { columns = columns.Select(c => new { name = c.Name, dataType = c.Type }) });
        }
        catch (Exception ex)
        {
            _logger.LogInformation("The copilot's SQL did not run on {Alias}: {Message}", request.DatabaseAlias, ex.Message);
            return Ok(new { error = ex.Message });
        }
    }

    public sealed class SqlColumnsRequest
    {
        public string? Xml { get; set; }
        public string? DatabaseAlias { get; set; }
        public string? Sql { get; set; }
        public List<SqlColumnsParameter>? Parameters { get; set; }
    }

    public sealed class SqlColumnsParameter
    {
        public string? Name { get; set; }
        public object? Value { get; set; }
        public int? DbType { get; set; }
    }

    /// <summary>
    /// The document as .rep XML: what the copilot exchanges with the cloud, exactly as the Delphi
    /// and C# designers do (the XML round trip is the proven one; JSON stays browser-side).
    /// </summary>
    [HttpPost("ToXml")]
    public async Task<IActionResult> ToXml()
    {
        var request = await ReadBodyAsync<WriteReportRequest>();
        var report = request.Report;
        if (report == null && !string.IsNullOrWhiteSpace(request.ReportJson)) report = _documents.FromJson(request.ReportJson);
        if (report == null) return BadRequest(new { error = "No report was provided" });
        return Ok(new { xml = Encoding.UTF8.GetString(_documents.ToXml(report)) });
    }

    /// <summary>The copilot's answer (XML) back as the JSON document the designer edits.</summary>
    [HttpPost("FromXml")]
    public IActionResult FromXml([FromBody] XmlDocumentRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Xml)) return BadRequest(new { error = "No xml was provided" });
        try
        {
            var report = _documents.FromXml(Encoding.UTF8.GetBytes(request.Xml));
            return Json(new { report });
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    // ---- helpers ----

    private static Report RequireReport(ReadReportRequest request) =>
        request.Report ?? throw new ArgumentException("This operation needs the report in the request");

    private static void FillComponent(ReportGenericResponse response, Exception ex)
    {
        var inner = ex is ReportExecutionException rex ? rex.InnerException : ex;
        switch (inner)
        {
            case ReportException rpex:
                response.ErrorComponentName = rpex.Item?.Name;
                response.ErrorComponentProperty = rpex.PropertyName;
                break;
            case ReportNamedException rpna:
                response.ErrorComponentName = rpna.ItemName;
                response.ErrorComponentProperty = rpna.PropertyName;
                break;
        }
        if (ex is ReportExecutionException e2)
        {
            response.ErrorComponentName ??= e2.ComponentName;
            response.ErrorComponentProperty ??= e2.PropertyName;
        }
    }

    private async Task<T> ReadBodyAsync<T>() where T : new()
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync();
        var value = JsonConvert.DeserializeObject<T>(body, ReportBatchJsonAdapter.ReportJsonSettings) ?? new T();
        if (value is ReadReportRequest rr && rr.Report != null) rr.Report.UpdateReferences();
        if (value is WriteReportRequest wr && wr.Report != null) wr.Report.UpdateReferences();
        if (value is ExecuteReportRequest er && er.Report != null) er.Report.UpdateReferences();
        return value;
    }

    private ContentResult Json(object response) =>
        Content(JsonConvert.SerializeObject(response, ReportBatchJsonAdapter.ReportJsonSettings), "application/json; charset=utf-8");
}

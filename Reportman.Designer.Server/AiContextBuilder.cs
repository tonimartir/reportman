using System.Text;
using System.Text.Json;
using Reportman.Reporting;


namespace Reportman.Designer.Server;

/// <summary>
/// The "live context" the copilot sends with every request, built the way the Delphi designer builds
/// it (PrepareLiveContext + BuildDesignExpressionContextJson) but on the server, which can open
/// every dataset itself: Agent aliases and direct connections alike. The cloud merges it into the
/// prompt (ReportContextJsonAdapter accepts these keys at the root).
/// </summary>
public sealed class AiContextBuilder
{
    private readonly DesignerService _designer;
    private readonly DatasetColumnsCache _columns;
    private readonly ILogger<AiContextBuilder> _logger;

    public AiContextBuilder(DesignerService designer, DatasetColumnsCache columns, ILogger<AiContextBuilder> logger)
    {
        _designer = designer;
        _columns = columns;
        _logger = logger;
    }

    public sealed class RuntimeIssue
    {
        public string Severity { get; set; } = "error";
        public string Code { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public sealed class RuntimeSchema
    {
        public string Status { get; set; } = "live_context";
        public string Source { get; set; } = "server_live";
        public bool RefreshRequired { get; set; }
        public string DatasetColumnsBlock { get; set; } = "";
        public List<RuntimeIssue> Issues { get; set; } = new();
    }

    public sealed class RuntimeDataSource
    {
        public string Name { get; set; } = "";
        public string Alias { get; set; } = "";
        public RuntimeSchema RuntimeSchema { get; set; } = new();
    }

    public sealed class FunctionEntry
    {
        public string Model { get; set; } = "";
        public string Help { get; set; } = "";
    }

    public sealed class ExpressionContext
    {
        public List<string> DatasetColumnsBlocks { get; set; } = new();
        public List<FunctionEntry> Functions { get; set; } = new();
        public List<FunctionEntry> Constants { get; set; } = new();
        public string MemoryVariablesBlock { get; set; } = "";
    }

    public sealed class AiContext
    {
        public ExpressionContext ExpressionContext { get; set; } = new();
        public List<RuntimeDataSource> RuntimeDataSources { get; set; } = new();
        /// <summary>Datasets that could not be opened, for the page to warn before sending.</summary>
        public List<string> OpenErrors { get; set; } = new();
    }

    public AiContext Build(Report report, bool refresh = false)
    {
        var context = new AiContext();

        // Functions and constants of the expression language, from the same list the builder shows.
        var constants = _designer.ConstantsCategory();
        foreach (var f in _designer.ReadFunctionList(report, readColumns: false))
        {
            if (string.IsNullOrEmpty(f.Name)) continue;
            var entry = new FunctionEntry { Model = f.Model ?? f.Name, Help = f.Hint ?? "" };
            if (string.Equals(f.Category, constants, StringComparison.OrdinalIgnoreCase))
                context.ExpressionContext.Constants.Add(entry);
            else
                context.ExpressionContext.Functions.Add(entry);
        }

        // Parameters = memory variables.
        var memory = new StringBuilder("[MEMORY_VARIABLES]\n");
        foreach (Param p in report.Params)
            memory.Append("M.").Append(p.Alias).Append(':').Append(ParamTypeName(p.ParamType)).Append('\n');
        memory.Append("[/MEMORY_VARIABLES]");
        context.ExpressionContext.MemoryVariablesBlock = memory.ToString();

        // Datasets: their columns, from the cache (a dataset is opened once per SQL text).
        var errors = new List<string>();
        var columns = _columns.GetAll(report, refresh, errors);
        foreach (DataInfo dinfo in report.DataInfo)
        {
            var source = new RuntimeDataSource { Name = dinfo.Alias, Alias = dinfo.DatabaseAlias ?? "" };
            if (columns.TryGetValue(dinfo.Alias, out var list))
            {
                var block = new StringBuilder();
                block.Append("[DATASET_COLUMNS ").Append(dinfo.Alias).Append(" columns]\n");
                foreach (var c in list)
                    block.Append(c.Name).Append(':').Append(TypeName(c.Type)).Append('\n');
                block.Append("[/DATASET_COLUMNS]");
                source.RuntimeSchema.DatasetColumnsBlock = block.ToString();
                context.ExpressionContext.DatasetColumnsBlocks.Add(block.ToString());
            }
            else
            {
                var message = errors.FirstOrDefault(e => e.StartsWith(dinfo.Alias + ":", StringComparison.OrdinalIgnoreCase)) ?? dinfo.Alias + ": not opened";
                _logger.LogInformation("AI context: dataset {Alias} could not be opened: {Message}", dinfo.Alias, message);
                source.RuntimeSchema.Status = "refresh_failed";
                source.RuntimeSchema.RefreshRequired = true;
                source.RuntimeSchema.Issues.Add(new RuntimeIssue { Code = "open_failed", Message = message });
                context.OpenErrors.Add(message);
            }
            context.RuntimeDataSources.Add(source);
        }
        return context;
    }

    /// <summary>The type vocabulary the Delphi designer uses in its context blocks.</summary>
    private static string TypeName(string dotNetType) => dotNetType switch
    {
        "System.String" or "System.Char" => "string",
        "System.Int16" or "System.Int32" or "System.Int64" or "System.Byte" or "System.SByte" or "System.UInt16" or "System.UInt32" or "System.UInt64" => "integer",
        "System.Decimal" => "currency",
        "System.Double" or "System.Single" => "float",
        "System.DateTime" or "System.DateTimeOffset" => "datetime",
        "System.TimeSpan" => "time",
        "System.DateOnly" => "date",
        "System.TimeOnly" => "time",
        "System.Boolean" => "boolean",
        "System.Byte[]" => "blob",
        _ => "string",
    };

    private static string ParamTypeName(ParamType type) => type switch
    {
        ParamType.Integer => "integer",
        ParamType.Double => "float",
        ParamType.Currency => "currency",
        ParamType.Date => "date",
        ParamType.Time => "time",
        ParamType.DateTime => "datetime",
        ParamType.Bool => "boolean",
        _ => "string",
    };
}

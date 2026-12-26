using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Reportman.Reporting;
using Reportman.Reporting.Design;

namespace Reportman.Designer.Server;

/// <summary>
/// The columns (name and .NET type) of each dataset of a report, remembered so that the expression
/// editor, the syntax check and the AI context do not open every dataset on every request: a
/// dataset is executed once per SQL text and connection, then its columns are served from here
/// until it changes or the person asks to refresh. The Delphi designer keeps this in the dialog's
/// evaluator (PrepareLiveContext); here it lives in the server, shared by every surface.
/// </summary>
public sealed class DatasetColumnsCache
{
    public sealed record Column(string Name, string Type);

    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(15);

    private readonly ReportDocumentService _documents;
    private readonly IDesignerConnections _connections;
    private readonly IMemoryCache _cache;
    private readonly ILogger<DatasetColumnsCache> _logger;

    public DatasetColumnsCache(ReportDocumentService documents, IDesignerConnections connections, IMemoryCache cache, ILogger<DatasetColumnsCache> logger)
    {
        _documents = documents;
        _connections = connections;
        _cache = cache;
        _logger = logger;
    }

    /// <summary>The remembered columns of a dataset, or null when it has not been opened yet.</summary>
    public IReadOnlyList<Column>? Peek(DataInfo dinfo)
    {
        return _cache.TryGetValue(Key(dinfo), out IReadOnlyList<Column>? columns) ? columns : null;
    }

    /// <summary>
    /// The columns of every dataset of the report: from the cache when known, else by opening the
    /// dataset (connections bound, then closed). A dataset that fails is reported in
    /// <paramref name="errors"/> and left out.
    /// </summary>
    public Dictionary<string, IReadOnlyList<Column>> GetAll(Report report, bool refresh, List<string> errors)
    {
        var result = new Dictionary<string, IReadOnlyList<Column>>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<DataInfo>();
        foreach (DataInfo dinfo in report.DataInfo)
        {
            var cached = refresh ? null : Peek(dinfo);
            if (cached != null) result[dinfo.Alias] = cached;
            else missing.Add(dinfo);
        }
        if (missing.Count == 0) return result;
        try
        {
            _documents.BindConnections(report);
            // With the values the parameters form would start from, as the preview: a multiple
            // selection filled by a lookup that keeps none is «all», and empty it put `IN ()` in the SQL.
            try { ReportParameters.ApplyDefaults(report); }
            catch (Exception ex) { _logger.LogInformation("Parameter defaults for the columns failed: {Message}", ex.Message); }
            foreach (var dinfo in missing)
            {
                try
                {
                    report.UpdateParamsBeforeOpen(report.DataInfo.IndexOf(dinfo.Alias), true);
                    dinfo.Connect();
                    var columns = ReportConnections.Columns(dinfo).Select(c => new Column(c.Name, c.Type)).ToList();
                    _cache.Set(Key(dinfo), (IReadOnlyList<Column>)columns, CacheFor);
                    result[dinfo.Alias] = columns;
                }
                catch (Exception ex)
                {
                    _logger.LogInformation("Dataset {Alias} could not be opened: {Message}", dinfo.Alias, ex.Message);
                    errors.Add(dinfo.Alias + ": " + ex.Message);
                }
            }
        }
        finally
        {
            ReportConnections.DisconnectAll(report);
        }
        return result;
    }

    /// <summary>A parameter of a SQL the copilot wrote: its name in the SQL, the value the AI gave and an optional DbType.</summary>
    public sealed record ProbeParameter(string Name, object? Value, int? DbType);

    /// <summary>
    /// The columns of a SQL the copilot wrote, run as the
    /// report would run it as one more dataset on that connection: the report's parameters it names take
    /// their defaults, as in the preview (a multiple selection is substituted into the
    /// text, not bound), and the new ones the value the AI gave. Throws with the database's message when
    /// it does not run: the cloud fixes the SQL with it.
    /// </summary>
    /// <remarks>
    /// The AI wrote this SQL and nobody reads it before it runs, so it is locked three times: only a single
    /// read gets here (<see cref="AiSqlGuard"/>), it is only described (<c>SchemaOnly</c>: no rows, and the
    /// providers prepare it without executing it) and the transaction it runs in is rolled back, never
    /// committed (the engine commits when it disconnects).
    /// </remarks>
    public IReadOnlyList<Column> Probe(Report report, string databaseAlias, string sql, IEnumerable<ProbeParameter> parameters)
    {
        if (AiSqlGuard.WhyNotARead(sql) is { } notARead)
            throw new InvalidOperationException(notARead);
        var databaseIndex = report.DatabaseInfo.IndexOf(databaseAlias);
        if (databaseIndex < 0)
            throw new ArgumentException("The report has no connection " + databaseAlias);
        var alias = "COPILOT_PROBE";
        for (var n = 1; report.DataInfo.IndexOf(alias) >= 0; n++) alias = "COPILOT_PROBE" + n;
        var probe = new DataInfo { Report = report, Alias = alias, DatabaseAlias = databaseAlias, SQL = sql };
        report.GenerateNewName(probe);
        report.DataInfo.Add(probe);
        DatabaseInfo? database = null;
        IDbTransaction? ownTransaction = null;
        try
        {
            _documents.BindConnections(report);
            try { ReportParameters.ApplyDefaults(report); }
            catch (Exception ex) { _logger.LogInformation("Parameter defaults for the copilot's SQL failed: {Message}", ex.Message); }
            foreach (var parameter in parameters) LinkParameter(report, alias, parameter);
            report.UpdateParamsBeforeOpen(report.DataInfo.IndexOf(alias), true);

            database = report.DatabaseInfo[databaseIndex];
            if (database.Driver == DriverType.HttpAgent)
                throw new InvalidOperationException("The SQL of an Agent connection is checked by the cloud.");
            if (database.Driver == DriverType.Mybase)
                throw new InvalidOperationException("The connection " + databaseAlias + " is in memory (unions of datasets): it runs no SQL.");
            IDbCommand command;
            if (database.SqlExecuter != null)
            {
                // The host's own connection (HostConnectionExecutor): no engine transaction, so one of ours.
                command = database.SqlExecuter.CreateCommand();
                ownTransaction = command.Connection?.BeginTransaction();
                command.Transaction = ownTransaction;
            }
            else
            {
                database.Connect();
                command = database.Connection.CreateCommand();
                command.Transaction = database.CurrentTransaction;
            }
            using var disposeCommand = command;
            command.CommandTimeout = 60;
            command.CommandText = SqlAsTheReportRunsIt(report, alias, sql);
            AddBoundParameters(command, report, alias);
            using var reader = command.ExecuteReader(CommandBehavior.SchemaOnly);
            var schema = reader.GetSchemaTable();
            var columns = new List<Column>();
            if (schema != null)
            {
                foreach (DataRow row in schema.Rows)
                {
                    var name = Convert.ToString(row["ColumnName"]) ?? "";
                    var type = schema.Columns.Contains("DataType") && row["DataType"] is Type t ? t : typeof(string);
                    if (name.Length > 0) columns.Add(new Column(name, type.ToString()));
                }
            }
            return columns;
        }
        finally
        {
            try { ownTransaction?.Rollback(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Rolling back the copilot's SQL on {Alias} failed", databaseAlias); }
            ownTransaction?.Dispose();
            try { database?.DisConnectRollingBack(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Rolling back the copilot's SQL on {Alias} failed", databaseAlias); }
            ReportConnections.DisconnectAll(report);
        }
    }

    /// <summary>The text the engine sends for the dataset: its substitution parameters replaced (DataInfo.Connect).</summary>
    private static string SqlAsTheReportRunsIt(Report report, string datasetAlias, string sql)
    {
        foreach (Param p in report.Params)
        {
            if (p.Datasets.IndexOf(datasetAlias) < 0 || string.IsNullOrEmpty(p.Search)) continue;
            sql = p.ParamType switch
            {
                ParamType.Subst or ParamType.Multiple => sql.Replace(p.Search, p.Value.ToString()),
                ParamType.SubstExpre or ParamType.SubsExpreList => sql.Replace(p.Search, p.LastValue.ToString()),
                _ => sql,
            };
        }
        return sql;
    }

    /// <summary>The bound parameters of the dataset, named and typed as the engine names and types them.</summary>
    private static void AddBoundParameters(IDbCommand command, Report report, string datasetAlias)
    {
        foreach (Param p in report.Params)
        {
            if (p.Datasets.IndexOf(datasetAlias) < 0) continue;
            if (p.ParamType is ParamType.Subst or ParamType.Multiple or ParamType.SubstExpre or ParamType.SubsExpreList) continue;
            var parameter = command.CreateParameter();
            parameter.ParameterName = p.Alias;
            parameter.Direction = ParameterDirection.Input;
            var value = p.LastValue.AsObject();
            parameter.DbType = ParameterDbType.For(command, p.Value.GetDbType(), value);
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
    }

    /// <summary>
    /// The parameter as the cloud will leave it when it applies the dataset: the report's one of that alias
    /// (upper case, without @ or :) now also feeds this dataset; a new one is created with the AI's value.
    /// </summary>
    private static void LinkParameter(Report report, string datasetAlias, ProbeParameter parameter)
    {
        var name = new string((parameter.Name ?? "").TrimStart('@', ':', '?').Trim().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).ToUpperInvariant();
        if (name.Length == 0) return;
        var existing = report.Params.Cast<Param>().FirstOrDefault(p => string.Equals(p.Alias, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (existing.Datasets.IndexOf(datasetAlias) < 0) existing.Datasets.Add(datasetAlias);
            return;
        }
        var value = PlainValue(parameter.Value);
        var type = ParamTypeOf(parameter.DbType, value);
        var created = new Param { Report = report, Alias = name, ParamType = type };
        report.GenerateNewName(created);
        var variant = ToVariant(value, type);
        created.Value = variant;
        created.LastValue = variant;
        created.Datasets.Add(datasetAlias);
        report.Params.Add(created);
    }

    /// <summary>A string, long, double, bool or null, whatever the JSON reader made of it.</summary>
    private static object? PlainValue(object? value) => value switch
    {
        System.Text.Json.JsonElement e => e.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => e.GetString(),
            System.Text.Json.JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDouble(),
            System.Text.Json.JsonValueKind.True => true,
            System.Text.Json.JsonValueKind.False => false,
            _ => null,
        },
        int i => (long)i,
        decimal m => (double)m,
        float f => (double)f,
        _ => value,
    };

    private static Variant ToVariant(object? value, ParamType type)
    {
        if (value == null) return new Variant();
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            return type switch
            {
                ParamType.Bool => (Variant)Convert.ToBoolean(value, invariant),
                ParamType.Integer => (Variant)Convert.ToInt64(value, invariant),
                ParamType.Double => (Variant)Convert.ToDouble(value, invariant),
                ParamType.Currency => (Variant)Convert.ToDecimal(value, invariant),
                ParamType.Date or ParamType.Time or ParamType.DateTime => (Variant)(value is DateTime date ? date : DateTime.Parse(Convert.ToString(value, invariant) ?? "", invariant)),
                _ => (Variant)(Convert.ToString(value, invariant) ?? ""),
            };
        }
        catch (FormatException)
        {
            return Convert.ToString(value, invariant) ?? "";
        }
    }

    private static ParamType ParamTypeOf(int? dbType, object? value)
    {
        if (dbType.HasValue)
        {
            switch ((DbType)dbType.Value)
            {
                case DbType.Boolean: return ParamType.Bool;
                case DbType.Byte: case DbType.SByte: case DbType.Int16: case DbType.Int32: case DbType.Int64:
                case DbType.UInt16: case DbType.UInt32: case DbType.UInt64: return ParamType.Integer;
                case DbType.Currency: case DbType.Decimal: case DbType.VarNumeric: return ParamType.Currency;
                case DbType.Double: case DbType.Single: return ParamType.Double;
                case DbType.Date: return ParamType.Date;
                case DbType.Time: return ParamType.Time;
                case DbType.DateTime: case DbType.DateTime2: case DbType.DateTimeOffset: return ParamType.DateTime;
            }
        }
        return value switch
        {
            bool => ParamType.Bool,
            long => ParamType.Integer,
            double => ParamType.Double,
            DateTime => ParamType.DateTime,
            _ => ParamType.String,
        };
    }

    /// <summary>
    /// A DataTable with the columns and one empty row, the shape the evaluator's alias list wants:
    /// even when only checking syntax it reads the field of the current row, so the row must exist.
    /// </summary>
    public static DataTable ToTable(string alias, IReadOnlyList<Column> columns)
    {
        var table = new DataTable(alias);
        foreach (var c in columns)
        {
            if (table.Columns.Contains(c.Name)) continue;
            var type = Type.GetType(c.Type) ?? typeof(string);
            table.Columns.Add(c.Name, type);
        }
        table.Rows.Add(table.NewRow());
        return table;
    }

    /// <summary>
    /// The dataset is the same while its alias, connection, SQL and master do not change. The
    /// connection counts by what the host says the alias opens, not by its name: a host that answers
    /// per request (a tenant's database) must not hand one tenant the columns of another's. A union
    /// of datasets (DataUnions) is the same while its definition and every dataset it reads are.
    /// </summary>
    private string Key(DataInfo dinfo) => Key(dinfo, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private string Key(DataInfo dinfo, HashSet<string> visiting)
    {
        var sql = (dinfo.SQL ?? "").Replace("\r\n", "\n").Trim();
        var key = "dscols|" + (dinfo.Alias ?? "").ToUpperInvariant() + "|" + (dinfo.DatabaseAlias ?? "").ToUpperInvariant() + "|" + ConnectionFingerprint(dinfo.DatabaseAlias) + "|" + (dinfo.DataSource ?? "") + "|" + dinfo.MyBaseFilename + "|" + sql.GetHashCode() + "|" + sql.Length;
        if (dinfo.DataUnions == null || dinfo.DataUnions.Count == 0) return key;

        // Its columns change with its definition and with those of its sources: their keys go in a hash,
        // a source already on the way (a union that reads itself) only by name
        var union = new StringBuilder(key)
            .Append("|union|").Append(string.Join("\n", dinfo.DataUnions)).Append('|').Append(dinfo.ParallelUnion).Append('|').Append(dinfo.GroupUnion)
            .Append('|').Append(dinfo.MyBaseIndexFields).Append('|').Append(dinfo.MyBaseMasterFields);
        visiting.Add(dinfo.Alias ?? "");
        foreach (var source in ReportDatasetUnions.GetSourceAliases(dinfo))
        {
            union.Append("|src:").Append(source.ToUpperInvariant());
            var index = dinfo.Report?.DataInfo.IndexOf(source) ?? -1;
            if (index < 0 || !visiting.Add(source)) continue;
            union.Append('=').Append(Key(dinfo.Report!.DataInfo[index], visiting));
            visiting.Remove(source);
        }
        visiting.Remove(dinfo.Alias ?? "");
        return "dscols|" + (dinfo.Alias ?? "").ToUpperInvariant() + "|union|" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(union.ToString())));
    }

    /// <summary>A hash of what the alias opens (never the connection string itself: it may carry a password).</summary>
    private string ConnectionFingerprint(string? alias)
    {
        var c = _connections.Find(alias ?? "");
        if (c == null) return "unknown";
        var text = c.Kind + "|" + c.ProviderFactory + "|" + c.ConnectionString + "|" + c.HubDatabaseId + "|" + c.ApiKey + "|" + c.InstallId;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 8);
    }
}

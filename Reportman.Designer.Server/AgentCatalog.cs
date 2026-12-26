using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>A column of a table of an Agent connection's database, as its Agent reads it (api/agent/readcolumns).</summary>
public sealed class AgentCatalogColumn
{
    public string Name { get; init; } = "";
    /// <summary>The .NET type the Agent reads the column as ("System.Int32"); may be empty.</summary>
    public string DetectedNetType { get; init; } = "";
    /// <summary>The type the database declares ("INTEGER", "VARCHAR"); may be empty.</summary>
    public string DeclaredDbType { get; init; } = "";
    public bool IsPrimaryKey { get; init; }
    public int OrdinalPosition { get; init; }
}

/// <summary>
/// The catalog of the database behind an Agent connection, read by its Agent through the cloud (api/agent/readtables,
/// readcolumns, readforeignkeys and previewdata), with the connection's Agent key as this installation: what the local
/// schema file of an Agent connection is made from, as a direct connection's is made from its own catalog. Without a key
/// the cloud answers for its example databases only. Implemented by the AI package (AgentCatalogClient); every call
/// throws <see cref="InvalidOperationException"/> with the cloud's reason when it refuses or fails.
/// </summary>
public interface IAgentCatalog
{
    /// <summary>The names of the tables and views of the database.</summary>
    Task<List<string>> ReadTablesAsync(long hubDatabaseId, string? apiKey, CancellationToken ct);

    /// <summary>The columns of one table, in their order.</summary>
    Task<List<AgentCatalogColumn>> ReadColumnsAsync(long hubDatabaseId, string? apiKey, string table, CancellationToken ct);

    /// <summary>The foreign keys whose source is that table.</summary>
    Task<List<LocalSchemaForeignKey>> ReadForeignKeysAsync(long hubDatabaseId, string? apiKey, string table, CancellationToken ct);

    /// <summary>The first <paramref name="maxRows"/> rows of a table, as text (null for a null value).</summary>
    Task<(List<string> Columns, List<List<string?>> Rows)> PreviewAsync(long hubDatabaseId, string? apiKey, string table, int maxRows, CancellationToken ct);
}

/// <summary>
/// The local schema file of an Agent connection read from its catalog (<see cref="IAgentCatalog"/>), as the engine reads a
/// direct connection's (<see cref="LocalSchemaStore.GenerateAsync"/>): every table sorted by name with its columns,
/// primary key and foreign keys; a large catalog (more than the threshold) with the names only, the columns of the tables
/// of the subschemas and of the ones read before read again, and the others marked as not read
/// (<see cref="LocalSchemaTable.ColumnsRead"/>) and read when they are used. The types are the engine's
/// (<see cref="DatabaseCatalogReader.CloudType"/> of the .NET type, the declared one telling a date from a timestamp and a
/// long text from a short one). The progress is the engine's too (<see cref="DatabaseReadTracker"/>): each call to the
/// cloud a query, each table or column a row.
/// </summary>
public static class AgentCatalogReader
{
    /// <summary>How many tables are read at a time: every one is two calls to the cloud.</summary>
    public const int Parallelism = 4;

    /// <summary>A column of the Agent as the file keeps it.</summary>
    public static LocalSchemaColumn ToColumn(AgentCatalogColumn c)
    {
        var clr = TypeOf(c.DetectedNetType);
        var declared = (c.DeclaredDbType ?? "").Trim();
        var column = new LocalSchemaColumn
        {
            Name = (c.Name ?? "").Trim(),
            IsPrimaryKey = c.IsPrimaryKey,
            DataType = clr != null ? DatabaseCatalogReader.CloudType(clr) : DatabaseCatalogReader.LooseType(declared),
            DetectedType = declared.Length > 0 ? declared : clr?.FullName ?? (c.DetectedNetType ?? ""),
        };
        if (clr != null && declared.Length > 0)
        {
            // The .NET type does not tell a date from a timestamp, nor a long text from a short one (the engine's rule).
            var loose = DatabaseCatalogReader.LooseType(declared);
            if ((column.DataType == "TimeStamp" && loose == "Date") || (column.DataType == "String" && loose == "TextLong"))
                column.DataType = loose;
        }
        return column;
    }

    private static Type? TypeOf(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try { return Type.GetType(name.Trim(), throwOnError: false); }
        catch { return null; }
    }

    /// <summary>
    /// A new file for <paramref name="alias"/> from the catalog, to refresh <paramref name="previous"/> (null for a new
    /// one; <see cref="LocalSchemaStore.Merge"/> keeps what people wrote). Cancelled by <paramref name="ct"/> it throws
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<LocalSchemaFile> GenerateAsync(IAgentCatalog catalog, long hubDatabaseId, string? apiKey, string alias, string dialect,
        LocalSchemaFile? previous, int largeCatalogThreshold, IProgress<DatabaseReadProgress>? progress, CancellationToken ct)
    {
        var tracker = new DatabaseReadTracker(progress);
        var names = await TableNamesAsync(catalog, hubDatabaseId, apiKey, tracker, ct);
        var large = largeCatalogThreshold > 0 && names.Count > largeCatalogThreshold;
        var wanted = large ? new HashSet<string>(LocalSchemaStore.TablesToRead(previous), StringComparer.OrdinalIgnoreCase) : null;
        var tables = names.Select(n => new LocalSchemaTable { Name = n }).ToList();
        var details = new List<LocalSchemaTable>();
        foreach (var table in tables)
        {
            if (wanted == null || wanted.Contains(table.Name)) details.Add(table);
            else table.ColumnsRead = false;
        }
        await ReadDetailsAsync(catalog, hubDatabaseId, apiKey, details, tracker, ct);
        ct.ThrowIfCancellationRequested();
        tracker.Finish();
        return new LocalSchemaFile
        {
            Alias = (alias ?? "").Trim().ToUpperInvariant(),
            Dialect = string.IsNullOrWhiteSpace(dialect) ? "Default" : dialect.Trim(),
            GeneratedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            Tables = tables,
        };
    }

    /// <summary>
    /// The tables named in <paramref name="tables"/> (ignoring case) that the catalog has, as it spells them and in its
    /// order, each with its columns, primary key and foreign keys (<see cref="DatabaseCatalogReader.ReadTableDetailsAsync"/>
    /// for an Agent): the columns of a large catalog, read when a table is used. A name it does not have is left out.
    /// </summary>
    public static async Task<List<LocalSchemaTable>> ReadTableDetailsAsync(IAgentCatalog catalog, long hubDatabaseId, string? apiKey,
        IEnumerable<string> tables, IProgress<DatabaseReadProgress>? progress, CancellationToken ct)
    {
        var asked = new HashSet<string>((tables ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()),
            StringComparer.OrdinalIgnoreCase);
        if (asked.Count == 0) return new();
        var tracker = new DatabaseReadTracker(progress);
        var names = await TableNamesAsync(catalog, hubDatabaseId, apiKey, tracker, ct);
        var result = names.Where(asked.Contains).Select(n => new LocalSchemaTable { Name = n }).ToList();
        await ReadDetailsAsync(catalog, hubDatabaseId, apiKey, result, tracker, ct);
        ct.ThrowIfCancellationRequested();
        tracker.Finish();
        return result;
    }

    /// <summary>
    /// The columns of the tables of <paramref name="tables"/> that <paramref name="file"/> has not read, merged into it
    /// (<see cref="LocalSchemaStore.MergeColumns"/>, as <see cref="LocalSchemaStore.ReadColumnsAsync"/> for a direct
    /// connection): nothing is asked when every one was read. Returns the names of the tables merged.
    /// </summary>
    public static async Task<List<string>> ReadColumnsAsync(LocalSchemaFile file, IAgentCatalog catalog, long hubDatabaseId, string? apiKey,
        IEnumerable<string> tables, IProgress<DatabaseReadProgress>? progress, CancellationToken ct)
    {
        var unread = LocalSchemaStore.UnreadTables(file, tables);
        if (unread.Count == 0) return new();
        var read = await ReadTableDetailsAsync(catalog, hubDatabaseId, apiKey, unread, progress, ct);
        ct.ThrowIfCancellationRequested();
        return LocalSchemaStore.MergeColumns(file, read);
    }

    private static async Task<List<string>> TableNamesAsync(IAgentCatalog catalog, long hubDatabaseId, string? apiKey,
        DatabaseReadTracker tracker, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        tracker.Connecting();
        tracker.Executing();
        var names = (await catalog.ReadTablesAsync(hubDatabaseId, apiKey, ct))
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        tracker.Fetched(names.Count);
        return names;
    }

    /// <summary>The columns and foreign keys of each table, <see cref="Parallelism"/> tables at a time.</summary>
    private static async Task ReadDetailsAsync(IAgentCatalog catalog, long hubDatabaseId, string? apiKey, List<LocalSchemaTable> tables,
        DatabaseReadTracker tracker, CancellationToken ct)
    {
        if (tables.Count == 0) return;
        // The tracker is not thread-safe: its calls go one at a time
        var gate = new object();
        void Track(Action<DatabaseReadTracker> step) { lock (gate) step(tracker); }
        using var throttle = new SemaphoreSlim(Parallelism);
        var tasks = tables.Select(async table =>
        {
            await throttle.WaitAsync(ct);
            try
            {
                Track(t => t.Executing());
                var columns = await catalog.ReadColumnsAsync(hubDatabaseId, apiKey, table.Name, ct);
                table.Columns = columns.OrderBy(c => c.OrdinalPosition).Select(ToColumn).Where(c => c.Name.Length > 0).ToList();
                Track(t => t.Fetched(table.Columns.Count));
                Track(t => t.Executing());
                var keys = await catalog.ReadForeignKeysAsync(hubDatabaseId, apiKey, table.Name, ct);
                table.ForeignKeys = keys.Where(k => !string.IsNullOrWhiteSpace(k.TargetTable)).ToList();
                Track(t => t.Fetched(table.ForeignKeys.Count));
            }
            finally
            {
                throttle.Release();
            }
        }).ToList();
        await Task.WhenAll(tasks);
    }
}

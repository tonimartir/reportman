using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace Reportman.Designer.Server;

/// <summary>
/// The schema behind a connection alias, in the shape the cloud's <c>DatabaseConfig.schemaTables</c>
/// has, so the SQL editor can complete tables and columns itself and send the same schema inline to
/// the AI (autocompletion, chat, audit) whatever the driver. An Agent alias is read from the Hub list
/// the cloud keeps; a direct alias from the provider's own catalog, with primary keys and foreign
/// keys when the provider tells them. Cached a few minutes per alias. Any connection of this server may
/// keep a local schema file with its subschemas (SqlSchemaFiles): a direct one reads it from its catalog,
/// an Agent one from the catalog its Agent reads through the cloud (<see cref="IAgentCatalog"/>), and then
/// that file describes it, as a direct one's.
/// </summary>
public sealed class SqlSchemaService
{
    public sealed class SchemaColumn
    {
        public string Name { get; set; } = "";
        /// <summary>One of the cloud's ColumnDataType names: Integer, Numeric, Currency, String, TextLong, Date, TimeStamp, Boolean.</summary>
        public string DataType { get; set; } = "String";
        public string Context { get; set; } = "";
        public bool IsPrimaryKey { get; set; }
        /// <summary>The type the database reports (CLR name for direct aliases), for the editor's hover.</summary>
        public string DetectedType { get; set; } = "";
        /// <summary>The values the column takes and what each one means (a local schema file, version 2); null when none.</summary>
        public List<AllowedValue>? AllowedValues { get; set; }
    }

    public sealed class AllowedValue
    {
        public string Value { get; set; } = "";
        public string Label { get; set; } = "";
    }

    public sealed class SchemaForeignKey
    {
        public string ConstraintName { get; set; } = "";
        public string TargetTable { get; set; } = "";
        public List<string> SourceColumns { get; set; } = new();
        public List<string> TargetColumns { get; set; } = new();
        public string RelationshipContext { get; set; } = "";
    }

    public sealed class SchemaTable
    {
        public string Name { get; set; } = "";
        public string Context { get; set; } = "";
        public List<SchemaColumn> Columns { get; set; } = new();
        public List<SchemaForeignKey> ForeignKeys { get; set; } = new();
    }

    public sealed class SqlSchema
    {
        public string Alias { get; set; } = "";
        /// <summary>"agent", "direct" or "unknown" (alias not in dbxconnections.ini).</summary>
        public string Kind { get; set; } = "unknown";
        /// <summary>A DatabaseDialect name of the cloud (PostgreSQL, Firebird5, SQLite, ...), Default when unknown.</summary>
        public string Dialect { get; set; } = "Default";
        public long? HubDatabaseId { get; set; }
        public long? HubSchemaId { get; set; }
        public List<SchemaTable> SchemaTables { get; set; } = new();
        /// <summary>
        /// Named parts of <see cref="SchemaTables"/>: an application's
        /// business areas or the subschemas of a connection's local file. The copilot sends only the tables of
        /// the one chosen; without one, all of them.
        /// </summary>
        public List<NamedSubschema> Schemas { get; set; } = new();
        /// <summary>
        /// The relations left out of every subschema and of all the tables (a local schema file): they never go to
        /// the AI. Null when none.
        /// </summary>
        public List<Reportman.Reporting.LocalRelationRef>? ExcludedRelations { get; set; }
        /// <summary>Why the schema is empty or partial, when it is.</summary>
        public string? Error { get; set; }
        /// <summary>
        /// Who described it: "host" (the host's own schemas, e.g. an application's areas), "file" (the connection's local
        /// file, whose subschemas people edit), "hub" or "catalog". The designer offers «New local schema» and the
        /// schema screens only for a file.
        /// </summary>
        public string Source { get; set; } = "";
    }

    public sealed class NamedSubschema
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        /// <summary>Names of tables of <see cref="SqlSchema.SchemaTables"/>.</summary>
        public List<string> Tables { get; set; } = new();
        /// <summary>
        /// The columns chosen of its tables (a local schema file, version 2; a host's part, e.g. an application's areas with
        /// those of its virtual schema). To the AI goes, of each table, the columns here, and of a table that is not
        /// here only its primary key: a table never goes whole. In a request, null means «keep the ones it had».
        /// </summary>
        public Dictionary<string, List<string>>? Columns { get; set; }
        /// <summary>
        /// The relations left out of it although both ends travel (a local schema file): they never go to the AI
        /// with it. In a request, null means «keep the ones it had».
        /// </summary>
        public List<Reportman.Reporting.LocalRelationRef>? ExcludedRelations { get; set; }
    }

    /// <summary>
    /// One schema of the Hub database behind an Agent connection, in the cloud's DatabaseConfig shape (what the
    /// copilot sends back as its config), plus the connection whose key listed it. The key itself never leaves.
    /// </summary>
    public sealed class AgentSchema
    {
        /// <summary>The Agent connection whose key listed it.</summary>
        public string Alias { get; set; } = "";
        public long HubDatabaseId { get; set; }
        public long? HubSchemaId { get; set; }
        /// <summary>The schema's name.</summary>
        public string Name { get; set; } = "";
        /// <summary>The cloud's «database - schema».</summary>
        public string DisplayName { get; set; } = "";
        public string Dialect { get; set; } = "Default";
        public bool IsExample { get; set; }
        /// <summary>Whether its Agent is connected (false: the lists' red dot); null when the cloud does not say.</summary>
        public bool? IsOnline { get; set; }
        /// <summary>Its Agent's name, for «schema - Agent»; null when the cloud does not say.</summary>
        public string? AgentName { get; set; }
        public List<SchemaTable> SchemaTables { get; set; } = new();
    }

    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    private readonly IDesignerConnections _connections;
    private readonly IAgentSchemaSource? _agentSchemas;
    private readonly IAgentCatalog? _agentCatalog;
    private readonly IDesignerSchemaSource? _hostSchemas;
    private readonly HostOpenedConnections? _hostOpened;
    private readonly IMemoryCache _cache;
    private readonly ILogger<SqlSchemaService> _logger;

    /// <param name="agentSchemas">Where the Hub describes the databases of Agent aliases (the AI package); without it they have no schema.</param>
    /// <param name="hostSchemas">The host's own description of its databases, when it has a better one than the catalog.</param>
    /// <param name="agentCatalog">The catalog of the databases of Agent aliases, read by their Agents through the cloud (the AI
    /// package): their local schema files; without it an Agent alias keeps none.</param>
    public SqlSchemaService(IDesignerConnections connections, IMemoryCache cache, ILogger<SqlSchemaService> logger,
        IAgentSchemaSource? agentSchemas = null, IDesignerSchemaSource? hostSchemas = null, HostOpenedConnections? hostOpened = null,
        IAgentCatalog? agentCatalog = null)
    {
        _connections = connections;
        _agentSchemas = agentSchemas;
        _agentCatalog = agentCatalog;
        _hostSchemas = hostSchemas;
        _hostOpened = hostOpened;
        _cache = cache;
        _logger = logger;
    }

    /// <summary>
    /// The number of tables from which a catalog is large (<see cref="Reportman.Reporting.DatabaseCatalogReader.LargeCatalogThreshold"/>):
    /// its file keeps the names of every table and the columns of the tables used. Tests lower it.
    /// </summary>
    public int LargeCatalogThreshold { get; init; } = Reportman.Reporting.DatabaseCatalogReader.LargeCatalogThreshold;

    public async Task<SqlSchema> GetAsync(string alias, bool refresh, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        var definition = _connections.Find(alias);
        if (definition == null)
            return new SqlSchema { Alias = alias, Error = "Database alias not found: " + alias };

        // The host knows its database better than the catalog: the tables that matter, what they
        // mean, without what a report should not read. It answers for the aliases it wants.
        if (_hostSchemas != null && await _hostSchemas.GetAsync(alias, refresh, ct) is { } described)
            return WithSource(described, "host");

        if (definition.Kind == DesignerConnectionKind.Agent)
        {
            // Somebody made a local schema file for it (its subschemas, as a direct connection's): that file describes it.
            // Without one, the Hub's schema, as always: the file is made in the local schema screen, never here.
            if (FileOf(alias) is { } agentFile && LoadFile(agentFile.Folder, alias) != null)
                return WithSource(AsAgent(await FromFileAsync(agentFile.Folder, alias, definition, refresh, null, ct), definition), "file");
            return WithSource(await FromHubAsync(alias, definition, ct), "hub");
        }

        // A direct connection of this server keeps its schema in a local file, with the subschemas people
        // defined (SqlSchemaFiles). Not one the host opens itself: that database is the host's to describe.
        var folder = definition.Open == null ? SqlSchemaFiles.FolderFor(_connections) : null;
        if (folder != null)
            return WithSource(await FromFileAsync(folder, alias, definition, refresh, null, ct), "file");

        var key ="sqlschema_" + alias.ToUpperInvariant() + "|" + Fingerprint(definition.ProviderFactory + "|" + definition.ConnectionString);
        if (!refresh && _cache.TryGetValue(key, out SqlSchema? cached) && cached != null) return cached;
        var schema = WithSource(await Task.Run(() => FromCatalog(alias, definition), ct), "catalog");
        if (schema.Error == null) _cache.Set(key, schema, CacheFor);
        return schema;
    }

    private static SqlSchema WithSource(SqlSchema schema, string source)
    {
        if (string.IsNullOrEmpty(schema.Source)) schema.Source = source;
        return schema;
    }

    /// <summary>The schema of an Agent connection's file: still an Agent one, with its Hub database (its cloud schemas, «New cloud schema»).</summary>
    private static SqlSchema AsAgent(SqlSchema schema, DesignerConnection definition)
    {
        schema.Kind = "agent";
        schema.HubDatabaseId = definition.HubDatabaseId;
        return schema;
    }

    /// <summary>The file of an alias, or null (none, or one that cannot be read: it is generated again).</summary>
    private Reportman.Reporting.LocalSchemaFile? LoadFile(string folder, string alias)
    {
        try { return SqlSchemaFiles.Load(folder, alias); }
        catch (Exception ex) { _logger.LogWarning(ex, "The schema file of {Alias} could not be read", alias); return null; }
    }

    /// <summary>
    /// Whether the connection keeps a local schema file on this server: a direct one this server opens (not one the host
    /// opens itself: that database is the host's to describe), or an Agent one when its catalog can be read through the
    /// cloud (the AI package).
    /// </summary>
    private bool KeepsFile(DesignerConnection? definition) =>
        definition is { Kind: DesignerConnectionKind.Direct, Open: null }
        || (definition is { Kind: DesignerConnectionKind.Agent, HubDatabaseId: > 0 } && _agentCatalog != null);

    /// <summary>
    /// The subschemas of a direct connection's file, as somebody edited them (names, tables of the file); the
    /// file is generated first when there is none. Null when the connection keeps no file.
    /// </summary>
    public async Task<SqlSchema?> SaveSubschemasAsync(string alias, IEnumerable<NamedSubschema> schemas, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        var definition = _connections.Find(alias);
        var folder = KeepsFile(definition) ? SqlSchemaFiles.FolderFor(_connections) : null;
        if (folder == null) return null;
        var file = SqlSchemaFiles.Load(folder, alias);
        if (file == null)
        {
            var generated = await FromFileAsync(folder, alias, definition!, refresh: true, null, ct);
            if (generated.Error != null) throw new InvalidOperationException(generated.Error);
            file = SqlSchemaFiles.Load(folder, alias) ?? throw new InvalidOperationException("The schema file could not be written");
        }
        // The tables of a subschema are always read (a large catalog reads them when they are used): before the
        // columns chosen are checked against them.
        var list = schemas.ToList();
        await ReadUnreadAsync(alias, definition!, file, list.SelectMany(s => s.Tables ?? new()), ct);
        file.Schemas = SqlSchemaFiles.Clean(file, list);
        SqlSchemaFiles.Save(folder, file);
        return SqlSchemaFiles.ToSchema(file, alias);
    }

    // ---- The local schema screen (F6): the whole file of a connection (a direct one or an Agent one) ----

    /// <summary>The folder of a connection's file and its definition; null when it keeps none (<see cref="KeepsFile"/>).</summary>
    private (string Folder, DesignerConnection Definition)? FileOf(string alias)
    {
        var definition = _connections.Find(alias);
        var folder = KeepsFile(definition) ? SqlSchemaFiles.FolderFor(_connections) : null;
        return folder == null ? null : (folder, definition!);
    }

    /// <summary>
    /// The whole file of a direct connection (generated the first time); with refresh, the catalog read again and
    /// merged, keeping what people wrote. Null when the connection keeps no file.
    /// </summary>
    public Task<Reportman.Reporting.LocalSchemaFile?> GetFileAsync(string alias, bool refresh, CancellationToken ct) =>
        GetFileAsync(alias, refresh, null, ct);

    /// <summary>
    /// <see cref="GetFileAsync(string, bool, CancellationToken)"/> reporting the progress of the read of the catalog, when it
    /// is read (the first time, and with refresh), to <paramref name="progress"/>. Cancelled by <paramref name="ct"/>
    /// it throws <see cref="OperationCanceledException"/> and the file stays as it was (or is not created).
    /// </summary>
    public async Task<Reportman.Reporting.LocalSchemaFile?> GetFileAsync(string alias, bool refresh,
        IProgress<Reportman.Reporting.DatabaseReadProgress>? progress, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        if (FileOf(alias) is not { } of) return null;
        var file = refresh ? null : SqlSchemaFiles.Load(of.Folder, alias);
        if (file != null) return file;
        var read = await FromFileAsync(of.Folder, alias, of.Definition, refresh: true, progress, ct);
        file = SqlSchemaFiles.Load(of.Folder, alias);
        if (file == null) throw new InvalidOperationException(read.Error ?? "The schema file could not be written");
        return file;
    }

    /// <summary>The screen's edits on the file on disk (<see cref="SqlSchemaFiles.ApplyEdits"/>), saved. Null when it keeps no file.</summary>
    public async Task<Reportman.Reporting.LocalSchemaFile?> SaveFileAsync(string alias, Reportman.Reporting.LocalSchemaFile edited, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        if (FileOf(alias) is not { } of) return null;
        var onDisk = await GetFileAsync(alias, false, ct) ?? throw new InvalidOperationException("No schema file");
        // The screen reads the tables it adds to a subschema first (ReadColumnsAsync): one it did not, is read here. So is
        // a table the screen has read and the disk has not (Import all reads them without saving, ImportAllAsync): its
        // columns and relations are only taken from what is on disk.
        var used = (edited.Schemas ?? new()).SelectMany(s => s.Tables ?? new())
            .Concat((edited.Tables ?? new()).Where(t => t != null && Reportman.Reporting.LocalSchemaStore.IsRead(t)).Select(t => t.Name));
        await ReadUnreadAsync(alias, of.Definition, onDisk, used, ct);
        var saved = SqlSchemaFiles.ApplyEdits(onDisk, edited);
        SqlSchemaFiles.Save(of.Folder, saved);
        return saved;
    }

    /// <summary>
    /// The tables of a large catalog read when they are used (the local schema screen): the ones of
    /// <paramref name="tables"/> the catalog has, as it spells them, with their columns, primary key, foreign keys and the
    /// comments of the database; a name it does not have is left out. The ones the file had not read are merged into it
    /// and saved (<see cref="Reportman.Reporting.LocalSchemaStore.MergeColumns"/>), so that the screen's save
    /// (<see cref="SaveFileAsync"/>) finds their columns on disk. Null when the connection keeps no file.
    /// </summary>
    public Task<List<Reportman.Reporting.LocalSchemaTable>?> ReadColumnsAsync(string alias, IEnumerable<string> tables, CancellationToken ct) =>
        ReadColumnsAsync(alias, tables, null, ct);

    /// <summary>
    /// <see cref="ReadColumnsAsync(string, IEnumerable{string}, CancellationToken)"/> reporting the progress of the read to
    /// <paramref name="progress"/>. Cancelled by <paramref name="ct"/> it throws
    /// <see cref="OperationCanceledException"/> and the file stays as it was: the tables stay unread.
    /// </summary>
    public async Task<List<Reportman.Reporting.LocalSchemaTable>?> ReadColumnsAsync(string alias, IEnumerable<string> tables,
        IProgress<Reportman.Reporting.DatabaseReadProgress>? progress, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        if (FileOf(alias) is not { } of) return null;
        var names = (tables ?? Enumerable.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) return new();
        var file = await GetFileAsync(alias, false, progress, ct) ?? throw new InvalidOperationException("No schema file");
        // Off the request thread: a provider whose asynchronous reading is synchronous (SQLite) would hold the events
        var read = await Task.Run(async () =>
        {
            if (IsAgent(of.Definition))
                return await AgentCatalogReader.ReadTableDetailsAsync(_agentCatalog!, of.Definition.HubDatabaseId!.Value, of.Definition.ApiKey,
                    names, progress, ct);
            using var connection = NewCatalogConnection(of.Definition);
            return await Reportman.Reporting.DatabaseCatalogReader.ReadTableDetailsAsync(connection, names, progress, ct);
        }, ct);
        // Cancelled while it read: the file is not touched
        ct.ThrowIfCancellationRequested();
        // The answer is the catalog's; the file takes the columns of the tables it had not read
        var answer = read.Select(Copy).ToList();
        if (Reportman.Reporting.LocalSchemaStore.MergeColumns(file, read).Count > 0)
            SqlSchemaFiles.Save(of.Folder, file);
        return answer;
    }

    /// <summary>
    /// «Import all» of the local schema screen: a whole local schema file (<paramref name="imported"/>, Export all of
    /// another installation) imported into the file the screen shows (<paramref name="current"/>, saved or not), merged or,
    /// with <paramref name="replace"/>, replacing what is written in it (<see cref="Reportman.Reporting.LocalSchemaFile.ImportAll"/>,
    /// the code of the C# designer). The tables of a large catalog the import needs and <paramref name="current"/> has not
    /// read (<see cref="Reportman.Reporting.LocalSchemaFile.UnreadTablesOf"/>) are read first from the connection's database
    /// into <paramref name="current"/>, reporting the progress to <paramref name="progress"/>. Nothing is written to
    /// disk: the screen shows the result, modified, and its Save writes it (<see cref="SaveFileAsync"/>). Null when the
    /// connection keeps no file. A database that does not answer throws, and nothing is imported; cancelled by
    /// <paramref name="ct"/> it throws <see cref="OperationCanceledException"/> and <paramref name="current"/> stays as it was.
    /// </summary>
    public async Task<Reportman.Reporting.LocalSchemaImportAllResult?> ImportAllAsync(string alias, Reportman.Reporting.LocalSchemaFile current,
        Reportman.Reporting.LocalSchemaFile imported, bool replace, IProgress<Reportman.Reporting.DatabaseReadProgress>? progress, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        if (FileOf(alias) is not { } of) return null;
        var unread = current.UnreadTablesOf(imported);
        if (unread.Count > 0)
        {
            // Off the request thread: a provider whose asynchronous reading is synchronous (SQLite) would hold the events
            await Task.Run(async () =>
            {
                if (IsAgent(of.Definition))
                {
                    await AgentCatalogReader.ReadColumnsAsync(current, _agentCatalog!, of.Definition.HubDatabaseId!.Value, of.Definition.ApiKey,
                        unread, progress, ct);
                    return;
                }
                using var connection = NewCatalogConnection(of.Definition);
                await Reportman.Reporting.LocalSchemaStore.ReadColumnsAsync(current, connection, unread, progress, ct);
            }, ct);
            // Cancelled while it read: nothing is imported
            ct.ThrowIfCancellationRequested();
        }
        return current.ImportAll(imported, replace);
    }

    /// <summary>
    /// Reads into <paramref name="file"/> the columns of the tables of <paramref name="tables"/> it has not read (none: the
    /// database is not opened). Best effort: a database that does not answer leaves them as they were.
    /// </summary>
    private async Task ReadUnreadAsync(string alias, DesignerConnection definition, Reportman.Reporting.LocalSchemaFile file, IEnumerable<string> tables, CancellationToken ct)
    {
        var unread = Reportman.Reporting.LocalSchemaStore.UnreadTables(file, tables);
        if (unread.Count == 0) return;
        try
        {
            await Task.Run(async () =>
            {
                if (IsAgent(definition))
                {
                    await AgentCatalogReader.ReadColumnsAsync(file, _agentCatalog!, definition.HubDatabaseId!.Value, definition.ApiKey, unread, null, ct);
                    return;
                }
                using var connection = NewCatalogConnection(definition);
                Reportman.Reporting.LocalSchemaStore.ReadColumns(file, connection, unread);
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The columns of {Tables} of {Alias} could not be read", string.Join(", ", unread), alias);
        }
    }

    /// <summary>
    /// «Generate with AI» of the local schema screen: what the schema generator
    /// of Reportman AI asks a client with a direct connection to read (the API's <c>clientRequests</c>: the names of the
    /// tables, the columns of some, the relations in which some are source OR target, ten rows of some), read on this
    /// alias's database with the engine's <see cref="Reportman.Reporting.SchemaGenerationReader"/> (the C# designer's) and
    /// answered as the API's <c>clientResults</c>, one per request, in order. No SQL comes from the cloud: the reads are
    /// the catalog's and the preview's. The rows are only of tables of the file's dictionary, as the preview's (a name
    /// the dictionary does not have is answered with an error, not read). Null when the connection keeps no file; an
    /// Agent connection throws <see cref="InvalidOperationException"/>: the cloud reads its database itself.
    /// Cancelled by <paramref name="ct"/> it throws <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<List<Dictionary<string, object>>?> AnswerSchemaGenerationAsync(string alias,
        IReadOnlyList<Reportman.Reporting.SchemaGenerationRequest> requests, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        if (FileOf(alias) is not { } of) return null;
        if (IsAgent(of.Definition))
            throw new InvalidOperationException("The database of an Agent connection is read by Reportman AI itself.");
        var file = await GetFileAsync(alias, false, ct) ?? throw new InvalidOperationException("No schema file");
        var dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in file.Tables)
            if (!string.IsNullOrEmpty(t?.Name)) dictionary.TryAdd(t.Name, t.Name);

        // The rows of a table the dictionary does not have are not read: said in its place, as the reader says a failure
        var unknown = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var asked = new List<Reportman.Reporting.SchemaGenerationRequest>();
        foreach (var request in requests ?? Array.Empty<Reportman.Reporting.SchemaGenerationRequest>())
        {
            var copy = new Reportman.Reporting.SchemaGenerationRequest { Id = request.Id ?? "", Kind = request.Kind ?? "", MaxRows = request.MaxRows };
            foreach (var name in request.Tables ?? new())
            {
                var trimmed = (name ?? "").Trim();
                if (!string.Equals(copy.Kind, "rows", StringComparison.OrdinalIgnoreCase)) copy.Tables.Add(trimmed);
                else if (dictionary.TryGetValue(trimmed, out var spelled)) copy.Tables.Add(spelled);
                else
                {
                    if (!unknown.TryGetValue(copy.Id, out var list)) unknown[copy.Id] = list = new();
                    list.Add(trimmed);
                }
            }
            asked.Add(copy);
        }

        // Off the request thread: a provider whose asynchronous reading is synchronous (SQLite) would hold it
        var answers = await Task.Run(async () =>
        {
            try
            {
                return await AnswerReadsAsync(of.Definition, asked, ct);
            }
            catch (Exception ex) when (ct.IsCancellationRequested && ex is not OperationCanceledException)
            {
                // A provider that answers a cancelled command with an error of its own
                throw new OperationCanceledException(ex.Message, ex, ct);
            }
        }, ct);
        ct.ThrowIfCancellationRequested();
        foreach (var answer in answers)
        {
            if (!answer.TryGetValue("id", out var id) || id is not string key || !unknown.TryGetValue(key, out var names)) continue;
            if (!answer.TryGetValue("rows", out var rows) || rows is not Dictionary<string, object> byTable)
                answer["rows"] = byTable = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in names)
                byTable[name] = new Dictionary<string, object>
                {
                    { "columns", new List<string>() }, { "rows", new List<object>() },
                    { "error", "The table " + name + " is not in the schema of " + alias },
                };
        }
        return answers;
    }

    /// <summary>An Agent alias whose file is read through the cloud (<see cref="KeepsFile"/>).</summary>
    private bool IsAgent(DesignerConnection definition) =>
        definition.Kind == DesignerConnectionKind.Agent && definition.HubDatabaseId is > 0 && _agentCatalog != null;

    /// <summary>
    /// The answers of the engine's <see cref="Reportman.Reporting.SchemaGenerationReader"/>, one per request, in order. On
    /// Firebird the catalog (tables, columns, relations) is read in UTF8 (<see cref="FirebirdCharsets"/>, rule 2) and the
    /// rows in the set of the connection, which says how a NONE text is read; a table whose rows failed in it is read again in
    /// UTF8, and that answer is the one if it reads (rule 3: the reader keeps the error, not the exception). Another engine, one
    /// connection, as always.
    /// </summary>
    private static async Task<List<Dictionary<string, object>>> AnswerReadsAsync(DesignerConnection definition,
        List<Reportman.Reporting.SchemaGenerationRequest> asked, CancellationToken ct)
    {
        var factory = DbProviderFactories.GetFactory(definition.ProviderFactory ?? "");
        var connectionString = definition.ConnectionString ?? "";
        async Task<List<Dictionary<string, object>>> AnswerAsync(string onConnection, List<Reportman.Reporting.SchemaGenerationRequest> requests)
        {
            if (requests.Count == 0) return new();
            using var connection = factory.CreateConnection() ?? throw new InvalidOperationException("it gives no connection");
            connection.ConnectionString = onConnection;
            return await Reportman.Reporting.SchemaGenerationReader.AnswerAsync(connection, requests, ct);
        }
        if (!FirebirdCharsets.IsFirebird(factory)) return await AnswerAsync(connectionString, asked);

        static bool IsRows(Reportman.Reporting.SchemaGenerationRequest r) => string.Equals(r.Kind, "rows", StringComparison.OrdinalIgnoreCase);
        var catalog = await AnswerAsync(FirebirdCharsets.ForCatalog(factory, connectionString), asked.Where(r => !IsRows(r)).ToList());
        var rows = await AnswerAsync(connectionString, asked.Where(IsRows).ToList());
        if (FirebirdCharsets.CanReadInUtf8(factory, connectionString))
        {
            var utf8 = FirebirdCharsets.WithCharset(factory, connectionString, FirebirdCharsets.Utf8);
            foreach (var answer in rows)
            {
                if (!answer.TryGetValue("rows", out var value) || value is not Dictionary<string, object> byTable) continue;
                foreach (var table in byTable.Keys.ToList())
                {
                    if (byTable[table] is not Dictionary<string, object> read || !read.ContainsKey("error")) continue;
                    var request = asked.First(r => IsRows(r) && Equals(r.Id, answer["id"]));
                    var again = (await AnswerAsync(utf8, [new Reportman.Reporting.SchemaGenerationRequest { Id = request.Id, Kind = request.Kind, MaxRows = request.MaxRows, Tables = [table] }]))[0];
                    if (again.TryGetValue("rows", out var r2) && r2 is Dictionary<string, object> t2 && t2.TryGetValue(table, out var read2)
                        && read2 is Dictionary<string, object> d2 && !d2.ContainsKey("error"))
                        byTable[table] = d2;
                }
            }
        }
        // In the order they were asked
        int c = 0, w = 0;
        return asked.Select(r => IsRows(r) ? rows[w++] : catalog[c++]).ToList();
    }

    /// <summary>
    /// A new connection of a direct alias to read its catalog, not opened yet. A Firebird one in UTF8, the set of its catalog:
    /// with WIN1252 a comment with «→» failed the whole read, and the engine leaves the comments of the columns out without
    /// saying why (<see cref="FirebirdCharsets"/>, rule 2).
    /// </summary>
    private static DbConnection NewCatalogConnection(DesignerConnection definition)
    {
        var factory = DbProviderFactories.GetFactory(definition.ProviderFactory ?? "");
        var connection = factory.CreateConnection() ?? throw new InvalidOperationException("it gives no connection");
        connection.ConnectionString = FirebirdCharsets.ForCatalog(factory, definition.ConnectionString ?? "");
        return connection;
    }

    /// <summary>A copy of a table of the catalog with lists of its own (the file takes the original ones).</summary>
    private static Reportman.Reporting.LocalSchemaTable Copy(Reportman.Reporting.LocalSchemaTable t) => new()
    {
        Name = t.Name,
        Context = t.Context,
        Columns = t.Columns.Select(c => new Reportman.Reporting.LocalSchemaColumn
        {
            Name = c.Name, DataType = c.DataType, Context = c.Context, IsPrimaryKey = c.IsPrimaryKey, DetectedType = c.DetectedType,
        }).ToList(),
        ForeignKeys = t.ForeignKeys.Select(fk => new Reportman.Reporting.LocalSchemaForeignKey
        {
            ConstraintName = fk.ConstraintName, TargetTable = fk.TargetTable, SourceColumns = new List<string>(fk.SourceColumns),
            TargetColumns = new List<string>(fk.TargetColumns), RelationshipContext = fk.RelationshipContext,
        }).ToList(),
    };

    /// <summary>
    /// The first rows of a table of the file, read through the connection (the screen's preview). Only a table the
    /// catalog has: its name is never the person's text.
    /// </summary>
    public Task<(List<string> Columns, List<List<string?>> Rows)?> PreviewAsync(string alias, string table, int maxRows, CancellationToken ct) =>
        PreviewAsync(alias, table, maxRows, null, ct);

    /// <summary>
    /// <see cref="PreviewAsync(string, string, int, CancellationToken)"/> reporting the progress of the read (connecting,
    /// executing, the rows fetched) to <paramref name="progress"/>; cancelled by <paramref name="ct"/> it throws
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<(List<string> Columns, List<List<string?>> Rows)?> PreviewAsync(string alias, string table, int maxRows,
        IProgress<Reportman.Reporting.DatabaseReadProgress>? progress, CancellationToken ct)
    {
        alias = (alias ?? "").Trim();
        if (FileOf(alias) is not { } of) return null;
        var file = await GetFileAsync(alias, false, progress, ct);
        var known = file?.Tables.FirstOrDefault(t => string.Equals(t.Name, (table ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The table " + table + " is not in the schema of " + alias);
        if (IsAgent(of.Definition))
        {
            // Its Agent reads the rows (api/agent/previewdata): one call, its rows as they come
            var agentTracker = new Reportman.Reporting.DatabaseReadTracker(progress);
            agentTracker.Connecting();
            agentTracker.Executing();
            var preview = await _agentCatalog!.PreviewAsync(of.Definition.HubDatabaseId!.Value, of.Definition.ApiKey, known.Name, maxRows, ct);
            ct.ThrowIfCancellationRequested();
            agentTracker.Fetched(preview.Rows.Count);
            agentTracker.Finish();
            return preview;
        }
        return await Task.Run(async () =>
        {
            var tracker = new Reportman.Reporting.DatabaseReadTracker(progress);
            try
            {
                var factory = DbProviderFactories.GetFactory(of.Definition.ProviderFactory ?? "");
                var connectionString = of.Definition.ConnectionString ?? "";
                // Rows: in the set of the connection (it says how a NONE text is read) and, if the server cannot send them
                // in it, again in UTF8 (Reportman.Db.Firebird.FirebirdCharsets, rule 3)
                return await FirebirdCharsets.ReadAsync(factory, connectionString, charset => ReadRowsAsync(factory,
                    charset == null ? connectionString : FirebirdCharsets.WithCharset(factory, connectionString, charset), known.Name, maxRows, tracker, ct));
            }
            catch (Exception ex) when (ct.IsCancellationRequested && ex is not OperationCanceledException)
            {
                // A provider that answers a cancelled command with an error of its own
                throw new OperationCanceledException(ex.Message, ex, ct);
            }
        }, ct);
    }

    // The first rows of a table of the file (its name is the catalog's), through a connection of its own
    private static async Task<(List<string> Columns, List<List<string?>> Rows)> ReadRowsAsync(DbProviderFactory factory, string connectionString,
        string table, int maxRows, Reportman.Reporting.DatabaseReadTracker tracker, CancellationToken ct)
    {
        using var connection = factory.CreateConnection() ?? throw new InvalidOperationException("it gives no connection");
        connection.ConnectionString = connectionString;
        await tracker.OpenAsync(connection, ct);
        var builder = factory.CreateCommandBuilder();
        string Quote(string part)
        {
            try { return builder?.QuoteIdentifier(part) ?? part; }
            catch (NotSupportedException) { return part; }
        }
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM " + string.Join(".", table.Split('.').Select(Quote));
        using var reader = await tracker.ExecuteReaderAsync(command, CommandBehavior.Default, ct);
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
        var rows = new List<List<string?>>();
        while (rows.Count < maxRows && await tracker.ReadAsync(reader, ct))
            rows.Add(Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).ToList());
        try { command.Cancel(); } catch { /* the rest of the table is not wanted */ }
        tracker.Finish();
        return (columns, rows);
    }

    /// <summary>
    /// The schema of a direct connection's file, generated (or, with refresh, read again) from the catalog, which reports
    /// its progress to <paramref name="progress"/>. Cancelled by <paramref name="ct"/> it throws
    /// <see cref="OperationCanceledException"/> and the file stays as it was.
    /// </summary>
    private async Task<SqlSchema> FromFileAsync(string folder, string alias, DesignerConnection definition, bool refresh,
        IProgress<Reportman.Reporting.DatabaseReadProgress>? progress, CancellationToken ct)
    {
        Reportman.Reporting.LocalSchemaFile? file = null;
        try { file = SqlSchemaFiles.Load(folder, alias); }
        catch (Exception ex) { _logger.LogWarning(ex, "The schema file of {Alias} could not be read; it is generated again", alias); }
        if (file != null && !refresh) return SqlSchemaFiles.ToSchema(file, alias);

        // A large catalog reads again the columns of the tables of the subschemas and of the ones the file had read. Off
        // the request thread: a provider whose asynchronous reading is synchronous (SQLite) would hold the events.
        var (fresh, error) = await Task.Run(() => GenerateFileAsync(alias, definition, file, LargeCatalogThreshold, progress, ct), ct);
        if (fresh == null)
        {
            if (file == null) return new SqlSchema { Alias = alias, Kind = IsAgent(definition) ? "agent" : "direct", Error = error };
            // The database does not answer now: what the file had, saying why it is not fresh.
            var kept = SqlSchemaFiles.ToSchema(file, alias);
            kept.Error = error;
            return kept;
        }
        // Cancelled while it read: nothing is written
        ct.ThrowIfCancellationRequested();
        var merged = SqlSchemaFiles.Merge(file, fresh);
        try { SqlSchemaFiles.Save(folder, merged); }
        catch (Exception ex) { _logger.LogWarning(ex, "The schema file of {Alias} could not be written", alias); }
        return SqlSchemaFiles.ToSchema(merged, alias);
    }

    /// <summary>
    /// The catalog of a direct connection read into a new file by the engine (<see cref="SqlSchemaFiles.GenerateAsync"/>),
    /// the same reader the C# designer uses, with the database's comments as the starting descriptions; an Agent
    /// connection's through the cloud (<see cref="AgentCatalogReader.GenerateAsync"/>), with the dialect the Hub gives its
    /// database. A failure is the error; a cancellation is thrown.
    /// </summary>
    private async Task<(Reportman.Reporting.LocalSchemaFile? File, string? Error)> GenerateFileAsync(string alias, DesignerConnection definition,
        Reportman.Reporting.LocalSchemaFile? previous, int largeCatalogThreshold, IProgress<Reportman.Reporting.DatabaseReadProgress>? progress,
        CancellationToken ct)
    {
        try
        {
            if (IsAgent(definition))
            {
                var hubDatabaseId = definition.HubDatabaseId!.Value;
                var dialect = previous?.Dialect;
                try
                {
                    if (_agentSchemas != null && await _agentSchemas.GetAsync(hubDatabaseId, definition.ApiKey, ct) is { Dialect.Length: > 0 } db)
                        dialect = db.Dialect;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "The dialect of Hub database {Id} could not be read", hubDatabaseId);
                }
                return (await AgentCatalogReader.GenerateAsync(_agentCatalog!, hubDatabaseId, definition.ApiKey, alias, dialect ?? "Default",
                    previous, largeCatalogThreshold, progress, ct), null);
            }
            using var connection = NewCatalogConnection(definition);
            return (await SqlSchemaFiles.GenerateAsync(connection, alias, previous, largeCatalogThreshold, progress, ct), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (null, alias + ": " + ex.Message);
        }
    }

    // ---- Agent aliases: the Hub already describes the database ----

    private async Task<SqlSchema> FromHubAsync(string alias, DesignerConnection definition, CancellationToken ct)
    {
        var schema = new SqlSchema { Alias = alias, Kind = "agent", HubDatabaseId = definition.HubDatabaseId };
        if (definition.HubDatabaseId is not > 0)
        {
            schema.Error = "The Agent connection has no HubDatabaseId";
            return schema;
        }
        if (_agentSchemas == null)
        {
            schema.Error = "This server cannot read the schema of Agent connections (it has no Reportman AI)";
            return schema;
        }
        // Without a key only the cloud's example databases are listed (and run).
        var db = await _agentSchemas.GetAsync(definition.HubDatabaseId.Value, definition.ApiKey, ct);
        if (db == null)
        {
            schema.Error = string.IsNullOrWhiteSpace(definition.ApiKey)
                ? "The Agent connection " + alias + " has no API key: add it in Connections"
                : "The Agent key of " + alias + " does not list Hub database " + definition.HubDatabaseId;
            return schema;
        }
        schema.HubSchemaId = db.HubSchemaId;
        schema.Dialect = string.IsNullOrEmpty(db.Dialect) ? "Default" : db.Dialect;
        schema.SchemaTables.AddRange(db.Tables.Select(ToSchemaTable));
        return schema;
    }

    private static SchemaTable ToSchemaTable(HubTable t)
    {
        var table = new SchemaTable { Name = t.Name, Context = t.Context };
        foreach (var c in t.Columns)
            table.Columns.Add(new SchemaColumn { Name = c.Name, DataType = string.IsNullOrEmpty(c.DataType) ? "String" : c.DataType, Context = c.Context, IsPrimaryKey = c.IsPrimaryKey });
        foreach (var fk in t.ForeignKeys)
            table.ForeignKeys.Add(new SchemaForeignKey { ConstraintName = fk.ConstraintName, TargetTable = fk.TargetTable, SourceColumns = fk.SourceColumns, TargetColumns = fk.TargetColumns, RelationshipContext = fk.RelationshipContext });
        return table;
    }

    /// <summary>
    /// The schemas of the Hub databases behind the Agent connections <paramref name="mayUse"/> lets through: each
    /// connection's key asks the cloud (keys shared by several connections, once), and of what it lists, every schema
    /// of the connection's own database — not one per database, as <see cref="GetAsync"/> needs — with whether its
    /// Agent is connected. A schema two connections reach comes once, with the
    /// first alias. Empty without Agent connections or without the AI package.
    /// </summary>
    public async Task<List<AgentSchema>> AgentSchemasAsync(Func<string, bool> mayUse, CancellationToken ct)
    {
        var result = new List<AgentSchema>();
        if (_agentSchemas == null) return result;
        var connections = _connections.List()
            .Where(c => c.Kind == DesignerConnectionKind.Agent && c.HubDatabaseId is > 0 && mayUse(c.Alias))
            .ToList();
        if (connections.Count == 0) return result;
        // Without a key the cloud lists its examples (the only databases that run without one).
        static string KeyOf(DesignerConnection c) => string.IsNullOrWhiteSpace(c.ApiKey) ? "" : c.ApiKey.Trim();
        var keys = connections.Select(KeyOf).Distinct(StringComparer.Ordinal).ToList();
        var lists = await Task.WhenAll(keys.Select(k => _agentSchemas.ListAsync(k.Length == 0 ? null : k, ct)));
        var byKey = keys.Zip(lists).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
        var seen = new HashSet<(long, long?)>();
        foreach (var c in connections)
        {
            foreach (var db in byKey[KeyOf(c)])
            {
                if (db.HubDatabaseId != c.HubDatabaseId || !seen.Add((db.HubDatabaseId, db.HubSchemaId))) continue;
                result.Add(new AgentSchema
                {
                    Alias = c.Alias,
                    HubDatabaseId = db.HubDatabaseId,
                    HubSchemaId = db.HubSchemaId,
                    Name = db.Name,
                    DisplayName = db.DisplayName,
                    Dialect = string.IsNullOrEmpty(db.Dialect) ? "Default" : db.Dialect,
                    IsExample = db.IsExample,
                    IsOnline = db.IsOnline,
                    AgentName = db.AgentName,
                    SchemaTables = db.Tables.Select(ToSchemaTable).ToList(),
                });
            }
        }
        return result;
    }

    // ---- Direct aliases: the provider's catalog ----

    private SqlSchema FromCatalog(string alias, DesignerConnection definition)
    {
        var schema = new SqlSchema { Alias = alias, Kind = "direct" };
        DbProviderFactory factory;
        DbConnection connection;
        DbConnection? owned = null;
        try
        {
            if (definition.Open != null && _hostOpened != null)
            {
                // A connection the host opens is read through it, like the reports (closed with the request).
                connection = _hostOpened.Open(definition);
                factory = DbProviderFactories.GetFactory(connection) ?? throw new InvalidOperationException("its provider is unknown");
            }
            else
            {
                factory = DbProviderFactories.GetFactory(definition.ProviderFactory ?? "");
                owned = factory.CreateConnection() ?? throw new InvalidOperationException("it gives no connection");
                // Only the catalog: a Firebird one in UTF8 (FirebirdCharsets, rule 2). One the host opens keeps its own set.
                owned.ConnectionString = FirebirdCharsets.ForCatalog(factory, definition.ConnectionString ?? "");
                connection = owned;
            }
        }
        catch (Exception ex)
        {
            schema.Error = "Provider " + definition.ProviderFactory + ": " + ex.Message;
            return schema;
        }
        using var ownedConnection = owned;
        try
        {
            if (connection.State != ConnectionState.Open) connection.Open();
            schema.Dialect = DialectOf(definition.ProviderFactory ?? "", connection);
            var isSqlite = string.Equals(definition.ProviderFactory, "SQLiteCore", StringComparison.OrdinalIgnoreCase);
            var tables = isSqlite ? SqliteTableNames(connection) : CatalogTableNames(connection);
            // The INFORMATION_SCHEMA family answers one query for the whole database far faster than one
            // per table, and its KeyInfo per table is slow (Npgsql reads the catalog each time): keys come
            // from one query too and the columns are read without KeyInfo.
            Dictionary<string, List<SchemaForeignKey>>? allForeignKeys = null;
            HashSet<string>? primaryKeys = null;
            var informationSchema = definition.ProviderFactory is "PostgreSQL" or "MySQLConnector" or "SQLServer";
            if (informationSchema)
            {
                try { allForeignKeys = InformationSchemaForeignKeys(connection); }
                catch (Exception ex) { _logger.LogDebug("Foreign keys not read: {Message}", ex.Message); allForeignKeys = new(); }
                try { primaryKeys = InformationSchemaPrimaryKeys(connection); }
                catch (Exception ex) { _logger.LogDebug("Primary keys not read: {Message}", ex.Message); }
            }
            foreach (var (tableName, tableSchema) in tables)
            {
                var table = new SchemaTable { Name = tableName };
                if (!TryColumnsFromReader(connection, factory, tableName, table, keyInfo: !informationSchema))
                    ColumnsFromCatalog(connection, isSqlite, tableName, tableSchema, table);
                if (primaryKeys != null)
                    foreach (var c in table.Columns) c.IsPrimaryKey = primaryKeys.Contains(tableName + "." + c.Name);
                try
                {
                    if (allForeignKeys != null)
                    {
                        if (allForeignKeys.TryGetValue(tableName, out var fks)) table.ForeignKeys.AddRange(fks);
                    }
                    else if (isSqlite) SqliteForeignKeys(connection, tableName, table);
                    else FirebirdForeignKeys(connection, definition.ProviderFactory ?? "", tableName, table);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("Foreign keys of {Table} not read: {Message}", tableName, ex.Message);
                }
                schema.SchemaTables.Add(table);
            }
        }
        catch (Exception ex)
        {
            schema.Error = alias + ": " + ex.Message;
        }
        return schema;
    }

    /// <summary>
    /// The cloud's ColumnDataType name for a CLR type: the buckets of Reportman.Core's
    /// ColumnTypeMapper, written here so the designer does not carry Reportman.Core.
    /// </summary>
    private static string CloudDataType(Type? type)
    {
        if (type == null) return "String";
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
            || type == typeof(sbyte) || type == typeof(uint) || type == typeof(ulong) || type == typeof(ushort))
            return "Integer";
        if (type == typeof(decimal) || type == typeof(double) || type == typeof(float)) return "Numeric";
        if (type == typeof(bool)) return "Boolean";
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset)) return "TimeStamp";
        if (type == typeof(DateOnly)) return "Date";
        return "String";
    }

    private static string DialectOf(string providerFactory, DbConnection connection)
    {
        switch (providerFactory)
        {
            case "FirebirdSql.Data.FirebirdClient":
                var version = "";
                try { version = connection.ServerVersion ?? ""; } catch { /* some drivers throw */ }
                // "WI-V5.0.1.1469 Firebird 5.0" → the major version after the V.
                var v = version.IndexOf("-V", StringComparison.OrdinalIgnoreCase);
                var major = v >= 0 && v + 2 < version.Length ? version[v + 2] : '5';
                return major switch { '2' or '3' => "Firebird2", '4' => "Firebird4", '1' => "Firebird1", _ => "Firebird5" };
            case "PostgreSQL": return "PostgreSQL";
            case "MySQLConnector": return "MySQL";
            case "SQLServer": return "SQLServer";
            case "SQLiteCore": return "SQLite";
            default: return "Default";
        }
    }

    /// <summary>Tables and views through the ADO.NET catalog (Firebird, PostgreSQL, MySQL, SQL Server, ODBC), with their schema name.</summary>
    private static List<(string Name, string Schema)> CatalogTableNames(DbConnection connection)
    {
        var result = new List<(string, string)>();
        var tables = connection.GetSchema("Tables");
        var nameColumn = tables.Columns.Contains("TABLE_NAME") ? "TABLE_NAME" : tables.Columns[0].ColumnName;
        foreach (DataRow row in tables.Rows)
        {
            var type = tables.Columns.Contains("TABLE_TYPE") ? row["TABLE_TYPE"]?.ToString() ?? "" : "";
            if (type.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase)) continue;
            var schema = tables.Columns.Contains("TABLE_SCHEMA") ? row["TABLE_SCHEMA"]?.ToString() ?? "" : "";
            if (schema.Equals("information_schema", StringComparison.OrdinalIgnoreCase) || schema.Equals("pg_catalog", StringComparison.OrdinalIgnoreCase) || schema.Equals("sys", StringComparison.OrdinalIgnoreCase)) continue;
            var tableName = row[nameColumn]?.ToString() ?? "";
            if (tableName.Length > 0) result.Add((tableName, schema));
        }
        result.Sort((a, b) => string.Compare(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    /// <summary>Microsoft.Data.Sqlite has no schema collections: sqlite_master.</summary>
    private static List<(string Name, string Schema)> SqliteTableNames(DbConnection connection)
    {
        var result = new List<(string, string)>();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY name";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) result.Add((reader.GetString(0), ""));
        return result;
    }

    /// <summary>
    /// Columns, CLR types and primary key from the reader's schema table (SchemaOnly + KeyInfo): the
    /// one path every provider supports and the one that knows which columns are the key.
    /// </summary>
    private static bool TryColumnsFromReader(DbConnection connection, DbProviderFactory factory, string tableName, SchemaTable table, bool keyInfo)
    {
        try
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT * FROM " + Quote(factory, tableName);
            cmd.CommandTimeout = 15;
            using var reader = cmd.ExecuteReader(keyInfo ? CommandBehavior.SchemaOnly | CommandBehavior.KeyInfo : CommandBehavior.SchemaOnly);
            var schema = reader.GetSchemaTable();
            if (schema == null || schema.Rows.Count == 0) return false;
            var ordinal = 0;
            foreach (DataRow row in schema.Rows)
            {
                var clr = schema.Columns.Contains("DataType") ? row["DataType"] as Type : null;
                var column = new SchemaColumn
                {
                    Name = row.Table.Columns.Contains("ColumnName") ? row["ColumnName"]?.ToString() ?? "" : "",
                    DataType = CloudDataType(clr),
                    IsPrimaryKey = schema.Columns.Contains("IsKey") && row["IsKey"] is bool isKey && isKey,
                    DetectedType = clr?.FullName ?? "",
                };
                try { var declared = reader.GetDataTypeName(ordinal); if (!string.IsNullOrEmpty(declared)) column.DetectedType = declared; } catch { /* best effort */ }
                if (column.Name.Length > 0) table.Columns.Add(column);
                ordinal++;
            }
            return table.Columns.Count > 0;
        }
        catch
        {
            table.Columns.Clear();
            return false;
        }
    }

    /// <summary>Fallback: names and declared types from the catalog, with a loose type mapping and no key.</summary>
    private static void ColumnsFromCatalog(DbConnection connection, bool isSqlite, string tableName, string tableSchema, SchemaTable table)
    {
        try
        {
            if (isSqlite)
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "PRAGMA table_info(\"" + tableName.Replace("\"", "\"\"") + "\")";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var declared = reader.IsDBNull(2) ? "" : reader.GetString(2);
                    table.Columns.Add(new SchemaColumn { Name = reader.GetString(1), DetectedType = declared, DataType = LooseType(declared), IsPrimaryKey = !reader.IsDBNull(5) && reader.GetInt64(5) > 0 });
                }
                return;
            }
            var columns = connection.GetSchema("Columns", new[] { null, string.IsNullOrEmpty(tableSchema) ? null : tableSchema, tableName });
            var colName = columns.Columns.Contains("COLUMN_NAME") ? "COLUMN_NAME" : columns.Columns[0].ColumnName;
            var colType = columns.Columns.Contains("DATA_TYPE") ? "DATA_TYPE" : null;
            foreach (DataRow c in columns.Rows)
            {
                var declared = colType == null ? "" : c[colType]?.ToString() ?? "";
                table.Columns.Add(new SchemaColumn { Name = c[colName]?.ToString() ?? "", DetectedType = declared, DataType = LooseType(declared) });
            }
        }
        catch { /* a table whose columns cannot be read is still listed */ }
    }

    /// <summary>A declared database type name ("VARCHAR(40)", "integer", "timestamp") to the cloud's coarse type.</summary>
    private static string LooseType(string declared)
    {
        var t = declared.ToUpperInvariant();
        if (t.Contains("INT") || t.Contains("SERIAL") || t.Contains("SMALL") || t.Contains("BIG")) return "Integer";
        if (t.Contains("BOOL") || t.Contains("BIT")) return "Boolean";
        if (t.Contains("TIMESTAMP") || t.Contains("DATETIME")) return "TimeStamp";
        if (t.Contains("DATE")) return "Date";
        if (t.Contains("DEC") || t.Contains("NUM") || t.Contains("FLOAT") || t.Contains("DOUBLE") || t.Contains("REAL") || t.Contains("MONEY")) return "Numeric";
        if (t.Contains("TEXT") || t.Contains("BLOB") || t.Contains("CLOB")) return "TextLong";
        return "String";
    }

    private static void FirebirdForeignKeys(DbConnection connection, string providerFactory, string tableName, SchemaTable table)
    {
        if (providerFactory != "FirebirdSql.Data.FirebirdClient") return;
        // The Firebird provider's collection has everything, ordered by constraint and position.
        var rows = connection.GetSchema("ForeignKeyColumns", new[] { null, null, tableName });
        foreach (var group in rows.Rows.Cast<DataRow>().GroupBy(r => r["CONSTRAINT_NAME"]?.ToString() ?? ""))
        {
            var ordered = group.OrderBy(r => Convert.ToInt32(r["ORDINAL_POSITION"])).ToList();
            table.ForeignKeys.Add(new SchemaForeignKey
            {
                ConstraintName = group.Key,
                TargetTable = ordered[0]["REFERENCED_TABLE_NAME"]?.ToString()?.Trim() ?? "",
                SourceColumns = ordered.Select(r => r["COLUMN_NAME"]?.ToString()?.Trim() ?? "").ToList(),
                TargetColumns = ordered.Select(r => r["REFERENCED_COLUMN_NAME"]?.ToString()?.Trim() ?? "").ToList(),
            });
        }
    }

    /// <summary>Every primary key column of the database in one INFORMATION_SCHEMA query, as "table.column".</summary>
    private static HashSet<string> InformationSchemaPrimaryKeys(DbConnection connection)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = @"SELECT kcu.TABLE_NAME, kcu.COLUMN_NAME
FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS tc
JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu ON kcu.CONSTRAINT_NAME = tc.CONSTRAINT_NAME AND kcu.CONSTRAINT_SCHEMA = tc.CONSTRAINT_SCHEMA AND kcu.TABLE_NAME = tc.TABLE_NAME
WHERE tc.CONSTRAINT_TYPE = 'PRIMARY KEY'";
        cmd.CommandTimeout = 20;
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) result.Add((reader[0]?.ToString() ?? "") + "." + (reader[1]?.ToString() ?? ""));
        return result;
    }

    /// <summary>Every foreign key of the database in one INFORMATION_SCHEMA query (PostgreSQL, MySQL, SQL Server), by source table.</summary>
    private static Dictionary<string, List<SchemaForeignKey>> InformationSchemaForeignKeys(DbConnection connection)
    {
        var result = new Dictionary<string, List<SchemaForeignKey>>(StringComparer.OrdinalIgnoreCase);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = @"SELECT rc.CONSTRAINT_NAME AS CN, kcu.TABLE_NAME AS FK_TABLE, kcu.COLUMN_NAME AS FK_COLUMN, kcu.ORDINAL_POSITION AS POS, kcu2.TABLE_NAME AS PK_TABLE, kcu2.COLUMN_NAME AS PK_COLUMN
FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS rc
JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu ON kcu.CONSTRAINT_NAME = rc.CONSTRAINT_NAME AND kcu.CONSTRAINT_SCHEMA = rc.CONSTRAINT_SCHEMA
JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE kcu2 ON kcu2.CONSTRAINT_NAME = rc.UNIQUE_CONSTRAINT_NAME AND kcu2.CONSTRAINT_SCHEMA = rc.UNIQUE_CONSTRAINT_SCHEMA AND kcu2.ORDINAL_POSITION = kcu.ORDINAL_POSITION
ORDER BY kcu.TABLE_NAME, rc.CONSTRAINT_NAME, kcu.ORDINAL_POSITION";
        cmd.CommandTimeout = 20;
        using var reader = cmd.ExecuteReader();
        SchemaForeignKey? current = null;
        string currentTable = "";
        while (reader.Read())
        {
            var tableName = reader["FK_TABLE"]?.ToString() ?? "";
            var name = reader["CN"]?.ToString() ?? "";
            if (current == null || current.ConstraintName != name || currentTable != tableName)
            {
                current = new SchemaForeignKey { ConstraintName = name, TargetTable = reader["PK_TABLE"]?.ToString() ?? "" };
                currentTable = tableName;
                if (!result.TryGetValue(tableName, out var list)) result[tableName] = list = new List<SchemaForeignKey>();
                list.Add(current);
            }
            current.SourceColumns.Add(reader["FK_COLUMN"]?.ToString() ?? "");
            current.TargetColumns.Add(reader["PK_COLUMN"]?.ToString() ?? "");
        }
        return result;
    }

    private static void SqliteForeignKeys(DbConnection connection, string tableName, SchemaTable table)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_key_list(\"" + tableName.Replace("\"", "\"\"") + "\")";
        using var reader = cmd.ExecuteReader();
        var byId = new Dictionary<long, SchemaForeignKey>();
        while (reader.Read())
        {
            var id = reader.GetInt64(0);
            if (!byId.TryGetValue(id, out var fk))
            {
                fk = new SchemaForeignKey { ConstraintName = "FK_" + tableName + "_" + id, TargetTable = reader.GetString(2) };
                byId[id] = fk;
                table.ForeignKeys.Add(fk);
            }
            fk.SourceColumns.Add(reader.IsDBNull(3) ? "" : reader.GetString(3));
            fk.TargetColumns.Add(reader.IsDBNull(4) ? "" : reader.GetString(4));
        }
    }

    private static string Quote(DbProviderFactory factory, string name)
    {
        try
        {
            using var builder = factory.CreateCommandBuilder();
            if (builder != null) return builder.QuoteIdentifier(name);
        }
        catch { /* providers without a builder */ }
        return "\"" + name.Replace("\"", "\"\"") + "\"";
    }

    private static string Fingerprint(string text)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash, 0, 8);
    }
}

using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// The tables and columns of a Hub database as the cloud describes them (the schemaTables of
/// GET /api/agent/databases), for the SQL editor's completion and the copilot. Read with the
/// connection's Agent key as this installation, cached a few minutes per key — a minute for the
/// lists that show whether each Agent is connected. Without a key the cloud answers as to any guest
/// installation: only its example databases (isExample), which it also runs for anybody.
/// </summary>
public sealed class HubSchemaService : IAgentSchemaSource
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    /// <summary>
    /// The lists with each Agent's state (the red dot) are asked again after a minute: five would show an Agent
    /// switched off for minutes as connected.
    /// </summary>
    private static readonly TimeSpan ListFor = TimeSpan.FromMinutes(1);
    /// <summary>A failed answer is remembered briefly: a page that lists connections asks once per keyless one.</summary>
    private static readonly TimeSpan FailedFor = TimeSpan.FromSeconds(30);

    /// <summary>What the cloud listed for one key (one entry per schema, in its order), and when it was asked.</summary>
    private sealed record Answer(List<HubDatabase> Schemas, DateTimeOffset At, bool Failed);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAiInstallation _installation;
    private readonly IMemoryCache _cache;
    private readonly ReportmanAiOptions _options;
    private readonly ILogger<HubSchemaService> _logger;
    private readonly TimeProvider _time;

    public HubSchemaService(IHttpClientFactory httpClientFactory, IAiInstallation installation, IMemoryCache cache, IOptions<ReportmanAiOptions> options, ILogger<HubSchemaService> logger, TimeProvider? time = null)
    {
        _httpClientFactory = httpClientFactory;
        _installation = installation;
        _cache = cache;
        _options = options.Value;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// One Hub database with its schema id, dialect and tables, or null when the cloud does not list
    /// it: with a key, as that key sees them; without one, only an example database. Of a database
    /// with several schemas, the last the cloud lists.
    /// </summary>
    public async Task<HubDatabase?> GetAsync(long hubDatabaseId, string? apiKey, CancellationToken ct)
    {
        var keyless = string.IsNullOrWhiteSpace(apiKey);
        var all = await GetAllAsync(keyless ? null : apiKey, CacheFor, ct);
        var db = all.LastOrDefault(d => d.HubDatabaseId == hubDatabaseId);
        return db != null && (!keyless || db.IsExample) ? db : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<HubDatabase>> ListAsync(string? apiKey, CancellationToken ct)
    {
        var keyless = string.IsNullOrWhiteSpace(apiKey);
        var all = await GetAllAsync(keyless ? null : apiKey, ListFor, ct);
        return keyless ? all.Where(d => d.IsExample).ToList() : all;
    }

    /// <summary>Whether the cloud lists this Hub database as one of its examples (no Agent key needed).</summary>
    public async Task<bool> IsExampleAsync(long hubDatabaseId, CancellationToken ct) =>
        await GetAsync(hubDatabaseId, null, ct) != null;

    /// <summary>The cloud's list for a key, asked again when what is kept is older than <paramref name="maxAge"/>.</summary>
    private async Task<List<HubDatabase>> GetAllAsync(string? apiKey, TimeSpan maxAge, CancellationToken ct)
    {
        var key = "hubschema_" + (apiKey ?? "(examples)");
        if (_cache.TryGetValue(key, out Answer? cached) && cached != null && _time.GetUtcNow() - cached.At <= (cached.Failed ? FailedFor : maxAge))
            return cached.Schemas;
        var answer = await AskAsync(apiKey, ct);
        _cache.Set(key, answer, answer.Failed ? FailedFor : CacheFor);
        return answer.Schemas;
    }

    private async Task<Answer> AskAsync(string? apiKey, CancellationToken ct)
    {
        var at = _time.GetUtcNow();
        var result = new List<HubDatabase>();
        try
        {
            var client = _httpClientFactory.CreateClient(CloudApi.HttpClientName);
            client.BaseAddress = new Uri(_options.ApiUrl.TrimEnd('/') + "/");
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/agent/databases");
            request.Headers.TryAddWithoutValidation(CloudApi.InstallIdHeader, _installation.InstallId);
            if (apiKey != null) request.Headers.TryAddWithoutValidation(CloudApi.ApiKeyHeader, apiKey);
            using var reply = await client.SendAsync(request, ct);
            if (!reply.IsSuccessStatusCode)
            {
                _logger.LogInformation("Hub schema list answered {Status}", (int)reply.StatusCode);
                return new Answer(result, at, Failed: true);
            }
            using var doc = JsonDocument.Parse(await reply.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("databases", out var dbs)) root = dbs;
            if (root.ValueKind != JsonValueKind.Array) return new Answer(result, at, Failed: true);
            foreach (var db in root.EnumerateArray())
            {
                if (!db.TryGetProperty("hubDatabaseId", out var idEl) || !idEl.TryGetInt64(out var id)) continue;
                var tables = new List<HubTable>();
                if (db.TryGetProperty("schemaTables", out var st) && st.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in st.EnumerateArray())
                    {
                        var table = new HubTable { Name = Str(t, "name"), Context = Str(t, "context") };
                        if (t.TryGetProperty("columns", out var cols) && cols.ValueKind == JsonValueKind.Array)
                            foreach (var c in cols.EnumerateArray())
                                table.Columns.Add(new HubColumn { Name = Str(c, "name"), DataType = Str(c, "dataType"), Context = Str(c, "context"), IsPrimaryKey = Bool(c, "isPrimaryKey") });
                        if (t.TryGetProperty("foreignKeys", out var fks) && fks.ValueKind == JsonValueKind.Array)
                            foreach (var fk in fks.EnumerateArray())
                                table.ForeignKeys.Add(new HubForeignKey
                                {
                                    ConstraintName = Str(fk, "constraintName"),
                                    TargetTable = Str(fk, "targetTable"),
                                    SourceColumns = Strings(fk, "sourceColumns"),
                                    TargetColumns = Strings(fk, "targetColumns"),
                                    RelationshipContext = Str(fk, "relationshipContext"),
                                });
                        if (table.Name.Length > 0) tables.Add(table);
                    }
                }
                result.Add(new HubDatabase
                {
                    HubDatabaseId = id,
                    HubSchemaId = db.TryGetProperty("hubSchemaId", out var sid) && sid.TryGetInt64(out var schemaId) ? schemaId : null,
                    Name = Str(db, "name"),
                    DisplayName = Str(db, "displayName") is { Length: > 0 } dn ? dn : Str(db, "name"),
                    Dialect = Str(db, "dialect"),
                    IsExample = Bool(db, "isExample"),
                    // Without the field (an older cloud) nobody knows: the lists draw nothing.
                    IsOnline = NullableBool(db, "isOnline"),
                    AgentName = Str(db, "agentName") is { Length: > 0 } agent ? agent : null,
                    Tables = tables,
                });
            }
            return new Answer(result, at, Failed: false);
        }
        // A timeout is the cloud failing, not the caller leaving: remembered as any other failure.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning("Hub schema list failed: {Message}", ex.Message);
            return new Answer(result, at, Failed: true);
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static bool? NullableBool(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? null : v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };

    private static List<string> Strings(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var item in v.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString() ?? "");
        return list;
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Reportman.Reporting;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// The catalog of an Agent connection's database read by its Agent through the cloud: POST api/agent/readtables,
/// readcolumns, readforeignkeys and previewdata, each answering <c>{"success":true,"data":{…}}</c>. As this installation
/// (X-Reportman-WebInstallId) with the connection's Agent key (X-Reportman-ApiKey), as the reports run; without one, as
/// any guest installation: the cloud answers for its example databases only. A refusal or a failure throws
/// <see cref="InvalidOperationException"/> with the cloud's reason.
/// </summary>
public sealed class AgentCatalogClient : IAgentCatalog
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAiInstallation _installation;
    private readonly ReportmanAiOptions _options;

    public AgentCatalogClient(IHttpClientFactory httpClientFactory, IAiInstallation installation, IOptions<ReportmanAiOptions> options)
    {
        _httpClientFactory = httpClientFactory;
        _installation = installation;
        _options = options.Value;
    }

    public async Task<List<string>> ReadTablesAsync(long hubDatabaseId, string? apiKey, CancellationToken ct)
    {
        var data = await CallAsync("readtables", new { hubDatabaseId }, apiKey, ct);
        var result = new List<string>();
        if (data.TryGetProperty("tables", out var tables) && tables.ValueKind == JsonValueKind.Array)
            foreach (var t in tables.EnumerateArray())
            {
                // A name, or an object with one (an older or newer Agent)
                var name = t.ValueKind == JsonValueKind.String ? t.GetString() : Str(t, "name");
                if (!string.IsNullOrWhiteSpace(name)) result.Add(name.Trim());
            }
        return result;
    }

    public async Task<List<AgentCatalogColumn>> ReadColumnsAsync(long hubDatabaseId, string? apiKey, string table, CancellationToken ct)
    {
        var data = await CallAsync("readcolumns", new { hubDatabaseId, tableName = table }, apiKey, ct);
        var result = new List<AgentCatalogColumn>();
        if (data.TryGetProperty("columns", out var columns) && columns.ValueKind == JsonValueKind.Array)
        {
            var position = 0;
            foreach (var c in columns.EnumerateArray())
            {
                result.Add(new AgentCatalogColumn
                {
                    Name = Str(c, "name"),
                    DetectedNetType = Str(c, "detectedNetType"),
                    DeclaredDbType = Str(c, "declaredDbType"),
                    IsPrimaryKey = c.TryGetProperty("isPrimaryKey", out var pk) && pk.ValueKind == JsonValueKind.True,
                    OrdinalPosition = c.TryGetProperty("ordinalPosition", out var op) && op.TryGetInt32(out var p) ? p : position,
                });
                position++;
            }
        }
        return result;
    }

    public async Task<List<LocalSchemaForeignKey>> ReadForeignKeysAsync(long hubDatabaseId, string? apiKey, string table, CancellationToken ct)
    {
        var data = await CallAsync("readforeignkeys", new { hubDatabaseId, tableName = table }, apiKey, ct);
        var result = new List<LocalSchemaForeignKey>();
        if (data.TryGetProperty("foreignKeys", out var keys) && keys.ValueKind == JsonValueKind.Array)
            foreach (var k in keys.EnumerateArray())
            {
                // The ones of this table only (the Agent answers for the table asked, but says the source)
                var source = Str(k, "sourceTable");
                if (source.Length > 0 && !string.Equals(source, table, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(new LocalSchemaForeignKey
                {
                    ConstraintName = Str(k, "constraintName"),
                    TargetTable = Str(k, "targetTable"),
                    SourceColumns = Strings(k, "sourceColumns"),
                    TargetColumns = Strings(k, "targetColumns"),
                });
            }
        return result;
    }

    public async Task<(List<string> Columns, List<List<string?>> Rows)> PreviewAsync(long hubDatabaseId, string? apiKey, string table, int maxRows, CancellationToken ct)
    {
        var data = await CallAsync("previewdata", new { hubDatabaseId, tableName = table, maxRows }, apiKey, ct);
        var columns = new List<string>();
        if (data.TryGetProperty("columns", out var cols) && cols.ValueKind == JsonValueKind.Array)
            foreach (var c in cols.EnumerateArray())
                columns.Add(c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : Str(c, "name"));
        var rows = new List<List<string?>>();
        if (data.TryGetProperty("rows", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var r in list.EnumerateArray())
            {
                if (rows.Count >= maxRows) break;
                if (r.ValueKind != JsonValueKind.Array) continue;
                rows.Add(r.EnumerateArray().Select(Text).ToList());
            }
        return (columns, rows);
    }

    /// <summary>One call to the cloud: its <c>data</c> (a copy that outlives the answer), or why not.</summary>
    private async Task<JsonElement> CallAsync(string action, object body, string? apiKey, CancellationToken ct)
    {
        var client = _httpClientFactory.CreateClient(CloudApi.HttpClientName);
        client.BaseAddress = new Uri(_options.ApiUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/agent/" + action) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation(CloudApi.InstallIdHeader, _installation.InstallId);
        if (!string.IsNullOrWhiteSpace(apiKey)) request.Headers.TryAddWithoutValidation(CloudApi.ApiKeyHeader, apiKey.Trim());
        using var reply = await client.SendAsync(request, ct);
        var text = await reply.Content.ReadAsStringAsync(ct);
        JsonElement root = default;
        var parsed = false;
        try
        {
            using var doc = JsonDocument.Parse(text);
            root = doc.RootElement.Clone();
            parsed = true;
        }
        catch (JsonException) { /* plain text: the reason as it is */ }
        if (!reply.IsSuccessStatusCode)
        {
            var reason = parsed ? ErrorOf(root) : text.Trim();
            if (string.IsNullOrEmpty(reason)) reason = (int)reply.StatusCode + " " + reply.ReasonPhrase;
            // Without a key the cloud lets only its example databases be read: say what is missing
            if (reply.StatusCode == HttpStatusCode.Forbidden && string.IsNullOrWhiteSpace(apiKey))
                reason += " (the Agent connection has no API key)";
            throw new InvalidOperationException(reason);
        }
        if (!parsed || root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("The answer of api/agent/" + action + " is not JSON");
        if (root.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.False)
            throw new InvalidOperationException(ErrorOf(root) is { Length: > 0 } why ? why : "api/agent/" + action + " failed");
        return root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? data : root;
    }

    /// <summary>The reason of a refusal: <c>error</c> (a text, or an object with its message) or <c>message</c>.</summary>
    private static string ErrorOf(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return root.ValueKind == JsonValueKind.String ? root.GetString() ?? "" : "";
        if (root.TryGetProperty("error", out var error))
        {
            if (error.ValueKind == JsonValueKind.String) return error.GetString() ?? "";
            if (error.ValueKind == JsonValueKind.Object)
                foreach (var name in new[] { "message", "detail", "code" })
                    if (Str(error, name) is { Length: > 0 } text) return text;
        }
        return Str(root, "message");
    }

    private static string? Text(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => v.TryGetDecimal(out var d) ? d.ToString(CultureInfo.InvariantCulture) : v.GetRawText(),
        _ => v.GetRawText(),
    };

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";

    private static List<string> Strings(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array)
            foreach (var item in v.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String) list.Add((item.GetString() ?? "").Trim());
        return list;
    }
}

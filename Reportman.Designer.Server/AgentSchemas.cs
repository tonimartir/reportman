namespace Reportman.Designer.Server;

/// <summary>A column of a Hub table, as the cloud describes it.</summary>
public sealed class HubColumn
{
    public string Name { get; init; } = "";
    /// <summary>One of the cloud's ColumnDataType names (Integer, Numeric, String, Date…).</summary>
    public string DataType { get; init; } = "";
    public string Context { get; init; } = "";
    public bool IsPrimaryKey { get; init; }
}

public sealed class HubForeignKey
{
    public string ConstraintName { get; init; } = "";
    public string TargetTable { get; init; } = "";
    public List<string> SourceColumns { get; init; } = new();
    public List<string> TargetColumns { get; init; } = new();
    public string RelationshipContext { get; init; } = "";
}

public sealed class HubTable
{
    public string Name { get; init; } = "";
    public string Context { get; init; } = "";
    public List<HubColumn> Columns { get; init; } = new();
    public List<HubForeignKey> ForeignKeys { get; init; } = new();
}

/// <summary>A schema of a database the Reportman Agent serves, as the cloud's Hub lists it (one entry per schema).</summary>
public sealed class HubDatabase
{
    public long HubDatabaseId { get; init; }
    public long? HubSchemaId { get; init; }
    /// <summary>The schema's name.</summary>
    public string Name { get; init; } = "";
    /// <summary>What the cloud shows for it: «database - schema».</summary>
    public string DisplayName { get; init; } = "";
    public string Dialect { get; init; } = "";
    /// <summary>One of the cloud's example databases: reachable without an Agent key.</summary>
    public bool IsExample { get; init; }
    /// <summary>Whether its Agent is connected (the lists' red dot); null when the cloud does not say.</summary>
    public bool? IsOnline { get; init; }
    /// <summary>The name of its Agent («schema - Agent» in the lists); null when the cloud does not say.</summary>
    public string? AgentName { get; init; }
    public List<HubTable> Tables { get; init; } = new();
}

/// <summary>
/// Where the designer reads the schema of an Agent connection: the cloud's Hub, which already
/// describes every database an Agent serves. Implemented by the AI package (HubSchemaService); a
/// host without it still runs Agent reports (the engine reaches the Agent itself), only the SQL
/// editor has no tables to complete.
/// </summary>
public interface IAgentSchemaSource
{
    /// <summary>
    /// One Hub database with its tables, or null when the cloud does not list it: with a key, as that
    /// key sees them; without one, only the cloud's example databases.
    /// </summary>
    Task<HubDatabase?> GetAsync(long hubDatabaseId, string? apiKey, CancellationToken ct);

    /// <summary>
    /// Every schema the cloud lists with a key, each with whether its Agent is connected — read at most a minute
    /// ago, so a switched-off Agent shows soon; without a key, only the
    /// cloud's example databases. Empty when the cloud cannot be asked.
    /// </summary>
    Task<IReadOnlyList<HubDatabase>> ListAsync(string? apiKey, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<HubDatabase>>(Array.Empty<HubDatabase>());
}

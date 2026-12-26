namespace Reportman.Designer.Server;

/// <summary>How a connection reaches its database.</summary>
public enum DesignerConnectionKind
{
    /// <summary>The host opens the database itself with an ADO.NET provider.</summary>
    Direct,
    /// <summary>Through the Reportman Agent, by Reportman AI: a Hub database and the Agent's key.</summary>
    Agent,
}

/// <summary>What a report's connection alias opens, as its host defines it.</summary>
public sealed class DesignerConnection
{
    public string Alias { get; init; } = "";
    public DesignerConnectionKind Kind { get; init; }
    /// <summary>Direct: the provider's invariant name (<c>DbProviderFactories</c>).</summary>
    public string? ProviderFactory { get; init; }
    /// <summary>
    /// Direct: the connection string, every file in it already an absolute path. With
    /// <see cref="Open"/> it is not used to connect, but it still names the database: the caches of
    /// columns and schemas are kept apart by it, so two databases must not share it.
    /// </summary>
    public string? ConnectionString { get; init; }
    /// <summary>
    /// Direct, optional: the host opens the connection itself, already prepared — a read-only role,
    /// the companies it may see registered, a session setting — and the report's SQL runs on it, each
    /// query read whole (several datasets share it, and most providers take one open reader at a
    /// time). The engine then ignores everything else about the connection, the report's own
    /// connection string parameters included. Called each time the designer binds a report; the
    /// designer closes what it returns at the end of the request (the host may keep its own resources
    /// until then).
    /// </summary>
    public Func<System.Data.Common.DbConnection>? Open { get; init; }
    /// <summary>Agent: the Hub database the alias reaches.</summary>
    public long? HubDatabaseId { get; init; }
    /// <summary>Agent: the Agent's API key; none for the cloud's example databases, which need none.</summary>
    public string? ApiKey { get; init; }
    /// <summary>Agent: the installation the calls go as (its guest credits and AI sessions).</summary>
    public string? InstallId { get; init; }
}

/// <summary>
/// The designer's connections, as its host has them: Reportman.Server reads its
/// <c>dbxconnections.ini</c>, another host its own list. Reports name only an alias; what the
/// alias opens is always the host's decision, never what the report carries.
/// </summary>
public interface IDesignerConnections
{
    /// <summary>The connection behind an alias, or null when the host does not know it.</summary>
    DesignerConnection? Find(string alias);

    /// <summary>
    /// Every connection the host defines, for what is not about one report (the schemas of its Agent
    /// connections, which the copilot lists). A host that only resolves aliases lists none.
    /// </summary>
    IReadOnlyList<DesignerConnection> List() => Array.Empty<DesignerConnection>();

    /// <summary>
    /// The <c>dbxconnections.ini</c> the engine may read for what an Agent alias leaves out (a
    /// <c>Url</c>, say), or null when the host has none. Never a file of the machine: the engine
    /// would otherwise look in %PUBLIC%, ProgramData and its own folder.
    /// </summary>
    string? EngineConfigFile { get; }

    /// <summary>
    /// Whether a report may open the connection it carries when its alias is unknown to the host.
    /// Off unless the host asks: a report is a file anybody who designs can write, so the
    /// connection it carries could reach any database the server can reach.
    /// </summary>
    bool AllowReportConnections { get; }
}

/// <summary>
/// Optional: parameters the host fills on every run, whatever value the report keeps (a multi-company host's active
/// company). A report that declares one previews, shows its data and has its SQL checked by the copilot
/// with the value it will run with, not the one somebody left in it. A report without the alias is left alone.
/// </summary>
public interface IDesignerHostParameters
{
    /// <summary>Parameter alias → value.</summary>
    IReadOnlyDictionary<string, object?> Values { get; }
}

/// <summary>A dataset of the report uses a connection alias its host does not define.</summary>
public sealed class UnknownConnectionException : Exception
{
    public UnknownConnectionException(string alias)
        : base("The connection " + alias + " is not defined on this server: add it in Connections.")
    {
        Alias = alias;
    }

    public string Alias { get; }
}

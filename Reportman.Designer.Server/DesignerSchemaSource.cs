namespace Reportman.Designer.Server;

/// <summary>
/// The host's own description of the database behind an alias, for the SQL editor's completion and
/// for the AI (which receives it inline). Optional: without it a direct alias is described from the
/// provider's catalog, every table and column. A host whose database is large, or whose tables a
/// report should not read, gives a better one — the tables that matter, with what they mean.
/// Resolved per request, like the connections.
/// </summary>
public interface IDesignerSchemaSource
{
    /// <summary>The schema of the alias, or null to let the designer read the catalog as usual.</summary>
    /// <param name="refresh">The person asked to read it again (the editor's refresh): skip any cache.</param>
    Task<SqlSchemaService.SqlSchema?> GetAsync(string alias, bool refresh, CancellationToken ct);
}

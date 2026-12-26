namespace Reportman.Designer.Server;

/// <summary>A folder in the tree of an alias.</summary>
public sealed class ReportFolderNode
{
    public string Name { get; init; } = "";
    /// <summary>Path relative to the alias root, forward slashes, empty for the root.</summary>
    public string Path { get; init; } = "";
    public List<ReportFolderNode> Folders { get; init; } = new();
    public List<ReportEntry> Reports { get; init; } = new();
}

/// <summary>A .rep file as listed.</summary>
public sealed class ReportEntry
{
    public string Name { get; init; } = "";
    /// <summary>Path relative to the alias root, forward slashes, including the .rep extension.</summary>
    public string Path { get; init; } = "";
    public long Size { get; init; }
    public DateTime ModifiedUtc { get; init; }
}

/// <summary>A report as read from the store: its bytes (XML .rep) plus the version tag a save must echo.</summary>
public sealed class StoredReport
{
    public string Alias { get; init; } = "";
    public string Path { get; init; } = "";
    public byte[] Content { get; init; } = Array.Empty<byte>();
    /// <summary>Changes whenever the content changes; a save that carries a stale one is refused.</summary>
    public string ETag { get; init; } = "";
    public DateTime ModifiedUtc { get; init; }

    /// <summary>The tag of some content, the same in every store: it depends on the bytes, not on where they are kept.</summary>
    public static string ETagOf(byte[] content) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))[..24].ToLowerInvariant();
}

/// <summary>Somebody else saved the report after the caller opened it.</summary>
public sealed class ReportStoreConflictException : Exception
{
    public ReportStoreConflictException(string path) : base($"'{path}' was modified by someone else; reload it before saving.") { }
}

public sealed class ReportNotFoundException : Exception
{
    public ReportNotFoundException(string path) : base($"'{path}' does not exist.") { }

    public ReportNotFoundException(string path, string message) : base(message) { }
}

public sealed class UnknownAliasException : Exception
{
    public UnknownAliasException(string alias) : base($"Alias '{alias}' is not configured.") { }
}

/// <summary>
/// The report store seam: folders of .rep files (<see cref="FolderReportStore"/>, the Docker
/// image's volume) or the library tables of Report Manager in a database
/// (<see cref="TableReportStore"/>, REPMAN_REPORTS / REPMAN_GROUPS).
/// </summary>
public interface IReportStore
{
    IReadOnlyList<string> ListAliases();
    ReportFolderNode GetTree(string alias);
    StoredReport Open(string alias, string path);
    /// <param name="expectedETag">The tag from <see cref="Open"/>; null means "create, must not exist yet".</param>
    StoredReport Save(string alias, string path, byte[] content, string? expectedETag);
    void Delete(string alias, string path);
    void Rename(string alias, string path, string newPath);
}

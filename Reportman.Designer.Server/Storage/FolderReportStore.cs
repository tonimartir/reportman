using Microsoft.Extensions.Options;

namespace Reportman.Designer.Server;

/// <summary>The folder of each report alias, as the host keeps them (Reportman.Server: <c>server.json</c>).</summary>
public interface IReportFolders
{
    /// <summary>The aliases there are.</summary>
    IEnumerable<string> Aliases();

    /// <summary>The absolute folder of an alias, or null when there is no such alias.</summary>
    string? FolderOf(string alias);
}

public sealed class FolderReportStoreOptions
{
    /// <summary>How many previous versions of a report the store keeps next to it (0: none).</summary>
    public int VersionsToKeep { get; set; } = 10;
}

/// <summary>
/// Reports as .rep files under the folder of each alias, the way <c>repwebexe</c> serves them and
/// the Delphi designer has always saved them. Adds what a shared server needs on top of a plain
/// folder: an ETag so two people cannot silently overwrite each other, atomic writes, and the last
/// versions of every report kept in a <c>.versions</c> subfolder.
/// </summary>
public sealed class FolderReportStore : IReportStore
{
    private const string Extension = ".rep";
    private const string VersionsFolder = ".versions";

    private readonly IReportFolders _folders;
    private readonly int _versionsToKeep;
    private readonly ILogger<FolderReportStore> _logger;

    public FolderReportStore(IReportFolders folders, IOptions<FolderReportStoreOptions> options, ILogger<FolderReportStore> logger)
    {
        _folders = folders;
        _versionsToKeep = Math.Max(0, options.Value.VersionsToKeep);
        _logger = logger;
    }

    public IReadOnlyList<string> ListAliases() => _folders.Aliases().OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

    public ReportFolderNode GetTree(string alias)
    {
        var root = AliasRoot(alias);
        return BuildNode(root, root, "");
    }

    public StoredReport Open(string alias, string path)
    {
        var file = ResolveFile(alias, path, out var relative);
        if (!File.Exists(file)) throw new ReportNotFoundException(relative);
        var bytes = File.ReadAllBytes(file);
        return new StoredReport
        {
            Alias = alias,
            Path = relative,
            Content = bytes,
            ETag = StoredReport.ETagOf(bytes),
            ModifiedUtc = File.GetLastWriteTimeUtc(file),
        };
    }

    public StoredReport Save(string alias, string path, byte[] content, string? expectedETag)
    {
        var file = ResolveFile(alias, path, out var relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        // One writer per file at a time; readers are unaffected because the swap is atomic.
        lock (LockFor(file))
        {
            var exists = File.Exists(file);
            if (expectedETag == null)
            {
                if (exists) throw new ReportStoreConflictException(relative);
            }
            else
            {
                if (!exists) throw new ReportNotFoundException(relative);
                var current = StoredReport.ETagOf(File.ReadAllBytes(file));
                if (!string.Equals(current, expectedETag, StringComparison.Ordinal))
                    throw new ReportStoreConflictException(relative);
                KeepVersion(file);
            }

            var temp = file + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(temp, content);
            File.Move(temp, file, overwrite: true);
        }

        return new StoredReport
        {
            Alias = alias,
            Path = relative,
            Content = content,
            ETag = StoredReport.ETagOf(content),
            ModifiedUtc = File.GetLastWriteTimeUtc(file),
        };
    }

    public void Delete(string alias, string path)
    {
        var file = ResolveFile(alias, path, out var relative);
        lock (LockFor(file))
        {
            if (!File.Exists(file)) throw new ReportNotFoundException(relative);
            KeepVersion(file);
            File.Delete(file);
        }
    }

    public void Rename(string alias, string path, string newPath)
    {
        var from = ResolveFile(alias, path, out var relative);
        var to = ResolveFile(alias, newPath, out var newRelative);
        lock (LockFor(from))
        {
            if (!File.Exists(from)) throw new ReportNotFoundException(relative);
            if (File.Exists(to)) throw new ReportStoreConflictException(newRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
        }
    }

    // ---- helpers ----

    private string AliasRoot(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) throw new UnknownAliasException(alias ?? "");
        return _folders.FolderOf(alias) ?? throw new UnknownAliasException(alias);
    }

    /// <summary>Maps a relative path to a file inside the alias folder, refusing anything that escapes it.</summary>
    private string ResolveFile(string alias, string path, out string relative)
    {
        var root = AliasRoot(alias);
        var cleaned = (path ?? "").Replace('\\', '/').Trim().TrimStart('/');
        if (cleaned.Length == 0) throw new ArgumentException("A report path is required.");
        if (!cleaned.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) cleaned += Extension;
        if (cleaned.Split('/').Any(part => part == ".." || part == "." || part.Length == 0 || part.Equals(VersionsFolder, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Invalid report path.");

        var full = Path.GetFullPath(Path.Combine(root, cleaned.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid report path.");

        relative = cleaned;
        return full;
    }

    private static ReportFolderNode BuildNode(string root, string folder, string relative)
    {
        var node = new ReportFolderNode { Name = relative.Length == 0 ? "" : Path.GetFileName(folder), Path = relative };
        foreach (var dir in Directory.EnumerateDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (name.StartsWith('.')) continue; // .versions and other hidden folders
            node.Folders.Add(BuildNode(root, dir, Combine(relative, name)));
        }
        foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(file);
            node.Reports.Add(new ReportEntry
            {
                Name = Path.GetFileNameWithoutExtension(file),
                Path = Combine(relative, info.Name),
                Size = info.Length,
                ModifiedUtc = info.LastWriteTimeUtc,
            });
        }
        return node;
    }

    private static string Combine(string relative, string name) => relative.Length == 0 ? name : relative + "/" + name;

    /// <summary>Copies the current file into .versions and prunes to the configured count.</summary>
    private void KeepVersion(string file)
    {
        if (_versionsToKeep == 0) return;
        try
        {
            var dir = Path.Combine(Path.GetDirectoryName(file)!, VersionsFolder);
            Directory.CreateDirectory(dir);
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            var baseName = Path.GetFileNameWithoutExtension(file);
            File.Copy(file, Path.Combine(dir, $"{baseName}.{stamp}{Extension}"), overwrite: true);

            var old = Directory.GetFiles(dir, baseName + ".*" + Extension)
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .Skip(_versionsToKeep);
            foreach (var f in old) File.Delete(f);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not keep a version of {File}: {Message}", file, ex.Message);
        }
    }

    private static readonly Dictionary<string, object> Locks = new(StringComparer.OrdinalIgnoreCase);
    private static object LockFor(string file)
    {
        lock (Locks)
        {
            if (!Locks.TryGetValue(file, out var gate))
            {
                gate = new object();
                Locks[file] = gate;
            }
            return gate;
        }
    }
}

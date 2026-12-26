using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.RegularExpressions;

namespace Reportman.Designer.Server;

/// <summary>
/// One report library: the tables Report Manager keeps its reports in, in some database, and how to
/// reach it. The column names are the designer's (REPORT_NAME, REPORT, REPORT_GROUP; GROUP_CODE,
/// GROUP_NAME, PARENT_GROUP), the ones its CREATE TABLE makes.
/// </summary>
public sealed class ReportLibrary
{
    /// <summary>A new, closed connection to the library's database: the store opens and disposes it.</summary>
    public required Func<DbConnection> CreateConnection { get; init; }

    public string ReportTable { get; init; } = "REPMAN_REPORTS";

    /// <summary>The folders; empty for a library without them (every report at the root).</summary>
    public string GroupsTable { get; init; } = "REPMAN_GROUPS";

    /// <summary>The longest report name the table takes: VARCHAR(50) in the designer's CREATE TABLE.</summary>
    public int MaxNameLength { get; init; } = 50;
}

/// <summary>The library behind each report alias, as the host keeps them (per request, if it likes: a tenant's database).</summary>
public interface IReportLibraries
{
    IEnumerable<string> Aliases();

    /// <summary>The library of an alias, or null when there is no such alias.</summary>
    ReportLibrary? LibraryOf(string alias);
}

/// <summary>
/// Reports in Report Manager's library tables, the ones the Delphi and C# designers open with «Open
/// from library» and the engine reads with <c>ReportLibraryConfig</c>: the designers, the engine
/// and this store work on the same rows, with plain ADO.NET and the SQL every one of them emits
/// (upper case, unquoted), so it is the same on PostgreSQL, SQLite and the rest.
///
/// <list type="bullet">
/// <item>A path is the folders (REPMAN_GROUPS, by name from the root) and the report name plus
/// <c>.rep</c>. Names are unique in the whole library, as in the designer: the folders are for
/// browsing, a report is found by its name.</item>
/// <item>A row with REPORT NULL is a report that exists but is not designed yet (a host
/// may seed them): it is listed, opening it says so, and creating it fills it.</item>
/// <item>The ETag is the hash of the content, as in the folder store. The check and the write go in
/// one transaction, serialized in this process per report; there are no previous versions.</item>
/// <item>A new folder takes MAX(GROUP_CODE)+1 and the root is group 0, as the designer does.</item>
/// </list>
/// </summary>
public sealed class TableReportStore : IReportStore
{
    private const string Extension = ".rep";
    private static readonly Regex Identifier = new(@"^[A-Za-z_][A-Za-z0-9_.]*$", RegexOptions.Compiled);

    private readonly IReportLibraries _libraries;

    public TableReportStore(IReportLibraries libraries)
    {
        _libraries = libraries;
    }

    public IReadOnlyList<string> ListAliases() => _libraries.Aliases().OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();

    public ReportFolderNode GetTree(string alias)
    {
        var library = LibraryOf(alias);
        using var connection = Open(library);
        var groups = ReadGroups(connection, null, library);
        var root = new ReportFolderNode { Name = "", Path = "" };
        var nodes = new Dictionary<int, ReportFolderNode>();
        ReportFolderNode NodeOf(int code, HashSet<int> visiting)
        {
            if (code == 0 || !groups.TryGetValue(code, out var group) || !visiting.Add(code)) return root;
            if (nodes.TryGetValue(code, out var known)) return known;
            var parent = NodeOf(group.Parent, visiting);
            var node = new ReportFolderNode { Name = group.Name, Path = Combine(parent.Path, group.Name) };
            parent.Folders.Add(node);
            nodes[code] = node;
            return node;
        }
        foreach (var code in groups.Keys.OrderBy(c => c)) NodeOf(code, new HashSet<int>());

        var size = SizeExpression(connection);
        using (var command = Command(connection, null,
            "SELECT REPORT_NAME, REPORT_GROUP" + (size == null ? "" : ", " + size) + " FROM " + library.ReportTable))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = reader.GetValue(0)?.ToString() ?? "";
                if (name.Length == 0) continue;
                var node = NodeOf(Int(reader.GetValue(1)), new HashSet<int>());
                node.Reports.Add(new ReportEntry
                {
                    Name = name,
                    Path = Combine(node.Path, name + Extension),
                    Size = size == null || reader.IsDBNull(2) ? 0 : Convert.ToInt64(reader.GetValue(2)),
                });
            }
        }
        Sort(root);
        return root;
    }

    public StoredReport Open(string alias, string path)
    {
        var library = LibraryOf(alias);
        var (_, name, relative) = Parse(library, path);
        using var connection = Open(library);
        var (exists, content) = ReadContent(connection, null, library, name);
        if (!exists) throw new ReportNotFoundException(relative);
        if (content is not { Length: > 0 }) throw NotDesigned(name, relative);
        return new StoredReport { Alias = alias, Path = relative, Content = content, ETag = StoredReport.ETagOf(content) };
    }

    public StoredReport Save(string alias, string path, byte[] content, string? expectedETag)
    {
        var library = LibraryOf(alias);
        var (folders, name, relative) = Parse(library, path);
        lock (LockFor(alias, name))
        {
            using var connection = Open(library);
            using var transaction = connection.BeginTransaction();
            var (exists, current) = ReadContent(connection, transaction, library, name);
            var designed = current is { Length: > 0 };
            if (expectedETag == null)
            {
                // Create: never over a designed report; over the empty row the library keeps for it, yes.
                if (designed) throw new ReportStoreConflictException(relative);
                if (exists) Update(connection, transaction, library, name, content);
                else Insert(connection, transaction, library, name, GroupOf(connection, transaction, library, folders), content);
            }
            else
            {
                if (!designed) throw new ReportNotFoundException(relative);
                if (!string.Equals(StoredReport.ETagOf(current!), expectedETag, StringComparison.Ordinal))
                    throw new ReportStoreConflictException(relative);
                Update(connection, transaction, library, name, content);
            }
            transaction.Commit();
        }
        return new StoredReport { Alias = alias, Path = relative, Content = content, ETag = StoredReport.ETagOf(content) };
    }

    public void Delete(string alias, string path)
    {
        var library = LibraryOf(alias);
        var (_, name, relative) = Parse(library, path);
        lock (LockFor(alias, name))
        {
            using var connection = Open(library);
            using var command = Command(connection, null, "DELETE FROM " + library.ReportTable + " WHERE REPORT_NAME = @name", ("@name", name, DbType.String));
            if (command.ExecuteNonQuery() == 0) throw new ReportNotFoundException(relative);
        }
    }

    public void Rename(string alias, string path, string newPath)
    {
        var library = LibraryOf(alias);
        var (folders, name, relative) = Parse(library, path);
        var (newFolders, newName, newRelative) = Parse(library, newPath);
        lock (LockFor(alias, name))
        {
            using var connection = Open(library);
            using var transaction = connection.BeginTransaction();
            if (!ReadContent(connection, transaction, library, name).Exists) throw new ReportNotFoundException(relative);
            if (!string.Equals(name, newName, StringComparison.Ordinal))
            {
                if (ReadContent(connection, transaction, library, newName).Exists) throw new ReportStoreConflictException(newRelative);
                Execute(connection, transaction, "UPDATE " + library.ReportTable + " SET REPORT_NAME = @newName WHERE REPORT_NAME = @name",
                    ("@newName", newName, DbType.String), ("@name", name, DbType.String));
            }
            if (!string.Equals(string.Join("/", folders), string.Join("/", newFolders), StringComparison.OrdinalIgnoreCase))
                Execute(connection, transaction, "UPDATE " + library.ReportTable + " SET REPORT_GROUP = @group WHERE REPORT_NAME = @name",
                    ("@group", GroupOf(connection, transaction, library, newFolders), DbType.Int32), ("@name", newName, DbType.String));
            transaction.Commit();
        }
    }

    // ---- paths ----

    private ReportLibrary LibraryOf(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) throw new UnknownAliasException(alias ?? "");
        var library = _libraries.LibraryOf(alias) ?? throw new UnknownAliasException(alias);
        if (!Identifier.IsMatch(library.ReportTable) || (library.GroupsTable.Length > 0 && !Identifier.IsMatch(library.GroupsTable)))
            throw new InvalidOperationException("The library of alias " + alias + " names a table that is not a plain identifier.");
        return library;
    }

    /// <summary>"Folder/Sub/name.rep" → the folders, the report name and the path as it is answered.</summary>
    private static (string[] Folders, string Name, string Relative) Parse(ReportLibrary library, string path)
    {
        var cleaned = (path ?? "").Replace('\\', '/').Trim().Trim('/');
        if (cleaned.Length == 0) throw new ArgumentException("A report path is required.");
        if (!cleaned.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) cleaned += Extension;
        var parts = cleaned.Split('/').Select(p => p.Trim()).ToArray();
        if (parts.Any(p => p.Length == 0 || p == "." || p == ".."))
            throw new ArgumentException("Invalid report path.");
        var name = parts[^1][..^Extension.Length];
        if (name.Length == 0) throw new ArgumentException("A report name is required.");
        if (name.Length > library.MaxNameLength)
            throw new ArgumentException("A report name in this library has at most " + library.MaxNameLength + " characters.");
        var folders = parts[..^1];
        if (folders.Length > 0 && library.GroupsTable.Length == 0)
            throw new ArgumentException("This library has no folders.");
        return (folders, name, string.Join("/", parts));
    }

    private static string Combine(string relative, string name) => relative.Length == 0 ? name : relative + "/" + name;

    private static ReportNotFoundException NotDesigned(string name, string relative) =>
        new(relative, "'" + name + "' is in the library but has no template yet: design it and save it first.");

    private static void Sort(ReportFolderNode node)
    {
        node.Folders.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        node.Reports.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        foreach (var folder in node.Folders) Sort(folder);
    }

    // ---- folders (REPMAN_GROUPS) ----

    private sealed record Group(int Code, string Name, int Parent);

    /// <summary>
    /// The folders, as the designer reads them: a parent that is NULL or not there is the root, and
    /// a parent of -1 hides the folder. A name is shown with "/" replaced, so it stays one segment.
    /// </summary>
    private static Dictionary<int, Group> ReadGroups(DbConnection connection, DbTransaction? transaction, ReportLibrary library)
    {
        var groups = new Dictionary<int, Group>();
        if (library.GroupsTable.Length == 0) return groups;
        using var command = Command(connection, transaction, "SELECT GROUP_CODE, GROUP_NAME, PARENT_GROUP FROM " + library.GroupsTable);
        using var reader = command.ExecuteReader();
        var rows = new List<Group>();
        while (reader.Read())
        {
            var code = Int(reader.GetValue(0));
            var name = (reader.GetValue(1)?.ToString() ?? "").Replace('/', '_').Trim();
            rows.Add(new Group(code, name.Length > 0 ? name : "group " + code, Int(reader.GetValue(2))));
        }
        foreach (var group in rows.Where(g => g.Code != 0 && g.Parent != -1))
            groups[group.Code] = group;
        foreach (var group in groups.Values.ToList())
            if (group.Parent != 0 && !groups.ContainsKey(group.Parent)) groups[group.Code] = group with { Parent = 0 };
        return groups;
    }

    /// <summary>The group of a folder path, creating the folders that are not there (0 for the root).</summary>
    private static int GroupOf(DbConnection connection, DbTransaction transaction, ReportLibrary library, string[] folders)
    {
        if (folders.Length == 0) return 0;
        var groups = ReadGroups(connection, transaction, library);
        var parent = 0;
        foreach (var folder in folders)
        {
            var existing = groups.Values.Where(g => g.Parent == parent && string.Equals(g.Name, folder, StringComparison.OrdinalIgnoreCase))
                .OrderBy(g => g.Code).FirstOrDefault();
            if (existing != null)
            {
                parent = existing.Code;
                continue;
            }
            using var max = Command(connection, transaction, "SELECT MAX(GROUP_CODE) FROM " + library.GroupsTable);
            var code = Int(max.ExecuteScalar()) + 1;
            Execute(connection, transaction, "INSERT INTO " + library.GroupsTable + " (GROUP_CODE, GROUP_NAME, PARENT_GROUP) VALUES (@code, @name, @parent)",
                ("@code", code, DbType.Int32), ("@name", folder, DbType.String), ("@parent", parent, DbType.Int32));
            groups[code] = new Group(code, folder, parent);
            parent = code;
        }
        return parent;
    }

    // ---- reports (REPMAN_REPORTS) ----

    private static (bool Exists, byte[]? Content) ReadContent(DbConnection connection, DbTransaction? transaction, ReportLibrary library, string name)
    {
        using var command = Command(connection, transaction, "SELECT REPORT FROM " + library.ReportTable + " WHERE REPORT_NAME = @name", ("@name", name, DbType.String));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return (false, null);
        return reader.GetValue(0) switch
        {
            byte[] bytes => (true, bytes),
            string text => (true, Encoding.UTF8.GetBytes(text)),   // a library that kept the XML as text
            _ => (true, null),
        };
    }

    private static void Update(DbConnection connection, DbTransaction transaction, ReportLibrary library, string name, byte[] content) =>
        Execute(connection, transaction, "UPDATE " + library.ReportTable + " SET REPORT = @report WHERE REPORT_NAME = @name",
            ("@report", content, DbType.Binary), ("@name", name, DbType.String));

    private static void Insert(DbConnection connection, DbTransaction transaction, ReportLibrary library, string name, int group, byte[] content) =>
        Execute(connection, transaction, "INSERT INTO " + library.ReportTable + " (REPORT_NAME, REPORT, REPORT_GROUP) VALUES (@name, @report, @group)",
            ("@name", name, DbType.String), ("@report", content, DbType.Binary), ("@group", group, DbType.Int32));

    /// <summary>The size of the REPORT column in bytes, in the dialect of the connection; null when unknown (size 0).</summary>
    private static string? SizeExpression(DbConnection connection)
    {
        var type = connection.GetType().FullName ?? "";
        if (type.Contains("Npgsql") || type.Contains("Sqlite") || type.Contains("MySql")) return "LENGTH(REPORT)";
        if (type.Contains("SqlClient")) return "DATALENGTH(REPORT)";
        if (type.Contains("Firebird")) return "OCTET_LENGTH(REPORT)";
        return null;
    }

    // ---- ADO.NET ----

    private static DbConnection Open(ReportLibrary library)
    {
        var connection = library.CreateConnection();
        try
        {
            if (connection.State != ConnectionState.Open) connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static DbCommand Command(DbConnection connection, DbTransaction? transaction, string sql, params (string Name, object Value, DbType Type)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value, type) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.DbType = type;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    private static void Execute(DbConnection connection, DbTransaction transaction, string sql, params (string Name, object Value, DbType Type)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        command.ExecuteNonQuery();
    }

    private static int Int(object? value) => value == null || value is DBNull ? 0 : Convert.ToInt32(value);

    private static readonly Dictionary<string, object> Locks = new(StringComparer.Ordinal);

    private static object LockFor(string alias, string name)
    {
        var key = alias.ToUpperInvariant() + "|" + name;
        lock (Locks)
        {
            if (!Locks.TryGetValue(key, out var gate)) Locks[key] = gate = new object();
            return gate;
        }
    }
}

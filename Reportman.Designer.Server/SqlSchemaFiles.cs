using System.Data.Common;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>
/// The schema of a direct connection kept in a local file, <c>dbxschemas/&lt;ALIAS&gt;.json</c> next to
/// dbxconnections.ini: every table of the
/// catalog — what «All» means — plus the subschemas somebody defined (a name, some tables and, from version 2,
/// some of their columns), which is what the copilot sends instead of the whole database. The Delphi and C#
/// designers write the same file on their machine; Reportman.Server keeps one on the server for all its users.
/// <list type="bullet">
/// <item>The file is the engine's (<see cref="LocalSchemaStore"/>), the same code the C# designer uses: reading,
/// writing, generating from the catalog (with the database's comments as the starting descriptions) and
/// refreshing are one implementation for both, and what a newer version wrote is kept.</item>
/// <item>A refresh reads the catalog again and keeps what people wrote: the descriptions and allowed values of
/// the tables and columns that are still there, and the subschemas (without the tables and columns that are
/// gone).</item>
/// </list>
/// </summary>
public static class SqlSchemaFiles
{
    /// <summary>The folder of the files, next to the engine's dbxconnections.ini; null when there is none.</summary>
    public static string? FolderFor(IDesignerConnections connections)
    {
        var ini = connections.EngineConfigFile;
        if (string.IsNullOrWhiteSpace(ini)) return null;
        return LocalSchemaStore.FolderFor(ini);
    }

    public static string PathFor(string folder, string alias) => LocalSchemaStore.PathFor(folder, alias);

    public static LocalSchemaFile? Load(string folder, string alias) => LocalSchemaStore.Load(PathFor(folder, alias));

    public static void Save(string folder, LocalSchemaFile file) => LocalSchemaStore.Save(file, PathFor(folder, file.Alias));

    /// <summary>The catalog of a connection read into a new file (opened and closed here).</summary>
    public static LocalSchemaFile Generate(DbConnection connection, string alias) => LocalSchemaStore.Generate(connection, alias);

    /// <summary>
    /// The catalog of a connection read into a new file to refresh <paramref name="previous"/>: a large catalog (more than
    /// <paramref name="largeCatalogThreshold"/> tables) reads the columns of the tables of its subschemas and of the ones
    /// it had read, and only the names of the others (<see cref="LocalSchemaStore.TablesToRead"/>).
    /// </summary>
    public static LocalSchemaFile Generate(DbConnection connection, string alias, LocalSchemaFile? previous, int largeCatalogThreshold) =>
        LocalSchemaStore.Generate(connection, alias, previous, largeCatalogThreshold);

    /// <summary>
    /// <see cref="Generate(DbConnection, string, LocalSchemaFile?, int)"/> reporting its progress (the phase, the rows of all
    /// its queries) to <paramref name="progress"/> and stopping when <paramref name="ct"/> is cancelled
    /// (<see cref="OperationCanceledException"/>).
    /// </summary>
    public static Task<LocalSchemaFile> GenerateAsync(DbConnection connection, string alias, LocalSchemaFile? previous, int largeCatalogThreshold,
        IProgress<DatabaseReadProgress>? progress, CancellationToken ct) =>
        LocalSchemaStore.GenerateAsync(connection, alias, previous, largeCatalogThreshold, progress, ct);

    /// <summary>The file just generated, with what the previous one had that the catalog cannot know.</summary>
    public static LocalSchemaFile Merge(LocalSchemaFile? previous, LocalSchemaFile fresh) => LocalSchemaStore.Merge(previous, fresh);

    /// <summary>
    /// The subschemas as somebody edited them: named, without repeated names, only tables and columns of the file,
    /// as the catalog spells them. An editor that does not know the columns of a subschema (it sends none) keeps
    /// the ones it had, and so with the relations it leaves out and what it does not know.
    /// </summary>
    public static List<LocalSubschema> Clean(LocalSchemaFile file, IEnumerable<SqlSchemaService.NamedSubschema> schemas)
    {
        var tables = file.Tables
            .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LocalSubschema>();
        foreach (var s in schemas)
        {
            var name = (s.Name ?? "").Trim();
            if (name.Length == 0 || !seen.Add(name)) continue;
            var before = file.Schemas.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            var subschema = new LocalSubschema
            {
                Name = name,
                Description = (s.Description ?? "").Trim(),
                Tables = (s.Tables ?? new()).Where(tables.ContainsKey).Select(t => tables[t].Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                ExcludedRelations = Relations(s.ExcludedRelations ?? before?.ExcludedRelations),
                Extra = before?.Extra,
            };
            var columns = s.Columns ?? before?.Columns;
            if (columns != null)
            {
                foreach (var (table, names) in columns)
                {
                    if (!tables.TryGetValue(table, out var t) || !subschema.Tables.Contains(t.Name)) continue;
                    var chosen = (names ?? new()).Select(n => t.Columns.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase))?.Name)
                        .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (chosen.Count == 0) continue;
                    subschema.Columns ??= new Dictionary<string, List<string>>();
                    subschema.Columns[t.Name] = chosen;
                }
            }
            result.Add(subschema);
        }
        return result;
    }

    /// <summary>A list of relations left out as it was sent, its names trimmed; null when it has none.</summary>
    private static List<LocalRelationRef>? Relations(List<LocalRelationRef>? list)
    {
        var result = (list ?? new()).Where(r => r != null && !string.IsNullOrWhiteSpace(r.SourceTable) && !string.IsNullOrWhiteSpace(r.TargetTable))
            .Select(r => new LocalRelationRef
            {
                SourceTable = r.SourceTable.Trim(),
                SourceColumns = (r.SourceColumns ?? new()).Select(c => (c ?? "").Trim()).ToList(),
                TargetTable = r.TargetTable.Trim(),
                TargetColumns = (r.TargetColumns ?? new()).Select(c => (c ?? "").Trim()).ToList(),
                Extra = r.Extra,
            }).ToList();
        return result.Count > 0 ? result : null;
    }

    private static readonly System.Text.Json.JsonSerializerOptions WebJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>A whole file as the local schema screen sends it (camelCase, what it does not know kept in Extra).</summary>
    public static LocalSchemaFile FromJson(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<LocalSchemaFile>(json, WebJson) ?? new LocalSchemaFile();

    /// <summary>
    /// What the local schema screen may change of the file on disk: the descriptions and allowed values of the
    /// tables and columns the catalog has, the relations (those of the catalog and the ones people add, whose two ends
    /// exist), the relations left out (of every subschema, and of each one) and the subschemas (<see cref="Clean"/>).
    /// The catalog itself (names, types, keys) and the connection (alias, dialect, date) stay as the disk says: only
    /// «Read the database again» changes them. Of a table whose columns the screen did not have (a large catalog:
    /// <c>columnsRead</c> false in what it sends) only the description is taken: its columns and relations stay as the
    /// disk has them.
    /// </summary>
    public static LocalSchemaFile ApplyEdits(LocalSchemaFile onDisk, LocalSchemaFile edited)
    {
        var editedTables = (edited.Tables ?? new()).Where(t => !string.IsNullOrWhiteSpace(t.Name))
            .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var diskTables = onDisk.Tables.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var table in onDisk.Tables)
        {
            if (!editedTables.TryGetValue(table.Name, out var e)) continue;
            table.Context = (e.Context ?? "").Trim();
            table.Extra = e.Extra ?? table.Extra;
            if (!LocalSchemaStore.IsRead(e)) continue;
            foreach (var column in table.Columns)
            {
                var ec = e.Columns?.FirstOrDefault(c => string.Equals(c.Name, column.Name, StringComparison.OrdinalIgnoreCase));
                if (ec == null) continue;
                column.Context = (ec.Context ?? "").Trim();
                var values = (ec.AllowedValues ?? new()).Where(v => !string.IsNullOrWhiteSpace(v.Value))
                    .GroupBy(v => v.Value.Trim()).Select(g => new LocalAllowedValue { Value = g.Key, Label = (g.First().Label ?? "").Trim(), Extra = g.First().Extra })
                    .ToList();
                column.AllowedValues = values.Count > 0 ? values : null;
                column.Extra = ec.Extra ?? column.Extra;
            }
            table.ForeignKeys = (e.ForeignKeys ?? new()).Where(fk => Exists(table, fk.SourceColumns) && diskTables.TryGetValue(fk.TargetTable ?? "", out var target) && Exists(target, fk.TargetColumns)
                    && (fk.SourceColumns?.Count ?? 0) == (fk.TargetColumns?.Count ?? 0) && (fk.SourceColumns?.Count ?? 0) > 0)
                .Select(fk => new LocalSchemaForeignKey
                {
                    ConstraintName = (fk.ConstraintName ?? "").Trim(),
                    TargetTable = diskTables[fk.TargetTable!].Name,
                    SourceColumns = fk.SourceColumns!.Select(c => Spelling(table, c)).ToList(),
                    TargetColumns = fk.TargetColumns!.Select(c => Spelling(diskTables[fk.TargetTable!], c)).ToList(),
                    RelationshipContext = (fk.RelationshipContext ?? "").Trim(),
                    Extra = fk.Extra,
                })
                // One relation once: added by hand over the columns of one the database declares, it is that one
                // (with what was written of it when the database's says nothing).
                .GroupBy(fk => (fk.TargetTable.ToUpperInvariant(), string.Join(",", fk.SourceColumns).ToUpperInvariant(), string.Join(",", fk.TargetColumns).ToUpperInvariant()))
                .Select(g =>
                {
                    var kept = g.OrderByDescending(fk => fk.ConstraintName.Length > 0).First();
                    if (kept.RelationshipContext.Length == 0)
                        kept.RelationshipContext = g.Select(fk => fk.RelationshipContext).FirstOrDefault(c => c.Length > 0) ?? "";
                    return kept;
                }).ToList();
        }
        onDisk.Schemas = Clean(onDisk, (edited.Schemas ?? new()).Select(s => new SqlSchemaService.NamedSubschema
        {
            Name = s.Name,
            Description = s.Description,
            Tables = s.Tables ?? new(),
            // The screen always sends the lists it has: none for a table means its primary key, none of
            // relations left out means that none is.
            Columns = s.Columns ?? new Dictionary<string, List<string>>(),
            ExcludedRelations = s.ExcludedRelations ?? new List<LocalRelationRef>(),
        }));
        onDisk.ExcludedRelations = Relations(edited.ExcludedRelations);
        onDisk.Extra = edited.Extra ?? onDisk.Extra;
        return onDisk;

        static bool Exists(LocalSchemaTable table, List<string>? columns) =>
            columns != null && columns.All(c => table.Columns.Any(x => string.Equals(x.Name, c, StringComparison.OrdinalIgnoreCase)));
        static string Spelling(LocalSchemaTable table, string column) =>
            table.Columns.First(x => string.Equals(x.Name, column, StringComparison.OrdinalIgnoreCase)).Name;
    }

    public static SqlSchemaService.SqlSchema ToSchema(LocalSchemaFile file, string alias) => new()
    {
        Alias = alias,
        Kind = "direct",
        Dialect = file.Dialect,
        SchemaTables = file.Tables.Select(t => new SqlSchemaService.SchemaTable
        {
            Name = t.Name,
            Context = t.Context,
            Columns = t.Columns.Select(c => new SqlSchemaService.SchemaColumn
            {
                Name = c.Name,
                DataType = LocalSchemaStore.CloudColumnType(c.DataType, c.DetectedType),
                Context = c.Context,
                IsPrimaryKey = c.IsPrimaryKey,
                DetectedType = c.DetectedType,
                AllowedValues = c.AllowedValues?.Select(v => new SqlSchemaService.AllowedValue { Value = v.Value, Label = v.Label }).ToList(),
            }).ToList(),
            ForeignKeys = t.ForeignKeys.Select(fk => new SqlSchemaService.SchemaForeignKey
            {
                ConstraintName = fk.ConstraintName,
                TargetTable = fk.TargetTable,
                SourceColumns = fk.SourceColumns,
                TargetColumns = fk.TargetColumns,
                RelationshipContext = fk.RelationshipContext,
            }).ToList(),
        }).ToList(),
        Schemas = file.Schemas.Select(s => new SqlSchemaService.NamedSubschema
        {
            Name = s.Name,
            Description = s.Description,
            Tables = s.Tables,
            Columns = s.Columns,
            ExcludedRelations = s.ExcludedRelations,
        }).ToList(),
        ExcludedRelations = file.ExcludedRelations,
    };
}

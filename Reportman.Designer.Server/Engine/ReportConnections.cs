using System.Data;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>Small helpers around the engine's datasets and connections.</summary>
public static class ReportConnections
{
    /// <summary>
    /// Closes every dataset and connection of the report. A direct connection keeps a transaction
    /// open from Connect() on, which locks file databases such as SQLite until it is closed.
    /// </summary>
    public static void DisconnectAll(Report report)
    {
        foreach (DataInfo dinfo in report.DataInfo)
        {
            try { dinfo.DisConnect(); } catch { /* best effort */ }
        }
        foreach (DatabaseInfo db in report.DatabaseInfo)
        {
            try { db.DisConnect(); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// Columns of an open dataset. The engine fills them itself from the reader schema (direct
    /// connections) or from the in-memory view (Agent datasets), so both paths look the same here.
    /// </summary>
    public static IReadOnlyList<(string Name, string Type)> Columns(DataInfo dinfo)
    {
        var data = dinfo.Data;
        if (data == null) return Array.Empty<(string, string)>();
        return data.Columns.Cast<DataColumn>().Select(c => (c.ColumnName, c.DataType.ToString())).ToList();
    }

    /// <summary>
    /// Up to <paramref name="maxRows"/> rows of an open dataset, walked with the engine's own cursor
    /// (Eof / CurrentRow / Next) so the record it already fetched on Connect() is not skipped.
    /// </summary>
    public static List<List<object?>> Rows(DataInfo dinfo, int maxRows)
    {
        var result = new List<List<object?>>();
        var data = dinfo.Data;
        if (data == null) return result;
        var columns = data.Columns.Cast<DataColumn>().ToList();
        while (!data.Eof && result.Count < maxRows)
        {
            var row = data.CurrentRow;
            if (row == null) break;
            // Agent datasets hand out rows of the table the Agent sent, not of the dataset's own
            // column collection, so the columns are matched by name (or position), never by object.
            var values = new List<object?>(columns.Count);
            for (var i = 0; i < columns.Count; i++)
            {
                var name = columns[i].ColumnName;
                object? value = row.Table.Columns.Contains(name) ? row[name]
                    : i < row.Table.Columns.Count ? row[i] : null;
                values.Add(value is DBNull ? null : value);
            }
            result.Add(values);
            if (!data.Next()) break;
        }
        return result;
    }
}

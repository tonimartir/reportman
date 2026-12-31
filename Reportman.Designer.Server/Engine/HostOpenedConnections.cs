using System.Data;
using System.Data.Common;
using Reportman.Drawing;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>
/// Runs a report's queries on a connection the host opened, reading each one whole into a table.
/// A report opens several datasets on one connection — a lookup for a parameter, then the data —
/// and most providers (Npgsql among them) take one open reader at a time: with readers the second
/// query fails with «a command is already in progress». The engine's own connections avoid it by
/// connection; a connection given by the host is one, so its results are buffered.
/// The stop of the report (RunCancellation) is looked at in every row: the engine cancels the command, but
/// a provider may ignore it, or miss it between two rows, and the query would be read to its end.
/// </summary>
internal sealed class HostConnectionExecutor(Report report, DbConnection connection) : IDbCommandExecuter
{
    public IDbCommand CreateCommand() => connection.CreateCommand();

    public DataTable Open(IDbCommand command)
    {
        var stop = report.RunCancellation;
        var table = new DataTable();
        using var reader = command.ExecuteReader();
        DataRowChangeEventHandler lookAtStop = (_, _) => stop.ThrowIfCancellationRequested();
        table.RowChanging += lookAtStop;
        try { table.Load(reader); }
        finally { table.RowChanging -= lookAtStop; }
        return table;
    }
}

/// <summary>
/// The connections the host opened for this request (<see cref="DesignerConnection.Open"/>). The
/// engine never closes a connection it was given, so they are closed here when the request ends.
/// </summary>
public sealed class HostOpenedConnections : IAsyncDisposable
{
    private readonly List<DbConnection> _opened = new();

    /// <summary>Opens a connection through the host and keeps it to close at the end of the request.</summary>
    public DbConnection Open(DesignerConnection connection)
    {
        var opened = connection.Open?.Invoke()
            ?? throw new InvalidOperationException("The connection " + connection.Alias + " gave no connection.");
        if (opened.State != System.Data.ConnectionState.Open) opened.Open();
        lock (_opened) _opened.Add(opened);
        return opened;
    }

    public async ValueTask DisposeAsync()
    {
        DbConnection[] opened;
        lock (_opened)
        {
            opened = _opened.ToArray();
            _opened.Clear();
        }
        foreach (var connection in opened)
        {
            try { await connection.DisposeAsync(); }
            catch { /* closing what is left is all that is left to do */ }
        }
    }
}

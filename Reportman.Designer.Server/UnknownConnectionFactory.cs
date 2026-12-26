using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

/// <summary>
/// The provider given to a connection its host does not define: it opens nothing and says why when
/// a dataset tries to. It fails there, dataset by dataset, like any connection error, so a report
/// that names an alias no dataset uses still runs, and the copilot's context still gets the columns
/// of the datasets that do open.
/// </summary>
internal sealed class UnknownConnectionFactory : DbProviderFactory
{
    /// <summary>The provider name given to the engine (<see cref="DatabaseInfo.CustomProviderFactories"/>).</summary>
    public const string Name = "Reportman.Designer.UnknownConnection";

    private static readonly UnknownConnectionFactory Instance = new();

    /// <summary>The connection string that carries the alias to the error message.</summary>
    public static string ConnectionStringFor(string alias) => "Alias=" + alias;

    public static void Register()
    {
        lock (DatabaseInfo.CustomProviderFactories)
        {
            if (DatabaseInfo.CustomProviderFactories.IndexOfKey(Name) < 0)
                DatabaseInfo.CustomProviderFactories.Add(Name, Instance);
        }
    }

    public override DbConnection CreateConnection() => new UnknownConnection();

    private sealed class UnknownConnection : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = "";
        public override string Database => "";
        public override string DataSource => "";
        public override string ServerVersion => "";
        public override ConnectionState State => ConnectionState.Closed;

        public override void Open()
        {
            var alias = ConnectionString.StartsWith("Alias=", StringComparison.Ordinal) ? ConnectionString["Alias=".Length..] : ConnectionString;
            throw new UnknownConnectionException(alias);
        }

        public override void Close() { }
        public override void ChangeDatabase(string databaseName) { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new InvalidOperationException("Not open.");
        protected override DbCommand CreateDbCommand() => throw new InvalidOperationException("Not open.");
    }
}

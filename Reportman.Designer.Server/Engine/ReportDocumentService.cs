using System.Text;
using Reportman.Reporting;
using Reportman.Reporting.Design.Json;

namespace Reportman.Designer.Server;

/// <summary>
/// Moves a report between its three shapes: the .rep XML at rest, the engine's <see cref="Report"/>
/// object, and the camelCase JSON the browser edits. The JSON is the one contract shared with the
/// AI API (<see cref="ReportBatchJsonAdapter.ReportJsonSettings"/>), so a document the designer
/// holds is the same document the copilot receives.
/// </summary>
public sealed class ReportDocumentService
{
    /// <summary>
    /// Given to the engine when the host has no dbxconnections.ini: a file that does not exist, so
    /// the engine reads none instead of looking for one in %PUBLIC%, ProgramData or its own folder.
    /// </summary>
    private static readonly string NoConfigFile = Path.Combine(AppContext.BaseDirectory, "reportman-designer-host-has-no-dbxconnections.ini");

    private static readonly string CloudUrl = new DatabaseInfo().HttpAgentBaseUrl;

    private readonly ReportBatchJsonAdapter _adapter = new();
    private readonly IDesignerConnections _connections;
    private readonly HostOpenedConnections? _hostOpened;
    private readonly IDesignerHostParameters? _hostParameters;

    static ReportDocumentService() => UnknownConnectionFactory.Register();

    public ReportDocumentService(IDesignerConnections connections, HostOpenedConnections? hostOpened = null, IDesignerHostParameters? hostParameters = null)
    {
        _connections = connections;
        _hostOpened = hostOpened;
        _hostParameters = hostParameters;
    }

    /// <summary>
    /// Loads a .rep (XML, plain or zlib) into the engine as it is: a report of the Delphi engine is
    /// converted to .Net only to run (<see cref="BindConnections"/>), so the designer edits and saves
    /// it as it was (converted, its SQL parameters and drivers changed and it stopped working in Delphi).
    /// </summary>
    public Report FromXml(byte[] xml)
    {
        var report = new Report();
        using var stream = new MemoryStream(xml, writable: false);
        report.LoadFromStream(stream, false);
        report.UpdateReferences();
        return report;
    }

    /// <summary>Writes the engine object as .rep XML (stream version 2: names, undo history).</summary>
    public byte[] ToXml(Report report)
    {
        var xml = _adapter.SerializeReport(report, ReportDocumentFormat.Xml);
        return Encoding.UTF8.GetBytes(xml);
    }

    /// <summary>The camelCase JSON document the browser works with.</summary>
    public string ToJson(Report report) => _adapter.SerializeReport(report, ReportDocumentFormat.Json);

    /// <summary>Rebuilds the engine object from the browser's JSON, repairing parents and references.</summary>
    public Report FromJson(string json)
    {
        var report = _adapter.DeserializeReport(json, ReportDocumentFormat.Json);
        report.UpdateReferences();
        return report;
    }

    /// <summary>
    /// Resolves every connection of the report by its alias, as the host defines it (Reportman.Server:
    /// the dbxconnections.ini every Report Manager machine reads): an Agent alias gets its Hub
    /// database and its key (this server always runs unattended, the case in which Delphi requires
    /// the key too), sent as the host's installation; a direct alias gets its ADO.NET provider and
    /// connection string. An alias the host does not define never opens the connection the report
    /// carries (unless the host allows it): its datasets fail, one by one, saying so. An in-memory
    /// connection (driver Mybase) opens no database, whatever its alias: its datasets are unions of
    /// other datasets of the report, so it is left as it is.
    /// </summary>
    public void BindConnections(Report report)
    {
        report.ConvertToDotNet();
        var configFile = _connections.EngineConfigFile ?? NoConfigFile;
        foreach (DatabaseInfo db in report.DatabaseInfo)
        {
            db.ConfigFile = configFile;
            if (db.Driver == DriverType.Mybase) continue;
            var connection = _connections.Find(db.Alias ?? "");
            switch (connection?.Kind)
            {
                case DesignerConnectionKind.Direct:
                    db.Driver = DriverType.DotNet2;
                    db.LoadParams = false;
                    db.ProviderFactory = connection.ProviderFactory ?? "";
                    db.ConnectionString = connection.ConnectionString ?? "";
                    // The host opens it (prepared its way): the engine runs its queries on it and
                    // connects nothing itself, so nothing the report carries can change where it goes.
                    if (connection.Open != null)
                        db.SqlExecuter = new HostConnectionExecutor(report, (_hostOpened ?? throw new InvalidOperationException(
                            "A connection the host opens needs the designer's services (AddReportmanDesigner).")).Open(connection));
                    break;
                case DesignerConnectionKind.Agent:
                    db.Driver = DriverType.HttpAgent;
                    // The key below goes to the cloud (or where the host's configuration file says), never to an
                    // address the report carries.
                    db.HttpAgentBaseUrl = CloudUrl;
                    db.HttpAgentToken = null;
                    db.LoadParams = true;
                    if (connection.HubDatabaseId is > 0) db.HttpAgentHubDatabaseId = connection.HubDatabaseId.Value;
                    if (!string.IsNullOrEmpty(connection.ApiKey)) db.HttpAgentApiKey = connection.ApiKey;
                    if (!string.IsNullOrEmpty(connection.InstallId)) db.HttpAgentInstallId = connection.InstallId;
                    break;
                default:
                    if (_connections.AllowReportConnections) break;   // the report's own connection
                    db.Driver = DriverType.DotNet2;
                    db.LoadParams = false;
                    db.ProviderFactory = UnknownConnectionFactory.Name;
                    db.ConnectionString = UnknownConnectionFactory.ConnectionStringFor(db.Alias ?? "");
                    break;
            }
        }
        ApplyHostParameters(report);
    }

    /// <summary>
    /// The values the host fixes (<see cref="IDesignerHostParameters"/>). Here because every run goes
    /// through the connections first: the preview, the data of the SQL editor and the copilot's check.
    /// </summary>
    private void ApplyHostParameters(Report report)
    {
        if (_hostParameters == null) return;
        foreach (var (alias, value) in _hostParameters.Values)
        {
            var param = report.Params.Cast<Param>().FirstOrDefault(p => string.Equals(p.Alias, alias, StringComparison.OrdinalIgnoreCase));
            if (param == null) continue;
            // Both: Value is what a run starts from, LastValue what a dataset binds outside one.
            param.Value = Variant.VariantFromObject(value!);
            param.LastValue = param.Value;
        }
    }
}

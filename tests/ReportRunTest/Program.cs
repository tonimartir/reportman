using System.Data;
using System.Data.Common;
using System.Diagnostics;
using FirebirdSql.Data.FirebirdClient;
using Microsoft.Data.Sqlite;
using Reportman.Designer.Server;
using Reportman.Drawing;
using Reportman.Drawing.CrossPlatform;
using Reportman.Reporting;

// The progress of a report run (BaseReport.RunProgress) and its cancellation (RunCancellation), also while the
// database has not answered yet. SQLite in memory, no server needed:
//   dotnet run -c Release
// With the connection string of a Firebird database (2.5 or later) that has nothing in use, the tests of the
// cancellation run there too, and look at MON$STATEMENTS:
//   dotnet run -c Release -- "DataSource=...;Database=..."
// Exit code 0 when every check passes.

const int Rows = 1000;
const int RowsPerGroup = 7;
// The time a cancelled run may take to end
const int StopMilliseconds = 2000;
int failures = 0;

void Check(bool condition, string name, string detail = "")
{
    Console.WriteLine((condition ? "[PASS] " : "[FAIL] ") + name + (detail.Length > 0 ? " -> " + detail : ""));
    if (!condition) failures++;
}

SqliteConnection Memory()
{
    var connection = new SqliteConnection("Data Source=:memory:");
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "CREATE TABLE ARTIC (ID INTEGER, GRUPO INTEGER, NOMBRE TEXT); CREATE TABLE LINEAS (ARTIC INTEGER, LINEA INTEGER);"
        + "WITH RECURSIVE C(X) AS (SELECT 1 UNION ALL SELECT X + 1 FROM C WHERE X < " + Rows + ") INSERT INTO ARTIC SELECT X, X / " + RowsPerGroup + ", 'ARTICLE ' || X FROM C;"
        + "INSERT INTO LINEAS SELECT ID, 1 FROM ARTIC; INSERT INTO LINEAS SELECT ID, 2 FROM ARTIC;";
    command.ExecuteNonQuery();
    return connection;
}

DataInfo AddData(Report report, string alias, string sql, string master = "")
{
    var data = new DataInfo { Report = report, Alias = alias, DatabaseAlias = "MAIN", SQL = sql, DataSource = master };
    report.GenerateNewName(data);
    report.DataInfo.Add(data);
    return data;
}

void AddText(Report report, Section section, string expression)
{
    var item = new ExpressionItem { Report = report, Section = section, Width = 6000, Height = 275, FontSize = 10 };
    report.GenerateNewName(item);
    item.Expression = expression;
    section.Components.Add(item);
}

Report Build(DbConnection connection, string sql, bool twoPass = false, int height = 300)
{
    var report = new Report();
    report.CreateNew();
    report.TwoPass = twoPass;
    var database = new DatabaseInfo { Report = report, Alias = "MAIN", Driver = DriverType.DotNet2, Connection = connection };
    report.GenerateNewName(database);
    report.DatabaseInfo.Add(database);
    AddData(report, "ARTIC", sql);
    var detail = report.SubReports[0].Sections[report.SubReports[0].FirstDetail];
    report.SubReports[0].Alias = "ARTIC";
    detail.Height = height;
    AddText(report, detail, "ARTIC.ID");
    return report;
}

byte[] Print(Report report)
{
    var pdf = new PrintOutPDFFreeType { FileName = "", Compressed = false };
    pdf.Print(report.MetaFile);
    return ((MemoryStream)pdf.PDFStream).ToArray();
}

// The numbers of the records the report goes through in a dataset
List<int> Watch(Report report, string alias)
{
    var numbers = new List<int>();
    report.DataInfo[alias].Data.OnDataChange += data => numbers.Add(data.RecordNumber);
    return numbers;
}

bool OneByOne(List<int> numbers, int last)
{
    int previous = 1;
    foreach (int number in numbers)
    {
        if (number < previous || number > previous + 1) return false;
        previous = number;
    }
    return previous == last;
}

// ---- The numbers ----
{
    var report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID");
    report.SubReports[0].AddGroup("G");
    report.SubReports[0].Sections[report.SubReports[0].FirstDetail - 1].ChangeExpression = "ARTIC.GRUPO";
    var numbers = Watch(report, "ARTIC");
    var notices = new Notices();
    report.RunProgress = notices;
    Print(report);
    Check(OneByOne(numbers, Rows), "Groups: the record goes up one by one, never back, up to the last one", numbers.Count + " changes, last " + numbers.LastOrDefault());
    Check(numbers.Count > Rows, "Groups: the engine did go back at each change of group");
    Check(notices.All.All(n => n.RecordCount == null), "A query does not say a total of records");
    Check(notices.All.First().Stage == ReportRunStage.Opening && notices.All.First().Dataset == "ARTIC", "The first notice opens ARTIC");
    Check(notices.All.Last().Stage == ReportRunStage.Finishing, "The last notice ends the document");
    var last = notices.All.Last(n => n.Stage == ReportRunStage.Processing);
    Check(last.Dataset == "ARTIC" && last.Record == Rows, "The last notice of the calculation is at the last record", last.Dataset + " " + last.Record);
    Check(notices.All.All(n => n.Record != 0 && n.Page != 0 && n.PageCount != 0), "What is not known is not said as 0");
    Check(notices.All.All(n => n.Stage != ReportRunStage.Rendering && n.PageCount == null), "Pages drawn while they are calculated have no total");
}
{
    var report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID");
    var view = new DataTable();
    view.Columns.Add("ID", typeof(int));
    for (int i = 1; i <= 50; i++) view.Rows.Add(i);
    report.DataInfo["ARTIC"].DataViewOverride = new DataView(view);
    var numbers = Watch(report, "ARTIC");
    var notices = new Notices();
    report.RunProgress = notices;
    Print(report);
    var last = notices.All.Last(n => n.Stage == ReportRunStage.Processing);
    Check(OneByOne(numbers, 50) && last.Record == 50 && last.RecordCount == 50, "Rows in memory: record 50 of 50", last.Record + " of " + last.RecordCount);
}
{
    // Every page calculated before they are drawn, also when it is a second output of the same pages
    var report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID", twoPass: true);
    var notices = new Notices();
    report.RunProgress = notices;
    Print(report);
    int pages = report.MetaFile.Pages.CurrentCount;
    var drawn = notices.All.Where(n => n.Stage == ReportRunStage.Rendering).ToList();
    Check(drawn.Count > 0 && drawn.All(n => n.PageCount == pages) && drawn[0].Page == 1, "All the pages calculated: page 1 of " + pages);
    notices.All.Clear();
    PrintOutCSV.ExportToCSV(report.MetaFile, true, 1, 1, ";", '"');
    Check(notices.All.Any(n => n.Stage == ReportRunStage.Rendering && n.PageCount == pages), "An export of the pages says the total too");
}
{
    // A detail, and a second main subreport
    var report = Build(Memory(), "SELECT * FROM ARTIC WHERE ID <= 40 ORDER BY ID");
    AddData(report, "LINEAS", "SELECT * FROM LINEAS WHERE ARTIC = @ID ORDER BY LINEA", "ARTIC");
    AddData(report, "SEGUNDO", "SELECT * FROM ARTIC WHERE ID <= 25 ORDER BY ID");
    var parameter = new Param { Report = report, Alias = "ID", ParamType = ParamType.Integer, Value = 0 };
    parameter.Datasets.Add("LINEAS");
    report.Params.Add(parameter);
    var detail = report.AddSubReport();
    detail.Alias = "LINEAS";
    AddText(report, detail.Sections[detail.FirstDetail], "LINEAS.LINEA");
    detail.ParentSubReport = report.SubReports[0];
    detail.ParentSection = report.SubReports[0].Sections[report.SubReports[0].FirstDetail];
    report.SubReports[0].Sections[report.SubReports[0].FirstDetail].ChildSubReport = detail;
    var second = report.AddSubReport();
    second.Alias = "SEGUNDO";
    second.Sections[second.FirstDetail].Height = 300;
    AddText(report, second.Sections[second.FirstDetail], "SEGUNDO.ID");
    // A notice for each record: the half second is not waited for
    report.MetaFile.RunProgressInterval = 0;
    var notices = new Notices();
    report.RunProgress = notices;
    Print(report);
    var processing = notices.All.Where(n => n.Stage == ReportRunStage.Processing).ToList();
    Check(processing.All(n => n.Dataset == "ARTIC" || n.Dataset == "SEGUNDO"), "Master and detail: only the main datasets are named", string.Join(",", processing.Select(n => n.Dataset).Distinct()));
    foreach (string alias in new[] { "ARTIC", "SEGUNDO" })
    {
        var records = processing.Where(n => n.Dataset == alias && n.Record != null).Select(n => n.Record.Value).ToList();
        Check(records.Count > 1 && records.Zip(records.Skip(1)).All(p => p.Second >= p.First), alias + ": its records never go back", string.Join(",", records));
    }
    int change = processing.FindIndex(n => n.Dataset == "SEGUNDO");
    Check(change > 0 && processing.Skip(change).All(n => n.Dataset == "SEGUNDO") && processing[change].Record < 25, "The second main subreport starts again with its name");
}
{
    var report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID");
    report.RunProgress = new Notices { Fail = true };
    Check(Print(report).Length > 0, "A listener that fails does not stop the report");
    report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID");
    Type reader = null;
    report.DataInfo["ARTIC"].Data.OnDataChange += data => reader ??= report.DataInfo["ARTIC"].DataReader.GetType();
    Print(report);
    Check(reader == typeof(SqliteDataReader), "Nobody can cancel: the reader is the one of the provider", reader?.Name);
}

// ---- The cancellation ----
void Stop(string name, Func<DbConnection> open, string sql, Func<Report, CancellationTokenSource, Action> prepare, bool twoPass = false, Func<int> running = null,
    bool host = false)
{
    using var connection = open();
    var report = Build(connection, sql, twoPass);
    if (host)
        new ReportDocumentService(new HostConnections(connection), new HostOpenedConnections()).BindConnections(report);
    using var source = new CancellationTokenSource();
    report.RunCancellation = source.Token;
    var watch = Stopwatch.StartNew();
    long asked = -1;
    source.Token.Register(() => asked = watch.ElapsedMilliseconds);
    Action start = prepare(report, source);
    string end = "it ended by itself";
    try
    {
        start?.Invoke();
        Print(report);
    }
    catch (OperationCanceledException ex)
    {
        end = ex.CancellationToken == source.Token ? "" : "another token";
    }
    catch (Exception ex)
    {
        end = ex.GetType().Name + ": " + ex.Message;
    }
    long took = watch.ElapsedMilliseconds - asked;
    Check(end == "" && asked >= 0 && took < StopMilliseconds, name, end == "" ? took + " ms after asking" : end);
    Check(report.DataInfo[0].DataReader == null, name + ": the dataset is closed");
    if (running != null)
    {
        int count = running();
        Check(count == 0, name + ": the database has nothing running", count.ToString());
    }
    // The connection is the host's: it goes on working
    string again;
    try
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM ARTIC WHERE ID < 10";
        again = Convert.ToString(command.ExecuteScalar());
        // Twice: a cancel that arrived late would stop the first one
        again = Convert.ToString(command.ExecuteScalar());
    }
    catch (Exception ex)
    {
        again = ex.Message;
    }
    Check(again == "9", name + ": the connection still works", again);
}

Func<Report, CancellationTokenSource, Action> After(int milliseconds) => (report, source) => () => source.CancelAfter(milliseconds);
Func<Report, CancellationTokenSource, Action> At(ReportRunStage stage, int record = 0) => (report, source) =>
{
    var notices = new Notices();
    notices.OnNotice = n => { if (n.Stage == stage && (n.Record ?? 0) >= record) source.Cancel(); };
    report.RunProgress = notices;
    return null;
};
Func<Report, CancellationTokenSource, Action> AtRecord(int record) => (report, source) =>
{
    report.DataInfo[0].Data.OnDataChange += data => { if (data.RecordNumber == record) source.Cancel(); };
    return null;
};

const string Numbers = "WITH RECURSIVE C(X) AS (SELECT 1 UNION ALL SELECT X + 1 FROM C WHERE X < 2000000000) ";
Stop("SQLite, a query without its first row yet", Memory, Numbers + "SELECT COUNT(*) ID FROM C", After(500));
Stop("SQLite, waiting for another row", Memory, Numbers + "SELECT X ID FROM C WHERE X < 5 OR X = 1999999999", After(500));
Stop("SQLite, opening", Memory, "SELECT * FROM ARTIC", At(ReportRunStage.Opening));
Stop("SQLite, at a record", Memory, "SELECT * FROM ARTIC ORDER BY ID", AtRecord(300));
Stop("SQLite, drawing", Memory, "SELECT * FROM ARTIC ORDER BY ID", At(ReportRunStage.Rendering), twoPass: true);
// A query that gives its rows slowly: each one takes 20 milliseconds, all of them 20 seconds
DbConnection Slow()
{
    var connection = Memory();
    connection.CreateFunction("SLOW", (long id) => { Thread.Sleep(20); return id; });
    return connection;
}
const string SlowRows = "SELECT SLOW(ID) ID FROM ARTIC";
Stop("Slow rows", Slow, SlowRows, After(500));
Stop("Slow rows, the provider can not cancel", () => new DeafConnection(Slow()), SlowRows, After(500));
Stop("Slow rows, a connection of the host", Slow, SlowRows, After(500), host: true);
Stop("Slow rows, a connection of the host whose provider can not cancel", () => new DeafConnection(Slow()), SlowRows, After(500), host: true);
Stop("A connection of the host without its first row yet", Memory, Numbers + "SELECT COUNT(*) ID FROM C", After(500), host: true);
Stop("SQLite, ending the document", Memory, "SELECT * FROM ARTIC ORDER BY ID", At(ReportRunStage.Finishing));
{
    // The query is opened by an expression: the error that wraps the stop with the name of the item is not said
    var report = Build(Memory(), "SELECT * FROM ARTIC WHERE ID < 5");
    AddText(report, report.SubReports[0].Sections[report.SubReports[0].FirstDetail], "GETVALUEFROMSQL('MAIN','" + Numbers + "SELECT COUNT(*) FROM C')");
    using var source = new CancellationTokenSource(500);
    report.RunCancellation = source.Token;
    string end = "it ended by itself";
    var watch = Stopwatch.StartNew();
    try { Print(report); }
    catch (Exception ex) { end = ex.GetType().Name; }
    Check(end == nameof(OperationCanceledException) && watch.ElapsedMilliseconds < 500 + StopMilliseconds, "A query of an expression", end + ", " + watch.ElapsedMilliseconds + " ms");
}
{
    // A PDF file is not left by halves, nor open
    string file = Path.Combine(Path.GetTempPath(), "reportrun-" + Guid.NewGuid().ToString("N") + ".pdf");
    var report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID");
    using var source = new CancellationTokenSource();
    report.RunCancellation = source.Token;
    bool existed = false;
    report.DataInfo[0].Data.OnDataChange += data => { if (data.RecordNumber == 300) { existed = File.Exists(file); source.Cancel(); } };
    try { new PrintOutPDFFreeType { FileName = file }.Print(report.MetaFile); } catch (OperationCanceledException) { }
    Check(existed && !File.Exists(file), "A stopped run leaves no PDF file");
}
{
    // The same report again after it was stopped
    var report = Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID");
    byte[] whole = Print(Build(Memory(), "SELECT * FROM ARTIC ORDER BY ID"));
    using (var source = new CancellationTokenSource())
    {
        report.RunCancellation = source.Token;
        source.Cancel();
        try { Print(report); } catch (OperationCanceledException) { }
    }
    report.RunCancellation = CancellationToken.None;
    Check(Math.Abs(Print(report).Length - whole.Length) < 16, "The report runs again whole after a stop");
}

if (args.Length > 0)
{
    DbConnection Open()
    {
        var connection = new FbConnection(args[0]);
        connection.Open();
        return connection;
    }
    void Execute(string sql, bool mayFail = false)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        try { command.ExecuteNonQuery(); } catch when (mayFail) { }
    }
    int Running()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM MON$STATEMENTS WHERE MON$STATE = 1 AND MON$ATTACHMENT_ID <> CURRENT_CONNECTION";
        return Convert.ToInt32(command.ExecuteScalar());
    }
    // A procedure that takes its time for each row
    Execute("CREATE PROCEDURE RUNTEST_SLOW (TURNS INTEGER) RETURNS (ID INTEGER) AS DECLARE I INTEGER; BEGIN ID = 0; WHILE (ID < 100000) DO BEGIN I = 0; WHILE (I < TURNS) DO I = I + 1; ID = ID + 1; SUSPEND; END END", mayFail: true);
    Stop("Firebird, a sum without its first row yet", Open, "SELECT COUNT(*) ID FROM ARTIC A, ARTIC B", After(1000), running: Running);
    Stop("Firebird, a sort", Open, "SELECT A.ID FROM ARTIC A CROSS JOIN (SELECT FIRST 60 ID X FROM ARTIC) B ORDER BY A.NOMBRE DESC, B.X", After(1000), running: Running);
    Stop("Firebird, a slow procedure, between rows", Open, "SELECT ID FROM RUNTEST_SLOW(100000)", After(1000), running: Running);
    Stop("Firebird, a very slow procedure, in its first row", Open, "SELECT ID FROM RUNTEST_SLOW(2000000000)", After(1000), running: Running);
    Stop("Firebird, a sum, a connection of the host", Open, "SELECT COUNT(*) ID FROM ARTIC A, ARTIC B", After(1000), running: Running, host: true);
    Stop("Firebird, a slow procedure, a connection of the host", Open, "SELECT ID FROM RUNTEST_SLOW(100000)", After(1000), running: Running, host: true);
    Stop("Firebird, rows that come fast, a connection of the host", Open, "SELECT A.ID FROM ARTIC A, ARTIC B", After(1000), running: Running, host: true);
    Stop("Firebird, at a record", Open, "SELECT * FROM ARTIC ORDER BY ID", AtRecord(3000), running: Running);
    Stop("Firebird, opening", Open, "SELECT * FROM ARTIC", At(ReportRunStage.Opening), running: Running);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;

sealed class Notices : IProgress<ReportRunProgress>
{
    public readonly List<ReportRunProgress> All = new();
    public Action<ReportRunProgress> OnNotice;
    /// <summary>Fails in each notice.</summary>
    public bool Fail;

    public void Report(ReportRunProgress value)
    {
        lock (All) All.Add(value);
        OnNotice?.Invoke(value);
        if (Fail) throw new InvalidOperationException("The listener failed");
    }
}

// The connections of a program that uses Reportman.Designer.Server and opens them itself
sealed class HostConnections(DbConnection connection) : IDesignerConnections
{
    public string EngineConfigFile => null;
    public bool AllowReportConnections => false;
    public DesignerConnection Find(string alias) =>
        new() { Alias = alias, Kind = DesignerConnectionKind.Direct, ConnectionString = "test", Open = () => connection };
}

// The connection of a provider whose Cancel does nothing
sealed class DeafConnection(DbConnection inner) : DbConnection
{
    public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }
    public override string Database => inner.Database;
    public override string DataSource => inner.DataSource;
    public override string ServerVersion => inner.ServerVersion;
    public override ConnectionState State => inner.State;
    public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);
    public override void Open() => inner.Open();
    public override void Close() => inner.Close();
    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => inner.BeginTransaction(isolationLevel);
    protected override DbCommand CreateDbCommand() => new DeafCommand(this, inner.CreateCommand());
    protected override void Dispose(bool disposing)
    {
        if (disposing) inner.Dispose();
        base.Dispose(disposing);
    }
}

sealed class DeafCommand(DeafConnection connection, DbCommand inner) : DbCommand
{
    public override string CommandText { get => inner.CommandText; set => inner.CommandText = value; }
    public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }
    public override CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }
    public override UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }
    public override bool DesignTimeVisible { get => false; set { } }
    protected override DbConnection DbConnection { get => connection; set { } }
    protected override DbTransaction DbTransaction { get => inner.Transaction; set => inner.Transaction = value; }
    protected override DbParameterCollection DbParameterCollection => inner.Parameters;
    public override void Cancel() { }
    public override void Prepare() => inner.Prepare();
    public override int ExecuteNonQuery() => inner.ExecuteNonQuery();
    public override object ExecuteScalar() => inner.ExecuteScalar();
    protected override DbParameter CreateDbParameter() => inner.CreateParameter();
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => inner.ExecuteReader(behavior);
}

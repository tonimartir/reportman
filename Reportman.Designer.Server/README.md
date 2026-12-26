# Reportman.Designer.Server

The server half of the Report Manager web designer, for any ASP.NET Core application. It opens,
saves and runs reports (the `ReadReport` / `WriteReport` / `ExecuteReport` protocol the browser
library speaks), evaluates expressions, describes the SQL behind each connection and builds the
copilot's context, under `/api/designer/*`. Reports are Report Manager `.rep` files; the engine
runs in process and writes PDF without GDI, on Windows and Linux.

It is the .NET counterpart of [`@reportman/designer-server`](../typescript/packages/reportman-designer-server)
(Node.js), and the server that `<reportman-designer>` ([`typescript/designer`](../typescript/designer)) talks to in
the Docker image `tonimartir/reportman-server`. The designer's copilot goes through the host with another package,
[`Reportman.Designer.Server.Ai`](../Reportman.Designer.Server.Ai).

## Mounting it

The designer asks its host three things, and the host answers them its own way:

| Question | Interface | Reportman.Server answers with |
|---|---|---|
| Where are the reports? | `IReportStore`: `FolderReportStore` + `IReportFolders` for folders, `TableReportStore` + `IReportLibraries` for Report Manager's library tables (REPMAN_REPORTS / REPMAN_GROUPS) in a database | the alias folders of `server.json` |
| What does a connection alias open? | `IDesignerConnections` | `dbxconnections.ini` |
| What may the caller of this request do? | `IDesignerAuthorization` | its users, groups and per-alias permissions |

```csharp
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IReportLibraries, MyLibraries>();          // e.g. the tenant's database
builder.Services.AddScoped<IReportStore, TableReportStore>();           // REPMAN_REPORTS, as the designers keep it
builder.Services.AddScoped<IDesignerConnections, MyConnections>();     // e.g. a read-only role
builder.Services.AddScoped<IDesignerAuthorization, MyAuthorization>(); // reads the request's user
builder.Services.AddReportmanDesigner();

var app = builder.Build();
EngineSetup.ConfigureFonts(fontsFolder: null, app.Logger);   // or a folder of the installation's own fonts
DbProviderFactories.RegisterFactory("PostgreSQL", Npgsql.NpgsqlFactory.Instance);   // the providers your connections name
app.MapControllers();
```

The designer's services live per request, so the three answers may too: a multi-tenant host picks
the reports and the database from the request. A report only names a connection alias; an alias
the host does not know never opens the connection the report carries (a report is a file anybody
who designs can write), unless `IDesignerConnections.AllowReportConnections` says so.

## Files of the server

A report runs on the server and anybody who designs can write one, so `AddReportmanDesigner()` closes the files of the
machine to the reports of the whole process: a dataset does not read a file, and an image given by a file name is only read
when the file is an image. A host whose reports are all its own can open them:
`AddReportmanDesigner(o => o.AllowReportFiles = true)`.

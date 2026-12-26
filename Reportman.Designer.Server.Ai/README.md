# Reportman.Designer.Server.Ai

The copilot of the Report Manager web designer in your own ASP.NET Core application, next to
[`Reportman.Designer.Server`](https://github.com/tonimartir/reportman/tree/main/Reportman.Designer.Server). The page calls your server and your
server sends the call on to Reportman AI (`https://aiapi.reportman.es`), copying the answer back as
it arrives: the page never talks to the cloud, so it needs no origin the cloud knows, and your
server needs no secret.

The AI is the Reportman AI service, with its own accounts and credits. This package is only its client.

## Mounting it

```
dotnet add package Reportman.Designer.Server.Ai
```

```csharp
builder.Services.AddReportmanDesigner();                              // and its three answers, see its README
builder.Services.AddSingleton<IAiInstallation, MyInstallation>();
builder.Services.AddReportmanDesignerAi();

app.MapControllers();

/// <summary>Which installation this is for Reportman AI: created once and kept, not a new one per start.</summary>
sealed class MyInstallation(IConfiguration settings) : IAiInstallation
{
    public string InstallId => settings["ReportmanAi:InstallId"]!;    // "repman-" and an id of your own, e.g. a GUID
}
```

```html
<reportman-designer report="REPORTS/sales.rep" ai-install-id="repman-…the same id…"></reportman-designer>
```

- `{ApiBase}/ai/*` passes on the copilot's calls: only the routes the designer uses, anything else is
  a 404. Stopping on the page stops the call to the cloud.
- `{ApiBase}/ai-login/*` is the login of Reportman AI (by e-mail, Google, Microsoft or Apple), from the
  designer's chat.
- Both are for whoever designs (`IDesignerAuthorization.IsDesigner()`).
- The page and the server must name the same installation: a session of Reportman AI is only valid
  with the one it was opened with.

## Who pays

The person logs into Reportman AI from the chat and their account pays. Without an account, the guest
credits of the installation do.

## What the host may add

| Question | Interface |
|---|---|
| Who does this call go as? For a host whose users already are Reportman AI accounts: it keeps their sessions, and the page never holds one | `IAiCredentials` |
| Which account and credits does the designer show? When somebody else pays | `IAiAccountStatus` |
| Where is each call written? | `IAiBridgeAudit` |

With `IAiCredentials`, open the element with `ai-account="host"`: its chat neither logs in nor out.

`ReportmanAiOptions` has the address of the cloud and the deadlines. The package also reads the schemas
of the databases of Reportman Agents (`HubSchemaService`, `AgentCatalogClient`), and `CloudProbe` says
whether the cloud answers, for a diagnostics page.

namespace Reportman.Designer.Server.Ai;

/// <summary>How the host reaches Reportman AI.</summary>
public sealed class ReportmanAiOptions
{
    /// <summary>The Reportman AI cloud API the host sends the calls and the login of its pages to.</summary>
    public string ApiUrl { get; set; } = "https://aiapi.reportman.es";

    /// <summary>Development only: accept the cloud API's self-signed certificate.</summary>
    public bool AcceptAnyCertificate { get; set; }

    /// <summary>How long the cloud may take to start answering (connect + headers).</summary>
    public int HeadersTimeoutSeconds { get; set; } = 60;

    /// <summary>
    /// The longest silence allowed between two chunks of an answer. Minutes, not seconds: a local
    /// agent may think a long while before its first token. Above the cloud's own wait for its model
    /// to start answering (5 minutes), so the cloud's answer or error arrives first.
    /// </summary>
    public int IdleTimeoutSeconds { get; set; } = 360;
}

/// <summary>Which installation the host is for Reportman AI.</summary>
public interface IAiInstallation
{
    /// <summary>
    /// The installation the AI calls go as (<c>X-Reportman-WebInstallId</c>): its guest credits and
    /// the AI sessions of the accounts that log in from it. The cloud takes it in clear only with the
    /// <c>repman-</c> or <c>web-</c> prefix.
    /// </summary>
    string InstallId { get; }
}

/// <summary>The Reportman AI identity one call to the cloud goes as.</summary>
public sealed class AiCredentials
{
    /// <summary>The installation (<c>X-Reportman-WebInstallId</c>): the one the token was issued for.</summary>
    public string InstallId { get; init; } = "";
    /// <summary>The account's session, sent as the Bearer; none: the installation's guest credits.</summary>
    public string? Token { get; init; }
    /// <summary>More headers the cloud reads: a product, a payer declared and signed…</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
}

/// <summary>
/// The Reportman AI identity of whoever calls, as the host keeps it. Optional, resolved per request.
/// Reportman.Server has none: the person logs into the AI from the chat and the page sends that
/// session. A host whose users already are Reportman AI accounts (it keeps each user's session on
/// the server) gives it here, with its installation and whatever else the cloud must read
/// (the product, who pays): the page then never holds an AI session.
/// </summary>
public interface IAiCredentials
{
    /// <summary>The identity for this request, or null for the default (the page's AI session, as this installation).</summary>
    ValueTask<AiCredentials?> GetAsync(HttpContext context, CancellationToken ct);
}

/// <summary>
/// The AI account and credits the designer shows (its account card and gauge), when the host knows
/// them better than the cloud's answer about the caller — when somebody else pays, say. Optional,
/// resolved per request: answers the bridge's <c>api/userprofile/status</c> instead of the cloud.
/// </summary>
public interface IAiAccountStatus
{
    /// <summary>
    /// The answer in the cloud's own shape (<c>{ profile: { email, tierId, tierName, freeInitial,
    /// freeRemaining, dailyMax, dailyConsumed, … }, tiers: [ … ] }</c>), or null to ask the cloud.
    /// </summary>
    Task<object?> GetAsync(HttpContext context, CancellationToken ct);
}

/// <summary>One call through the AI bridge, for the host's audit.</summary>
public sealed class AiBridgeCall
{
    /// <summary>The cloud route (<c>NlToSql/TranslateToSQLStream</c>, <c>api/aireport</c>…).</summary>
    public string Route { get; init; } = "";
    /// <summary>Who paid: the page's Reportman AI account, or the installation's guest credits.</summary>
    public bool PaidByAccount { get; init; }
    /// <summary>The HTTP status; 499 when the person stopped it on the page.</summary>
    public int Status { get; init; }
    public long Bytes { get; init; }
    public long Ms { get; init; }
    public string Error { get; init; } = "";
}

/// <summary>
/// The host's audit of the AI bridge, resolved per request: Reportman.Server writes every call to
/// its audit log. Optional; without it the calls are only logged.
/// </summary>
public interface IAiBridgeAudit
{
    void Write(HttpContext context, AiBridgeCall call);
}

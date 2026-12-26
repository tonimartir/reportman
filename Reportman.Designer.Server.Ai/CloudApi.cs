using System.Net.Security;
using Microsoft.Extensions.Options;

namespace Reportman.Designer.Server.Ai;

/// <summary>The names this server uses to talk to the Reportman AI cloud.</summary>
public static class CloudApi
{
    /// <summary>The HTTP client for the cloud's ordinary calls (Hub schemas, testing an Agent connection).</summary>
    public const string HttpClientName = "cloud-api";

    /// <summary>The installation: the host's <c>repman-server-…</c> id (see <see cref="IAiInstallation.InstallId"/>).</summary>
    public const string InstallIdHeader = "X-Reportman-WebInstallId";

    /// <summary>The key of an Agent (all its databases).</summary>
    public const string ApiKeyHeader = "X-Reportman-ApiKey";

    /// <summary>
    /// The page's Reportman AI session, when the person logged into the AI: the bridge turns it into
    /// the Bearer the cloud expects. A header of its own so it never mixes with this server's session.
    /// </summary>
    public const string AiTokenHeader = "X-Reportman-AI-Token";

    /// <summary>The TLS of every client to the cloud: development accepts its self-signed certificate.</summary>
    internal static SslClientAuthenticationOptions SslOptions(IServiceProvider services) =>
        services.GetRequiredService<IOptions<ReportmanAiOptions>>().Value.AcceptAnyCertificate
            ? new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, _, _, _) => true }
            : new SslClientAuthenticationOptions();
}

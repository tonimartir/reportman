namespace Reportman.Designer.Server.Ai;

public static class AiServiceCollectionExtensions
{
    /// <summary>
    /// The designer's AI through the host: the bridge (<c>/api/ai/*</c>), the AI's login
    /// (<c>/api/ai-login/*</c>), the Hub schemas of Agent connections and a probe for diagnostics.
    /// The page never talks to the cloud, so the host needs no secret to prove itself to it.
    /// Configure <see cref="ReportmanAiOptions"/> and register <see cref="IAiInstallation"/>; an
    /// <see cref="IAiBridgeAudit"/> is optional. Needs <c>AddReportmanDesigner()</c> (the caller's
    /// permissions come from its <see cref="IDesignerAuthorization"/>).
    /// </summary>
    public static IServiceCollection AddReportmanDesignerAi(this IServiceCollection services)
    {
        services.AddOptions<ReportmanAiOptions>();
        services.AddMemoryCache();
        services.AddHttpClient(CloudApi.HttpClientName).ConfigurePrimaryHttpMessageHandler(CertificateHandler);
        services.AddSingleton<HubSchemaService>();
        services.AddSingleton<IAgentSchemaSource>(sp => sp.GetRequiredService<HubSchemaService>());
        // The catalog of Agent connections, for their local schema files (as a direct connection's catalog)
        services.AddSingleton<IAgentCatalog, AgentCatalogClient>();
        services.AddSingleton<CloudProbe>();
        CloudBridge.Register(services);
        CloudLoginRelay.Register(services);
        services.AddControllers().AddApplicationPart(typeof(AiBridgeController).Assembly);
        return services;
    }

    /// <summary>Development only: the local cloud API runs with a self-signed certificate.</summary>
    private static HttpMessageHandler CertificateHandler(IServiceProvider services) =>
        services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ReportmanAiOptions>>().Value.AcceptAnyCertificate
            ? new HttpClientHandler { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator }
            : new HttpClientHandler();
}

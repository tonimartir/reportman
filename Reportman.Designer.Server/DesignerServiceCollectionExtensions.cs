using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Reportman.Reporting;

namespace Reportman.Designer.Server;

public static class DesignerServiceCollectionExtensions
{
    private sealed class ReportFilesAllowed;

    /// <summary>
    /// The designer's services and its endpoints (<c>/api/designer/*</c>, mapped by the host's
    /// <c>MapControllers()</c>). They live per request, so the host may answer its three questions
    /// per request too (a tenant's store, a tenant's connection) or once for all:
    /// <list type="bullet">
    /// <item><see cref="IReportStore"/>: where the reports are (<see cref="FolderReportStore"/> for folders).</item>
    /// <item><see cref="IDesignerConnections"/>: what each connection alias opens.</item>
    /// <item><see cref="IDesignerAuthorization"/>: what the caller of the request may do.</item>
    /// </list>
    /// Optional: <see cref="IDesignerSchemaSource"/>, the SQL schema the editor and the AI see, when the
    /// host describes its database better than its catalog does.
    /// The host also calls <see cref="EngineSetup.ConfigureFonts"/> at start-up and registers the
    /// ADO.NET providers its direct connections use.
    /// </summary>
    /// <param name="configure">Where the routes hang (<see cref="DesignerOptions.ApiBase"/>); <c>api</c> by default.</param>
    public static IServiceCollection AddReportmanDesigner(this IServiceCollection services, Action<DesignerOptions>? configure = null)
    {
        var options = services.AddOptions<DesignerOptions>();
        if (configure != null) options.Configure(configure);
        // For the whole process, and before any report runs. A package that adds the designer again does not undo
        // what the host asked for.
        var asked = new DesignerOptions();
        configure?.Invoke(asked);
        if (asked.AllowReportFiles) services.AddSingleton<ReportFilesAllowed>();
        Evaluator.AllowReportFiles = services.Any(s => s.ServiceType == typeof(ReportFilesAllowed));
        services.AddOptions<MvcOptions>().Configure<IOptions<DesignerOptions>>((mvc, designer) =>
        {
            // Once, however many times the designer and its AI package are added.
            if (!mvc.Conventions.OfType<DesignerRouteConvention>().Any())
                mvc.Conventions.Add(new DesignerRouteConvention(designer.Value.ApiBase));
        });
        services.AddMemoryCache();
        services.AddScoped<HostOpenedConnections>();
        services.AddScoped<ReportDocumentService>();
        services.AddScoped<ReportExecutionService>();
        services.AddScoped<DatasetColumnsCache>();
        services.AddScoped<SqlSchemaService>();
        services.AddScoped<DesignerService>();
        services.AddScoped<AiContextBuilder>();
        services.AddControllers().AddApplicationPart(typeof(DesignerController).Assembly);
        return services;
    }
}

using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace Reportman.Designer.Server;

/// <summary>How the host mounts the designer.</summary>
public sealed class DesignerOptions
{
    /// <summary>
    /// Where the designer's routes hang: <c>{ApiBase}/designer/*</c>, and with the AI package
    /// <c>{ApiBase}/ai/*</c> and <c>{ApiBase}/ai-login/*</c>. <c>api</c> by default, Reportman.Server's.
    /// A host that answers per company puts the company in it, as a route value its own services read
    /// from the request: <c>api/empresas/{empresaId:long}/disenador</c>. The page is told the same base
    /// (the web component's <c>api-base</c>).
    /// </summary>
    public string ApiBase { get; set; } = "api";

    /// <summary>
    /// Whether a report may read any file of this computer, as a desktop designer lets it: the datasets that read a
    /// file and the images given by a file name (<see cref="Reportman.Reporting.Evaluator.AllowReportFiles"/>). Off unless
    /// the host asks: a report is a file anybody who designs can write, and here it runs on the server. Off, no dataset
    /// reads a file and an image file is only read when it is an image. It is a setting of the whole process.
    /// </summary>
    public bool AllowReportFiles { get; set; }
}

/// <summary>Marks a controller whose routes start at the designer's base (<see cref="DesignerOptions.ApiBase"/>).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DesignerApiAttribute : Attribute
{
}

/// <summary>
/// Moves the routes of the designer's controllers (<see cref="DesignerApiAttribute"/>) from <c>api/…</c>
/// to <c>{ApiBase}/…</c>. With the default base nothing changes.
/// </summary>
/// <remarks>
/// An application convention and not a controller one: MVC wraps a controller convention in an adapter
/// when it is added, so <c>Conventions.OfType&lt;DesignerRouteConvention&gt;()</c> never found it and
/// the designer added twice would move its routes twice (a base that itself starts with <c>api/</c>,
/// like <c>api/empresas/{id}/disenador</c>, would come out doubled).
/// </remarks>
internal sealed class DesignerRouteConvention : IApplicationModelConvention
{
    private const string DefaultBase = "api";
    private readonly string _base;

    public DesignerRouteConvention(string apiBase) => _base = (apiBase ?? "").Trim().Trim('/');

    public void Apply(ApplicationModel application)
    {
        if (_base.Length == 0 || _base == DefaultBase) return;
        foreach (var controller in application.Controllers)
        {
            if (!controller.Attributes.OfType<DesignerApiAttribute>().Any()) continue;
            foreach (var selector in controller.Selectors)
            {
                var route = selector.AttributeRouteModel;
                if (route?.Template is not { } template) continue;
                if (template.StartsWith(DefaultBase + "/", StringComparison.OrdinalIgnoreCase))
                    route.Template = _base + template[DefaultBase.Length..];
            }
        }
    }
}

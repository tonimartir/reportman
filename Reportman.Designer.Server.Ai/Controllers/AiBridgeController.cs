using Microsoft.AspNetCore.Mvc;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// <c>/api/ai/{cloud route}</c>: the designer's AI through this server (see <see cref="CloudBridge"/>).
/// The route after <c>/api/ai/</c> is the cloud's own (<c>NlToSql/TranslateToSQLStream</c>,
/// <c>api/aireport</c>…); only the ones in <see cref="CloudBridge.Routes"/> and <see cref="CloudBridge.NumberedRoutes"/> pass.
/// </summary>
[ApiController]
[Route("api/ai")]
[DesignerApi]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AiBridgeController : ControllerBase
{
    private readonly CloudBridge _bridge;
    private readonly IDesignerAuthorization _caller;

    public AiBridgeController(CloudBridge bridge, IDesignerAuthorization caller)
    {
        _bridge = bridge;
        _caller = caller;
    }

    [HttpGet("{**route}")]
    [HttpPost("{**route}")]
    public Task Forward(string? route) => _bridge.HandleAsync(HttpContext, route, _caller);
}

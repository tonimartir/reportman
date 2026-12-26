using Microsoft.AspNetCore.Mvc;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// <c>/api/ai-login/{cloud route}</c>: the AI's login through this server, so the page never talks to
/// the cloud (see <see cref="CloudLoginRelay"/>). Like the AI itself, for those who design; only the
/// login routes, 404 for anything else.
/// </summary>
[ApiController]
[Route("api/ai-login")]
[DesignerApi]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AiLoginRelayController : ControllerBase
{
    private readonly CloudLoginRelay _relay;
    private readonly IDesignerAuthorization _caller;

    public AiLoginRelayController(CloudLoginRelay relay, IDesignerAuthorization caller)
    {
        _relay = relay;
        _caller = caller;
    }

    [HttpGet("{**route}")]
    [HttpPost("{**route}")]
    public async Task Forward(string? route)
    {
        if (!_caller.IsDesigner())
        {
            HttpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
            await HttpContext.Response.WriteAsJsonAsync(new { error = "The AI of the designer is for the users who design reports.", code = "NotDesigner" });
            return;
        }
        await _relay.HandleAsync(HttpContext, route);
    }
}

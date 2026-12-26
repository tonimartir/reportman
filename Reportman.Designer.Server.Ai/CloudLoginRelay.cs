using Microsoft.Extensions.Options;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// The AI's login through the host, like every other AI call (<see cref="CloudBridge"/>): the page
/// never talks to the cloud. So a page served from an origin the cloud does not know (an on-premises
/// server, any integrator) logs in too, and the host needs no secret. It also covers a development
/// cloud, whose self-signed certificate no browser accepts.
///
/// Only the login routes pass. The browser's own installation and language headers travel; its
/// Origin does not, nor its cookies. Redirects come back as they are, so the Google and Microsoft
/// popup follows them; the cloud builds its OAuth callback from its own host name, which is the one
/// this request goes to, so Google and Microsoft call the cloud back as before.
/// </summary>
public sealed class CloudLoginRelay
{
    public const string HttpClientName = "cloud-login-relay";

    /// <summary>The cloud's login routes, with their method. Nothing else passes.</summary>
    public static readonly IReadOnlyDictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["api/LoginResend/send"] = "POST",
        ["api/login/email"] = "POST",
        ["api/login/google/web"] = "GET",
        ["api/login/microsoft/web"] = "GET",
        // Sign in with Apple: the cloud only sends its token back to an origin it knows (or to 127.0.0.1)
        ["api/login/apple/web"] = "GET",
    };

    private static readonly string[] ForwardedHeaders = { "Accept", "Accept-Language", CloudApi.InstallIdHeader };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ReportmanAiOptions _options;
    private readonly ILogger<CloudLoginRelay> _logger;

    public CloudLoginRelay(IHttpClientFactory httpClientFactory, IOptions<ReportmanAiOptions> options, ILogger<CloudLoginRelay> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task HandleAsync(HttpContext context, string? route)
    {
        var path = (route ?? "").Trim('/');
        if (!Routes.TryGetValue(path, out var method) || !string.Equals(method, context.Request.Method, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = "This login route is not relayed by the server.", code = "NotRelayed" });
            return;
        }

        var baseUri = new Uri(_options.ApiUrl.TrimEnd('/') + "/");
        using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), new Uri(baseUri, path + context.Request.QueryString));
        request.Headers.TryAddWithoutValidation("User-Agent", "Reportman.Server");
        foreach (var name in ForwardedHeaders)
        {
            var value = context.Request.Headers[name].ToString();
            if (value.Length > 0) request.Headers.TryAddWithoutValidation(name, value);
        }
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            var content = new StreamContent(context.Request.Body);
            if (!string.IsNullOrEmpty(context.Request.ContentType)) content.Headers.TryAddWithoutValidation("Content-Type", context.Request.ContentType);
            request.Content = content;
        }

        HttpResponseMessage reply;
        try
        {
            reply = await _httpClientFactory.CreateClient(HttpClientName).SendAsync(request, context.RequestAborted);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("AI login relay {Route}: cloud unreachable: {Message}", path, ex.Message);
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsJsonAsync(new { error = "Could not reach the Reportman AI cloud: " + ex.Message, code = "CloudUnreachable" });
            return;
        }

        using (reply)
        {
            _logger.LogInformation("AI login relay {Route}: {Status}", path, (int)reply.StatusCode);
            context.Response.StatusCode = (int)reply.StatusCode;
            if (reply.Headers.Location != null) context.Response.Headers.Location = reply.Headers.Location.ToString();
            var contentType = reply.Content.Headers.ContentType;
            if (contentType != null) context.Response.ContentType = contentType.ToString();
            await reply.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
    }

    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<CloudLoginRelay>();
        services.AddHttpClient(HttpClientName).ConfigurePrimaryHttpMessageHandler(sp => new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            // The OAuth start answers with a redirect to Google or Microsoft: the popup follows it, not us.
            AllowAutoRedirect = false,
            SslOptions = CloudApi.SslOptions(sp),
        });
    }
}

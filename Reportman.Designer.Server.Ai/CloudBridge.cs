using System.Buffers;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// The bridge between the page and the Reportman AI cloud for everything the designer asks the
/// cloud except the login. The page calls <c>/api/ai/{route}</c> instead of <c>{cloud}/{route}</c>
/// with the very same body; this server sends it on as this installation (its <c>repman-server-…</c>
/// id: the guest credits are per server) with the page's Reportman AI session when the person logged
/// into the AI in its chat (<see cref="CloudApi.AiTokenHeader"/>), and copies the answer
/// back byte by byte as it arrives. The SSE chunks travel untouched: nothing is parsed, rebuilt or
/// accumulated on the way, so the page reads exactly what the cloud wrote.
///
/// Stopping on the page closes its connection; <c>RequestAborted</c> then cancels the read from the
/// cloud, the connection to the cloud closes, and the cloud (which passes its own RequestAborted to
/// the model) stops the inference. It is the pattern the cloud itself uses to relay an agent's stream
/// (AgentController, synthesize_tts_stream).
/// </summary>
public sealed class CloudBridge
{
    public const string HttpClientName = "cloud-ai";

    /// <summary>The cloud routes reachable through the bridge, with their method; besides <see cref="NumberedRoutes"/>, nothing else passes.</summary>
    public static readonly IReadOnlyDictionary<string, string> Routes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["NlToSql/TranslateToSQLStream"] = "POST",
        ["NlToSql/SuggestSqlCodeStream"] = "POST",
        ["NlToSql/ExplainSQLStream"] = "POST",
        // «Analizar con IA» of the local schema screen: the schema goes inline, nothing is stored in the cloud.
        ["NlToSql/AnalyzeSchemaStream"] = "POST",
        // «Generate with AI» of the same screen: the cloud asks the page for what to read of a direct connection
        // (the server's generator-reads answers it) and proposes a subschema; nothing is stored in the cloud.
        ["NlToSql/GenerateSchemaStream"] = "POST",
        ["ReportmanExpression/SuggestExpressionStream"] = "POST",
        ["ReportDesigner/PreprocessSqlContextStream"] = "POST",
        ["ReportDesigner/ModifyReportStream"] = "POST",
        ["api/aireport"] = "POST",
        ["api/agent/databases"] = "GET",
        // The profile and credits for the gauge and the account card (the guest's too): it goes where
        // every AI call goes, so it works wherever the server reaches the cloud. Only the login itself
        // talks to the cloud from the browser.
        ["api/userprofile/status"] = "POST",
        // The schema library of Reportman AI, read by «From the library» of the local schema screen: it becomes a
        // local subschema. Only reading: api/schema/save writes the library and never passes.
        ["api/schema/list"] = "GET",
    };

    /// <summary>
    /// Cloud routes that end in the number of one record, by their prefix, with their method: <c>api/schema/{id}</c>
    /// reads one schema of the library. Only digits may follow the prefix, so nothing else under it passes
    /// (<c>api/schema/save</c> included).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> NumberedRoutes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["api/schema/"] = "GET",
    };

    /// <summary>The method a cloud route passes with, or null when it does not pass: listed as it is, or a prefix and a number.</summary>
    internal static string? MethodOf(string path)
    {
        if (Routes.TryGetValue(path, out var method)) return method;
        foreach (var (prefix, numbered) in NumberedRoutes)
        {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var id = path.AsSpan(prefix.Length);
            // ASCII digits only, 18 at most (always a long): the id goes into the cloud's URL as it came.
            if (id.Length is > 0 and <= 18 && !id.ContainsAnyExceptInRange('0', '9')) return numbered;
        }
        return null;
    }

    /// <summary>Routes that spend nothing and are asked on every page: not written to the audit.</summary>
    private const string StatusRoute = "api/userprofile/status";

    private static readonly HashSet<string> Unaudited = new(StringComparer.OrdinalIgnoreCase) { StatusRoute, "api/agent/databases" };

    /// <summary>
    /// Request headers passed on besides the session: what the page accepts, the language the AI
    /// answers in, and the Agent API key the connections page may type to list its databases.
    /// </summary>
    private static readonly string[] ForwardedHeaders = { "Accept", "Accept-Language", "X-Reportman-ApiKey" };

    private const int BufferSize = 16 * 1024;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ReportmanAiOptions _options;
    private readonly IAiInstallation _installation;
    private readonly ILogger<CloudBridge> _logger;

    public CloudBridge(IHttpClientFactory httpClientFactory, IOptions<ReportmanAiOptions> options, IAiInstallation installation, ILogger<CloudBridge> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _installation = installation;
        _logger = logger;
    }

    public async Task HandleAsync(HttpContext context, string? route, IDesignerAuthorization caller)
    {
        var path = (route ?? "").Trim('/');
        if (MethodOf(path) is not { } method || !string.Equals(method, context.Request.Method, StringComparison.OrdinalIgnoreCase))
        {
            await RefuseAsync(context, StatusCodes.Status404NotFound, "NotBridged", "This cloud route is not available through the server.");
            return;
        }
        // The AI is a designer tool: for whoever designs (Reportman.Server: some alias, everybody on a
        // trusted network, never an API key). No Reportman AI account is needed: without one the
        // installation's guest credits pay, and the chat offers the login with its gift.
        if (!caller.IsDesigner())
        {
            await RefuseAsync(context, StatusCodes.Status403Forbidden, "NotDesigner", "The AI of the designer is for the users who design reports.");
            return;
        }
        // The account card asks for the profile and credits: the host may know them better (who pays).
        if (string.Equals(path, StatusRoute, StringComparison.OrdinalIgnoreCase)
            && context.RequestServices.GetService<IAiAccountStatus>() is { } hostStatus
            && await hostStatus.GetAsync(context, context.RequestAborted) is { } status)
        {
            await context.Response.WriteAsJsonAsync(status, context.RequestAborted);
            return;
        }

        // Who the call goes as: the host's account for this person, or the page's AI session as this
        // installation (the guest credits when there is none).
        var credentials = context.RequestServices.GetService<IAiCredentials>() is { } host
            ? await host.GetAsync(context, context.RequestAborted)
            : null;
        if (credentials == null)
        {
            var aiToken = context.Request.Headers[CloudApi.AiTokenHeader].ToString().Trim();
            credentials = new AiCredentials { InstallId = _installation.InstallId, Token = aiToken.Length > 0 ? aiToken : null };
        }

        var watch = Stopwatch.StartNew();
        var outcome = new Outcome();
        try
        {
            await ForwardAsync(context, path, credentials, outcome);
        }
        finally
        {
            watch.Stop();
            if (!Unaudited.Contains(path)) context.RequestServices.GetService<IAiBridgeAudit>()?.Write(context, new AiBridgeCall
            {
                Route = path,
                PaidByAccount = !string.IsNullOrEmpty(credentials.Token),
                Status = outcome.Status,
                Bytes = outcome.Bytes,
                Ms = watch.ElapsedMilliseconds,
                Error = outcome.Error,
            });
            _logger.LogInformation("AI bridge {Route} for {User}: {Status} {Bytes} bytes in {Ms} ms {Error}",
                path, caller.CallerName, outcome.Status, outcome.Bytes, watch.ElapsedMilliseconds, outcome.Error);
        }
    }

    private async Task ForwardAsync(HttpContext context, string path, AiCredentials credentials, Outcome outcome)
    {
        var aborted = context.RequestAborted;
        // Our own deadlines: with ResponseHeadersRead the HttpClient timeout only
        // covers the headers, and a cloud that stalls mid-stream would hold the call forever.
        using var deadline = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, deadline.Token);

        using var request = BuildRequest(context, path, credentials);
        HttpResponseMessage reply;
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.HeadersTimeoutSeconds));
        try
        {
            reply = await _httpClientFactory.CreateClient(HttpClientName)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            outcome.Cancelled();
            return;
        }
        catch (OperationCanceledException)
        {
            outcome.Status = StatusCodes.Status504GatewayTimeout;
            outcome.Error = "timeout waiting for the cloud";
            await RefuseAsync(context, outcome.Status, "CloudTimeout", "The Reportman AI cloud did not answer in time.");
            return;
        }
        catch (HttpRequestException ex)
        {
            outcome.Status = StatusCodes.Status502BadGateway;
            outcome.Error = "cloud unreachable: " + ex.Message;
            await RefuseAsync(context, outcome.Status, "CloudUnreachable", "Could not reach the Reportman AI cloud: " + ex.Message);
            return;
        }

        using (reply)
        {
            outcome.Status = (int)reply.StatusCode;
            var response = context.Response;
            response.StatusCode = (int)reply.StatusCode;
            var contentType = reply.Content.Headers.ContentType;
            if (contentType != null) response.ContentType = contentType.ToString();
            var isEventStream = string.Equals(contentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase);
            if (isEventStream)
            {
                response.Headers.CacheControl = "no-cache";
                // A reverse proxy in front of the container (nginx) must not hold the chunks either.
                response.Headers["X-Accel-Buffering"] = "no";
            }
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

            var idle = TimeSpan.FromSeconds(_options.IdleTimeoutSeconds);
            var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
            try
            {
                await using var body = await reply.Content.ReadAsStreamAsync(linked.Token);
                while (true)
                {
                    // Silence allowed between two chunks: a local agent may think a long while
                    // before its first token, so this is minutes, not seconds.
                    deadline.CancelAfter(idle);
                    int read;
                    try
                    {
                        read = await body.ReadAsync(buffer.AsMemory(0, BufferSize), linked.Token);
                    }
                    catch (OperationCanceledException) when (!aborted.IsCancellationRequested)
                    {
                        outcome.Error = "timeout: no data from the cloud for " + idle.TotalSeconds + " s";
                        if (isEventStream) await WriteErrorFrameAsync(response, "CloudTimeout", "The Reportman AI cloud stopped answering.", aborted);
                        return;
                    }
                    catch (Exception ex) when (!aborted.IsCancellationRequested && ex is IOException or HttpRequestException)
                    {
                        outcome.Error = "cloud connection lost: " + ex.Message;
                        if (isEventStream) await WriteErrorFrameAsync(response, "CloudConnectionLost", "The connection with the Reportman AI cloud was lost.", aborted);
                        return;
                    }
                    if (read == 0) break;
                    await response.Body.WriteAsync(buffer.AsMemory(0, read), aborted);
                    await response.Body.FlushAsync(aborted);
                    outcome.Bytes += read;
                }
            }
            catch (OperationCanceledException) when (aborted.IsCancellationRequested)
            {
                outcome.Cancelled();
            }
            catch (IOException) when (aborted.IsCancellationRequested)
            {
                outcome.Cancelled();
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    private HttpRequestMessage BuildRequest(HttpContext context, string path, AiCredentials credentials)
    {
        var baseUri = new Uri(_options.ApiUrl.TrimEnd('/') + "/");
        var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), new Uri(baseUri, path + context.Request.QueryString));
        // Always the installation the server decides, whatever the page says: by default this server's
        // (the guest credits are per server), or the one the host's account was issued for.
        request.Headers.TryAddWithoutValidation(CloudApi.InstallIdHeader, credentials.InstallId);
        if (!string.IsNullOrEmpty(credentials.Token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.Token);
        request.Headers.TryAddWithoutValidation("User-Agent", "Reportman.Server");
        foreach (var name in ForwardedHeaders)
        {
            var value = context.Request.Headers[name].ToString();
            if (value.Length > 0) request.Headers.TryAddWithoutValidation(name, value);
        }
        // The host's own (the product, who pays): after the page's, so the page cannot override them.
        foreach (var (name, value) in credentials.Headers)
        {
            request.Headers.Remove(name);
            request.Headers.TryAddWithoutValidation(name, value);
        }
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            // The body goes on as it came, without being read here.
            var content = new StreamContent(context.Request.Body);
            if (!string.IsNullOrEmpty(context.Request.ContentType))
                content.Headers.TryAddWithoutValidation("Content-Type", context.Request.ContentType);
            if (context.Request.ContentLength is long length) content.Headers.ContentLength = length;
            request.Content = content;
        }
        return request;
    }

    /// <summary>
    /// The stream was cut on the cloud side after it started: a last frame in the cloud's own final
    /// shape (errorMessage) and [DONE], so the page shows the error instead of "no result". The
    /// leading blank lines close whatever partial line the cloud left behind.
    /// </summary>
    private static async Task WriteErrorFrameAsync(HttpResponse response, string code, string message, CancellationToken ct)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { errorMessage = message, errorCode = code });
            await response.WriteAsync("\n\ndata: " + json + "\n\ndata: [DONE]\n\n", ct);
            await response.Body.FlushAsync(ct);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            // The page is gone as well: nothing left to tell it.
        }
    }

    private static async Task RefuseAsync(HttpContext context, int status, string code, string message)
    {
        if (context.Response.HasStarted) return;
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new { error = message, code });
    }

    /// <summary>
    /// The bridge and its HTTP client: no overall timeout (the bridge keeps its own deadlines and
    /// stops with the page), a short connect timeout, and no decompression so bytes pass as they are.
    /// </summary>
    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton<CloudBridge>();
        services.AddHttpClient(HttpClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(sp => new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(15),
                AutomaticDecompression = System.Net.DecompressionMethods.None,
                SslOptions = CloudApi.SslOptions(sp),
            });
    }

    private sealed class Outcome
    {
        public int Status;
        public long Bytes;
        public string Error = "";

        /// <summary>The page stopped: 499, the "client closed request" of nginx.</summary>
        public void Cancelled()
        {
            Status = 499;
            Error = "stopped by the user";
        }
    }
}

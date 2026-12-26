using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Options;

namespace Reportman.Designer.Server.Ai;

/// <summary>
/// Whether the cloud answers this installation, for a diagnostics page: the call the account card
/// makes on every page (the profile and credits, <c>api/userprofile/status</c>), which spends nothing.
/// </summary>
public sealed class CloudProbe
{
    public sealed record Result(bool Ok, int? Status, long Ms, string? Error);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ReportmanAiOptions _options;
    private readonly IAiInstallation _installation;

    public CloudProbe(IHttpClientFactory httpClientFactory, IOptions<ReportmanAiOptions> options, IAiInstallation installation)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _installation = installation;
    }

    public async Task<Result> CheckAsync(CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.ApiUrl.TrimEnd('/') + "/"), "api/userprofile/status"))
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation(CloudApi.InstallIdHeader, _installation.InstallId);
            using var reply = await _httpClientFactory.CreateClient(CloudApi.HttpClientName).SendAsync(request, deadline.Token);
            var ok = reply.IsSuccessStatusCode;
            return new Result(ok, (int)reply.StatusCode, watch.ElapsedMilliseconds, ok ? null : "HTTP " + (int)reply.StatusCode);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new Result(false, null, watch.ElapsedMilliseconds, "no answer in " + Timeout.TotalSeconds + " s");
        }
        catch (HttpRequestException ex)
        {
            return new Result(false, null, watch.ElapsedMilliseconds, ex.Message);
        }
    }
}

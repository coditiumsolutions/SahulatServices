using HomeServicesPortal.Helpers;
using HomeServicesPortal.Options;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Streams Orchard media through this site. Refuses to call the CMS when it is unconfigured,
/// and never buffers the whole file.
/// </summary>
public sealed class CmsMediaProxy
{
    public const string HttpClientName = "CmsMedia";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly CmsOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly CmsAvailability _availability;
    private readonly ILogger<CmsMediaProxy> _logger;

    public CmsMediaProxy(
        IHttpClientFactory httpClientFactory,
        IOptions<CmsOptions> options,
        IHostEnvironment environment,
        CmsAvailability availability,
        ILogger<CmsMediaProxy> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _environment = environment;
        _availability = availability;
        _logger = logger;
    }

    public async Task ProxyAsync(HttpContext httpContext, string? path, CancellationToken cancellationToken)
    {
        if (httpContext.Request.QueryString.HasValue || httpContext.Request.Query.Count > 0)
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!CmsMediaRules.TryNormalizePath(path, out var relative))
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var baseUrl = CmsEndpoints.Resolve(_options, _environment.IsDevelopment());
        if (baseUrl is null || _availability.IsDown)
        {
            httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var timeoutSeconds = _options.ClampMediaTimeoutSeconds();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            var encodedPath = string.Join('/', relative.Split('/').Select(Uri.EscapeDataString));
            using var request = new HttpRequestMessage(HttpMethod.Get, "media/" + encodedPath);
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token);

            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode >= 500)
                {
                    _availability.MarkDown(TimeSpan.FromSeconds(_options.ClampFailureCooldownSeconds()));
                }

                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var contentType = CmsMediaRules.NormalizeContentType(response.Content.Headers.ContentType?.MediaType);
            if (contentType is null)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var maxBytes = _options.ClampMediaMaxBytes();
            var length = response.Content.Headers.ContentLength;
            if (length is > 0 && length.Value > maxBytes)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            httpContext.Response.ContentType = contentType;
            httpContext.Response.Headers.CacheControl = "public, max-age=" + _options.ClampMediaCacheSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
            httpContext.Response.Headers.XContentTypeOptions = "nosniff";
            if (length is > 0)
            {
                httpContext.Response.ContentLength = length.Value;
            }

            await using var source = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            var buffer = new byte[16 * 1024];
            long total = 0;
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), timeoutCts.Token);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > maxBytes)
                {
                    _logger.LogWarning("CMS media response exceeded the size limit and was aborted.");
                    httpContext.Abort();
                    return;
                }

                await httpContext.Response.Body.WriteAsync(buffer.AsMemory(0, read), timeoutCts.Token);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _availability.MarkDown(TimeSpan.FromSeconds(_options.ClampFailureCooldownSeconds()));
            _logger.LogWarning(ex, "CMS media proxy timed out.");
            if (!httpContext.Response.HasStarted)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        }
        catch (HttpRequestException ex)
        {
            _availability.MarkDown(TimeSpan.FromSeconds(_options.ClampFailureCooldownSeconds()));
            _logger.LogWarning(ex, "CMS media proxy failed.");
            if (!httpContext.Response.HasStarted)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS media proxy failed.");
            if (!httpContext.Response.HasStarted)
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        }
    }
}

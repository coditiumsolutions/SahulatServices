using System.Net.Http.Headers;
using System.Text.Json;
using HomeServicesPortal.Helpers;
using HomeServicesPortal.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Obtains Orchard Core OpenID access tokens via client_credentials and caches them until near expiry.
/// </summary>
public class CmsAuthService : ICmsAuthService
{
    // Not attached to CmsCacheSignal. A content publish must not force a new OpenID token.
    private const string CacheKey = "cms:orchard:access-token";
    private const int ExpirySafetyMarginSeconds = 60;
    private const int MinimumCacheSeconds = 30;

    // Shared across transient typed-client instances so concurrent requests single-flight the refresh.
    private static readonly SemaphoreSlim RefreshLock = new(1, 1);

    private readonly HttpClient _httpClient;
    private readonly CmsOptions _options;
    private readonly IMemoryCache _cache;
    private readonly IHostEnvironment _environment;
    private readonly CmsAvailability _availability;
    private readonly ILogger<CmsAuthService> _logger;

    public CmsAuthService(
        HttpClient httpClient,
        IOptions<CmsOptions> options,
        IMemoryCache cache,
        IHostEnvironment environment,
        CmsAvailability availability,
        ILogger<CmsAuthService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _cache = cache;
        _environment = environment;
        _availability = availability;
        _logger = logger;
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(CacheKey, out string? cached) && !string.IsNullOrWhiteSpace(cached))
        {
            return cached;
        }

        if (!CanRequestToken() || _availability.IsDown)
        {
            return null;
        }

        await RefreshLock.WaitAsync(cancellationToken);
        try
        {
            if (_cache.TryGetValue(CacheKey, out cached) && !string.IsNullOrWhiteSpace(cached))
            {
                return cached;
            }

            if (_availability.IsDown)
            {
                return null;
            }

            return await RequestAndCacheTokenAsync(cancellationToken);
        }
        finally
        {
            RefreshLock.Release();
        }
    }

    private bool CanRequestToken() =>
        CmsEndpoints.Resolve(_options, _environment.IsDevelopment()) is not null
        && !string.IsNullOrWhiteSpace(_options.ClientId)
        && !string.IsNullOrWhiteSpace(_options.ClientSecret);

    private async Task<string?> RequestAndCacheTokenAsync(CancellationToken cancellationToken)
    {
        if (!CanRequestToken())
        {
            _logger.LogDebug("CMS auth skipped: CMS base URL or client credentials are not configured.");
            return null;
        }

        var tokenPath = string.IsNullOrWhiteSpace(_options.TokenPath) ? "/connect/token" : _options.TokenPath.Trim();
        if (!tokenPath.StartsWith('/'))
        {
            tokenPath = "/" + tokenPath;
        }

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret
        });
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.PostAsync(tokenPath, content, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            MarkDown();
            _logger.LogWarning(ex, "CMS token request timed out.");
            return null;
        }
        catch (HttpRequestException ex)
        {
            MarkDown();
            _logger.LogWarning(ex, "CMS token request failed.");
            return null;
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                MarkDown();
                _logger.LogWarning("CMS token request returned status {StatusCode}.", (int)response.StatusCode);
                _cache.Remove(CacheKey);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            JsonDocument document;
            try
            {
                document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
            catch (JsonException ex)
            {
                MarkDown();
                _logger.LogWarning(ex, "CMS token response was not valid JSON.");
                _cache.Remove(CacheKey);
                return null;
            }

            using (document)
            {
                var root = document.RootElement;
                if (!root.TryGetProperty("access_token", out var accessTokenElement))
                {
                    _logger.LogWarning("CMS token response did not include access_token.");
                    _cache.Remove(CacheKey);
                    return null;
                }

                var accessToken = accessTokenElement.GetString();
                if (string.IsNullOrWhiteSpace(accessToken))
                {
                    _logger.LogWarning("CMS token response contained an empty access_token.");
                    _cache.Remove(CacheKey);
                    return null;
                }

                var expiresIn = 3600;
                if (root.TryGetProperty("expires_in", out var expiresElement)
                    && expiresElement.TryGetInt32(out var parsedExpires)
                    && parsedExpires > 0)
                {
                    expiresIn = parsedExpires;
                }

                var cacheSeconds = expiresIn - ExpirySafetyMarginSeconds;
                if (cacheSeconds < MinimumCacheSeconds)
                {
                    cacheSeconds = MinimumCacheSeconds;
                }

                _cache.Set(
                    CacheKey,
                    accessToken,
                    new MemoryCacheEntryOptions
                    {
                        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(cacheSeconds)
                    });

                _logger.LogInformation(
                    "CMS access token acquired and cached for {CacheSeconds}s (expires_in={ExpiresIn}s).",
                    cacheSeconds,
                    expiresIn);

                return accessToken;
            }
        }
    }

    private void MarkDown() =>
        _availability.MarkDown(TimeSpan.FromSeconds(_options.ClampFailureCooldownSeconds()));
}

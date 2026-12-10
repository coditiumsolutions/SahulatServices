using System.Text.Json;
using System.Text.RegularExpressions;
using HomeServicesPortal.Helpers;
using HomeServicesPortal.Models.Cms;
using HomeServicesPortal.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Loads Orchard menus over GraphQL and caches them by alias.
/// </summary>
public partial class CmsMenuService : ICmsMenuService
{
    private const string CacheKeyPrefix = "cms:menu:";

    private readonly ICmsGraphQlClient _graphQl;
    private readonly IMemoryCache _cache;
    private readonly CmsOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly CmsAvailability _availability;
    private readonly CmsCacheSignal _cacheSignal;
    private readonly ILogger<CmsMenuService> _logger;

    public CmsMenuService(
        ICmsGraphQlClient graphQl,
        IMemoryCache cache,
        IOptions<CmsOptions> options,
        IHostEnvironment environment,
        CmsAvailability availability,
        CmsCacheSignal cacheSignal,
        ILogger<CmsMenuService> logger)
    {
        _graphQl = graphQl;
        _cache = cache;
        _options = options.Value;
        _environment = environment;
        _availability = availability;
        _cacheSignal = cacheSignal;
        _logger = logger;
    }

    public Task<IReadOnlyList<CmsMenuItem>?> GetMainMenuAsync(CancellationToken cancellationToken = default)
    {
        var alias = string.IsNullOrWhiteSpace(_options.MainMenuAlias)
            ? "main-menu"
            : _options.MainMenuAlias.Trim();
        return GetMenuByAliasAsync(alias, cancellationToken);
    }

    public async Task<IReadOnlyList<CmsMenuItem>?> GetMenuByAliasAsync(string alias, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            return null;
        }

        alias = alias.Trim().ToLowerInvariant();
        if (!AliasRegex().IsMatch(alias))
        {
            _logger.LogWarning("CMS menu alias rejected (invalid characters): {Alias}", alias);
            return null;
        }

        var cacheKey = CacheKeyPrefix + alias;
        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<CmsMenuItem>? cached))
        {
            return cached;
        }

        if (CmsEndpoints.Resolve(_options, _environment.IsDevelopment()) is null || _availability.IsDown)
        {
            return null;
        }

        var query = $$"""
            {
              menu(status: PUBLISHED, where: { alias: { alias: "{{alias}}" } }) {
                displayText
                alias { alias }
                menuItemsList {
                  menuItems {
                    ... on LinkMenuItem {
                      displayText
                      linkMenuItem { url }
                    }
                  }
                }
              }
            }
            """;

        var snapshot = _cacheSignal.Capture();
        try
        {
            using var document = await _graphQl.ExecuteAsync(query, cancellationToken);
            if (document is null)
            {
                _logger.LogDebug("CMS menu lookup failed for alias {Alias}: GraphQL returned no document.", alias);
                return null;
            }

            if (!document.RootElement.TryGetProperty("data", out var data)
                || !data.TryGetProperty("menu", out var menus)
                || menus.ValueKind != JsonValueKind.Array
                || menus.GetArrayLength() == 0)
            {
                // Missing page menus are normal; don't warn loudly for every page without a sub-nav.
                _logger.LogDebug("CMS menu not found for alias {Alias}.", alias);
                return null;
            }

            var menu = menus[0];
            if (!menu.TryGetProperty("menuItemsList", out var list)
                || list.ValueKind != JsonValueKind.Object
                || !list.TryGetProperty("menuItems", out var items)
                || items.ValueKind != JsonValueKind.Array)
            {
                _logger.LogDebug("CMS menu {Alias} has no menuItemsList.", alias);
                return null;
            }

            var result = new List<CmsMenuItem>();
            foreach (var item in items.EnumerateArray())
            {
                var text = GetString(item, "displayText");
                string? url = null;
                if (item.TryGetProperty("linkMenuItem", out var link) && link.ValueKind == JsonValueKind.Object)
                {
                    url = GetString(link, "url");
                }

                url = NormalizeUrl(url);
                if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                result.Add(new CmsMenuItem
                {
                    Text = text.Trim(),
                    Url = url,
                    IsSpacerBefore = IsDownloadStyleLink(text, url)
                });
            }

            if (result.Count == 0)
            {
                _logger.LogDebug("CMS menu {Alias} contained no usable link items.", alias);
                return null;
            }

            var spacerSeen = false;
            foreach (var linkItem in result)
            {
                if (!linkItem.IsSpacerBefore)
                {
                    continue;
                }

                if (spacerSeen)
                {
                    linkItem.IsSpacerBefore = false;
                }
                else
                {
                    spacerSeen = true;
                }
            }

            if (!snapshot.IsCurrent(_cacheSignal))
            {
                return result;
            }

            var minutes = _options.CacheDurationMinutes > 0 ? _options.CacheDurationMinutes : 10;
            var entryOptions = new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(minutes)
            };
            entryOptions.AddExpirationToken(snapshot.ChangeToken);
            _cache.Set(cacheKey, (IReadOnlyList<CmsMenuItem>)result, entryOptions);
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS menu lookup failed for alias {Alias}.", alias);
            return null;
        }
    }

    private static bool IsDownloadStyleLink(string text, string url) =>
        text.Contains("download", StringComparison.OrdinalIgnoreCase)
        || url.Contains("DownloadApp", StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        url = url.Trim();
        if (url.StartsWith("~/"))
        {
            url = "/" + url[2..].TrimStart('/');
        }
        else if (url == "~")
        {
            url = "/";
        }

        if (url.Length == 0)
        {
            return "/";
        }

        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith('#')
            || url.StartsWith('/'))
        {
            return url;
        }

        return "/" + url;
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.GetString();
    }

    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex AliasRegex();
}

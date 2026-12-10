using System.Text.Json;
using HomeServicesPortal.Helpers;
using HomeServicesPortal.Models.Cms;
using HomeServicesPortal.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Loads published Orchard pages over GraphQL and caches them for the configured duration.
/// </summary>
public class CmsContentService : ICmsContentService
{
    private readonly ICmsGraphQlClient _graphQl;
    private readonly IMemoryCache _cache;
    private readonly CmsOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly CmsAvailability _availability;
    private readonly CmsCacheSignal _cacheSignal;
    private readonly ILogger<CmsContentService> _logger;

    public CmsContentService(
        ICmsGraphQlClient graphQl,
        IMemoryCache cache,
        IOptions<CmsOptions> options,
        IHostEnvironment environment,
        CmsAvailability availability,
        CmsCacheSignal cacheSignal,
        ILogger<CmsContentService> logger)
    {
        _graphQl = graphQl;
        _cache = cache;
        _options = options.Value;
        _environment = environment;
        _availability = availability;
        _cacheSignal = cacheSignal;
        _logger = logger;
    }

    public async Task<CmsPage?> GetPageByPathAsync(string path, CancellationToken cancellationToken = default)
    {
        var lookup = await LookupPageAsync(path, cancellationToken);
        return lookup.Page;
    }

    public async Task<CmsPageLookup> LookupPageAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return CmsPageLookup.Unavailable;
        }

        path = path.Trim().Trim('/');
        var cacheKey = $"cms:page:{path}";
        if (_cache.TryGetValue(cacheKey, out CmsPage? cached) && cached is not null)
        {
            return new CmsPageLookup(cached, confirmedMissing: false);
        }

        if (CmsEndpoints.Resolve(_options, _environment.IsDevelopment()) is null || _availability.IsDown)
        {
            return CmsPageLookup.Unavailable;
        }

        const string query = """
            {
              page(status: PUBLISHED) {
                contentItemId
                displayText
                path
                shortDescription
                htmlBody { html }
                seoMeta { pageTitle metaDescription }
              }
            }
            """;

        var snapshot = _cacheSignal.Capture();
        try
        {
            using var document = await _graphQl.ExecuteAsync(query, cancellationToken);
            if (document is null)
            {
                _logger.LogDebug("CMS page lookup failed for path {Path}: GraphQL returned no document.", path);
                return CmsPageLookup.Unavailable;
            }

            if (!document.RootElement.TryGetProperty("data", out var data)
                || !data.TryGetProperty("page", out var pagesElement)
                || pagesElement.ValueKind != JsonValueKind.Array)
            {
                _logger.LogWarning("CMS page lookup failed for path {Path}: unexpected GraphQL shape.", path);
                return CmsPageLookup.Unavailable;
            }

            CmsPage? match = null;
            foreach (var item in pagesElement.EnumerateArray())
            {
                var itemPath = GetString(item, "path");
                if (!string.Equals(itemPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var html = item.TryGetProperty("htmlBody", out var htmlBody)
                    && htmlBody.ValueKind == JsonValueKind.Object
                        ? GetString(htmlBody, "html")
                        : null;

                string? metaTitle = null;
                string? metaDescription = null;
                if (item.TryGetProperty("seoMeta", out var seo) && seo.ValueKind == JsonValueKind.Object)
                {
                    metaTitle = GetString(seo, "pageTitle");
                    metaDescription = GetString(seo, "metaDescription");
                }

                var cmsBase = CmsEndpoints.Resolve(_options, _environment.IsDevelopment()) ?? string.Empty;

                match = new CmsPage
                {
                    ContentItemId = GetString(item, "contentItemId") ?? string.Empty,
                    Title = GetString(item, "displayText") ?? path,
                    Path = itemPath ?? path,
                    ShortDescription = GetString(item, "shortDescription"),
                    HtmlBody = CmsHtmlMedia.RewriteToSiteMedia(html, cmsBase),
                    MetaTitle = metaTitle,
                    MetaDescription = metaDescription ?? GetString(item, "shortDescription")
                };
                break;
            }

            if (match is null || string.IsNullOrWhiteSpace(match.HtmlBody))
            {
                _logger.LogDebug("CMS page not found or empty for path {Path}.", path);
                return CmsPageLookup.Missing;
            }

            if (!snapshot.IsCurrent(_cacheSignal))
            {
                return new CmsPageLookup(match, confirmedMissing: false);
            }

            var minutes = _options.CacheDurationMinutes > 0 ? _options.CacheDurationMinutes : 10;
            var entryOptions = new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(minutes)
            };
            entryOptions.AddExpirationToken(snapshot.ChangeToken);
            _cache.Set(cacheKey, match, entryOptions);
            return new CmsPageLookup(match, confirmedMissing: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS page lookup failed for path {Path}.", path);
            return CmsPageLookup.Unavailable;
        }
    }

    private static string? GetString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.GetString();
    }
}

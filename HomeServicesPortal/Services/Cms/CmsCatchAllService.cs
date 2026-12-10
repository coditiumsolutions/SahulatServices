using HomeServicesPortal.Helpers;
using HomeServicesPortal.Models.Cms;
using HomeServicesPortal.Options;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

public sealed class CmsCatchAllService : ICmsCatchAllService
{
    private readonly ICmsContentService _content;
    private readonly CmsNotFoundCache _notFound;
    private readonly CmsAvailability _availability;
    private readonly CmsOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly CmsCacheSignal _cacheSignal;
    private readonly ILogger<CmsCatchAllService> _logger;

    public CmsCatchAllService(
        ICmsContentService content,
        CmsNotFoundCache notFound,
        CmsAvailability availability,
        IOptions<CmsOptions> options,
        IHostEnvironment environment,
        CmsCacheSignal cacheSignal,
        ILogger<CmsCatchAllService> logger)
    {
        _content = content;
        _notFound = notFound;
        _availability = availability;
        _options = options.Value;
        _environment = environment;
        _cacheSignal = cacheSignal;
        _logger = logger;
    }

    public async Task<CmsPage?> ResolvePublishedPageAsync(string? cmsPath, CancellationToken cancellationToken = default)
    {
        if (CmsCatchAllPaths.IsReserved(cmsPath))
        {
            return null;
        }

        var path = cmsPath!.Trim().Trim('/');
        if (_notFound.Contains(path))
        {
            return null;
        }

        if (CmsEndpoints.Resolve(_options, _environment.IsDevelopment()) is null || _availability.IsDown)
        {
            return null;
        }

        var observedGeneration = _cacheSignal.Generation;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.ClampCatchAllTimeoutSeconds()));

        try
        {
            var lookup = await _content.LookupPageAsync(path, timeoutCts.Token);
            if (lookup.Page is not null)
            {
                return lookup.Page;
            }

            if (lookup.ConfirmedMissing)
            {
                _notFound.Remember(path, observedGeneration);
            }

            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _availability.MarkDown(TimeSpan.FromSeconds(_options.ClampFailureCooldownSeconds()));
            _logger.LogWarning(ex, "CMS catch-all timed out for path {Path}.", TrimForLog(path));
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CMS catch-all failed for path {Path}.", TrimForLog(path));
            return null;
        }
    }

    private static string TrimForLog(string path) => path.Length <= 200 ? path : path[..200];
}

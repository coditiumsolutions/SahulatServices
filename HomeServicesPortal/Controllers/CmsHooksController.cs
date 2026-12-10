using System.Text;
using System.Text.Json;
using HomeServicesPortal.Options;
using HomeServicesPortal.Services.Cms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Controllers;

/// <summary>
/// Called by the Sahulat CMS when content is published, unpublished, or deleted.
/// One call drops every CMS-derived cache entry. Outside <c>/api</c> so JWT challenge
/// handlers do not run, and anonymous so cookie auth does not redirect to login.
/// </summary>
[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class CmsHooksController : Controller
{
    public const string HeaderName = "X-Cms-Webhook-Secret";

    private const int MaxNoticeBytes = 2048;

    private static readonly JsonSerializerOptions NoticeJson = new()
    {
        PropertyNameCaseInsensitive = true,
        MaxDepth = 8
    };

    private readonly CmsOptions _options;
    private readonly CmsCacheSignal _cacheSignal;
    private readonly ILogger<CmsHooksController> _logger;

    public CmsHooksController(
        IOptions<CmsOptions> options,
        CmsCacheSignal cacheSignal,
        ILogger<CmsHooksController> logger)
    {
        _options = options.Value;
        _cacheSignal = cacheSignal;
        _logger = logger;
    }

    [HttpPost("/cms-hooks/cache-purge")]
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> CachePurge(CancellationToken cancellationToken)
    {
        var secret = _options.WebhookSecret;
        if (!CmsWebhookSecret.IsConfigured(secret))
        {
            return NotFound();
        }

        if (!Request.Headers.TryGetValue(HeaderName, out var headerValues)
            || headerValues.Count != 1
            || !CmsWebhookSecret.Matches(secret, headerValues.ToString()))
        {
            return Unauthorized();
        }

        var notice = await TryReadNoticeAsync(cancellationToken);
        _cacheSignal.Purge();

        _logger.LogInformation(
            "CMS cache purged. Event={Event} ContentType={ContentType} ContentItemId={ContentItemId}",
            Sanitize(notice?.Event),
            Sanitize(notice?.ContentType),
            Sanitize(notice?.ContentItemId));

        Response.Headers.CacheControl = "no-store";
        return NoContent();
    }

    private async Task<CmsCachePurgeNotice?> TryReadNoticeAsync(CancellationToken cancellationToken)
    {
        if (Request.ContentLength is 0 or > MaxNoticeBytes || !Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            var buffer = new byte[MaxNoticeBytes + 1];
            var read = 0;
            while (read <= MaxNoticeBytes)
            {
                var n = await Request.Body.ReadAsync(buffer.AsMemory(read, buffer.Length - read), cancellationToken);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            if (read == 0 || read > MaxNoticeBytes)
            {
                return null;
            }

            return JsonSerializer.Deserialize<CmsCachePurgeNotice>(buffer.AsSpan(0, read), NoticeJson);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Body is for logging only. Never include it here: it is untrusted, and the
            // secret header must not be written beside a parse failure either.
            _logger.LogInformation("CMS cache purge ignored an unreadable notice body.");
            return null;
        }
    }

    private string? Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var builder = new StringBuilder(Math.Min(value.Length, 80));
        foreach (var c in value.Trim())
        {
            if (builder.Length >= 80)
            {
                break;
            }

            if (!char.IsControl(c))
            {
                builder.Append(c);
            }
        }

        if (builder.Length == 0)
        {
            return null;
        }

        var cleaned = builder.ToString();
        // A notice field that is the secret itself must not reach the log.
        return CmsWebhookSecret.Matches(_options.WebhookSecret, cleaned) ? null : cleaned;
    }

    private sealed class CmsCachePurgeNotice
    {
        public string? ContentType { get; set; }

        public string? ContentItemId { get; set; }

        public string? Event { get; set; }
    }
}

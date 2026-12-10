namespace HomeServicesPortal.Options;

/// <summary>
/// Orchard Core CMS headless API settings (GraphQL + OpenID client credentials).
/// ClientSecret must come from user secrets / environment / Development overrides — not from committed config.
/// An empty <see cref="BaseUrl"/> disables the CMS outside Development. Development falls back to
/// <see cref="DevelopmentBaseUrl"/> so a local Orchard instance still works.
/// </summary>
public class CmsOptions
{
    public const string SectionName = "Cms";

    /// <summary>Absolute CMS origin (http or https, no query). Empty means unconfigured.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Used only when <see cref="BaseUrl"/> is empty and the host is Development.</summary>
    public string DevelopmentBaseUrl { get; set; } = "https://localhost:5001";

    public string GraphQLPath { get; set; } = "/api/graphql";

    public string TokenPath { get; set; } = "/connect/token";

    public string ClientId { get; set; } = "sahulat-mvc-headless";

    /// <summary>OpenID client secret. Bind from user secrets or environment; leave empty in appsettings.json.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>GraphQL and token HTTP timeout. Values outside 1–15 seconds are clamped.</summary>
    public int TimeoutSeconds { get; set; } = 4;

    public int CacheDurationMinutes { get; set; } = 10;

    /// <summary>Orchard Alias of the public website navbar menu (default: main-menu).</summary>
    public string MainMenuAlias { get; set; } = "main-menu";

    /// <summary>Media proxy HTTP timeout. Values outside 1–20 seconds are clamped.</summary>
    public int MediaTimeoutSeconds { get; set; } = 8;

    /// <summary>Maximum proxied media body. Default 8 MiB. Values outside 1–32 MiB are clamped.</summary>
    public long MediaMaxBytes { get; set; } = 8 * 1024 * 1024;

    /// <summary>Cache-Control max-age for a successful media response. Default one day. Clamped to 0–7 days.</summary>
    public int MediaCacheSeconds { get; set; } = 86400;

    /// <summary>Catch-all page lookup timeout. Default 3 seconds. Values outside 1–8 seconds are clamped.</summary>
    public int CatchAllTimeoutSeconds { get; set; } = 3;

    /// <summary>How long a confirmed missing CMS path is remembered. Default 3 minutes. Clamped to 30–600 seconds.</summary>
    public int NegativeCacheSeconds { get; set; } = 180;

    /// <summary>Cap on remembered missing paths. Default 512. Clamped to 32–5000.</summary>
    public int NegativeCacheMaxEntries { get; set; } = 512;

    /// <summary>After a transport failure, skip further CMS calls for this long. Default 30 seconds. Clamped to 5–120.</summary>
    public int FailureCooldownSeconds { get; set; } = 30;

    /// <summary>
    /// Shared secret for <c>POST /cms-hooks/cache-purge</c> (header <c>X-Cms-Webhook-Secret</c>).
    /// Empty disables the endpoint. Bind from the server environment or untracked appsettings — never commit a real value.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    public int ClampTimeoutSeconds() => Math.Clamp(TimeoutSeconds <= 0 ? 4 : TimeoutSeconds, 1, 15);

    public int ClampMediaTimeoutSeconds() => Math.Clamp(MediaTimeoutSeconds <= 0 ? 8 : MediaTimeoutSeconds, 1, 20);

    public long ClampMediaMaxBytes() =>
        Math.Clamp(MediaMaxBytes <= 0 ? 8L * 1024 * 1024 : MediaMaxBytes, 1L * 1024 * 1024, 32L * 1024 * 1024);

    public int ClampMediaCacheSeconds() => Math.Clamp(MediaCacheSeconds < 0 ? 86400 : MediaCacheSeconds, 0, 604800);

    public int ClampCatchAllTimeoutSeconds() => Math.Clamp(CatchAllTimeoutSeconds <= 0 ? 3 : CatchAllTimeoutSeconds, 1, 8);

    public int ClampNegativeCacheSeconds() => Math.Clamp(NegativeCacheSeconds <= 0 ? 180 : NegativeCacheSeconds, 30, 600);

    public int ClampNegativeCacheMaxEntries() => Math.Clamp(NegativeCacheMaxEntries <= 0 ? 512 : NegativeCacheMaxEntries, 32, 5000);

    public int ClampFailureCooldownSeconds() => Math.Clamp(FailureCooldownSeconds <= 0 ? 30 : FailureCooldownSeconds, 5, 120);
}

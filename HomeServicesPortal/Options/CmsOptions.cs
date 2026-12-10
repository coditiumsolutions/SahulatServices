namespace HomeServicesPortal.Options;

/// <summary>
/// Orchard Core CMS headless API settings (GraphQL + OpenID client credentials).
/// ClientSecret must come from user secrets / environment / Development overrides — not from committed config.
/// </summary>
public class CmsOptions
{
    public const string SectionName = "Cms";

    public string BaseUrl { get; set; } = "https://localhost:5001";

    public string GraphQLPath { get; set; } = "/api/graphql";

    public string TokenPath { get; set; } = "/connect/token";

    public string ClientId { get; set; } = "sahulat-mvc-headless";

    /// <summary>OpenID client secret. Bind from user secrets or environment; leave empty in appsettings.json.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 30;

    public int CacheDurationMinutes { get; set; } = 10;

    /// <summary>Orchard Alias of the public website navbar menu (default: main-menu).</summary>
    public string MainMenuAlias { get; set; } = "main-menu";
}

namespace HomeServicesPortal.Helpers;

/// <summary>
/// Paths the CMS catch-all must not hijack (app routes, static roots, APIs).
/// </summary>
public static class CmsCatchAllPaths
{
    private static readonly HashSet<string> ReservedFirstSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin",
        "adminportal",
        "account",
        "api",
        "app",
        "client",
        "client-dashboard",
        "connect",
        "css",
        "dev",
        "favicon.ico",
        "health",
        "home",
        "home-maintenance",
        "hubs",
        "img",
        "js",
        "lib",
        "login",
        "media",
        "property-and-legal-services",
        "provider",
        "provider-dashboard",
        "robots.txt",
        "sitemap.xml",
        "specialized-services",
        "swagger",
        "uploads",
        ".well-known",
    };

    /// <summary>
    /// Dedicated website actions that keep their own views/fallback behavior.
    /// </summary>
    private static readonly HashSet<string> DedicatedCmsRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "about",
        "privacy-policy",
        "terms-and-conditions",
        "delete-account",
    };

    public static bool IsReserved(string? cmsPath)
    {
        if (string.IsNullOrWhiteSpace(cmsPath))
        {
            return true;
        }

        var trimmed = cmsPath.Trim().Trim('/');
        if (trimmed.Length == 0 || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return true;
        }

        if (DedicatedCmsRoutes.Contains(trimmed))
        {
            return true;
        }

        var first = trimmed.Split('/', 2, StringSplitOptions.RemoveEmptyEntries)[0];
        return ReservedFirstSegments.Contains(first);
    }
}

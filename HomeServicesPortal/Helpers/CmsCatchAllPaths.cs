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
        "cms-hooks",
        "connect",
        "css",
        "dev",
        "downloads",
        "error",
        "favicon.ico",
        "health",
        "home",
        "home-maintenance",
        "hubs",
        "img",
        "js",
        "lib",
        "login",
        "logout",
        "manifest.json",
        "media",
        "preferences",
        "property-and-legal-services",
        "provider",
        "provider-dashboard",
        "robots.txt",
        "signup",
        "sitemap.xml",
        "specialized-services",
        "swagger",
        "switch-role",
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
        if (trimmed.Length == 0 || trimmed.Length > 300)
        {
            return true;
        }

        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('\\')
            || trimmed.Contains('%')
            || trimmed.Contains('?')
            || trimmed.Contains('#')
            || trimmed.Contains('\0'))
        {
            return true;
        }

        if (DedicatedCmsRoutes.Contains(trimmed))
        {
            return true;
        }

        var segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return true;
        }

        var first = segments[0];
        if (first.StartsWith('.') || ReservedFirstSegments.Contains(first))
        {
            return true;
        }

        // File-like URLs (static assets, scanner probes) are not Orchard autoroutes.
        var last = segments[^1];
        var dot = last.LastIndexOf('.');
        if (dot > 0 && dot < last.Length - 1)
        {
            return true;
        }

        return false;
    }
}

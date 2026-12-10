namespace HomeServicesPortal.Helpers;

/// <summary>
/// Active class for a public header tab. Matches the hardcoded nav from before the CMS menu:
/// only the real page link is selected. Homepage section anchors (<c>/#services</c>, <c>#contact</c>)
/// are not the Home link, so they stay unselected on <c>/</c>.
/// </summary>
public static class PublicNavActive
{
    public static string Class(string? currentPath, string? href)
    {
        if (string.IsNullOrWhiteSpace(href) || !TryGetLinkPath(href, out var linkPath, out var hasFragment))
        {
            return "";
        }

        var current = NormalizeCurrent(currentPath);
        if (IsHomePath(linkPath))
        {
            // /#services still has path "/", but it is an in-page anchor, not Home.
            return !hasFragment && IsHomePath(current) ? "active" : "";
        }

        return current == linkPath || current.StartsWith(linkPath + "/", StringComparison.Ordinal)
            ? "active"
            : "";
    }

    private static string NormalizeCurrent(string? path)
    {
        var value = (path ?? "/").Trim();
        var hash = value.IndexOf('#');
        if (hash >= 0)
        {
            value = value[..hash];
        }

        var query = value.IndexOf('?');
        if (query >= 0)
        {
            value = value[..query];
        }

        value = value.TrimEnd('/').ToLowerInvariant();
        return value.Length == 0 ? "/" : value;
    }

    private static bool TryGetLinkPath(string href, out string path, out bool hasFragment)
    {
        hasFragment = false;
        path = "/";
        var link = href.Trim();

        if (link.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri))
            {
                return false;
            }

            link = uri.AbsolutePath + uri.Fragment;
        }
        else if (link.StartsWith("~/", StringComparison.Ordinal))
        {
            link = "/" + link[2..];
        }
        else if (link == "~")
        {
            link = "/";
        }

        var hash = link.IndexOf('#');
        if (hash >= 0)
        {
            hasFragment = link.Length > hash + 1;
            link = link[..hash];
        }

        var query = link.IndexOf('?');
        if (query >= 0)
        {
            link = link[..query];
        }

        if (link.Length == 0)
        {
            path = "/";
            return true;
        }

        if (!link.StartsWith('/'))
        {
            link = "/" + link;
        }

        link = link.TrimEnd('/').ToLowerInvariant();
        path = link.Length == 0 ? "/" : link;
        return true;
    }

    private static bool IsHomePath(string path) =>
        path is "/" or "/home" or "/home/index";
}

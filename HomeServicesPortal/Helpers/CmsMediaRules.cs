namespace HomeServicesPortal.Helpers;

/// <summary>
/// Allow-list for the /media proxy: path shape plus response content type.
/// </summary>
public static class CmsMediaRules
{
    public const int MaxPathLength = 512;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".avif", ".bmp", ".ico",
        ".mp4", ".webm", ".mp3", ".wav", ".ogg", ".pdf"
    };

    private static readonly HashSet<string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/jpg", "image/pjpeg", "image/png", "image/gif", "image/webp",
        "image/avif", "image/bmp", "image/x-icon", "image/vnd.microsoft.icon",
        "video/mp4", "video/webm",
        "audio/mpeg", "audio/wav", "audio/ogg", "audio/webm",
        "application/pdf"
    };

    public static bool TryNormalizePath(string? path, out string relative)
    {
        relative = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        path = path.Trim();
        if (path.Length == 0 || path.Length > MaxPathLength)
        {
            return false;
        }

        if (path.Contains("..", StringComparison.Ordinal)
            || path.Contains('\\')
            || path.Contains('?')
            || path.Contains('#')
            || path.Contains('%')
            || path.Contains('\0')
            || path.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (path.StartsWith('/') || path.StartsWith('.'))
        {
            return false;
        }

        foreach (var c in path)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.'))
            {
                return false;
            }
        }

        var segments = path.Split('/');
        if (segments.Length == 0)
        {
            return false;
        }

        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or ".." || segment.StartsWith('.'))
            {
                return false;
            }
        }

        var extension = Path.GetExtension(segments[^1]);
        if (!Extensions.Contains(extension))
        {
            return false;
        }

        relative = path;
        return true;
    }

    /// <summary>
    /// Returns the allow-listed media type (no parameters), or null when the type must not be proxied.
    /// </summary>
    public static string? NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return null;
        }

        var mediaType = contentType.Split(';', 2)[0].Trim();
        if (mediaType.Length == 0 || mediaType.Contains('/') == false)
        {
            return null;
        }

        if (mediaType.Contains('\r') || mediaType.Contains('\n') || mediaType.Contains(' '))
        {
            return null;
        }

        return ContentTypes.Contains(mediaType) ? mediaType.ToLowerInvariant() : null;
    }
}

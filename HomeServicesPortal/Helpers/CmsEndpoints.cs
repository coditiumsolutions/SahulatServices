using HomeServicesPortal.Options;

namespace HomeServicesPortal.Helpers;

/// <summary>
/// Resolves the CMS origin. Non-Development hosts never fall back to localhost.
/// </summary>
public static class CmsEndpoints
{
    public const string DevelopmentFallbackBaseUrl = "https://localhost:5001";

    public static string? Resolve(CmsOptions options, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(options);

        var raw = (options.BaseUrl ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            if (!isDevelopment)
            {
                return null;
            }

            raw = string.IsNullOrWhiteSpace(options.DevelopmentBaseUrl)
                ? DevelopmentFallbackBaseUrl
                : options.DevelopmentBaseUrl.Trim();
        }

        raw = raw.TrimEnd('/');
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            return null;
        }

        if (string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        return raw;
    }
}

using System.Text.RegularExpressions;

namespace HomeServicesPortal.Helpers;

/// <summary>
/// Normalizes Orchard media URLs in CMS HTML so the public website can serve them
/// via its <c>/media</c> proxy (same-origin), instead of pointing at the CMS host.
/// </summary>
public static partial class CmsHtmlMedia
{
    /// <summary>
    /// Converts absolute CMS media URLs to site-relative <c>/media/...</c> paths.
    /// Root-relative <c>/media/...</c> and <c>~/media/...</c> are normalized to <c>/media/...</c>.
    /// </summary>
    public static string? RewriteToSiteMedia(string? html, string cmsBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return html;
        }

        var result = html;

        if (!string.IsNullOrWhiteSpace(cmsBaseUrl))
        {
            var baseUrl = cmsBaseUrl.TrimEnd('/');
            // https://localhost:5001/media/x  →  /media/x
            result = Regex.Replace(
                result,
                $@"(?<attr>\b(?:src|href))\s*=\s*(?<q>['""]){Regex.Escape(baseUrl)}(?<path>/media/[^'""]*)\k<q>",
                "${attr}=${q}${path}${q}",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // ~/media/x → /media/x
        result = TildeMediaRegex().Replace(result, "${attr}=${q}${path}${q}");
        return result;
    }

    [GeneratedRegex(
        @"(?<attr>\b(?:src|href))\s*=\s*(?<q>['""])~(?<path>/media/[^'""]*)\k<q>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TildeMediaRegex();
}

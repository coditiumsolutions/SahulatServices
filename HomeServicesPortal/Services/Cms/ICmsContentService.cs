using HomeServicesPortal.Models.Cms;

namespace HomeServicesPortal.Services.Cms;

public interface ICmsContentService
{
    /// <summary>
    /// Returns a published CMS page by autoroute path (e.g. privacy-policy), or null if unavailable.
    /// </summary>
    Task<CmsPage?> GetPageByPathAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Same lookup as <see cref="GetPageByPathAsync"/>, plus whether the CMS confirmed the path is missing.
    /// </summary>
    Task<CmsPageLookup> LookupPageAsync(string path, CancellationToken cancellationToken = default);
}

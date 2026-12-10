using HomeServicesPortal.Models.Cms;

namespace HomeServicesPortal.Services.Cms;

public interface ICmsCatchAllService
{
    /// <summary>
    /// Resolves a published CMS page for an unknown public URL.
    /// Returns null when the path is reserved, missing, or the CMS is unavailable.
    /// CMS failures return null; a cancelled request still propagates.
    /// </summary>
    Task<CmsPage?> ResolvePublishedPageAsync(string? cmsPath, CancellationToken cancellationToken = default);
}

using HomeServicesPortal.Models.Cms;

namespace HomeServicesPortal.Services.Cms;

public interface ICmsMenuService
{
    /// <summary>
    /// Returns published menu links for the configured main-menu alias, or null when CMS is unavailable / empty
    /// so the view can fall back to hardcoded links.
    /// </summary>
    Task<IReadOnlyList<CmsMenuItem>?> GetMainMenuAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns published menu links for a specific Orchard menu alias (e.g. sahulat-ride-menu),
    /// or null when missing / empty.
    /// </summary>
    Task<IReadOnlyList<CmsMenuItem>?> GetMenuByAliasAsync(string alias, CancellationToken cancellationToken = default);
}

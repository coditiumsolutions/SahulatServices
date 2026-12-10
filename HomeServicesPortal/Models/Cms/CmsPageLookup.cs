namespace HomeServicesPortal.Models.Cms;

/// <summary>
/// Result of a CMS page lookup. <see cref="ConfirmedMissing"/> is true only when the CMS answered and the path is not published.
/// A down or unconfigured CMS is not a confirmed miss, so callers must not cache it as a 404.
/// </summary>
public sealed class CmsPageLookup
{
    public static CmsPageLookup Unavailable { get; } = new(null, confirmedMissing: false);

    public static CmsPageLookup Missing { get; } = new(null, confirmedMissing: true);

    public CmsPageLookup(CmsPage? page, bool confirmedMissing)
    {
        Page = page;
        ConfirmedMissing = page is null && confirmedMissing;
    }

    public CmsPage? Page { get; }

    public bool ConfirmedMissing { get; }
}

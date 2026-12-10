namespace HomeServicesPortal.Models.Cms;

/// <summary>One link from an Orchard CMS menu.</summary>
public class CmsMenuItem
{
    public string Text { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    /// <summary>True when this item should sit after the visual spacer (e.g. Download App).</summary>
    public bool IsSpacerBefore { get; set; }
}

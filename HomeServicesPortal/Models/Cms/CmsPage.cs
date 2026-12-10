namespace HomeServicesPortal.Models.Cms;

/// <summary>Published marketing page retrieved from Orchard Core via GraphQL.</summary>
public class CmsPage
{
    public string ContentItemId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public string? ShortDescription { get; set; }

    public string? HtmlBody { get; set; }

    public string? MetaTitle { get; set; }

    public string? MetaDescription { get; set; }
}

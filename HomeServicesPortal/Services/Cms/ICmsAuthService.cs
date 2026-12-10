namespace HomeServicesPortal.Services.Cms;

public interface ICmsAuthService
{
    /// <summary>
    /// Returns a cached or freshly issued Orchard Core access token, or null if authentication fails.
    /// Callers must not log or persist the returned value.
    /// </summary>
    Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default);
}

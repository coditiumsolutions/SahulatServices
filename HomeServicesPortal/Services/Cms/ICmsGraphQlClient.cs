using System.Text.Json;

namespace HomeServicesPortal.Services.Cms;

public interface ICmsGraphQlClient
{
    /// <summary>
    /// Executes a GraphQL query against Orchard Core.
    /// Returns null on auth/HTTP/parse/GraphQL failure.
    /// Caller owns and must dispose the returned <see cref="JsonDocument"/>.
    /// </summary>
    Task<JsonDocument?> ExecuteAsync(string query, CancellationToken cancellationToken = default);
}

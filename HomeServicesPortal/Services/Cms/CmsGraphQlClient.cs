using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HomeServicesPortal.Helpers;
using HomeServicesPortal.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Authenticated GraphQL client for the Orchard Core CMS headless API.
/// </summary>
public class CmsGraphQlClient : ICmsGraphQlClient
{
    private readonly HttpClient _httpClient;
    private readonly ICmsAuthService _authService;
    private readonly CmsOptions _options;
    private readonly IHostEnvironment _environment;
    private readonly CmsAvailability _availability;
    private readonly ILogger<CmsGraphQlClient> _logger;

    public CmsGraphQlClient(
        HttpClient httpClient,
        ICmsAuthService authService,
        IOptions<CmsOptions> options,
        IHostEnvironment environment,
        CmsAvailability availability,
        ILogger<CmsGraphQlClient> logger)
    {
        _httpClient = httpClient;
        _authService = authService;
        _options = options.Value;
        _environment = environment;
        _availability = availability;
        _logger = logger;
    }

    public async Task<JsonDocument?> ExecuteAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            _logger.LogWarning("CMS GraphQL request skipped: query was empty.");
            return null;
        }

        if (CmsEndpoints.Resolve(_options, _environment.IsDevelopment()) is null || _availability.IsDown)
        {
            return null;
        }

        var accessToken = await _authService.GetAccessTokenAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            _logger.LogDebug("CMS GraphQL request skipped: access token was unavailable.");
            return null;
        }

        var graphQlPath = string.IsNullOrWhiteSpace(_options.GraphQLPath) ? "/api/graphql" : _options.GraphQLPath.Trim();
        if (!graphQlPath.StartsWith('/'))
        {
            graphQlPath = "/" + graphQlPath;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, graphQlPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        accessToken = null;

        var payloadJson = JsonSerializer.Serialize(new { query });
        request.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            MarkDown();
            _logger.LogWarning(ex, "CMS GraphQL request timed out.");
            return null;
        }
        catch (HttpRequestException ex)
        {
            MarkDown();
            _logger.LogWarning(ex, "CMS GraphQL request failed.");
            return null;
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                MarkDown();
                _logger.LogWarning("CMS GraphQL request returned status {StatusCode}.", (int)response.StatusCode);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            JsonDocument document;
            try
            {
                document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
            catch (JsonException ex)
            {
                MarkDown();
                _logger.LogWarning(ex, "CMS GraphQL response was not valid JSON.");
                return null;
            }

            if (document.RootElement.TryGetProperty("errors", out var errorsElement)
                && errorsElement.ValueKind == JsonValueKind.Array
                && errorsElement.GetArrayLength() > 0)
            {
                var messages = new List<string>();
                foreach (var error in errorsElement.EnumerateArray())
                {
                    if (error.TryGetProperty("message", out var messageElement))
                    {
                        var message = messageElement.GetString();
                        if (!string.IsNullOrWhiteSpace(message))
                        {
                            messages.Add(message);
                        }
                    }
                }

                _logger.LogWarning(
                    "CMS GraphQL returned {ErrorCount} error(s): {Messages}",
                    errorsElement.GetArrayLength(),
                    messages.Count > 0 ? string.Join(" | ", messages) : "(no message fields)");

                document.Dispose();
                return null;
            }

            return document;
        }
    }

    private void MarkDown() =>
        _availability.MarkDown(TimeSpan.FromSeconds(_options.ClampFailureCooldownSeconds()));
}

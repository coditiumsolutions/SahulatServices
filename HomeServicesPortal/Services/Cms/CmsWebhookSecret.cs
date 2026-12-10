using System.Security.Cryptography;
using System.Text;

namespace HomeServicesPortal.Services.Cms;

/// <summary>
/// Compares the CMS cache-purge secret without leaking it through timing or logs.
/// </summary>
internal static class CmsWebhookSecret
{
    public static bool IsConfigured(string? secret) => !string.IsNullOrWhiteSpace(secret);

    public static bool Matches(string configured, string provided)
    {
        // Hash both sides so a different length still compares in constant time.
        // CryptographicOperations.FixedTimeEquals rejects unequal lengths.
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configured));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(configuredHash, providedHash);
    }
}

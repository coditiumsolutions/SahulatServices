namespace HomeServicesPortal.Helpers;

/// <summary>
/// Startup and token-signing guard for <c>Jwt:Key</c>. A missing or blank key must fail before any token is signed.
/// </summary>
public static class JwtSigningKey
{
    public const string MissingKeyMessage =
        "Jwt:Key is not configured. Set a non-empty signing key before starting the app.";

    public static string Require(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(MissingKeyMessage);
        }

        return key;
    }
}

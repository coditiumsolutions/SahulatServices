using System.Text.Json;
using HomeServicesPortal.Helpers;
using HomeServicesPortal.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HomeServicesPortal.Tests;

public class JwtSigningKeyTests
{
    private const string PresentKey = "unit-test-signing-key-not-a-secret-0123456789";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_key_fails_before_a_token_is_signed(string? key)
    {
        var error = Assert.Throws<InvalidOperationException>(() => JwtSigningKey.Require(key));
        Assert.Equal(JwtSigningKey.MissingKeyMessage, error.Message);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = key,
                ["Jwt:Issuer"] = "SahulatGharTak",
                ["Jwt:Audience"] = "SahulatGharTakClients"
            })
            .Build();
        var service = new JwtTokenService(configuration);

        var fromService = Assert.Throws<InvalidOperationException>(() => service.CreateToken(1, "Client", "03001234567"));
        Assert.Equal(JwtSigningKey.MissingKeyMessage, fromService.Message);
    }

    [Fact]
    public void Present_key_is_used_unchanged_to_sign_a_token()
    {
        Assert.Same(PresentKey, JwtSigningKey.Require(PresentKey));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = PresentKey,
                ["Jwt:Issuer"] = "SahulatGharTak",
                ["Jwt:Audience"] = "SahulatGharTakClients",
                ["Jwt:ExpiryMinutes"] = "480"
            })
            .Build();
        var service = new JwtTokenService(configuration);

        var token = service.CreateToken(7, "Client", "03001234567");

        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.Equal(2, token.Count(c => c == '.'));
        Assert.DoesNotContain(PresentKey, token, StringComparison.Ordinal);
    }
}

public class ProductionSettingsExampleTests
{
    [Fact]
    public void Example_matches_the_production_shape_and_has_no_secret_material()
    {
        var path = CmsCertificateBypassTests.RepoFile("HomeServicesPortal/appsettings.Production.example.json");
        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "AllowedHosts", "AppConfig", "Cms", "FileStorage", "Firebase", "Jwt", "Logging", "Nominatim", "Notifications", "Otp" },
            root.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());

        var jwt = root.GetProperty("Jwt");
        Assert.Equal("CHANGE_THIS_TO_A_SECURE_KEY_AT_LEAST_32_CHARACTERS_LONG", jwt.GetProperty("Key").GetString());
        Assert.Equal("SahulatGharTak", jwt.GetProperty("Issuer").GetString());
        Assert.Equal("SahulatGharTakClients", jwt.GetProperty("Audience").GetString());
        Assert.Equal(480, jwt.GetProperty("ExpiryMinutes").GetInt32());
        Assert.Equal("*", root.GetProperty("AllowedHosts").GetString());
        Assert.Equal("path/to/firebase-service-account.json", root.GetProperty("Firebase").GetProperty("ServiceAccountPath").GetString());
        Assert.Equal(string.Empty, root.GetProperty("Cms").GetProperty("WebhookSecret").GetString());
        Assert.DoesNotContain("Password=", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", json, StringComparison.Ordinal);

        var gitignore = File.ReadAllText(CmsCertificateBypassTests.RepoFile(".gitignore"));
        Assert.Contains("**/appsettings.Production.json", gitignore, StringComparison.Ordinal);
        Assert.Contains("!**/appsettings.Production.example.json", gitignore, StringComparison.Ordinal);
    }
}

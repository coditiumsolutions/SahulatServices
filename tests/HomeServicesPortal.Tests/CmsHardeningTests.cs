using System.Net;
using System.Text;
using System.Text.Json;
using HomeServicesPortal.Helpers;
using HomeServicesPortal.Models.Cms;
using HomeServicesPortal.Options;
using HomeServicesPortal.Services.Cms;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeServicesPortal.Tests;

public class CmsEndpointTests
{
    [Fact]
    public void Empty_base_url_is_unconfigured_outside_development()
    {
        var resolved = CmsEndpoints.Resolve(new CmsOptions(), isDevelopment: false);

        Assert.Null(resolved);
    }

    [Fact]
    public void Empty_base_url_falls_back_to_localhost_in_development()
    {
        var resolved = CmsEndpoints.Resolve(new CmsOptions(), isDevelopment: true);

        Assert.Equal(CmsEndpoints.DevelopmentFallbackBaseUrl, resolved);
    }

    [Theory]
    [InlineData("https://cms.example")]
    [InlineData("https://cms.example/")]
    [InlineData("http://127.0.0.1:5001")]
    public void Explicit_absolute_http_url_is_kept_in_production(string baseUrl)
    {
        var resolved = CmsEndpoints.Resolve(new CmsOptions { BaseUrl = baseUrl }, isDevelopment: false);

        Assert.Equal(baseUrl.TrimEnd('/'), resolved);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("ftp://cms.example")]
    [InlineData("https://user:secret@cms.example")]
    [InlineData("https://cms.example/cms?x=1")]
    [InlineData("/relative")]
    public void Unsafe_base_urls_are_rejected(string baseUrl)
    {
        var resolved = CmsEndpoints.Resolve(new CmsOptions { BaseUrl = baseUrl }, isDevelopment: false);

        Assert.Null(resolved);
    }

    [Fact]
    public void Timeouts_and_sizes_clamp_to_a_safe_range()
    {
        var options = new CmsOptions
        {
            TimeoutSeconds = 0,
            MediaTimeoutSeconds = 500,
            MediaMaxBytes = long.MaxValue,
            CatchAllTimeoutSeconds = -1,
            NegativeCacheMaxEntries = 1,
            FailureCooldownSeconds = 1
        };

        Assert.Equal(4, options.ClampTimeoutSeconds());
        Assert.Equal(20, options.ClampMediaTimeoutSeconds());
        Assert.Equal(32L * 1024 * 1024, options.ClampMediaMaxBytes());
        Assert.Equal(3, options.ClampCatchAllTimeoutSeconds());
        Assert.Equal(32, options.ClampNegativeCacheMaxEntries());
        Assert.Equal(5, options.ClampFailureCooldownSeconds());
    }
}

public class CmsCatchAllPathTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("api")]
    [InlineData("API/auth/login")]
    [InlineData("swagger/index.html")]
    [InlineData("hubs/location")]
    [InlineData(".well-known/assetlinks.json")]
    [InlineData("app")]
    [InlineData("app/open")]
    [InlineData("admin")]
    [InlineData("Admin/Dashboard")]
    [InlineData("cms-hooks")]
    [InlineData("cms-hooks/cache-purge")]
    [InlineData("client/dashboard")]
    [InlineData("provider/requests")]
    [InlineData("css/site.css")]
    [InlineData("js/site.js")]
    [InlineData("lib/jquery/dist/jquery.js")]
    [InlineData("img/app-logo.png")]
    [InlineData("uploads/providers/a.jpg")]
    [InlineData("downloads/app.apk")]
    [InlineData("favicon.ico")]
    [InlineData("robots.txt")]
    [InlineData("sitemap.xml")]
    [InlineData("manifest.json")]
    [InlineData("login")]
    [InlineData("signup")]
    [InlineData("logout")]
    [InlineData("switch-role")]
    [InlineData("preferences/time-format")]
    [InlineData("about")]
    [InlineData("privacy-policy")]
    [InlineData("media/photo.jpg")]
    [InlineData("../etc/passwd")]
    [InlineData("foo/%2e%2e/secret")]
    [InlineData("wp-login.php")]
    [InlineData("assets/app.js")]
    public void Reserved_paths_never_reach_the_cms(string? path)
    {
        Assert.True(CmsCatchAllPaths.IsReserved(path));
    }

    [Theory]
    [InlineData("about-sahulatghartak")]
    [InlineData("sahulat-ride")]
    [InlineData("help/faq")]
    public void Published_style_paths_are_not_reserved(string path)
    {
        Assert.False(CmsCatchAllPaths.IsReserved(path));
    }
}

public class CmsMediaRuleTests
{
    [Theory]
    [InlineData("photo.jpg")]
    [InlineData("folder/sub/photo.webp")]
    [InlineData("icons/logo_1.png")]
    [InlineData("docs/guide.pdf")]
    public void Safe_media_paths_are_allowed(string path)
    {
        Assert.True(CmsMediaRules.TryNormalizePath(path, out var relative));
        Assert.Equal(path, relative);
    }

    [Theory]
    [InlineData("../secret.jpg")]
    [InlineData("folder/../../secret.png")]
    [InlineData("/etc/passwd.jpg")]
    [InlineData("photo.jpg?download=1")]
    [InlineData("photo.jpg#x")]
    [InlineData("%2e%2e/secret.png")]
    [InlineData("folder\\photo.jpg")]
    [InlineData("page.html")]
    [InlineData("script.svg")]
    [InlineData("file.exe")]
    [InlineData("notes.txt")]
    [InlineData("")]
    [InlineData("photo.jpg/")]
    public void Unsafe_media_paths_are_blocked(string path)
    {
        Assert.False(CmsMediaRules.TryNormalizePath(path, out _));
    }

    [Theory]
    [InlineData("image/jpeg", "image/jpeg")]
    [InlineData("image/jpeg; charset=binary", "image/jpeg")]
    [InlineData("application/pdf", "application/pdf")]
    public void Safe_content_types_are_normalized(string raw, string expected)
    {
        Assert.Equal(expected, CmsMediaRules.NormalizeContentType(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("text/html")]
    [InlineData("image/svg+xml")]
    [InlineData("application/javascript")]
    [InlineData("application/octet-stream")]
    [InlineData("image/jpeg\r\nX-Evil: 1")]
    public void Non_media_content_types_are_blocked(string? raw)
    {
        Assert.Null(CmsMediaRules.NormalizeContentType(raw));
    }
}

public class CmsMediaProxyTests
{
    [Fact]
    public async Task Unconfigured_production_returns_404_without_calling_the_cms()
    {
        var handler = new RecordingHandler();
        var factory = new ClientFactory(handler);
        var availability = new CmsAvailability();
        var proxy = CreateProxy(factory, availability, new CmsOptions(), development: false);
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();

        await proxy.ProxyAsync(http, "photo.jpg", CancellationToken.None);

        Assert.Equal(StatusCodes.Status404NotFound, http.Response.StatusCode);
        Assert.Equal(0, factory.Calls);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Development_localhost_fallback_streams_an_image_with_cache_headers()
    {
        var payload = new byte[] { 1, 2, 3, 4, 5 };
        var handler = new RecordingHandler
        {
            Status = HttpStatusCode.OK,
            Body = payload,
            ContentType = "image/jpeg; charset=binary"
        };
        var factory = new ClientFactory(handler);
        var proxy = CreateProxy(factory, new CmsAvailability(), new CmsOptions { MediaCacheSeconds = 3600 }, development: true);
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();

        await proxy.ProxyAsync(http, "gallery/photo.jpg", CancellationToken.None);

        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
        Assert.Equal("image/jpeg", http.Response.ContentType);
        Assert.Equal("public, max-age=3600", http.Response.Headers.CacheControl.ToString());
        Assert.Equal("nosniff", http.Response.Headers.XContentTypeOptions.ToString());
        Assert.Equal(payload, ((MemoryStream)http.Response.Body).ToArray());
        Assert.Contains("media/gallery/photo.jpg", handler.RequestUri, StringComparison.Ordinal);
        Assert.DoesNotContain("?", handler.RequestUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Query_string_traversal_and_html_do_not_pass_through()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.OK, Body = Encoding.UTF8.GetBytes("<html></html>"), ContentType = "text/html" };
        var factory = new ClientFactory(handler);
        var proxy = CreateProxy(factory, new CmsAvailability(), new CmsOptions { BaseUrl = "https://cms.example" }, development: false);

        var query = new DefaultHttpContext();
        query.Request.QueryString = new QueryString("?download=1");
        query.Response.Body = new MemoryStream();
        await proxy.ProxyAsync(query, "photo.jpg", CancellationToken.None);

        var traversal = new DefaultHttpContext();
        traversal.Response.Body = new MemoryStream();
        await proxy.ProxyAsync(traversal, "../secret.jpg", CancellationToken.None);

        var html = new DefaultHttpContext();
        html.Response.Body = new MemoryStream();
        await proxy.ProxyAsync(html, "photo.jpg", CancellationToken.None);

        Assert.Equal(StatusCodes.Status404NotFound, query.Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, traversal.Response.StatusCode);
        Assert.Equal(StatusCodes.Status404NotFound, html.Response.StatusCode);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, ((MemoryStream)html.Response.Body).Length);
    }

    [Fact]
    public async Task Oversized_content_length_is_rejected_before_the_body_is_read()
    {
        var stream = new BombStream();
        var handler = new RecordingHandler { Status = HttpStatusCode.OK, Stream = stream, ContentType = "image/jpeg", ContentLength = 50_000_000 };
        var factory = new ClientFactory(handler);
        var proxy = CreateProxy(factory, new CmsAvailability(), new CmsOptions { BaseUrl = "https://cms.example", MediaMaxBytes = 1024 * 1024 }, development: false);
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();

        await proxy.ProxyAsync(http, "photo.jpg", CancellationToken.None);

        Assert.Equal(StatusCodes.Status404NotFound, http.Response.StatusCode);
        Assert.Equal(0, stream.Reads);
    }

    [Fact]
    public async Task Upstream_failure_returns_404_and_opens_the_circuit()
    {
        var handler = new RecordingHandler { Throw = new HttpRequestException("cms down") };
        var factory = new ClientFactory(handler);
        var availability = new CmsAvailability();
        var proxy = CreateProxy(factory, availability, new CmsOptions { BaseUrl = "https://cms.example" }, development: false);
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();

        await proxy.ProxyAsync(http, "photo.jpg", CancellationToken.None);
        await proxy.ProxyAsync(http, "photo.jpg", CancellationToken.None);

        Assert.Equal(StatusCodes.Status404NotFound, http.Response.StatusCode);
        Assert.True(availability.IsDown);
        Assert.Equal(1, handler.Calls);
    }

    private static CmsMediaProxy CreateProxy(ClientFactory factory, CmsAvailability availability, CmsOptions options, bool development) =>
        new(
            factory,
            Microsoft.Extensions.Options.Options.Create(options),
            new TestHostEnvironment(development),
            availability,
            NullLogger<CmsMediaProxy>.Instance);
}

public class CmsFailSoftTests
{
    [Fact]
    public async Task Auth_skips_the_network_when_the_cms_is_unconfigured()
    {
        var handler = new RecordingHandler();
        using var http = new HttpClient(handler);
        var service = new CmsAuthService(
            http,
            Microsoft.Extensions.Options.Options.Create(new CmsOptions()),
            new MemoryCache(new MemoryCacheOptions()),
            new TestHostEnvironment(development: false),
            new CmsAvailability(),
            NullLogger<CmsAuthService>.Instance);

        var token = await service.GetAccessTokenAsync();

        Assert.Null(token);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Auth_failure_returns_null_and_backs_off()
    {
        var handler = new RecordingHandler { Throw = new HttpRequestException("down") };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://cms.example/") };
        var availability = new CmsAvailability();
        var service = new CmsAuthService(
            http,
            Microsoft.Extensions.Options.Options.Create(new CmsOptions
            {
                BaseUrl = "https://cms.example",
                ClientId = "client",
                ClientSecret = "secret"
            }),
            new MemoryCache(new MemoryCacheOptions()),
            new TestHostEnvironment(development: false),
            availability,
            NullLogger<CmsAuthService>.Instance);

        Assert.Null(await service.GetAccessTokenAsync());
        Assert.Null(await service.GetAccessTokenAsync());

        Assert.True(availability.IsDown);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task GraphQl_does_not_call_auth_when_unconfigured()
    {
        var auth = new AuthFake();
        var handler = new RecordingHandler();
        using var http = new HttpClient(handler);
        var client = new CmsGraphQlClient(
            http,
            auth,
            Microsoft.Extensions.Options.Options.Create(new CmsOptions()),
            new TestHostEnvironment(development: false),
            new CmsAvailability(),
            NullLogger<CmsGraphQlClient>.Instance);

        var document = await client.ExecuteAsync("{ page { path } }");

        Assert.Null(document);
        Assert.Equal(0, auth.Calls);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Content_lookup_distinguishes_a_confirmed_miss_from_an_outage()
    {
        var graph = new GraphFake
        {
            Next = JsonDocument.Parse("""{"data":{"page":[]}}""")
        };
        var service = new CmsContentService(
            graph,
            new MemoryCache(new MemoryCacheOptions()),
            Microsoft.Extensions.Options.Options.Create(new CmsOptions { BaseUrl = "https://cms.example" }),
            new TestHostEnvironment(development: false),
            new CmsAvailability(),
            new CmsCacheSignal(),
            NullLogger<CmsContentService>.Instance);

        var missing = await service.LookupPageAsync("missing-page");
        Assert.Null(missing.Page);
        Assert.True(missing.ConfirmedMissing);

        graph.Next = null;
        var down = await service.LookupPageAsync("other-page");
        Assert.Null(down.Page);
        Assert.False(down.ConfirmedMissing);
    }

    [Fact]
    public async Task Content_and_menu_skip_graphql_when_unconfigured()
    {
        var graph = new GraphFake();
        var options = Microsoft.Extensions.Options.Options.Create(new CmsOptions());
        var env = new TestHostEnvironment(development: false);
        var availability = new CmsAvailability();
        var content = new CmsContentService(graph, new MemoryCache(new MemoryCacheOptions()), options, env, availability, new CmsCacheSignal(), NullLogger<CmsContentService>.Instance);
        var menu = new CmsMenuService(graph, new MemoryCache(new MemoryCacheOptions()), options, env, availability, new CmsCacheSignal(), NullLogger<CmsMenuService>.Instance);

        Assert.Null(await content.GetPageByPathAsync("about"));
        Assert.Null(await menu.GetMainMenuAsync());
        Assert.Equal(0, graph.Calls);
    }

    [Fact]
    public async Task Catch_all_does_not_call_the_cms_for_reserved_or_unconfigured_paths()
    {
        var content = new ContentFake();
        var service = CreateCatchAll(content, new CmsOptions(), development: false);

        Assert.Null(await service.ResolvePublishedPageAsync("api/auth/login"));
        Assert.Null(await service.ResolvePublishedPageAsync("swagger"));
        Assert.Null(await service.ResolvePublishedPageAsync(".well-known/assetlinks.json"));
        Assert.Null(await service.ResolvePublishedPageAsync("some-cms-page"));
        Assert.Equal(0, content.Calls);
    }

    [Fact]
    public async Task Catch_all_caches_confirmed_misses_and_not_outages()
    {
        var content = new ContentFake { Result = CmsPageLookup.Missing };
        var service = CreateCatchAll(content, new CmsOptions { BaseUrl = "https://cms.example", NegativeCacheSeconds = 60, NegativeCacheMaxEntries = 32 }, development: false);

        Assert.Null(await service.ResolvePublishedPageAsync("missing-page"));
        Assert.Null(await service.ResolvePublishedPageAsync("missing-page"));
        Assert.Equal(1, content.Calls);

        content.Result = CmsPageLookup.Unavailable;
        Assert.Null(await service.ResolvePublishedPageAsync("temporary"));
        Assert.Null(await service.ResolvePublishedPageAsync("temporary"));
        Assert.Equal(3, content.Calls);
    }

    [Fact]
    public async Task Catch_all_returns_null_when_the_lookup_times_out()
    {
        var content = new ContentFake
        {
            OnLookup = async (_, cancellationToken) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                return CmsPageLookup.Missing;
            }
        };
        var service = CreateCatchAll(
            content,
            new CmsOptions { BaseUrl = "https://cms.example", CatchAllTimeoutSeconds = 1, FailureCooldownSeconds = 30 },
            development: false);

        var page = await service.ResolvePublishedPageAsync("slow-page");

        Assert.Null(page);
    }

    [Fact]
    public async Task Not_found_cache_is_capped_and_expires()
    {
        using var capped = new CmsNotFoundCache(maxEntries: 4, ttl: TimeSpan.FromMinutes(5));
        for (var i = 0; i < 20; i++)
        {
            capped.Remember("page-" + i);
        }

        Assert.Equal(4, capped.Count);
        Assert.True(capped.Contains("page-0"));
        Assert.False(capped.Contains("page-10"));

        using var expiring = new CmsNotFoundCache(maxEntries: 8, ttl: TimeSpan.FromMilliseconds(50));
        expiring.Remember("soon-gone");
        Assert.True(expiring.Contains("soon-gone"));
        await Task.Delay(200);
        Assert.False(expiring.Contains("soon-gone"));
    }

    private static CmsCatchAllService CreateCatchAll(ContentFake content, CmsOptions options, bool development)
    {
        var signal = new CmsCacheSignal();
        return new CmsCatchAllService(
            content,
            new CmsNotFoundCache(Microsoft.Extensions.Options.Options.Create(options), signal),
            new CmsAvailability(),
            Microsoft.Extensions.Options.Options.Create(options),
            new TestHostEnvironment(development),
            signal,
            NullLogger<CmsCatchAllService>.Instance);
    }

    private sealed class AuthFake : ICmsAuthService
    {
        public int Calls { get; private set; }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<string?>("token");
        }
    }

    private sealed class GraphFake : ICmsGraphQlClient
    {
        public int Calls { get; private set; }
        public JsonDocument? Next { get; set; }

        public Task<JsonDocument?> ExecuteAsync(string query, CancellationToken cancellationToken = default)
        {
            Calls++;
            var document = Next;
            Next = null;
            return Task.FromResult(document);
        }
    }

    private sealed class ContentFake : ICmsContentService
    {
        public int Calls { get; private set; }
        public CmsPageLookup Result { get; set; } = CmsPageLookup.Unavailable;
        public Func<string, CancellationToken, Task<CmsPageLookup>>? OnLookup { get; set; }

        public async Task<CmsPage?> GetPageByPathAsync(string path, CancellationToken cancellationToken = default)
        {
            var lookup = await LookupPageAsync(path, cancellationToken);
            return lookup.Page;
        }

        public Task<CmsPageLookup> LookupPageAsync(string path, CancellationToken cancellationToken = default)
        {
            Calls++;
            return OnLookup is null ? Task.FromResult(Result) : OnLookup(path, cancellationToken);
        }
    }
}

public class CmsCertificateBypassTests
{
    [Fact]
    public void Media_proxy_accepts_any_certificate_only_inside_the_development_guard()
    {
        var program = File.ReadAllText(RepoFile("HomeServicesPortal/Program.cs"));
        const string marker = "DangerousAcceptAnyServerCertificateValidator";
        var index = program.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(index > 0);
        Assert.Equal(index, program.LastIndexOf(marker, StringComparison.Ordinal));
        var window = program[Math.Max(0, index - 350)..index];
        Assert.Contains("if (isDevelopment)", window, StringComparison.Ordinal);
    }

    internal static string RepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Could not find {relative} from {AppContext.BaseDirectory}.");
    }
}

sealed class TestHostEnvironment : IHostEnvironment
{
    public TestHostEnvironment(bool development)
    {
        EnvironmentName = development ? Environments.Development : Environments.Production;
    }

    public string EnvironmentName { get; set; }
    public string ApplicationName { get; set; } = "tests";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}

sealed class ClientFactory : IHttpClientFactory
{
    private readonly HttpClient _client;

    public ClientFactory(HttpMessageHandler handler)
    {
        _client = new HttpClient(handler) { BaseAddress = new Uri("https://cms.test/") };
    }

    public int Calls { get; private set; }

    public HttpClient CreateClient(string name)
    {
        Calls++;
        return _client;
    }
}

sealed class RecordingHandler : HttpMessageHandler
{
    public int Calls { get; private set; }
    public Exception? Throw { get; set; }
    public HttpStatusCode Status { get; set; } = HttpStatusCode.NotFound;
    public byte[] Body { get; set; } = Array.Empty<byte>();
    public Stream? Stream { get; set; }
    public string? ContentType { get; set; }
    public long? ContentLength { get; set; }
    public string? RequestUri { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        RequestUri = request.RequestUri?.ToString();
        if (Throw != null)
        {
            throw Throw;
        }

        var response = new HttpResponseMessage(Status);
        if (Stream != null)
        {
            response.Content = new StreamContent(Stream);
        }
        else if (Body.Length > 0 || ContentType != null)
        {
            response.Content = new ByteArrayContent(Body);
        }

        if (response.Content != null && ContentType != null)
        {
            response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(ContentType);
        }

        if (response.Content != null && ContentLength.HasValue)
        {
            response.Content.Headers.ContentLength = ContentLength;
        }

        return Task.FromResult(response);
    }
}

sealed class BombStream : Stream
{
    public int Reads { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("body was read");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Reads++;
        throw new InvalidOperationException("body was read");
    }
}

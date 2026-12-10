using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using HomeServicesPortal.Controllers;
using HomeServicesPortal.Models.Cms;
using HomeServicesPortal.Options;
using HomeServicesPortal.Services.Cms;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeServicesPortal.Tests;

public class CmsCachePurgeTests
{
    private const string ConfiguredValue = "purge-hook-value";

    [Fact]
    public void Configured_value_match_is_exact_and_ignores_length_differences()
    {
        Assert.True(CmsWebhookSecret.Matches(ConfiguredValue, ConfiguredValue));
        Assert.False(CmsWebhookSecret.Matches(ConfiguredValue, ConfiguredValue + "-x"));
        Assert.False(CmsWebhookSecret.Matches(ConfiguredValue, "webhook-secret-do-not-lo"));
        Assert.False(CmsWebhookSecret.Matches(ConfiguredValue, ""));
        Assert.False(CmsWebhookSecret.IsConfigured("  "));
    }

    [Fact]
    public void Endpoint_is_anonymous_and_exempt_from_antiforgery()
    {
        var method = typeof(CmsHooksController).GetMethod(nameof(CmsHooksController.CachePurge));
        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>());
        Assert.NotNull(method.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(typeof(CmsHooksController).GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>());
        Assert.NotNull(typeof(CmsHooksController).GetCustomAttribute<AllowAnonymousAttribute>());

        var route = method.GetCustomAttribute<HttpPostAttribute>();
        Assert.Equal("/cms-hooks/cache-purge", route?.Template);
        Assert.DoesNotContain("/api", route?.Template, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Empty_secret_disables_the_endpoint(string? secret)
    {
        var signal = new CmsCacheSignal();
        var controller = CreateController(secret, signal);

        var result = await controller.CachePurge(CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
        Assert.Equal(0, signal.Generation);
    }

    [Fact]
    public async Task Wrong_or_missing_secret_returns_401_and_does_not_purge()
    {
        var signal = new CmsCacheSignal();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var content = CreateContent(cache, signal, htmlForCall: _ => "<p>v1</p>");
        Assert.Equal("<p>v1</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);

        var missing = CreateController(ConfiguredValue, signal);
        Assert.IsType<UnauthorizedResult>(await missing.CachePurge(CancellationToken.None));

        var wrong = CreateController(ConfiguredValue, signal);
        wrong.Request.Headers[CmsHooksController.HeaderName] = "not-the-secret";
        Assert.IsType<UnauthorizedResult>(await wrong.CachePurge(CancellationToken.None));

        var doubled = CreateController(ConfiguredValue, signal);
        doubled.Request.Headers.Append(CmsHooksController.HeaderName, ConfiguredValue);
        doubled.Request.Headers.Append(CmsHooksController.HeaderName, ConfiguredValue);
        Assert.IsType<UnauthorizedResult>(await doubled.CachePurge(CancellationToken.None));

        Assert.Equal(0, signal.Generation);
        Assert.Equal("<p>v1</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);
        Assert.Equal(1, content.GraphCalls);
    }

    [Fact]
    public async Task Matching_secret_returns_204_and_refetches_pages_menus_and_misses()
    {
        var signal = new CmsCacheSignal();
        var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set("cms:orchard:access-token", "keep-me", TimeSpan.FromMinutes(10));
        cache.Set("home-public-stats", 7, TimeSpan.FromMinutes(10));

        var content = CreateContent(cache, signal, htmlForCall: call => call == 1 ? "<p>v1</p>" : "<p>v2</p>");
        var menu = CreateMenu(cache, signal, call => call == 1 ? "Home" : "Updated");
        var notFound = new CmsNotFoundCache(maxEntries: 8, ttl: TimeSpan.FromMinutes(5), signal);
        var catchAll = CreateCatchAll(new MissingThenStayMissing(), notFound, signal);

        Assert.Equal("<p>v1</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);
        Assert.Equal("<p>v1</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);
        Assert.Equal("Home", (await menu.GetMainMenuAsync())![0].Text);
        Assert.Equal("Home", (await menu.GetMainMenuAsync())![0].Text);
        Assert.Null(await catchAll.ResolvePublishedPageAsync("gone-page"));
        Assert.Null(await catchAll.ResolvePublishedPageAsync("gone-page"));
        Assert.Equal(1, content.GraphCalls);
        Assert.Equal(1, menu.GraphCalls);
        Assert.Equal(1, catchAll.Calls);
        Assert.True(notFound.Contains("gone-page"));

        var logger = new CollectingLogger<CmsHooksController>();
        var controller = CreateController(ConfiguredValue, signal, logger);
        controller.Request.Headers[CmsHooksController.HeaderName] = ConfiguredValue;
        var body = """{"event":"published","contentType":"Page","contentItemId":"4abc"}""";
        var bytes = Encoding.UTF8.GetBytes(body);
        controller.Request.ContentType = "application/json";
        controller.Request.Body = new MemoryStream(bytes);
        controller.Request.ContentLength = bytes.Length;

        var result = await controller.CachePurge(CancellationToken.None);

        var noContent = Assert.IsType<NoContentResult>(result);
        Assert.Equal((int)HttpStatusCode.NoContent, noContent.StatusCode);
        Assert.Equal("no-store", controller.Response.Headers.CacheControl.ToString());
        Assert.Equal(1, signal.Generation);
        var logged = string.Join("\n", logger.Messages);
        Assert.Contains("published", logged, StringComparison.Ordinal);
        Assert.Contains("Page", logged, StringComparison.Ordinal);
        Assert.Contains("4abc", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(ConfiguredValue, logged, StringComparison.Ordinal);

        Assert.False(notFound.Contains("gone-page"));
        // Token eviction callbacks run on the thread pool. The entry is already invisible;
        // the capped counter catches up once those callbacks finish.
        var countDeadline = DateTime.UtcNow.AddSeconds(2);
        while (notFound.Count != 0 && DateTime.UtcNow < countDeadline)
        {
            await Task.Delay(20);
        }

        Assert.Equal(0, notFound.Count);
        Assert.Equal("keep-me", cache.Get<string>("cms:orchard:access-token"));
        Assert.Equal(7, cache.Get<int>("home-public-stats"));

        Assert.Equal("<p>v2</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);
        Assert.Equal("Updated", (await menu.GetMainMenuAsync())![0].Text);
        Assert.Null(await catchAll.ResolvePublishedPageAsync("gone-page"));
        Assert.Equal(2, content.GraphCalls);
        Assert.Equal(2, menu.GraphCalls);
        Assert.Equal(2, catchAll.Calls);

        var again = CreateController(ConfiguredValue, signal);
        again.Request.Headers[CmsHooksController.HeaderName] = ConfiguredValue;
        Assert.IsType<NoContentResult>(await again.CachePurge(CancellationToken.None));
        Assert.Equal(2, signal.Generation);
    }

    [Fact]
    public async Task Notice_field_equal_to_the_secret_is_not_logged()
    {
        var signal = new CmsCacheSignal();
        var logger = new CollectingLogger<CmsHooksController>();
        var controller = CreateController(ConfiguredValue, signal, logger);
        controller.Request.Headers[CmsHooksController.HeaderName] = ConfiguredValue;
        var body = "{\"event\":\"" + ConfiguredValue + "\",\"contentType\":\"Page\",\"contentItemId\":\"1\"}";
        var bytes = Encoding.UTF8.GetBytes(body);
        controller.Request.ContentType = "application/json";
        controller.Request.Body = new MemoryStream(bytes);
        controller.Request.ContentLength = bytes.Length;

        Assert.IsType<NoContentResult>(await controller.CachePurge(CancellationToken.None));

        var logged = string.Join("\n", logger.Messages);
        Assert.DoesNotContain(ConfiguredValue, logged, StringComparison.Ordinal);
        Assert.Contains("Page", logged, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Purge_during_a_lookup_does_not_keep_the_stale_page_or_miss()
    {
        var signal = new CmsCacheSignal();
        var cache = new MemoryCache(new MemoryCacheOptions());
        var content = CreateContent(cache, signal, htmlForCall: call =>
        {
            if (call == 1)
            {
                signal.Purge();
                return "<p>stale</p>";
            }

            return "<p>fresh</p>";
        });

        Assert.Equal("<p>stale</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);
        Assert.Equal("<p>fresh</p>", (await content.LookupPageAsync("about-us")).Page!.HtmlBody);
        Assert.Equal(2, content.GraphCalls);

        var notFound = new CmsNotFoundCache(maxEntries: 8, ttl: TimeSpan.FromMinutes(5), signal);
        var catchAll = CreateCatchAll(new PurgeOnLookup(signal), notFound, signal);
        Assert.Null(await catchAll.ResolvePublishedPageAsync("brand-new"));
        Assert.False(notFound.Contains("brand-new"));
        Assert.Null(await catchAll.ResolvePublishedPageAsync("brand-new"));
        Assert.Equal(2, catchAll.Calls);
    }

    private static CountingContent CreateContent(IMemoryCache cache, CmsCacheSignal signal, Func<int, string> htmlForCall)
    {
        var graph = new SequenceGraph(call => PageJson("about-us", htmlForCall(call)));
        var service = new CmsContentService(
            graph,
            cache,
            Microsoft.Extensions.Options.Options.Create(new CmsOptions { BaseUrl = "https://cms.example" }),
            new TestHostEnvironment(development: false),
            new CmsAvailability(),
            signal,
            NullLogger<CmsContentService>.Instance);
        return new CountingContent(service, graph);
    }

    private static CountingMenu CreateMenu(IMemoryCache cache, CmsCacheSignal signal, Func<int, string> textForCall)
    {
        var graph = new SequenceGraph(call => MenuJson(textForCall(call)));
        var service = new CmsMenuService(
            graph,
            cache,
            Microsoft.Extensions.Options.Options.Create(new CmsOptions { BaseUrl = "https://cms.example" }),
            new TestHostEnvironment(development: false),
            new CmsAvailability(),
            signal,
            NullLogger<CmsMenuService>.Instance);
        return new CountingMenu(service, graph);
    }

    private static CatchAllProbe CreateCatchAll(ICmsContentService content, CmsNotFoundCache notFound, CmsCacheSignal signal) =>
        new(
            new CmsCatchAllService(
                content,
                notFound,
                new CmsAvailability(),
                Microsoft.Extensions.Options.Options.Create(new CmsOptions
                {
                    BaseUrl = "https://cms.example",
                    NegativeCacheSeconds = 60,
                    NegativeCacheMaxEntries = 32
                }),
                new TestHostEnvironment(development: false),
                signal,
                NullLogger<CmsCatchAllService>.Instance),
            content);

    private static CmsHooksController CreateController(string? secret, CmsCacheSignal signal, ILogger<CmsHooksController>? logger = null)
    {
        var controller = new CmsHooksController(
            Microsoft.Extensions.Options.Options.Create(new CmsOptions { WebhookSecret = secret ?? string.Empty }),
            signal,
            logger ?? NullLogger<CmsHooksController>.Instance);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private static string PageJson(string path, string html) =>
        JsonSerializer.Serialize(new
        {
            data = new
            {
                page = new[]
                {
                    new
                    {
                        contentItemId = "item-1",
                        displayText = "About",
                        path,
                        shortDescription = "short",
                        htmlBody = new { html },
                        seoMeta = new { pageTitle = "About", metaDescription = "short" }
                    }
                }
            }
        });

    private static string MenuJson(string text) =>
        JsonSerializer.Serialize(new
        {
            data = new
            {
                menu = new[]
                {
                    new
                    {
                        displayText = "Main",
                        alias = new { alias = "main-menu" },
                        menuItemsList = new
                        {
                            menuItems = new[]
                            {
                                new { displayText = text, linkMenuItem = new { url = "/" } }
                            }
                        }
                    }
                }
            }
        });

    private sealed class SequenceGraph : ICmsGraphQlClient
    {
        private readonly Func<int, string> _json;
        public int Calls { get; private set; }

        public SequenceGraph(Func<int, string> json) => _json = json;

        public Task<JsonDocument?> ExecuteAsync(string query, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<JsonDocument?>(JsonDocument.Parse(_json(Calls)));
        }
    }

    private sealed class CountingContent
    {
        private readonly CmsContentService _service;
        private readonly SequenceGraph _graph;

        public CountingContent(CmsContentService service, SequenceGraph graph)
        {
            _service = service;
            _graph = graph;
        }

        public int GraphCalls => _graph.Calls;

        public Task<CmsPageLookup> LookupPageAsync(string path) => _service.LookupPageAsync(path);
    }

    private sealed class CountingMenu
    {
        private readonly CmsMenuService _service;
        private readonly SequenceGraph _graph;

        public CountingMenu(CmsMenuService service, SequenceGraph graph)
        {
            _service = service;
            _graph = graph;
        }

        public int GraphCalls => _graph.Calls;

        public Task<IReadOnlyList<CmsMenuItem>?> GetMainMenuAsync() => _service.GetMainMenuAsync();
    }

    private sealed class CatchAllProbe
    {
        private readonly CmsCatchAllService _service;
        private readonly ICmsContentService _content;

        public CatchAllProbe(CmsCatchAllService service, ICmsContentService content)
        {
            _service = service;
            _content = content;
        }

        public int Calls => _content switch
        {
            MissingThenStayMissing missing => missing.Calls,
            PurgeOnLookup purge => purge.Calls,
            _ => throw new InvalidOperationException("Unexpected content fake.")
        };

        public Task<CmsPage?> ResolvePublishedPageAsync(string path) => _service.ResolvePublishedPageAsync(path);
    }

    private sealed class MissingThenStayMissing : ICmsContentService
    {
        public int Calls { get; private set; }

        public async Task<CmsPage?> GetPageByPathAsync(string path, CancellationToken cancellationToken = default) =>
            (await LookupPageAsync(path, cancellationToken)).Page;

        public Task<CmsPageLookup> LookupPageAsync(string path, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(CmsPageLookup.Missing);
        }
    }

    private sealed class PurgeOnLookup : ICmsContentService
    {
        private readonly CmsCacheSignal _signal;

        public PurgeOnLookup(CmsCacheSignal signal) => _signal = signal;

        public int Calls { get; private set; }

        public async Task<CmsPage?> GetPageByPathAsync(string path, CancellationToken cancellationToken = default) =>
            (await LookupPageAsync(path, cancellationToken)).Page;

        public Task<CmsPageLookup> LookupPageAsync(string path, CancellationToken cancellationToken = default)
        {
            Calls++;
            _signal.Purge();
            return Task.FromResult(CmsPageLookup.Missing);
        }
    }

    private sealed class CollectingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose()
            {
            }
        }
    }
}

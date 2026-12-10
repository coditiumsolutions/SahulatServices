using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using HomeServicesPortal.Data;
using HomeServicesPortal.Helpers;
// using HomeServicesPortal.Infrastructure; // DevSqlTunnelBootstrap disabled
using HomeServicesPortal.Hubs;
using HomeServicesPortal.Interfaces;
using HomeServicesPortal.Mappings;
using HomeServicesPortal.Middleware;
using HomeServicesPortal.Models.Api;
using HomeServicesPortal.Options;
using HomeServicesPortal.Repositories;
using HomeServicesPortal.Services;
using HomeServicesPortal.Services.Cms;

var builder = WebApplication.CreateBuilder(args);

// Hostinger SSH SQL tunnel (localhost:11433 -> root@93.127.199.220:1433) is no longer used.
// App now connects directly to the live SQL Server (see ConnectionStrings:DefaultConnection).
// if (builder.Environment.IsDevelopment())
// {
//     DevSqlTunnelBootstrap.EnsureStarted(
//         builder.Configuration,
//         builder.Environment,
//         LoggerFactory.Create(b => b.AddConsole()).CreateLogger("DevSqlTunnel"));
// }

// Add services to the container.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
var isDevelopment = builder.Environment.IsDevelopment();

void ConfigureSqlServer(DbContextOptionsBuilder options) =>
    options.UseSqlServer(connectionString, sql =>
    {
        if (isDevelopment)
        {
            sql.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(3),
                errorNumbersToAdd: null);
        }
    });

static void ConfigureCmsApiClient(HttpClient client, CmsOptions opts, bool isDevelopment)
{
    var baseUrl = CmsEndpoints.Resolve(opts, isDevelopment);
    if (baseUrl is not null)
    {
        client.BaseAddress = new Uri(baseUrl + "/");
    }

    client.Timeout = TimeSpan.FromSeconds(opts.ClampTimeoutSeconds());
}

builder.Services.AddDbContext<SahulatAppDbContext>(ConfigureSqlServer);
builder.Services.AddDbContext<AppDbContext>(ConfigureSqlServer);

builder.Services.AddAutoMapper(typeof(AuthMappingProfile));

builder.Services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IServiceService, ServiceService>();
builder.Services.AddScoped<IServiceCategoryService, ServiceCategoryService>();
builder.Services.AddScoped<IServiceTitleService, ServiceTitleService>();
builder.Services.AddScoped<IServiceCatalogService, ServiceCatalogService>();
builder.Services.AddScoped<IServiceProviderService, ServiceProviderService>();
builder.Services.AddScoped<IProviderCategoryService, ProviderCategoryService>();
builder.Services.AddScoped<IProviderZoneService, ProviderZoneService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<IServicePillarService, ServicePillarService>();
builder.Services.AddHttpClient<IIndexNowService, IndexNowService>(client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHostedService<IndexNowStartupSubmitter>();
builder.Services.AddScoped<IProviderServiceTitleService, ProviderServiceTitleService>();
builder.Services.AddScoped<IProviderAvailabilityService, ProviderAvailabilityService>();
builder.Services.AddScoped<IProviderDetailService, ProviderDetailService>();
builder.Services.AddScoped<IClientDetailService, ClientDetailService>();
builder.Services.AddScoped<IGenderSyncService, GenderSyncService>();
builder.Services.AddScoped<IClientAddressService, ClientAddressService>();
builder.Services.AddScoped<ICustomerServiceRequestService, CustomerServiceRequestService>();
builder.Services.AddScoped<IAdminNotificationService, AdminNotificationService>();
builder.Services.AddScoped<IServiceBookingApiService, ServiceBookingApiService>();
builder.Services.AddScoped<IProviderDocumentService, ProviderDocumentService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IServiceRequestService, ServiceRequestService>();
builder.Services.AddScoped<IProviderQuoteService, ProviderQuoteService>();
builder.Services.AddScoped<IBookingService, BookingService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<ICommissionRuleService, CommissionRuleService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.Configure<FirebaseOptions>(builder.Configuration.GetSection(FirebaseOptions.SectionName));
builder.Services.Configure<AppConfigOptions>(builder.Configuration.GetSection(AppConfigOptions.SectionName));
builder.Services.Configure<NotificationOptions>(builder.Configuration.GetSection(NotificationOptions.SectionName));
builder.Services.AddScoped<IBookingPushNotifier, BookingPushNotifier>();
builder.Services.AddScoped<IAppVersionPolicyService, AppVersionPolicyService>();
builder.Services.AddScoped<IUpdateBlockReleaseService, UpdateBlockReleaseService>();
builder.Services.AddHttpClient<IStoreVersionChecker, StoreVersionChecker>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.Configure<OtpOptions>(builder.Configuration.GetSection(OtpOptions.SectionName));
builder.Services.Configure<FileStorageOptions>(builder.Configuration.GetSection(FileStorageOptions.SectionName));
builder.Services.Configure<CmsOptions>(builder.Configuration.GetSection(CmsOptions.SectionName));
builder.Services.AddSingleton<CmsAvailability>();
builder.Services.AddSingleton<CmsCacheSignal>();
builder.Services.AddSingleton<CmsNotFoundCache>();
builder.Services.AddHttpClient<ICmsAuthService, CmsAuthService>((sp, client) =>
    ConfigureCmsApiClient(client, sp.GetRequiredService<IOptions<CmsOptions>>().Value, isDevelopment));
builder.Services.AddHttpClient<ICmsGraphQlClient, CmsGraphQlClient>((sp, client) =>
    ConfigureCmsApiClient(client, sp.GetRequiredService<IOptions<CmsOptions>>().Value, isDevelopment));
// Proxies Orchard /media assets onto this site so CMS HTML image paths keep working.
// The development certificate bypass is Development-only. Production keeps normal TLS validation.
var cmsMediaClient = builder.Services.AddHttpClient(CmsMediaProxy.HttpClientName, (sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<CmsOptions>>().Value;
    var baseUrl = CmsEndpoints.Resolve(opts, isDevelopment);
    if (baseUrl is not null)
    {
        client.BaseAddress = new Uri(baseUrl + "/");
    }

    client.Timeout = TimeSpan.FromSeconds(opts.ClampMediaTimeoutSeconds());
});
cmsMediaClient.ConfigurePrimaryHttpMessageHandler(() =>
{
    var handler = new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    };
    if (isDevelopment)
    {
        handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
    }

    return handler;
});
builder.Services.AddScoped<ICmsContentService, CmsContentService>();
builder.Services.AddScoped<ICmsMenuService, CmsMenuService>();
builder.Services.AddScoped<ICmsCatchAllService, CmsCatchAllService>();
builder.Services.AddSingleton<CmsMediaProxy>();
builder.Services.AddScoped<IOtpService, OtpService>();
builder.Services.AddScoped<ISmsService, DummySmsService>();
builder.Services.AddScoped<IImageService, ImageService>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddScoped<IApkManagementService, ApkManagementService>();
builder.Services.AddScoped<IConfigurationEntryService, ConfigurationEntryService>();
builder.Services.AddScoped<IPreferencesService, PreferencesService>();
builder.Services.AddScoped<IProviderDocumentRepository, ProviderDocumentRepository>();
builder.Services.AddScoped<IProviderDocumentsApiService, ProviderDocumentsApiService>();
builder.Services.AddScoped<IProviderLocationQueryService, ProviderLocationQueryService>();

builder.Services.Configure<NominatimOptions>(builder.Configuration.GetSection(NominatimOptions.SectionName));
builder.Services.AddHttpClient<INominatimService, NominatimService>((sp, client) =>
{
    var opts = sp.GetRequiredService<IOptions<NominatimOptions>>().Value;
    client.BaseAddress = new Uri(opts.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
    client.DefaultRequestHeaders.UserAgent.ParseAdd(opts.UserAgent);
});

builder.Services.AddSignalR();

var jwtKey = JwtSigningKey.Require(builder.Configuration["Jwt:Key"]);
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "SahulatGharTak";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "SahulatGharTakClients";

static bool IsPublicUserPath(PathString path) =>
    path.StartsWithSegments("/client-dashboard")
    || path.StartsWithSegments("/provider-dashboard")
    || path.StartsWithSegments("/client")
    || path.StartsWithSegments("/provider");

// Cookie auth for admin portal (UsersLogin + Staff). No AspNet Identity tables / migrations.
// Public Client/Provider sessions share the same cookie scheme but challenge to /login for dashboard routes.
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
    {
        options.LoginPath = "/adminportal";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/adminportal";
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);

        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/json";
                return context.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail("Authentication required. Provide a valid Bearer token."));
            }

            // Public Client/Provider dashboards challenge to /login, not the admin portal.
            if (IsPublicUserPath(context.Request.Path))
            {
                var returnUrl = context.Request.Path + context.Request.QueryString;
                context.Response.Redirect("/login?returnUrl=" + Uri.EscapeDataString(returnUrl));
                return Task.CompletedTask;
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };

        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json";
                return context.Response.WriteAsJsonAsync(
                    ApiResponse<object>.Fail("Access denied."));
            }

            // Wrong public role (e.g. Client hitting provider dashboard) → their own dashboard, not admin login.
            if (IsPublicUserPath(context.Request.Path))
            {
                var userType = context.HttpContext.User.FindFirst("UserType")?.Value;
                if (string.Equals(userType, "Provider", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Redirect("/provider/dashboard");
                }
                else if (string.Equals(userType, "Client", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Redirect("/client/dashboard");
                }
                else
                {
                    context.Response.Redirect("/login");
                }

                return Task.CompletedTask;
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    })
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.FromMinutes(1),
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.NameIdentifier
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // SignalR WebSocket clients can't set the Authorization header on the handshake —
                // accept the JWT via ?access_token= for the location-tracking hub route only.
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/location"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },
            OnChallenge = async context =>
            {
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    context.HandleResponse();
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsJsonAsync(
                        ApiResponse<object>.Fail("Authentication required. Provide a valid Bearer token."));
                }
            },
            OnForbidden = async context =>
            {
                if (context.Request.Path.StartsWithSegments("/api"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsJsonAsync(
                        ApiResponse<object>.Fail("Access denied."));
                }
            }
        };
    });

builder.Services.AddControllersWithViews()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
    });

builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var message = context.ModelState.Values
            .SelectMany(v => v.Errors)
            .Select(e => e.ErrorMessage)
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))
            ?? "Invalid request.";

        return new BadRequestObjectResult(ApiResponse<object>.Fail(message));
    };
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("delete-account", limiterOptions =>
    {
        limiterOptions.PermitLimit = 5;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueLimit = 0;
    });
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo
    {
        Title = "Sahulat Ghar Tak API",
        Version = "v1",
        Description = "Public REST APIs for Sahulat Ghar Tak mobile and web clients."
    });
    options.DocInclusionPredicate((_, apiDesc) =>
        apiDesc.RelativePath?.StartsWith("api/", StringComparison.OrdinalIgnoreCase) == true);
});

var app = builder.Build();

var resolvedCmsBase = CmsEndpoints.Resolve(
    builder.Configuration.GetSection(CmsOptions.SectionName).Get<CmsOptions>() ?? new CmsOptions(),
    isDevelopment);
if (!string.IsNullOrWhiteSpace(builder.Configuration["Cms:BaseUrl"]) && resolvedCmsBase is null)
{
    app.Logger.LogWarning("Cms:BaseUrl is not an absolute http(s) URL. CMS integration is disabled.");
}
else if (resolvedCmsBase is null)
{
    app.Logger.LogInformation("CMS integration is disabled because Cms:BaseUrl is not configured.");
}

// Firebase Admin SDK (FCM). Missing/invalid credentials must not stop the portal from starting —
// push sends are skipped (and logged) until Firebase:ServiceAccountPath is fixed.
if (FirebaseApp.DefaultInstance == null)
{
    var startupLogger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Firebase");
    var firebasePath = builder.Configuration[$"{FirebaseOptions.SectionName}:ServiceAccountPath"];
    if (string.IsNullOrWhiteSpace(firebasePath))
    {
        firebasePath = Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS");
    }

    if (string.IsNullOrWhiteSpace(firebasePath))
    {
        startupLogger.LogWarning("Firebase service account not configured; FCM push notifications are disabled.");
    }
    else
    {
        var resolvedPath = Path.IsPathRooted(firebasePath)
            ? firebasePath
            : Path.Combine(app.Environment.ContentRootPath, firebasePath);
        try
        {
            FirebaseApp.Create(new AppOptions { Credential = CredentialFactory.FromFile<ServiceAccountCredential>(resolvedPath).ToGoogleCredential() });
        }
        catch (Exception ex)
        {
            startupLogger.LogError(ex, "Failed to initialize Firebase from {Path}; FCM push notifications are disabled.", resolvedPath);
        }
    }
}

// Seed the in-process TimeFormatPreference cache from the DB so every view/helper reads the
// admin's saved 12h/24h choice from process start, not just after someone opens the Preferences
// page (which is what actually refreshes it thereafter — see PreferencesController).
using (var startupScope = app.Services.CreateScope())
{
    var preferencesService = startupScope.ServiceProvider.GetRequiredService<IPreferencesService>();
    await preferencesService.GetUse12HourAsync();
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(errorApp =>
    {
        errorApp.Run(async context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(ApiResponse<object>.Fail("An unexpected error occurred."));
                return;
            }

            context.Response.Redirect("/Home/Error");
        });
    });
    app.UseHsts();
}

app.UseHttpsRedirection();

var apkContentTypeProvider = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
apkContentTypeProvider.Mappings[".apk"] = "application/vnd.android.package-archive";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = apkContentTypeProvider,
    // Without this browsers re-validate every asset on every visit. Versioned URLs (?v=hash from
    // asp-append-version) can be cached for a year; unversioned site assets for a week.
    OnPrepareResponse = ctx =>
    {
        var path = ctx.Context.Request.Path;
        var cacheable = path.StartsWithSegments("/css") || path.StartsWithSegments("/js")
            || path.StartsWithSegments("/lib") || path.StartsWithSegments("/img");
        if (!cacheable)
        {
            return;
        }

        ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Query.ContainsKey("v")
            ? "public, max-age=31536000, immutable"
            : "public, max-age=604800";
    }
});

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Sahulat Ghar Tak API v1");
    options.RoutePrefix = "swagger";
});

app.UseRouting();
app.UseMiddleware<HomeServicesPortal.Middleware.UserTimeFormatMiddleware>();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// Serve Orchard CMS media through this site so <img src="/media/..."> from CMS HTML works.
// Returns 404 without calling the CMS when Cms:BaseUrl is not configured outside Development.
app.MapGet("/media/{**path}", (string path, CmsMediaProxy proxy, HttpContext httpContext, CancellationToken cancellationToken) =>
    proxy.ProxyAsync(httpContext, path, cancellationToken));

// App link verification files. Both must be served as application/json with no redirect.
app.MapGet("/.well-known/assetlinks.json",
    () => Results.Content(HomeServicesPortal.Helpers.AppLinkFiles.BuildAssetLinks(), "application/json"));
app.MapGet("/.well-known/apple-app-site-association",
    () => Results.Content(HomeServicesPortal.Helpers.AppLinkFiles.BuildAppleAppSiteAssociation(), "application/json"));

// /app/... links are meant for the installed app (see AppLinkFiles). Without the app they land here, so send
// them to the download page rather than a 404.
app.MapGet("/app", () => Results.Redirect("/Home/DownloadApp"));
app.MapGet("/app/{**rest}", () => Results.Redirect("/Home/DownloadApp"));

// Temporary CMS GraphQL connectivity check — Development only. Remove when integration is verified.
if (app.Environment.IsDevelopment())
{
    app.MapGet("/dev/cms-test", async (ICmsGraphQlClient cmsGraphQl, CancellationToken cancellationToken) =>
    {
        try
        {
            using var document = await cmsGraphQl.ExecuteAsync("{ __typename }", cancellationToken);
            if (document is null)
            {
                return Results.Json(new
                {
                    success = false,
                    typename = (string?)null,
                    error = "CMS GraphQL request failed."
                });
            }

            string? typename = null;
            if (document.RootElement.TryGetProperty("data", out var data)
                && data.TryGetProperty("__typename", out var typenameElement))
            {
                typename = typenameElement.GetString();
            }

            if (string.IsNullOrWhiteSpace(typename))
            {
                return Results.Json(new
                {
                    success = false,
                    typename = (string?)null,
                    error = "CMS GraphQL response did not include __typename."
                });
            }

            return Results.Json(new
            {
                success = true,
                typename,
                error = (string?)null
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // No exception details, tokens, or response bodies in the payload or logs here.
            return Results.Json(new
            {
                success = false,
                typename = (string?)null,
                error = "CMS GraphQL request failed."
            });
        }
    });
}

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");
app.MapControllers();
app.MapHub<LocationTrackingHub>("/hubs/location");
app.MapHub<AdminNotificationsHub>("/hubs/admin-notifications");

// Any published Orchard Autoroute path (e.g. /about-sahulatghartak). Keep last so APIs and
// dedicated public routes win. HomeController.CmsCatchAll returns 404 for unknown/reserved paths.
app.MapControllerRoute(
    name: "cms-catch-all",
    pattern: "{*cmsPath}",
    defaults: new { controller = "Home", action = "CmsCatchAll" },
    constraints: new { cmsPath = @".+" });

app.Run();

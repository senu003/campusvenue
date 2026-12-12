using System.Security.Claims;
using System.Threading.RateLimiting;
using CampusVenue.Api.Common;
using CampusVenue.Api.Infrastructure.Data;
using CampusVenue.Api.Infrastructure.Development;
using CampusVenue.Api.Infrastructure.Email;
using CampusVenue.Api.Infrastructure.Health;
using CampusVenue.Api.Infrastructure.Middleware;
using CampusVenue.Api.Infrastructure.Storage;
using CampusVenue.Api.Modules.Events.Features.Banners;
using CampusVenue.Api.Modules.Events.Features.Management;
using CampusVenue.Api.Modules.Events.Features.PublicCatalog;
using CampusVenue.Api.Modules.Events.Features.Sessions;
using CampusVenue.Api.Modules.Events.Services;
using CampusVenue.Api.Modules.Registrations.Features.Availability;
using CampusVenue.Api.Modules.Registrations.Features.Cancel;
using CampusVenue.Api.Modules.Registrations.Features.CoordinatorManagement;
using CampusVenue.Api.Modules.Registrations.Features.MyRegistrations;
using CampusVenue.Api.Modules.Registrations.Features.Register;
using CampusVenue.Api.Modules.Registrations.Features.Tickets;
using CampusVenue.Api.Modules.Registrations.Services;
using CampusVenue.Api.Modules.Facilities.Features.Availability;
using CampusVenue.Api.Modules.Facilities.Features.Buildings;
using CampusVenue.Api.Modules.Facilities.Features.Calendar;
using CampusVenue.Api.Modules.Facilities.Features.Capabilities;
using CampusVenue.Api.Modules.Facilities.Features.Media;
using CampusVenue.Api.Modules.Facilities.Features.Recommendations;
using CampusVenue.Api.Modules.Facilities.Features.Venues;
using CampusVenue.Api.Modules.Facilities.Services;
using CampusVenue.Api.Modules.Reservations.Features.BookingRequests;
using CampusVenue.Api.Modules.Reservations.Services;
using CampusVenue.Api.Modules.Identity.Domain;
using CampusVenue.Api.Modules.Identity.Features.Auth;
using CampusVenue.Api.Modules.Identity.Features.ChangePassword;
using CampusVenue.Api.Modules.Identity.Features.PasswordRecovery;
using CampusVenue.Api.Modules.Identity.Features.SignOutEverywhere;
using CampusVenue.Api.Modules.Identity.Features.TwoFactor;
using CampusVenue.Api.Modules.Identity.Features.Users;
using CampusVenue.Api.Modules.Identity.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// 1. Structured Logging Configuration
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// 2. Configuration & Connection Strings
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Port=5432;Database=campusvenue_dev;Username=campusvenue_user;Password=campusvenue_dev_secret_change_me";

// 3. Database Context (PostgreSQL via Npgsql)
builder.Services.AddDbContext<CampusVenueDbContext>(options =>
{
    options.UseNpgsql(connectionString, npgsqlOptions =>
    {
        npgsqlOptions.MigrationsAssembly(typeof(CampusVenueDbContext).Assembly.FullName);
        npgsqlOptions.EnableRetryOnFailure(maxRetryCount: 3);
    });

    if (builder.Environment.IsDevelopment())
    {
        options.EnableSensitiveDataLogging(false);
        options.EnableDetailedErrors();
    }
});

// 4. Data Protection Key Ring Persistence
var dpKeysPath = builder.Configuration["DataProtection:KeyPath"]
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspnet", "DataProtection-Keys");
Directory.CreateDirectory(dpKeysPath);
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dpKeysPath))
    .SetApplicationName("CampusVenue");

// 5. ASP.NET Core Identity & Cookie Authentication
builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProviderDefaults.ProviderName;
})
.AddEntityFrameworkStores<CampusVenueDbContext>()
.AddDefaultTokenProviders()
.AddTokenProvider<PasswordResetTokenProvider<ApplicationUser>>(PasswordResetTokenProviderDefaults.ProviderName);

builder.Services.Configure<PasswordResetTokenProviderOptions>(options =>
{
    // Dedicated 2-hour token lifespan scoped exclusively to password reset
    options.TokenLifespan = TimeSpan.FromHours(2);
});

builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    // Re-verify session security stamp against database every 5 minutes to reject invalidated sessions
    options.ValidationInterval = TimeSpan.FromMinutes(5);
    options.OnRefreshingPrincipal = refreshContext =>
    {
        // Preserve trusted amr=mfa claim from already-validated session principal
        if (refreshContext.CurrentPrincipal?.HasClaim("amr", "mfa") == true &&
            refreshContext.NewPrincipal?.Identity is ClaimsIdentity newIdentity &&
            !refreshContext.NewPrincipal.HasClaim("amr", "mfa"))
        {
            newIdentity.AddClaim(new Claim("amr", "mfa"));
        }

        return Task.CompletedTask;
    };
});

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "CampusVenue.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsProduction()
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false; // Finite session lifetime with no indefinite renewal
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});

builder.Services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
{
    options.Cookie.Name = "CampusVenue.TwoFactorUserId";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsProduction()
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthorizationPolicies.UniversityAdminWithMfa, policy =>
    {
        policy.RequireAuthenticatedUser();
        policy.RequireRole(CampusRoles.UniversityAdmin);
        policy.RequireClaim("amr", "mfa");
    });
});

// 6. Antiforgery Configuration
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "CampusVenue.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsProduction()
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
});

// 7. Rate Limiter Configuration (Brute Force Defense & Proxy-Aware IP Limiting)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthLimiter", httpContext =>
    {
        var config = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var limit = config.GetValue<int>("RateLimiting:AuthPermitLimit", 10);
        var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous_client";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: partitionKey,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});

// 8. Forwarded Headers for Proxy Support
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// 9. Centralized Exception Handling & Problem Details (RFC 7807)
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// 10. Health Checks
builder.Services.AddCampusVenueHealthChecks(builder.Configuration);

// 11. CORS Policy
var allowedOrigins = builder.Configuration.GetValue<string>("AllowedCorsOrigins")
    ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    ?? ["http://localhost:3000", "http://127.0.0.1:3000"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("CampusVenueCorsPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

// 12. OpenAPI / Swagger Documentation
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "CampusVenue API",
        Version = "v1",
        Description = "Enterprise University Venue Reservation & Event Management Platform API."
    });
});

// 13. Email Service (Local in-memory mailbox for development)
builder.Services.AddSingleton<DevMailboxService>();
builder.Services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<DevMailboxService>());

// 14. Facilities, Media Storage & Availability Services
builder.Services.AddOptions<MediaStorageOptions>()
    .Bind(builder.Configuration.GetSection(MediaStorageOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<MediaStorageOptions>, MediaStorageOptionsValidator>();
builder.Services.AddSingleton<IMediaStorage>(sp =>
{
    var options = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MediaStorageOptions>>().Value;
    var provider = options.Provider?.Trim();
    if (string.Equals(provider, MediaStorageOptions.CloudflareR2Provider, StringComparison.OrdinalIgnoreCase))
    {
        return ActivatorUtilities.CreateInstance<CloudflareR2MediaStorage>(sp);
    }

    return ActivatorUtilities.CreateInstance<LocalFileMediaStorage>(sp);
});
builder.Services.AddScoped<MediaDeletionService>();
builder.Services.AddScoped<IMediaDeletionService>(sp => sp.GetRequiredService<MediaDeletionService>());
builder.Services.AddHostedService<PendingMediaDeletionWorker>();
builder.Services.AddScoped<AvailabilityService>();
builder.Services.AddScoped<FacilitiesAuthorizationService>();
builder.Services.AddScoped<VenueRecommendationService>();

// 15. Reservations Services
builder.Services.AddScoped<BookingConfirmationService>();
builder.Services.AddScoped<IConfirmedReservationLookupService, ConfirmedReservationLookupService>();

// 16. Events Services
builder.Services.AddScoped<EventsAuthorizationService>();
builder.Services.AddScoped<IEventLookupService, EventLookupService>();
builder.Services.AddScoped<EventManagementService>();
builder.Services.AddScoped<EventSessionService>();
builder.Services.AddScoped<PublicEventsService>();

// 17. Registrations & Digital Tickets Services
builder.Services.AddScoped<RegistrationsAuthorizationService>();
builder.Services.AddScoped<IEventRegistrationQueryService, EventRegistrationQueryService>();
builder.Services.AddSingleton<ITicketQrCodeService, TicketQrCodeService>();
builder.Services.AddScoped<RegistrationAvailabilityService>();
builder.Services.AddScoped<RegisterForEventService>();
builder.Services.AddScoped<CancelRegistrationService>();
builder.Services.AddScoped<MyRegistrationsService>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddScoped<CoordinatorRegistrationsService>();

var app = builder.Build();

// Pipeline Configuration
app.UseForwardedHeaders();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "CampusVenue API v1");
        c.RoutePrefix = "swagger";
    });
    app.MapDevMailboxEndpoints();
}

app.UseCors("CampusVenueCorsPolicy");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Explicit development-only demo data CLI (--seed-demo-data / --clean-demo-data); exits immediately before any startup seeders or server start.
if (await DemoDataCliHandler.TryExecuteAsync(app.Services, app.Environment, args, app.Configuration, app.Logger))
{
    return;
}

// Seed default institutional roles if not present
await IdentityRoleSeeder.SeedRolesAsync(app.Services);

// Process operator role commands if supplied via CLI.
// If an operator command (e.g., --grant-admin-email) was passed, the command executes and exits immediately
// without starting the web server. This ensures elevation is a one-time operation and cannot be re-applied on server restart.
var isOperatorCommand = await OperatorRoleProvisioner.ProcessOperatorCommandsAsync(app.Services, args, app.Logger);
if (isOperatorCommand)
{
    return;
}

// Seed dev user if explicitly supplied in Development
await DevUserSeeder.SeedDevUserAsync(app.Services, app.Environment, args, app.Configuration, app.Logger);

// Seed local demo venues (Central Hall & Department Room) with sample coverage and blocks
await VenueSeeder.SeedVenuesAsync(app.Services, app.Logger);

// Root information endpoint
app.MapGet("/", () => Results.Ok(new
{
    name = "CampusVenue API",
    version = "1.0.0-pilot",
    status = "Active",
    documentation = "/swagger",
    health = "/health"
}))
.WithName("GetApiRoot")
.WithSummary("API Root Metadata")
.Produces(StatusCodes.Status200OK);

// Map Health Check Endpoints
app.MapCampusVenueHealthEndpoint();

// Map Module Endpoints
app.MapAuthEndpoints();
app.MapPasswordRecoveryEndpoints();
app.MapChangePasswordEndpoints();
app.MapSignOutEverywhereEndpoints();
app.MapTwoFactorEndpoints();
app.MapUserDirectoryEndpoints();
app.MapVenueEndpoints();
app.MapBuildingEndpoints();
app.MapEquipmentCatalogEndpoints();
app.MapAccessibilityCatalogEndpoints();
app.MapVenueCapabilitiesEndpoints();
app.MapVenueMediaEndpoints();
app.MapCalendarEndpoints();
app.MapAvailabilityEndpoints();
app.MapVenueRecommendationEndpoints();
app.MapBookingRequestEndpoints();
app.MapEventManagementEndpoints();
app.MapEventSessionEndpoints();
app.MapEventBannerEndpoints();
app.MapPublicEventsEndpoints();
app.MapRegistrationAvailabilityEndpoints();
app.MapRegisterForEventEndpoints();
app.MapCancelRegistrationEndpoints();
app.MapMyRegistrationsEndpoints();
app.MapTicketEndpoints();
app.MapCoordinatorRegistrationsEndpoints();

app.Run();

// Required for WebApplicationFactory in integration tests
public partial class Program { }

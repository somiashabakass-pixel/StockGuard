using StockGuard.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;
using StockGuard.Infrastructure.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Serilog;
using Serilog.Events;
using StockGuard.Core.Services;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Services;

var builder = WebApplication.CreateBuilder(args);

bool isTesting = builder.Environment.IsEnvironment("Testing");

builder.Host.UseSerilog((context, services, configuration) =>
{
    configuration
        .MinimumLevel.Information()
        .MinimumLevel.Override(
            "Microsoft.AspNetCore",
            LogEventLevel.Warning)
        .MinimumLevel.Override(
            "Microsoft.EntityFrameworkCore",
            LogEventLevel.Warning)
        .Enrich.FromLogContext()
        .Enrich.WithProperty(
            "Application",
            "StockGuard Audit")
        .WriteTo.Console();

    if (!isTesting)
    {
        configuration.WriteTo.File(
            "Logs/stockguard-.log",
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 14,
            fileSizeLimitBytes: 10 * 1024 * 1024,
            rollOnFileSizeLimit: true);
    }
});

string connectionVariable = isTesting
    ? "STOCKGUARD_TEST_CONNECTION_STRING"
    : "STOCKGUARD_CONNECTION_STRING";

string connectionString =
    Environment.GetEnvironmentVariable(connectionVariable)
    ?? throw new InvalidOperationException(
        "StockGuard database connection is not configured.");

if (isTesting)
{
    var databaseBuilder =
        new NpgsqlConnectionStringBuilder(connectionString);

    if (databaseBuilder.Database != "stockguard_test")
    {
        throw new InvalidOperationException(
            "HTTP integration tests must use stockguard_test.");
    }
}

builder.Services.AddScoped<
    StockGuard.Infrastructure.Integrations.IntegrationConnectionService>();

builder.Services.AddScoped<
    StockGuard.Core.Integrations.Contracts.IIntegrationProviderResolver,
    StockGuard.Infrastructure.Integrations.IntegrationProviderResolver>();

builder.Services.AddControllers();

builder.Services.AddProblemDetails();

builder.Services.AddOpenApi();

builder.Services.AddDbContext<StockGuardDbContext>(
    options => options.UseNpgsql(connectionString));

builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    options.User.RequireUniqueEmail = true;

    options.Password.RequiredLength = 15;
    options.Password.RequiredUniqueChars = 1;
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;

    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan =
        TimeSpan.FromMinutes(15);

    options.SignIn.RequireConfirmedEmail = true;
})
.AddEntityFrameworkStores<StockGuardDbContext>()
    .AddSignInManager();

builder.Services.Configure<PasswordHasherOptions>(options =>
{
    options.CompatibilityMode =
        PasswordHasherCompatibilityMode.IdentityV3;

    options.IterationCount = 210_000;
});

builder.Services.AddScoped<RegistrationService>();
builder.Services.AddSingleton<LoginTimingProtection>();
builder.Services.AddSingleton<ILoginTimingProtection>(
    services => services.GetRequiredService<LoginTimingProtection>());
builder.Services.AddScoped<LoginService>();
builder.Services.AddSingleton<SessionTokenGenerator>();
builder.Services.AddScoped<SessionCreationService>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddScoped<SessionValidationService>();
builder.Services.AddScoped<SessionRenewalService>();
builder.Services.AddScoped<SessionRevocationService>();
builder.Services.AddSingleton<SessionCookieService>();

builder.Services.AddSingleton<
    Microsoft.AspNetCore.Antiforgery.IAntiforgeryAdditionalDataProvider,
    SessionAntiforgeryDataProvider>();
builder.Services.AddScoped<AntiforgeryTokenService>();
builder.Services.AddScoped<AntiforgeryValidationService>();

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";

    options.Cookie.Name =
        "__Host-StockGuard.Antiforgery";

    options.Cookie.HttpOnly = true;

    options.Cookie.SecurePolicy =
        Microsoft.AspNetCore.Http.CookieSecurePolicy.Always;

    options.Cookie.SameSite =
        Microsoft.AspNetCore.Http.SameSiteMode.Strict;

    options.Cookie.Path = "/";
    options.Cookie.Domain = null;
    options.Cookie.IsEssential = true;
});

builder.Services.AddAuthentication(
    SessionAuthenticationHandler.SchemeName)
    .AddScheme<
        Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions,
        SessionAuthenticationHandler>(
        SessionAuthenticationHandler.SchemeName,
        options => { });

builder.Services.AddOptions<StockGuard.Api.Services.Auth.SessionOptions>()
    .Bind(builder.Configuration.GetSection(StockGuard.Api.Services.Auth.SessionOptions.SectionName))
    .Validate(
        options => options.IsValid(),
        "Invalid session security configuration.")
    .ValidateOnStart();

builder.Services.AddScoped<InventoryAuditService>();

builder.Services.AddScoped<InventoryRiskService>();

builder.Services.AddScoped<AuditPersistenceService>(sp =>
    new AuditPersistenceService(
        sp.GetRequiredService<DbContextOptions<StockGuardDbContext>>(),
        sp.GetRequiredService<StockGuardDbContext>()));

builder.Services.AddScoped<AuditHistoryService>(sp =>
    new AuditHistoryService(
        sp.GetRequiredService<DbContextOptions<StockGuardDbContext>>()));

builder.Services.AddScoped<CsvUploadService>();

builder.Services.AddScoped<InventoryAnalyticsService>();

StockGuard.Api.Services.Auth.AuthenticationRateLimiting
    .AddAuthenticationRateLimiting(
        builder.Services,
        builder.Configuration,
        isTesting);

builder.Services.AddScoped<
    StockGuard.Api.Services.Authorization.OrganizationMembershipService>();

builder.Services.AddScoped<
    StockGuard.Api.Services.Authorization.OrganizationContextResolver>();

builder.Services.AddSingleton<
    StockGuard.Api.Services.Authorization.OrganizationPermissionService>();

builder.Services.AddScoped<
    StockGuard.Api.Services.Authorization.AuditResourceAuthorizationService>();

builder.Services.AddScoped<
    StockGuard.Api.Services.Authorization.AuditRequestSecurityFilter>();

builder.Services.AddScoped<
    StockGuard.Api.Services.Authorization.AuditAuthorizationLockService>();
builder.Services.AddScoped<StockGuard.Api.Services.Authorization.OrganizationManagementAuthorizationService>();

StockGuard.Api.Services.Authorization
    .OrganizationAuthorizationPolicies
    .AddOrganizationAuthorization(builder.Services);

var app = builder.Build();

// Initialize login timing protection before accepting requests.
_ = app.Services.GetRequiredService<ILoginTimingProtection>();

app.UseSerilogRequestLogging();

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception =>
        exception is Microsoft.AspNetCore.Http.BadHttpRequestException badRequest
            ? badRequest.StatusCode
            : StatusCodes.Status500InternalServerError
});

app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint(
            "/openapi/v1.json",
            "StockGuard Audit API v1");

        options.RoutePrefix = "swagger";

        options.DocumentTitle =
            "StockGuard Audit API Documentation";
    });
}
else if (!isTesting)
{
    app.UseHttpsRedirection();
}

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Logger.LogInformation(
    "StockGuard Audit API starting in {Environment} environment",
    app.Environment.EnvironmentName);

app.Run();

public partial class Program
{
}

using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace StockGuard.Api.Services.Auth;

public static class AuthenticationRateLimiting
{
    private const string SectionName =
        "Authentication:RateLimiting";

    public static IServiceCollection
        AddAuthenticationRateLimiting(
            this IServiceCollection services,
            IConfiguration configuration,
            bool isTesting)
    {
        services.AddRateLimiter(options =>
        {
            var section =
                configuration.GetSection(SectionName);

            var useProductionLimitsInTesting =
                section.GetValue(
                    "UseProductionLimitsInTesting",
                    false);

            var windowSeconds =
                section.GetValue("WindowSeconds", 60);

            if (windowSeconds < 1 || windowSeconds > 3600)
            {
                throw new InvalidOperationException(
                    "Invalid authentication rate limit window.");
            }

            var limits = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["/api/auth/register"] =
                    section.GetValue("RegistrationLimit", 5),

                ["/api/auth/login"] =
                    section.GetValue("LoginLimit", 10),

                ["/api/auth/logout"] =
                    section.GetValue("LogoutLimit", 30),

                ["/api/auth/session/renew"] =
                    section.GetValue("RenewalLimit", 30),

                ["/api/auth/antiforgery"] =
                    section.GetValue("AntiforgeryLimit", 60),

                ["/api/auth/me"] =
                    section.GetValue("CurrentUserLimit", 120)
            };

            if (limits.Values.Any(
                limit => limit < 1 || limit > 100000))
            {
                throw new InvalidOperationException(
                    "Invalid authentication request limit.");
            }

            options.RejectionStatusCode =
                StatusCodes.Status429TooManyRequests;

            options.GlobalLimiter =
                PartitionedRateLimiter.Create<HttpContext, string>(
                    context =>
                    {
                        var path =
                            (context.Request.Path.Value ?? "")
                                .TrimEnd('/');

                        if (!limits.TryGetValue(
                            path,
                            out var permitLimit))
                        {
                            return RateLimitPartition.GetNoLimiter(
                                "non-authentication");
                        }

                        var address =
                            context.Connection.RemoteIpAddress;

                        if (address?.IsIPv4MappedToIPv6 == true)
                        {
                            address = address.MapToIPv4();
                        }

                        var clientKey =
                            address?.ToString() ?? "unknown";

                        var partitionKey =
                            $"{path.ToLowerInvariant()}:{clientKey}";

                        var effectiveLimit =
                            isTesting && !useProductionLimitsInTesting
                                ? Math.Max(permitLimit, 10000)
                                : permitLimit;

                        return RateLimitPartition.GetFixedWindowLimiter(
                            partitionKey,
                            _ => new FixedWindowRateLimiterOptions
                            {
                                PermitLimit = effectiveLimit,

                                Window = TimeSpan.FromSeconds(
                                    windowSeconds),

                                QueueLimit = 0,

                                QueueProcessingOrder =
                                    QueueProcessingOrder.OldestFirst,

                                AutoReplenishment = true
                            });
                    });

            options.OnRejected =
                async (context, cancellationToken) =>
                {
                    var response =
                        context.HttpContext.Response;

                    response.StatusCode =
                        StatusCodes.Status429TooManyRequests;

                    response.Headers["Cache-Control"] =
                        "no-store";

                    response.Headers["Pragma"] =
                        "no-cache";

                    if (context.Lease.TryGetMetadata(
                        MetadataName.RetryAfter,
                        out var retryAfter))
                    {
                        response.Headers["Retry-After"] =
                            Math.Max(
                                1,
                                Math.Ceiling(
                                    retryAfter.TotalSeconds))
                            .ToString(
                                CultureInfo.InvariantCulture);
                    }

                    await response.WriteAsJsonAsync(
                        new
                        {
                            status = 429,
                            title = "Too many requests."
                        },
                        cancellationToken);
                };
        });

        return services;
    }
}
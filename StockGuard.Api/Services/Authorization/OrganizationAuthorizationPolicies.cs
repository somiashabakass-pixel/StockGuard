using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Services.Authorization;

public static class OrganizationAuthorizationPolicies
{
    public const string Prefix = "Organization.";

    public static string GetPolicyName(
        OrganizationPermission permission)
    {
        if (!Enum.IsDefined(permission))
        {
            throw new ArgumentOutOfRangeException(
                nameof(permission));
        }

        return Prefix + permission;
    }

    public static IServiceCollection AddOrganizationAuthorization(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<
            IAuthorizationHandler,
            OrganizationPermissionHandler>();

        services.AddAuthorization(options =>
        {
            foreach (var permission in
                Enum.GetValues<OrganizationPermission>())
            {
                options.AddPolicy(
                    GetPolicyName(permission),
                    policy =>
                    {
                        policy.AddAuthenticationSchemes(
                            SessionAuthenticationHandler.SchemeName);

                        policy.RequireAuthenticatedUser();

                        policy.AddRequirements(
                            new OrganizationPermissionRequirement(
                                permission));
                    });
            }
        });

        return services;
    }
}

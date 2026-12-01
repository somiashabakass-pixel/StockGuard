using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace StockGuard.Api.Services.Authorization;

public sealed class OrganizationPermissionHandler
    : AuthorizationHandler<OrganizationPermissionRequirement>
{
    private readonly OrganizationContextResolver _resolver;

    private readonly OrganizationPermissionService _permissions;

    public OrganizationPermissionHandler(
        OrganizationContextResolver resolver,
        OrganizationPermissionService permissions)
    {
        _resolver = resolver;
        _permissions = permissions;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        OrganizationPermissionRequirement requirement)
    {
        if (context.Resource is not HttpContext httpContext)
        {
            context.Fail();
            return;
        }

        var cancellationToken = httpContext.RequestAborted;

        cancellationToken.ThrowIfCancellationRequested();

        if (!httpContext.Request.IsHttps)
        {
            context.Fail();
            return;
        }

        if (!httpContext.Request.RouteValues.TryGetValue(
                "organizationId",
                out var rawOrganizationId))
        {
            context.Fail();
            return;
        }

        if (!Guid.TryParseExact(
                rawOrganizationId?.ToString(),
                "D",
                out var organizationId) ||
            organizationId == Guid.Empty)
        {
            context.Fail();
            return;
        }

        var verifiedContext = await _resolver.ResolveAsync(
            httpContext,
            organizationId,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (verifiedContext is null)
        {
            context.Fail();
            return;
        }

        if (verifiedContext.OrganizationId != organizationId)
        {
            context.Fail();
            return;
        }

        if (!_permissions.HasPermission(
                verifiedContext,
                requirement.Permission))
        {
            context.Fail();
            return;
        }

        context.Succeed(requirement);
    }
}

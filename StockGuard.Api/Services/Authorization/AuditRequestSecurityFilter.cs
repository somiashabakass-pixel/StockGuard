using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Services.Authorization;

public sealed class AuditRequestSecurityFilter
    : IAsyncResourceFilter
{
    private static readonly object VerifiedContextKey = new();

    internal static VerifiedOrganizationContext? GetVerifiedContext(
        HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return httpContext.Items.TryGetValue(
            VerifiedContextKey, out var value)
            ? value as VerifiedOrganizationContext
            : null;
    }

    private readonly OrganizationContextResolver _resolver;
    private readonly OrganizationPermissionService _permissions;
    private readonly AuditResourceAuthorizationService _resources;
    private readonly AntiforgeryValidationService _antiforgery;

    public AuditRequestSecurityFilter(
        OrganizationContextResolver resolver,
        OrganizationPermissionService permissions,
        AuditResourceAuthorizationService resources,
        AntiforgeryValidationService antiforgery)
    {
        _resolver = resolver;
        _permissions = permissions;
        _resources = resources;
        _antiforgery = antiforgery;
    }

    public async Task OnResourceExecutionAsync(
        ResourceExecutingContext context,
        ResourceExecutionDelegate next)
    {
        var http = context.HttpContext;
        var cancellationToken = http.RequestAborted;

        cancellationToken.ThrowIfCancellationRequested();

        http.Response.Headers["Cache-Control"] = "no-store";
        http.Response.Headers["Pragma"] = "no-cache";

        if (!http.Request.IsHttps)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        if (http.Request.Headers.TryGetValue(
            "Sec-Fetch-Site", out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                context.Result = new StatusCodeResult(403);
                return;
            }
        }

        if (!TryReadId(
            context, "organizationId", out var organizationId))
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        var verified = await _resolver.ResolveAsync(
            http,
            organizationId,
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (verified is null ||
            verified.OrganizationId != organizationId ||
            !_permissions.HasPermission(
                verified,
                OrganizationPermission.RunAudits))
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        if (!await _antiforgery.ValidateAsync(http))
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        var routeValues = context.RouteData.Values;

        var hasStore = routeValues.ContainsKey("storeId");
        var hasWarehouse = routeValues.ContainsKey("warehouseId");

        if (hasStore || hasWarehouse)
        {
            if (!TryReadId(
                    context, "storeId", out var storeId) ||
                !TryReadId(
                    context, "warehouseId", out var warehouseId))
            {
                context.Result = new StatusCodeResult(403);
                return;
            }

            if (!await _resources.CanRunAuditAsync(
                verified,
                storeId,
                warehouseId,
                cancellationToken))
            {
                context.Result = new StatusCodeResult(403);
                return;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (verified.SessionId is null ||
            http.Items.ContainsKey(VerifiedContextKey))
        {
            context.Result = new StatusCodeResult(403);
            return;
        }

        http.Items.Add(VerifiedContextKey, verified);

        try
        {
            await next();
        }
        finally
        {
            http.Items.Remove(VerifiedContextKey);
        }
    }

    private static bool TryReadId(
        ResourceExecutingContext context,
        string name,
        out Guid id)
    {
        id = Guid.Empty;

        return context.RouteData.Values.TryGetValue(
                   name, out var value) &&
               Guid.TryParseExact(
                   value?.ToString(), "D", out id) &&
               id != Guid.Empty;
    }
}

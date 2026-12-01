using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Services.Authorization;

public sealed class OrganizationContextResolver
{
    private readonly OrganizationMembershipService _memberships;

    public OrganizationContextResolver(
        OrganizationMembershipService memberships)
    {
        _memberships = memberships;
    }

    public async Task<VerifiedOrganizationContext?> ResolveAsync(
        HttpContext httpContext,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        using var linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                httpContext.RequestAborted);

        var requestCancellation = linkedCancellation.Token;

        requestCancellation.ThrowIfCancellationRequested();

        if (!httpContext.Request.IsHttps ||
            organizationId == Guid.Empty)
        {
            return null;
        }

        var authentication =
            await httpContext.AuthenticateAsync(
                SessionAuthenticationHandler.SchemeName);

        requestCancellation.ThrowIfCancellationRequested();

        if (!authentication.Succeeded ||
            authentication.Principal is null ||
            authentication.Ticket is null ||
            !string.Equals(
                authentication.Ticket.AuthenticationScheme,
                SessionAuthenticationHandler.SchemeName,
                StringComparison.Ordinal))
        {
            return null;
        }

        return await ResolveAsync(
            authentication.Principal,
            organizationId,
            requestCancellation);
    }

    internal async Task<VerifiedOrganizationContext?> ResolveAsync(
        ClaimsPrincipal principal,
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);

        cancellationToken.ThrowIfCancellationRequested();

        if (organizationId == Guid.Empty)
        {
            return null;
        }

        var identities = principal.Identities
            .Where(identity => identity.IsAuthenticated)
            .ToArray();

        if (identities.Length != 1)
        {
            return null;
        }

        var identity = identities[0];

        if (!string.Equals(
            identity.AuthenticationType,
            SessionAuthenticationHandler.SchemeName,
            StringComparison.Ordinal))
        {
            return null;
        }

        var userClaims = identity
            .FindAll(ClaimTypes.NameIdentifier)
            .ToArray();

        var sessionClaims = identity
            .FindAll(SessionAuthenticationHandler.SessionIdClaim)
            .ToArray();

        if (userClaims.Length != 1 ||
            sessionClaims.Length != 1)
        {
            return null;
        }

        if (!Guid.TryParseExact(
                userClaims[0].Value,
                "D",
                out var userId) ||
            userId == Guid.Empty)
        {
            return null;
        }

        if (!Guid.TryParseExact(
                sessionClaims[0].Value,
                "D",
                out var sessionId) ||
            sessionId == Guid.Empty)
        {
            return null;
        }

        var role = await _memberships.GetActiveRoleAsync(
            userId,
            organizationId,
            cancellationToken);

        if (!role.HasValue)
        {
            return null;
        }

        return new VerifiedOrganizationContext(
            userId,
            organizationId,
            role.Value,
            sessionId);
    }
}

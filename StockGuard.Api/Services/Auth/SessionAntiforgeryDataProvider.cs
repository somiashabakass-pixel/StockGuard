using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionAntiforgeryDataProvider
    : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!TryGetBinding(context, out var binding))
        {
            throw new InvalidOperationException(
                "Authenticated session identity is invalid.");
        }

        return binding;
    }

    public bool ValidateAdditionalData(
        HttpContext context,
        string additionalData)
    {
        ArgumentNullException.ThrowIfNull(context);

        return TryGetBinding(context, out var binding) &&
            string.Equals(
                additionalData,
                binding,
                StringComparison.Ordinal);
    }

    private static bool TryGetBinding(
        HttpContext context,
        out string binding)
    {
        binding = string.Empty;

        var identities = context.User.Identities
            .Where(identity => identity.IsAuthenticated)
            .ToArray();

        if (identities.Length == 0)
        {
            binding = "anonymous:v1";

            return true;
        }

        if (identities.Length != 1)
        {
            return false;
        }

        var identity = identities[0];

        if (!string.Equals(
            identity.AuthenticationType,
            SessionAuthenticationHandler.SchemeName,
            StringComparison.Ordinal))
        {
            return false;
        }

        var claims = identity
            .FindAll(SessionAuthenticationHandler.SessionIdClaim)
            .ToArray();

        if (claims.Length != 1 ||
            !Guid.TryParseExact(
                claims[0].Value,
                "D",
                out var sessionId) ||
            sessionId == Guid.Empty)
        {
            return false;
        }

        binding = $"session:v1:{sessionId:D}";

        return true;
    }
}

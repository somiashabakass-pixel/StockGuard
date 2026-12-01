using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Api.Services.Authorization;

public sealed class VerifiedOrganizationContext
{
    public Guid UserId { get; }

    public Guid? SessionId { get; }

    public Guid OrganizationId { get; }

    public OrganizationRole Role { get; }

    internal VerifiedOrganizationContext(
        Guid userId,
        Guid organizationId,
        OrganizationRole role, Guid? sessionId = null)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException(
                "A valid user ID is required.",
                nameof(userId));
        }

        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "A valid organization ID is required.",
                nameof(organizationId));
        }

        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(
                nameof(role));
        }

        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException(
                "A valid session ID is required.",
                nameof(sessionId));
        }

        SessionId = sessionId;
        UserId = userId;
        OrganizationId = organizationId;
        Role = role;
    }
}

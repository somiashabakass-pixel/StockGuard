namespace StockGuard.Api.Services.Auth;

public sealed class SessionValidationResult
{
    public bool Succeeded { get; private init; }

    public Guid? SessionId { get; private init; }

    public Guid? UserId { get; private init; }

    public DateTime? IdleExpiresAtUtc { get; private init; }

    public DateTime? AbsoluteExpiresAtUtc { get; private init; }

    internal static SessionValidationResult Success(
        Guid sessionId,
        Guid userId,
        DateTime idleExpiresAtUtc,
        DateTime absoluteExpiresAtUtc)
    {
        return new SessionValidationResult
        {
            Succeeded = true,
            SessionId = sessionId,
            UserId = userId,
            IdleExpiresAtUtc = idleExpiresAtUtc,
            AbsoluteExpiresAtUtc = absoluteExpiresAtUtc
        };
    }

    internal static SessionValidationResult Failure()
    {
        return new SessionValidationResult();
    }
}
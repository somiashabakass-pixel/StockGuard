namespace StockGuard.Api.Services.Auth;

public sealed class SessionCreationResult
{
    public bool Succeeded { get; private init; }

    public Guid? SessionId { get; private init; }

    public DateTime? AbsoluteExpiresAtUtc { get; private init; }

    public DateTime? IdleExpiresAtUtc { get; private init; }

    internal string? Token { get; private init; }

    internal static SessionCreationResult Success(
        Guid sessionId,
        string token,
        DateTime idleExpiresAtUtc,
        DateTime absoluteExpiresAtUtc)
    {
        return new SessionCreationResult
        {
            Succeeded = true,
            SessionId = sessionId,
            Token = token,
            IdleExpiresAtUtc = idleExpiresAtUtc,
            AbsoluteExpiresAtUtc = absoluteExpiresAtUtc
        };
    }

    internal static SessionCreationResult Failure()
    {
        return new SessionCreationResult();
    }
}
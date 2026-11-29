namespace StockGuard.Api.Services.Auth;

public sealed class LoginResult
{
    public bool Succeeded { get; private init; }

    public Guid? UserId { get; private init; }

    internal string? VerifiedSecurityStamp { get; private init; }

    public static LoginResult Success(
        Guid userId,
        string verifiedSecurityStamp)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException(
                "User ID must not be empty.",
                nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(
            verifiedSecurityStamp);

        return new LoginResult
        {
            Succeeded = true,
            UserId = userId,
            VerifiedSecurityStamp = verifiedSecurityStamp
        };
    }

    public static LoginResult Failure()
    {
        return new LoginResult
        {
            Succeeded = false,
            UserId = null,
            VerifiedSecurityStamp = null
        };
    }
}
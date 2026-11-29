using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionAuthenticationHandler
    : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName =
        "StockGuardSession";

    public const string SessionIdClaim =
        "stockguard:session_id";

    private readonly SessionCookieService _cookies;
    private readonly SessionValidationService _sessions;

    public SessionAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        SessionCookieService cookies,
        SessionValidationService sessions)
        : base(options, logger, encoder)
    {
        _cookies = cookies;
        _sessions = sessions;
    }

    protected override async Task<AuthenticateResult>
        HandleAuthenticateAsync()
    {
        Context.RequestAborted.ThrowIfCancellationRequested();

        var token = _cookies.Read(Request);

        if (string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        var result = await _sessions.ValidateAsync(
            token,
            Context.RequestAborted);

        if (!result.Succeeded ||
            !result.UserId.HasValue ||
            !result.SessionId.HasValue ||
            result.UserId.Value == Guid.Empty ||
            result.SessionId.Value == Guid.Empty)
        {
            return AuthenticateResult.Fail(
                "Invalid session.");
        }

        var claims = new[]
        {
            new Claim(
                ClaimTypes.NameIdentifier,
                result.UserId.Value.ToString("D")),

            new Claim(
                SessionIdClaim,
                result.SessionId.Value.ToString("D"))
        };

        var identity = new ClaimsIdentity(
            claims,
            Scheme.Name);

        var principal = new ClaimsPrincipal(identity);

        var ticket = new AuthenticationTicket(
            principal,
            Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(
        AuthenticationProperties properties)
    {
        Response.StatusCode =
            StatusCodes.Status401Unauthorized;

        Response.Headers["Cache-Control"] =
            "no-store";

        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(
        AuthenticationProperties properties)
    {
        Response.StatusCode =
            StatusCodes.Status403Forbidden;

        Response.Headers["Cache-Control"] =
            "no-store";

        return Task.CompletedTask;
    }
}

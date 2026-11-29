using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Dtos.Auth;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class LoginController : ControllerBase
{
    private readonly LoginService _login;
    private readonly SessionCreationService _sessions;
    private readonly SessionCookieService _cookies;
    private readonly AntiforgeryValidationService _validation;
    private readonly AntiforgeryTokenService _tokens;

    public LoginController(
        LoginService login,
        SessionCreationService sessions,
        SessionCookieService cookies,
        AntiforgeryValidationService validation,
        AntiforgeryTokenService tokens)
    {
        _login = login;
        _sessions = sessions;
        _cookies = cookies;
        _validation = validation;
        _tokens = tokens;
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [RequestSizeLimit(16_384)]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

        cancellationToken.ThrowIfCancellationRequested();

        if (!Request.IsHttps)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "HTTPS is required."
            });
        }

        if (Request.Headers.TryGetValue(
            "Sec-Fetch-Site",
            out var fetchSite))
        {
            if (fetchSite.Count != 1 ||
                !string.Equals(
                    fetchSite[0],
                    "same-origin",
                    StringComparison.Ordinal))
            {
                return StatusCode(
                    StatusCodes.Status403Forbidden);
            }
        }

        var authentication =
            await HttpContext.AuthenticateAsync(
                SessionAuthenticationHandler.SchemeName);

        if (authentication.Failure is not null)
        {
            return Unauthorized();
        }

        if (authentication.Succeeded)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "An active session already exists."
            });
        }

        HttpContext.User =
            new System.Security.Claims.ClaimsPrincipal(
                new System.Security.Claims.ClaimsIdentity());

        if (!await _validation.ValidateAsync(HttpContext))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden);
        }

        var login = await _login.VerifyCredentialsAsync(
            request,
            cancellationToken);

        if (!login.Succeeded)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid login credentials."
            });
        }

        var session = await _sessions.CreateAsync(
            login,
            request.RememberMe,
            cancellationToken);

        if (!session.Succeeded)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid login credentials."
            });
        }

        if (string.IsNullOrWhiteSpace(session.Token) ||
            !session.AbsoluteExpiresAtUtc.HasValue ||
            !session.SessionId.HasValue ||
            session.SessionId.Value == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Session creation returned an invalid result.");
        }

        var expiration = new DateTimeOffset(
            DateTime.SpecifyKind(
                session.AbsoluteExpiresAtUtc.Value,
                DateTimeKind.Utc));

        _cookies.Write(
            Response,
            session.Token,
            request.RememberMe,
            expiration);

        _tokens.Clear(HttpContext);

        return NoContent();
    }
}
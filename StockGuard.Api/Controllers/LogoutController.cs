using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class LogoutController : ControllerBase
{
    private readonly SessionRevocationService _revocation;
    private readonly SessionCookieService _cookies;
    private readonly AntiforgeryValidationService _validation;
    private readonly AntiforgeryTokenService _tokens;

    public LogoutController(
        SessionRevocationService revocation,
        SessionCookieService cookies,
        AntiforgeryValidationService validation,
        AntiforgeryTokenService tokens)
    {
        _revocation = revocation;
        _cookies = cookies;
        _validation = validation;
        _tokens = tokens;
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [RequestSizeLimit(4096)]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Logout(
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
            "Sec-Fetch-Site", out var fetchSite))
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

        cancellationToken.ThrowIfCancellationRequested();

        if (!authentication.Succeeded ||
            authentication.Principal is null)
        {
            return Unauthorized();
        }

        HttpContext.User = authentication.Principal;

        if (!await _validation.ValidateAsync(HttpContext))
        {
            return StatusCode(
                StatusCodes.Status403Forbidden);
        }

        var token = _cookies.Read(Request);

        if (string.IsNullOrWhiteSpace(token))
        {
            return Unauthorized();
        }

        await _revocation.RevokeAsync(
            token,
            cancellationToken);

        _cookies.Delete(Response);

        _tokens.Clear(HttpContext);

        return NoContent();
    }
}
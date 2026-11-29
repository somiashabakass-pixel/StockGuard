using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/auth/session")]
public sealed class SessionRenewalController : ControllerBase
{
    private readonly SessionRenewalService _renewal;
    private readonly SessionCookieService _cookies;
    private readonly AntiforgeryValidationService _validation;

    public SessionRenewalController(
        SessionRenewalService renewal,
        SessionCookieService cookies,
        AntiforgeryValidationService validation)
    {
        _renewal = renewal;
        _cookies = cookies;
        _validation = validation;
    }

    [AllowAnonymous]
    [HttpPost("renew")]
    [RequestSizeLimit(4096)]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Renew(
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

        var result = await _renewal.RenewAsync(
            token,
            cancellationToken);

        if (!result.Succeeded)
        {
            return Unauthorized();
        }

        if (!result.IdleExpiresAtUtc.HasValue ||
            !result.AbsoluteExpiresAtUtc.HasValue)
        {
            throw new InvalidOperationException(
                "Session renewal returned invalid expiration data.");
        }

        return Ok(new
        {
            idleExpiresAtUtc =
                result.IdleExpiresAtUtc.Value,

            absoluteExpiresAtUtc =
                result.AbsoluteExpiresAtUtc.Value
        });
    }
}
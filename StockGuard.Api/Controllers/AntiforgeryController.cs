using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StockGuard.Api.Services.Auth;

namespace StockGuard.Api.Controllers;

[ApiController]
[Route("api/auth/antiforgery")]
public sealed class AntiforgeryController : ControllerBase
{
    private readonly AntiforgeryTokenService _tokens;
    private readonly SessionCookieService _cookies;

    public AntiforgeryController(
        AntiforgeryTokenService tokens,
        SessionCookieService cookies)
    {
        _tokens = tokens;
        _cookies = cookies;
    }

    private IActionResult ClearInvalidSession()
    {
        _cookies.Delete(Response);
        _tokens.Clear(HttpContext);

        return Unauthorized();
    }

    [AllowAnonymous]
    [HttpGet]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Refresh()
    {
        HttpContext.RequestAborted
            .ThrowIfCancellationRequested();

        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Pragma"] = "no-cache";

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

        HttpContext.RequestAborted
            .ThrowIfCancellationRequested();

        if (authentication.Failure is not null)
        {
            return ClearInvalidSession();
        }

        if (authentication.Succeeded)
        {
            if (authentication.Principal is null)
            {
                return Unauthorized();
            }

            HttpContext.User = authentication.Principal;
        }
        else
        {
            HttpContext.User =
                new System.Security.Claims.ClaimsPrincipal(
                    new System.Security.Claims.ClaimsIdentity());
        }

        _tokens.Issue(HttpContext);

        return NoContent();
    }
}

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace StockGuard.Api.Services.Auth;

public sealed class AntiforgeryTokenService
{
    public const string RequestCookieName = "XSRF-TOKEN";

    public const string RequestHeaderName = "X-XSRF-TOKEN";

    private readonly IAntiforgery _antiforgery;

    public AntiforgeryTokenService(
        IAntiforgery antiforgery)
    {
        _antiforgery = antiforgery;
    }

    internal void Issue(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.RequestAborted.ThrowIfCancellationRequested();

        EnsureSecureResponse(context);

        var tokens = _antiforgery.GetAndStoreTokens(context);

        if (string.IsNullOrWhiteSpace(tokens.RequestToken))
        {
            throw new InvalidOperationException(
                "Unable to generate antiforgery request token.");
        }

        context.Response.Cookies.Append(
            RequestCookieName,
            tokens.RequestToken,
            CreateCookieOptions());

        PreventCaching(context.Response);
    }

    internal void Clear(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        EnsureSecureResponse(context);

        context.Response.Cookies.Delete(
            RequestCookieName,
            CreateCookieOptions());

        PreventCaching(context.Response);
    }

    private static void EnsureSecureResponse(
        HttpContext context)
    {
        if (!context.Request.IsHttps)
        {
            throw new InvalidOperationException(
                "Antiforgery tokens require HTTPS.");
        }

        if (context.Response.HasStarted)
        {
            throw new InvalidOperationException(
                "The response has already started.");
        }
    }

    private static CookieOptions CreateCookieOptions()
    {
        return new CookieOptions
        {
            HttpOnly = false,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true
        };
    }

    private static void PreventCaching(
        HttpResponse response)
    {
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["Pragma"] = "no-cache";
    }
}

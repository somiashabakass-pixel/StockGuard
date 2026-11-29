using Microsoft.AspNetCore.Http;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionCookieService
{
    public const string CookieName =
        "__Host-StockGuard.Session";

    internal void Write(
        HttpResponse response,
        string token,
        bool rememberMe,
        DateTimeOffset absoluteExpiration)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        if (!response.HttpContext.Request.IsHttps)
        {
            throw new InvalidOperationException(
                "Session cookies require HTTPS.");
        }

        if (absoluteExpiration <= DateTimeOffset.UtcNow)
        {
            throw new ArgumentException(
                "Session expiration must be in the future.",
                nameof(absoluteExpiration));
        }

        var options = CreateOptions();

        if (rememberMe)
        {
            options.Expires = absoluteExpiration;
        }

        response.Cookies.Append(
            CookieName,
            token,
            options);
    }

    internal string? Read(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!request.IsHttps)
        {
            return null;
        }

        var matchingCookies = 0;

        foreach (var header in request.Headers.Cookie)
        {
            if (string.IsNullOrEmpty(header))
            {
                continue;
            }

            foreach (var segment in header.Split(';'))
            {
                var separator = segment.IndexOf('=');

                if (separator < 0)
                {
                    continue;
                }

                var name = segment[..separator].Trim();

                if (!string.Equals(
                    name,
                    CookieName,
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matchingCookies++;

                if (matchingCookies > 1)
                {
                    return "invalid-duplicate-session-cookie";
                }
            }
        }

        return request.Cookies.TryGetValue(
            CookieName,
            out var token)
                ? token
                : null;
    }

    internal void Delete(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        if (!response.HttpContext.Request.IsHttps)
        {
            throw new InvalidOperationException(
                "Session cookies require HTTPS.");
        }

        response.Cookies.Delete(
            CookieName,
            CreateOptions());
    }

    private static CookieOptions CreateOptions()
    {
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true
        };
    }
}

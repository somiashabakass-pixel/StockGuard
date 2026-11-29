using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace StockGuard.Api.Services.Auth;

public sealed class AntiforgeryValidationService
{
    private readonly IAntiforgery _antiforgery;

    public AntiforgeryValidationService(
        IAntiforgery antiforgery)
    {
        _antiforgery = antiforgery;
    }

    public async Task<bool> ValidateAsync(
        HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.RequestAborted.ThrowIfCancellationRequested();

        if (!context.Request.IsHttps)
        {
            return false;
        }

        var request = context.Request;

        if (HttpMethods.IsGet(request.Method) ||
            HttpMethods.IsHead(request.Method) ||
            HttpMethods.IsOptions(request.Method))
        {
            return true;
        }

        if (!request.Headers.TryGetValue(
            AntiforgeryTokenService.RequestHeaderName,
            out var headerValues))
        {
            return false;
        }

        if (headerValues.Count != 1)
        {
            return false;
        }

        var token = headerValues[0];

        if (string.IsNullOrWhiteSpace(token) ||
            token.Length > 4096 ||
            token.Contains(',') ||
            token.Any(char.IsWhiteSpace) ||
            token.Any(char.IsControl))
        {
            return false;
        }

        try
        {
            await _antiforgery.ValidateRequestAsync(context);

            context.RequestAborted.ThrowIfCancellationRequested();

            return true;
        }
        catch (AntiforgeryValidationException)
        {
            context.RequestAborted.ThrowIfCancellationRequested();

            return false;
        }
    }
}

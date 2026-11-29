using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace StockGuard.Api.Services.Auth;

public sealed class SessionTokenGenerator
{
    public const int TokenByteLength = 32;

    public const int EncodedTokenLength = 43;

    public const int TokenHashLength = 64;

    public string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(
            TokenByteLength);

        try
        {
            return WebEncoders.Base64UrlEncode(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public bool TryHashToken(
        string? token,
        out string tokenHash)
    {
        tokenHash = string.Empty;

        if (token is null ||
            token.Length != EncodedTokenLength)
        {
            return false;
        }

        foreach (var character in token)
        {
            if (!char.IsAsciiLetterOrDigit(character) &&
                character != '-' &&
                character != '_')
            {
                return false;
            }
        }

        byte[] bytes;

        try
        {
            bytes = WebEncoders.Base64UrlDecode(token);
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            if (bytes.Length != TokenByteLength)
            {
                return false;
            }

            if (!string.Equals(
                WebEncoders.Base64UrlEncode(bytes),
                token,
                StringComparison.Ordinal))
            {
                return false;
            }

            var hash = SHA256.HashData(bytes);

            tokenHash = Convert.ToHexString(hash);

            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
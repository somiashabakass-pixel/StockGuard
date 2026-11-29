using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using StockGuard.Api.Services.Auth;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class SessionTokenGeneratorTests
{
    private readonly SessionTokenGenerator _generator = new();

    [Fact]
    public void GenerateToken_HasExpectedLength()
    {
        var token = _generator.GenerateToken();

        Assert.Equal(43, token.Length);
    }

    [Fact]
    public void GenerateToken_UsesUrlSafeCharacters()
    {
        var token = _generator.GenerateToken();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
    }

    [Fact]
    public void GenerateToken_Contains32Bytes()
    {
        var token = _generator.GenerateToken();

        var bytes = WebEncoders.Base64UrlDecode(token);

        Assert.Equal(32, bytes.Length);
    }

    [Fact]
    public void GenerateToken_ProducesUniqueSample()
    {
        var tokens = Enumerable.Range(0, 1000)
            .Select(_ => _generator.GenerateToken())
            .ToArray();

        Assert.Equal(1000, tokens.Distinct().Count());
    }

    [Fact]
    public void TryHashToken_ProducesExpectedFormat()
    {
        var token = _generator.GenerateToken();

        Assert.True(
            _generator.TryHashToken(token, out var hash));

        Assert.Matches("^[0-9A-F]{64}$", hash);
    }

    [Fact]
    public void TryHashToken_IsDeterministic()
    {
        var token = _generator.GenerateToken();

        Assert.True(
            _generator.TryHashToken(token, out var first));

        Assert.True(
            _generator.TryHashToken(token, out var second));

        Assert.Equal(first, second);
    }

    [Fact]
    public void TryHashToken_MatchesIndependentSha256()
    {
        var token = _generator.GenerateToken();

        var bytes = WebEncoders.Base64UrlDecode(token);

        var expected = Convert.ToHexString(
            SHA256.HashData(bytes));

        Assert.True(
            _generator.TryHashToken(token, out var actual));

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData(" ")]
    public void TryHashToken_RejectsInvalidInput(string? token)
    {
        Assert.False(
            _generator.TryHashToken(token, out var hash));

        Assert.Empty(hash);
    }

    [Theory]
    [InlineData('+')]
    [InlineData('/')]
    [InlineData('=')]
    [InlineData(' ')]
    [InlineData('\n')]
    public void TryHashToken_RejectsInvalidCharacters(char character)
    {
        var token = new string('A', 42) + character;

        Assert.False(
            _generator.TryHashToken(token, out var hash));

        Assert.Empty(hash);
    }

    [Theory]
    [InlineData(42)]
    [InlineData(44)]
    [InlineData(1000)]
    public void TryHashToken_RejectsInvalidLength(int length)
    {
        var token = new string('A', length);

        Assert.False(
            _generator.TryHashToken(token, out var hash));

        Assert.Empty(hash);
    }

    [Fact]
    public void TryHashToken_RejectsNoncanonicalEncoding()
    {
        var token = new string('A', 42) + "B";

        Assert.False(
            _generator.TryHashToken(token, out var hash));

        Assert.Empty(hash);
    }

    [Fact]
    public async Task GenerateToken_SupportsConcurrentCalls()
    {
        var tasks = Enumerable.Range(0, 100)
            .Select(_ => Task.Run(() =>
            {
                var token = _generator.GenerateToken();

                Assert.True(
                    _generator.TryHashToken(token, out var hash));

                Assert.Equal(64, hash.Length);

                return token;
            }));

        var tokens = await Task.WhenAll(tasks);

        Assert.Equal(100, tokens.Distinct().Count());
    }

    [Fact]
    public void DifferentTokens_ProduceDifferentHashes()
    {
        var first = _generator.GenerateToken();
        var second = _generator.GenerateToken();

        Assert.True(
            _generator.TryHashToken(first, out var firstHash));

        Assert.True(
            _generator.TryHashToken(second, out var secondHash));

        Assert.NotEqual(firstHash, secondHash);
    }
}
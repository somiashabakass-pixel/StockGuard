using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using SessionOptions = StockGuard.Api.Services.Auth.SessionOptions;

namespace StockGuard.Tests.Http;

public sealed class SessionOptionsTests
{
    [Fact]
    public void DefaultPolicy_IsValid()
    {
        Assert.True(new SessionOptions().IsValid());
    }

    [Fact]
    public void DefaultPolicy_HasExpectedTimeouts()
    {
        var options = new SessionOptions();

        Assert.Equal(
            TimeSpan.FromMinutes(30),
            options.StandardIdleTimeout);

        Assert.Equal(
            TimeSpan.FromHours(12),
            options.StandardAbsoluteLifetime);

        Assert.Equal(
            TimeSpan.FromDays(7),
            options.RememberMeIdleTimeout);

        Assert.Equal(
            TimeSpan.FromDays(30),
            options.RememberMeAbsoluteLifetime);
    }

    [Theory]
    [InlineData("ZeroIdle")]
    [InlineData("NegativeIdle")]
    [InlineData("StandardAbsoluteTooShort")]
    [InlineData("StandardAbsoluteTooLong")]
    [InlineData("RememberIdleTooShort")]
    [InlineData("RememberAbsoluteTooShort")]
    [InlineData("RememberAbsoluteBelowStandard")]
    [InlineData("RememberAbsoluteTooLong")]
    public void InvalidPolicy_IsRejected(string scenario)
    {
        var options = new SessionOptions();

        switch (scenario)
        {
            case "ZeroIdle":
                options.StandardIdleTimeout = TimeSpan.Zero;
                break;

            case "NegativeIdle":
                options.StandardIdleTimeout =
                    TimeSpan.FromMinutes(-1);
                break;

            case "StandardAbsoluteTooShort":
                options.StandardAbsoluteLifetime =
                    TimeSpan.FromMinutes(15);
                break;

            case "StandardAbsoluteTooLong":
                options.StandardAbsoluteLifetime =
                    TimeSpan.FromHours(25);
                break;

            case "RememberIdleTooShort":
                options.RememberMeIdleTimeout =
                    TimeSpan.FromMinutes(15);
                break;

            case "RememberAbsoluteTooShort":
                options.RememberMeAbsoluteLifetime =
                    TimeSpan.FromDays(6);
                break;

            case "RememberAbsoluteBelowStandard":
                options.RememberMeIdleTimeout =
                    TimeSpan.FromHours(1);

                options.RememberMeAbsoluteLifetime =
                    TimeSpan.FromHours(2);
                break;

            case "RememberAbsoluteTooLong":
                options.RememberMeAbsoluteLifetime =
                    TimeSpan.FromDays(31);
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(scenario));
        }

        Assert.False(options.IsValid());
    }

    [Fact]
    public void CustomValidPolicy_IsAccepted()
    {
        var options = new SessionOptions
        {
            StandardIdleTimeout = TimeSpan.FromMinutes(15),
            StandardAbsoluteLifetime = TimeSpan.FromHours(8),
            RememberMeIdleTimeout = TimeSpan.FromDays(3),
            RememberMeAbsoluteLifetime = TimeSpan.FromDays(14)
        };

        Assert.True(options.IsValid());
    }

    [Fact]
    public void OptionsValidation_RejectsInvalidConfiguration()
    {
        var services = new ServiceCollection();

        services.AddOptions<SessionOptions>()
            .Configure(options =>
            {
                options.StandardIdleTimeout = TimeSpan.Zero;
            })
            .Validate(
                options => options.IsValid(),
                "Invalid session security configuration.");

        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
        {
            _ = provider
                .GetRequiredService<IOptions<SessionOptions>>()
                .Value;
        });
    }
}
namespace StockGuard.Api.Services.Auth;

public sealed class SessionOptions
{
    public const string SectionName = "Authentication:Sessions";

    public TimeSpan StandardIdleTimeout { get; set; }
        = TimeSpan.FromMinutes(30);

    public TimeSpan StandardAbsoluteLifetime { get; set; }
        = TimeSpan.FromHours(12);

    public TimeSpan RememberMeIdleTimeout { get; set; }
        = TimeSpan.FromDays(7);

    public TimeSpan RememberMeAbsoluteLifetime { get; set; }
        = TimeSpan.FromDays(30);

    public bool IsValid()
    {
        return StandardIdleTimeout > TimeSpan.Zero
            && StandardAbsoluteLifetime >= StandardIdleTimeout
            && StandardAbsoluteLifetime <= TimeSpan.FromHours(24)
            && RememberMeIdleTimeout >= StandardIdleTimeout
            && RememberMeAbsoluteLifetime >= RememberMeIdleTimeout
            && RememberMeAbsoluteLifetime >= StandardAbsoluteLifetime
            && RememberMeAbsoluteLifetime <= TimeSpan.FromDays(30);
    }
}
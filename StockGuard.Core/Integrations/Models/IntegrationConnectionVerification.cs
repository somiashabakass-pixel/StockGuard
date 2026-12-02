namespace StockGuard.Core.Integrations.Models;

public sealed record IntegrationConnectionVerification(
    bool IsSuccessful,
    string? ExternalStoreId,
    string? ExternalStoreName,
    IReadOnlyList<string> GrantedPermissions,
    DateTimeOffset VerifiedAtUtc,
    string? FailureCode);

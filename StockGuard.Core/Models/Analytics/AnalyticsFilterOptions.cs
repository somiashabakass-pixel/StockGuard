namespace StockGuard.Core.Models.Analytics;

public sealed record AnalyticsResourceOption(
    Guid Id,
    string Name,
    bool IsActive);

public sealed record AnalyticsFilterOptions(
    IReadOnlyList<AnalyticsResourceOption> Stores,
    IReadOnlyList<AnalyticsResourceOption> Warehouses);

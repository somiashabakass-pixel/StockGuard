namespace StockGuard.Core.Models.Analytics;

public sealed record FinancialAnalyticsSummary(
    long TotalExposureCount,
    long ValuedExposureCount,
    long FinancialCaseCount,
    IReadOnlyList<FinancialCurrencySummary> Currencies)
{
    public bool HasData =>
        TotalExposureCount > 0 ||
        FinancialCaseCount > 0;

    public long UnvaluedExposureCount =>
        TotalExposureCount - ValuedExposureCount;

    public decimal? ValuationCoveragePercentage =>
        TotalExposureCount == 0
            ? null
            : Math.Round(
                (decimal)ValuedExposureCount /
                TotalExposureCount * 100m,
                2,
                MidpointRounding.AwayFromZero);
}

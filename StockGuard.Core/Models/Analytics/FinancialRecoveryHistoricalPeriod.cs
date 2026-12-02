namespace StockGuard.Core.Models.Analytics;

public sealed record FinancialRecoveryHistoricalPeriod(
    DateTime PeriodStartUtc,
    string CurrencyCode,
    long VerifiedRecoveryTransactionCount,
    decimal RecoveredAmount);

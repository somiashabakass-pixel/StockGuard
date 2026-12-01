namespace StockGuard.Core.Models.Analytics;

public sealed record FinancialCurrencySummary(
    string CurrencyCode,
    long ValuedExposureCount,
    decimal? EstimatedExposureAmount,
    long FinancialCaseCount,
    long CasesWithPotentialLoss,
    decimal? PotentialLossAmount,
    long CasesWithConfirmedLoss,
    decimal? ConfirmedLossAmount,
    long CasesWithRecoverableAmount,
    decimal? RecoverableAmount,
    long VerifiedRecoveryTransactionCount,
    decimal? RecoveredAmount,
    decimal? OutstandingRecoveryAmount,
    decimal? RecoveryRatePercentage,
    long CasesWithRecoveryIntegrityIssues);

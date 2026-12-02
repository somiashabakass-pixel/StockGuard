using Microsoft.EntityFrameworkCore;
using StockGuard.Core.Models.Analytics;
using StockGuard.Infrastructure.Data.Entities;

namespace StockGuard.Infrastructure.Data;

public sealed class InventoryAnalyticsService
{
    private readonly StockGuardDbContext _context;

    public InventoryAnalyticsService(
        StockGuardDbContext context)
    {
        _context = context;
    }

    public async Task<AnalyticsFilterOptions> GetFilterOptionsAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Organization ID is required.",
                nameof(organizationId));
        }

        var stores = await _context.Stores
            .AsNoTracking()
            .Where(store =>
                store.OrganizationId == organizationId)
            .OrderByDescending(store => store.IsActive)
            .ThenBy(store => store.Name)
            .ThenBy(store => store.Id)
            .Select(store => new AnalyticsResourceOption(
                store.Id,
                store.Name,
                store.IsActive))
            .ToListAsync(cancellationToken);

        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Where(warehouse =>
                warehouse.OrganizationId == organizationId)
            .OrderByDescending(warehouse => warehouse.IsActive)
            .ThenBy(warehouse => warehouse.Name)
            .ThenBy(warehouse => warehouse.Id)
            .Select(warehouse => new AnalyticsResourceOption(
                warehouse.Id,
                warehouse.Name,
                warehouse.IsActive))
            .ToListAsync(cancellationToken);

        return new AnalyticsFilterOptions(
            stores.AsReadOnly(),
            warehouses.AsReadOnly());
    }

    private IQueryable<AuditRun> CreateCompletedAuditQuery(
        InventoryAnalyticsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        query.Validate();

        var audits = _context.AuditRuns
            .AsNoTracking()
            .Where(audit =>
                audit.OrganizationId == query.OrganizationId &&
                audit.Status == "Completed" &&
                audit.CompletedAtUtc.HasValue);

        if (query.StoreId.HasValue)
        {
            audits = audits.Where(audit =>
                audit.StoreId == query.StoreId.Value);
        }

        if (query.WarehouseId.HasValue)
        {
            audits = audits.Where(audit =>
                audit.WarehouseId == query.WarehouseId.Value);
        }

        if (query.FromUtc.HasValue)
        {
            audits = audits.Where(audit =>
                audit.CompletedAtUtc >= query.FromUtc.Value);
        }

        if (query.ToUtcExclusive.HasValue)
        {
            audits = audits.Where(audit =>
                audit.CompletedAtUtc < query.ToUtcExclusive.Value);
        }

        return audits;
    }

    public async Task<InventoryAnalyticsSummary?>
        GetLatestAuditAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return await CreateCompletedAuditQuery(query)
            .OrderByDescending(audit => audit.CompletedAtUtc)
            .ThenByDescending(audit => audit.Id)
            .Select(audit => new InventoryAnalyticsSummary(
                audit.Id,
                audit.StoreId,
                audit.WarehouseId,
                audit.StartedAtUtc,
                audit.CompletedAtUtc!.Value,
                audit.TotalProducts,
                audit.MatchingProducts,
                audit.MismatchedProducts,
                audit.MissingProducts,
                audit.TotalUnitsDiscrepancy))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private IQueryable<AuditRun> CreateLatestAuditPerPairQuery(
        InventoryAnalyticsQuery query)
    {
        var completedAudits = CreateCompletedAuditQuery(query);

        var latestAuditIds = completedAudits
            .GroupBy(audit => new
            {
                audit.StoreId,
                audit.WarehouseId
            })
            .Select(group => group
                .OrderByDescending(audit => audit.CompletedAtUtc)
                .ThenByDescending(audit => audit.Id)
                .Select(audit => audit.Id)
                .First());

        return completedAudits.Where(audit =>
            latestAuditIds.Contains(audit.Id));
    }

    public async Task<ConsolidatedInventoryAnalyticsSummary>
        GetConsolidatedSummaryAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var latestAudits = CreateLatestAuditPerPairQuery(query);

        var aggregate = await latestAudits
            .GroupBy(audit => audit.OrganizationId)
            .Select(group => new
            {
                AuditedStoreCount = group
                    .Select(audit => audit.StoreId)
                    .Distinct()
                    .LongCount(),

                AuditedWarehouseCount = group
                    .Select(audit => audit.WarehouseId)
                    .Distinct()
                    .LongCount(),

                AuditedStoreWarehousePairCount =
                    group.LongCount(),

                TotalProductComparisons = group.Sum(
                    audit => (long)audit.TotalProducts),

                MatchingProductComparisons = group.Sum(
                    audit => (long)audit.MatchingProducts),

                MismatchedProductComparisons = group.Sum(
                    audit => (long)audit.MismatchedProducts),

                MissingProductComparisons = group.Sum(
                    audit => (long)audit.MissingProducts),

                TotalUnitsDiscrepancy = group.Sum(
                    audit => audit.TotalUnitsDiscrepancy),

                OldestSelectedAuditCompletedAtUtc =
                    group.Min(audit => audit.CompletedAtUtc),

                LatestSelectedAuditCompletedAtUtc =
                    group.Max(audit => audit.CompletedAtUtc)
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (aggregate is null)
        {
            return new ConsolidatedInventoryAnalyticsSummary(
                0, 0, 0, 0, 0, 0, 0, 0, null, null);
        }

        return new ConsolidatedInventoryAnalyticsSummary(
            aggregate.AuditedStoreCount,
            aggregate.AuditedWarehouseCount,
            aggregate.AuditedStoreWarehousePairCount,
            aggregate.TotalProductComparisons,
            aggregate.MatchingProductComparisons,
            aggregate.MismatchedProductComparisons,
            aggregate.MissingProductComparisons,
            aggregate.TotalUnitsDiscrepancy,
            aggregate.OldestSelectedAuditCompletedAtUtc,
            aggregate.LatestSelectedAuditCompletedAtUtc);
    }


    private sealed record FinancialExposureTotals(
        string? CurrencyCode,
        long ExposureCount,
        long ValuedExposureCount,
        decimal? EstimatedExposureAmount);

    private async Task<List<FinancialExposureTotals>>
        GetFinancialExposureTotalsAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken)
    {
        var latestAuditIds = CreateLatestAuditPerPairQuery(query)
            .Select(audit => audit.Id);

        return await _context.FinancialExposures
            .AsNoTracking()
            .Where(exposure =>
                exposure.OrganizationId == query.OrganizationId &&
                latestAuditIds.Contains(exposure.AuditRunId))
            .GroupBy(exposure => exposure.CurrencyCode)
            .Select(group => new FinancialExposureTotals(
                group.Key,
                group.LongCount(),
                group.LongCount(exposure =>
                    exposure.EstimatedExposureAmount.HasValue),
                group.LongCount(exposure =>
                    exposure.EstimatedExposureAmount.HasValue) == 0
                    ? null
                    : group.Sum(exposure =>
                        exposure.EstimatedExposureAmount)))
            .ToListAsync(cancellationToken);
    }


    private sealed record FinancialCaseTotals(
        string CurrencyCode,
        long FinancialCaseCount,
        long CasesWithPotentialLoss,
        decimal? PotentialLossAmount,
        long CasesWithConfirmedLoss,
        decimal? ConfirmedLossAmount,
        long CasesWithRecoverableAmount,
        decimal? RecoverableAmount);

    private IQueryable<FinancialLossCase>
        CreateFinancialCaseQuery(
            InventoryAnalyticsQuery query)
    {
        var cases = _context.FinancialLossCases
            .AsNoTracking()
            .Where(item =>
                item.OrganizationId == query.OrganizationId);

        if (query.StoreId.HasValue)
        {
            cases = cases.Where(item =>
                item.StoreId == query.StoreId.Value);
        }

        if (query.WarehouseId.HasValue)
        {
            cases = cases.Where(item =>
                item.WarehouseId == query.WarehouseId.Value);
        }

        if (query.FromUtc.HasValue)
        {
            cases = cases.Where(item =>
                item.FirstObservedAtUtc >= query.FromUtc.Value);
        }

        if (query.ToUtcExclusive.HasValue)
        {
            cases = cases.Where(item =>
                item.FirstObservedAtUtc <
                query.ToUtcExclusive.Value);
        }

        return cases;
    }

    private async Task<List<FinancialCaseTotals>>
        GetFinancialCaseTotalsAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken)
    {
        return await CreateFinancialCaseQuery(query)
            .GroupBy(item => item.CurrencyCode)
            .Select(group => new FinancialCaseTotals(
                group.Key,
                group.LongCount(),

                group.LongCount(item =>
                    item.PotentialLossAmount.HasValue),

                group.LongCount(item =>
                    item.PotentialLossAmount.HasValue) == 0
                    ? null
                    : group.Sum(item =>
                        item.PotentialLossAmount),

                group.LongCount(item =>
                    item.ConfirmedLossAmount.HasValue),

                group.LongCount(item =>
                    item.ConfirmedLossAmount.HasValue) == 0
                    ? null
                    : group.Sum(item =>
                        item.ConfirmedLossAmount),

                group.LongCount(item =>
                    item.RecoverableAmount.HasValue),

                group.LongCount(item =>
                    item.RecoverableAmount.HasValue) == 0
                    ? null
                    : group.Sum(item =>
                        item.RecoverableAmount)))
            .ToListAsync(cancellationToken);
    }


    private sealed record FinancialRecoveryTotals(
        string CurrencyCode,
        long VerifiedRecoveryTransactionCount,
        decimal RecoveredAmount,
        decimal? OutstandingRecoveryAmount,
        long CasesWithRecoveryIntegrityIssues);

    private async Task<List<FinancialRecoveryTotals>>
        GetFinancialRecoveryTotalsAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken)
    {
        var cases = CreateFinancialCaseQuery(query);

        var verifiedRecoveries = _context
            .FinancialRecoveryTransactions
            .AsNoTracking()
            .Where(transaction =>
                transaction.OrganizationId ==
                    query.OrganizationId &&
                transaction.VerifiedAtUtc.HasValue &&
                transaction.VerifiedByUserId.HasValue)
            .GroupBy(transaction =>
                transaction.FinancialLossCaseId)
            .Select(group => new
            {
                CaseId = group.Key,
                TransactionCount = group.LongCount(),
                RecoveredAmount = group.Sum(
                    transaction => transaction.Amount)
            });

        var caseBalances =
            from item in cases
            join recovery in verifiedRecoveries
                on item.Id equals recovery.CaseId
                into recoveryGroup
            from recovery in recoveryGroup.DefaultIfEmpty()
            select new
            {
                item.CurrencyCode,
                item.RecoverableAmount,

                TransactionCount =
                    (long?)recovery.TransactionCount ?? 0L,

                RecoveredAmount =
                    (decimal?)recovery.RecoveredAmount ?? 0m
            };

        return await caseBalances
            .GroupBy(item => item.CurrencyCode)
            .Select(group => new FinancialRecoveryTotals(
                group.Key,

                group.Sum(item =>
                    item.TransactionCount),

                group.Sum(item =>
                    item.RecoveredAmount),

                group.LongCount(item =>
                    item.RecoverableAmount.HasValue) == 0
                    ? null
                    : group.Sum(item =>
                        item.RecoverableAmount.HasValue &&
                        item.RecoverableAmount.Value >
                            item.RecoveredAmount
                            ? item.RecoverableAmount.Value -
                                item.RecoveredAmount
                            : 0m),

                group.LongCount(item =>
                    item.RecoveredAmount > 0m &&
                    (!item.RecoverableAmount.HasValue ||
                     item.RecoveredAmount >
                        item.RecoverableAmount.Value))))
            .ToListAsync(cancellationToken);
    }


    public async Task<FinancialAnalyticsSummary>
        GetFinancialSummaryAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.RepeatableRead,
                cancellationToken);

        var exposures =
            await GetFinancialExposureTotalsAsync(
                query, cancellationToken);

        var cases =
            await GetFinancialCaseTotalsAsync(
                query, cancellationToken);

        var recoveries =
            await GetFinancialRecoveryTotalsAsync(
                query, cancellationToken);

        var currencies = exposures
            .Where(item => item.CurrencyCode is not null)
            .Select(item => item.CurrencyCode!)
            .Concat(cases.Select(item => item.CurrencyCode))
            .Concat(recoveries.Select(item => item.CurrencyCode))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(currency => currency, StringComparer.Ordinal);

        var exposureLookup = exposures
            .Where(item => item.CurrencyCode is not null)
            .ToDictionary(
                item => item.CurrencyCode!,
                StringComparer.Ordinal);

        var caseLookup = cases.ToDictionary(
            item => item.CurrencyCode,
            StringComparer.Ordinal);

        var recoveryLookup = recoveries.ToDictionary(
            item => item.CurrencyCode,
            StringComparer.Ordinal);

        var summaries = new List<FinancialCurrencySummary>();

        foreach (var currency in currencies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            exposureLookup.TryGetValue(
                currency, out var exposure);

            caseLookup.TryGetValue(
                currency, out var financialCase);

            recoveryLookup.TryGetValue(
                currency, out var recovery);

            var recoverableAmount =
                financialCase?.RecoverableAmount;

            var recoveredAmount =
                recovery?.RecoveredAmount;

            var integrityIssues =
                recovery?.CasesWithRecoveryIntegrityIssues ?? 0L;

            decimal? recoveryRate = null;

            if (financialCase is not null &&
                financialCase.CasesWithRecoverableAmount ==
                    financialCase.FinancialCaseCount &&
                recoverableAmount is > 0m &&
                recoveredAmount.HasValue &&
                integrityIssues == 0)
            {
                recoveryRate = Math.Round(
                    recoveredAmount.Value /
                    recoverableAmount.Value * 100m,
                    2,
                    MidpointRounding.AwayFromZero);
            }

            summaries.Add(new FinancialCurrencySummary(
                currency,
                exposure?.ValuedExposureCount ?? 0L,
                exposure?.EstimatedExposureAmount,
                financialCase?.FinancialCaseCount ?? 0L,
                financialCase?.CasesWithPotentialLoss ?? 0L,
                financialCase?.PotentialLossAmount,
                financialCase?.CasesWithConfirmedLoss ?? 0L,
                financialCase?.ConfirmedLossAmount,
                financialCase?.CasesWithRecoverableAmount ?? 0L,
                recoverableAmount,
                recovery?.VerifiedRecoveryTransactionCount ?? 0L,
                recoveredAmount,
                recovery?.OutstandingRecoveryAmount,
                recoveryRate,
                integrityIssues));
        }

        var summary = new FinancialAnalyticsSummary(
            exposures.Sum(item => item.ExposureCount),
            exposures.Sum(item => item.ValuedExposureCount),
            cases.Sum(item => item.FinancialCaseCount),
            summaries.AsReadOnly());

        await transaction.CommitAsync(cancellationToken);

        return summary;
    }


    public async Task<InventorySeveritySummary>
        GetSeveritySummaryAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var latestAuditIds =
            CreateLatestAuditPerPairQuery(query)
                .Select(audit => audit.Id);

        var counts = await _context
            .Set<AuditResultEntity>()
            .AsNoTracking()
            .Where(result =>
                latestAuditIds.Contains(result.AuditRunId))
            .GroupBy(result => result.Severity)
            .Select(group => new
            {
                Severity = group.Key,
                Count = group.LongCount()
            })
            .ToListAsync(cancellationToken);

        long high = 0;
        long medium = 0;
        long low = 0;
        long missing = 0;
        long matching = 0;
        long unclassified = 0;

        foreach (var item in counts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            switch (item.Severity)
            {
                case "High":
                    high = item.Count;
                    break;

                case "Medium":
                    medium = item.Count;
                    break;

                case "Low":
                    low = item.Count;
                    break;

                case "Missing":
                    missing = item.Count;
                    break;

                case "None":
                    matching = item.Count;
                    break;

                default:
                    unclassified = checked(
                        unclassified + item.Count);
                    break;
            }
        }

        return new InventorySeveritySummary(
            high,
            medium,
            low,
            missing,
            matching,
            unclassified);
    }

    public async Task<IReadOnlyList<InventoryPairPerformance>>
        GetPairPerformanceAsync(
            InventoryAnalyticsQuery query,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var rows = await CreateLatestAuditPerPairQuery(query)
            .OrderBy(audit => audit.Store.Name)
            .ThenBy(audit => audit.Warehouse.Name)
            .ThenBy(audit => audit.StoreId)
            .ThenBy(audit => audit.WarehouseId)
            .Select(audit => new InventoryPairPerformance(
                audit.Id,
                audit.StoreId,
                audit.Store.Name,
                audit.WarehouseId,
                audit.Warehouse.Name,
                audit.CompletedAtUtc!.Value,
                audit.TotalProducts,
                audit.MatchingProducts,
                audit.MismatchedProducts,
                audit.MissingProducts,
                audit.TotalUnitsDiscrepancy))
            .ToListAsync(cancellationToken);

        return rows.AsReadOnly();
    }

    public async Task<IReadOnlyList<InventoryHistoricalPeriod>>
        GetHistoricalInventoryAsync(
            InventoryAnalyticsQuery query,
            AnalyticsReportingInterval interval,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var audits = CreateCompletedAuditQuery(query);

        var periods = interval switch
        {
            AnalyticsReportingInterval.Daily =>
                audits.GroupBy(audit =>
                    DateOnly.FromDateTime(
                        audit.CompletedAtUtc!.Value)),

            AnalyticsReportingInterval.Weekly =>
                audits.GroupBy(audit =>
                    DateOnly.FromDateTime(
                        audit.CompletedAtUtc!.Value)
                        .AddDays(
                            -(((int)audit.CompletedAtUtc.Value.DayOfWeek
                                + 6) % 7))),

            AnalyticsReportingInterval.Monthly =>
                audits.GroupBy(audit =>
                    DateOnly.FromDateTime(
                        audit.CompletedAtUtc!.Value)
                        .AddDays(
                            1 - audit.CompletedAtUtc.Value.Day)),

            _ => throw new ArgumentOutOfRangeException(
                nameof(interval),
                "Unsupported reporting interval.")
        };

        var aggregates = await periods
            .Select(group => new
            {
                PeriodStartUtc = group.Key,

                CompletedAuditCount = group.LongCount(),

                TotalProductComparisons = group.Sum(
                    audit => (long)audit.TotalProducts),

                MatchingProductComparisons = group.Sum(
                    audit => (long)audit.MatchingProducts),

                MismatchedProductComparisons = group.Sum(
                    audit => (long)audit.MismatchedProducts),

                MissingProductComparisons = group.Sum(
                    audit => (long)audit.MissingProducts),

                TotalUnitsDiscrepancy = group.Sum(
                    audit => audit.TotalUnitsDiscrepancy)
            })
            .OrderBy(period => period.PeriodStartUtc)
            .ToListAsync(cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        var rows = aggregates
            .Select(period => new InventoryHistoricalPeriod(
                period.PeriodStartUtc.ToDateTime(
                    TimeOnly.MinValue,
                    DateTimeKind.Utc),
                period.CompletedAuditCount,
                period.TotalProductComparisons,
                period.MatchingProductComparisons,
                period.MismatchedProductComparisons,
                period.MissingProductComparisons,
                period.TotalUnitsDiscrepancy))
            .ToList();

        return rows.AsReadOnly();
    }

    public async Task<IReadOnlyList<FinancialRecoveryHistoricalPeriod>>
        GetHistoricalRecoveryAsync(
            InventoryAnalyticsQuery query,
            AnalyticsReportingInterval interval,
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        query.Validate();

        var transactions = _context
            .Set<FinancialRecoveryTransaction>()
            .AsNoTracking()
            .Where(transaction =>
                transaction.OrganizationId == query.OrganizationId &&
                transaction.VerifiedAtUtc.HasValue &&
                transaction.VerifiedByUserId.HasValue);

        if (query.StoreId.HasValue)
        {
            transactions = transactions.Where(transaction =>
                transaction.FinancialLossCase.StoreId ==
                    query.StoreId.Value);
        }

        if (query.WarehouseId.HasValue)
        {
            transactions = transactions.Where(transaction =>
                transaction.FinancialLossCase.WarehouseId ==
                    query.WarehouseId.Value);
        }

        if (query.FromUtc.HasValue)
        {
            transactions = transactions.Where(transaction =>
                transaction.RecoveredAtUtc >= query.FromUtc.Value);
        }

        if (query.ToUtcExclusive.HasValue)
        {
            transactions = transactions.Where(transaction =>
                transaction.RecoveredAtUtc <
                    query.ToUtcExclusive.Value);
        }

        var periods = interval switch
        {
            AnalyticsReportingInterval.Daily =>
                transactions.GroupBy(transaction => new
                {
                    Period = DateOnly.FromDateTime(
                        transaction.RecoveredAtUtc),
                    transaction.CurrencyCode
                }),

            AnalyticsReportingInterval.Weekly =>
                transactions.GroupBy(transaction => new
                {
                    Period = DateOnly.FromDateTime(
                        transaction.RecoveredAtUtc)
                        .AddDays(
                            -(((int)transaction.RecoveredAtUtc.DayOfWeek
                                + 6) % 7)),
                    transaction.CurrencyCode
                }),

            AnalyticsReportingInterval.Monthly =>
                transactions.GroupBy(transaction => new
                {
                    Period = DateOnly.FromDateTime(
                        transaction.RecoveredAtUtc)
                        .AddDays(
                            1 - transaction.RecoveredAtUtc.Day),
                    transaction.CurrencyCode
                }),

            _ => throw new ArgumentOutOfRangeException(
                nameof(interval),
                "Unsupported reporting interval.")
        };

        var aggregates = await periods
            .Select(group => new
            {
                group.Key.Period,
                group.Key.CurrencyCode,

                VerifiedRecoveryTransactionCount =
                    group.LongCount(),

                RecoveredAmount = group.Sum(
                    transaction => transaction.Amount)
            })
            .OrderBy(period => period.Period)
            .ThenBy(period => period.CurrencyCode)
            .ToListAsync(cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        var rows = aggregates
            .Select(period => new FinancialRecoveryHistoricalPeriod(
                period.Period.ToDateTime(
                    TimeOnly.MinValue,
                    DateTimeKind.Utc),
                period.CurrencyCode,
                period.VerifiedRecoveryTransactionCount,
                period.RecoveredAmount))
            .ToList();

        return rows.AsReadOnly();
    }
}

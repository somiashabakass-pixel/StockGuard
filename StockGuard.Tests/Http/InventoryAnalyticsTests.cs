using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using StockGuard.Infrastructure.Data.Entities;
using StockGuard.Tests.Integration;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class InventoryAnalyticsTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    public InventoryAnalyticsTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Summary_ReturnsAccurateTenantScopedAnalytics()
    {
        _factory.VerifyDatabaseIsolation();

        await using var db = TestDatabase.CreateContext();

        Assert.Equal(
            "stockguard_test",
            db.Database.GetDbConnection().Database);

        var first = new Organization
        {
            Name = $"Analytics-A-{Guid.NewGuid():N}"
        };

        var second = new Organization
        {
            Name = $"Analytics-B-{Guid.NewGuid():N}"
        };

        var firstStore = new Store
        {
            OrganizationId = first.Id,
            Name = "First Store",
            ShopifyDomain = $"{Guid.NewGuid():N}.myshopify.com"
        };

        var secondStore = new Store
        {
            OrganizationId = second.Id,
            Name = "Second Store",
            ShopifyDomain = $"{Guid.NewGuid():N}.myshopify.com"
        };

        var firstWarehouse = new Warehouse
        {
            OrganizationId = first.Id,
            Name = "First Warehouse"
        };

        var secondWarehouse = new Warehouse
        {
            OrganizationId = second.Id,
            Name = "Second Warehouse"
        };

        var now = DateTime.UtcNow;

        var older = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            StartedAtUtc = now.AddDays(-3),
            CompletedAtUtc = now.AddDays(-3).AddMinutes(1),
            Status = "Completed",
            TotalProducts = 100,
            MatchingProducts = 90,
            MismatchedProducts = 10,
            TotalUnitsDiscrepancy = 20
        };

        var latest = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            StartedAtUtc = now.AddDays(-1),
            CompletedAtUtc = now.AddDays(-1).AddMinutes(1),
            Status = "Completed",
            TotalProducts = 1000,
            MatchingProducts = 965,
            MismatchedProducts = 25,
            MissingProducts = 10,
            TotalUnitsDiscrepancy = 87
        };

        var pending = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = firstWarehouse.Id,
            StartedAtUtc = now,
            Status = "Pending"
        };

        var foreign = new AuditRun
        {
            OrganizationId = second.Id,
            StoreId = secondStore.Id,
            WarehouseId = secondWarehouse.Id,
            StartedAtUtc = now.AddMinutes(-2),
            CompletedAtUtc = now.AddMinutes(-1),
            Status = "Completed",
            TotalProducts = 500,
            MatchingProducts = 500
        };


        var additionalWarehouse = new Warehouse
        {
            OrganizationId = first.Id,
            Name = "Additional Warehouse"
        };

        var additionalAudit = new AuditRun
        {
            OrganizationId = first.Id,
            StoreId = firstStore.Id,
            WarehouseId = additionalWarehouse.Id,
            StartedAtUtc = now.AddDays(-2),
            CompletedAtUtc = now.AddDays(-2).AddMinutes(1),
            Status = "Completed",
            TotalProducts = 500,
            MatchingProducts = 450,
            MismatchedProducts = 40,
            MissingProducts = 10,
            TotalUnitsDiscrepancy = 65
        };

        db.Organizations.AddRange(first, second);
        db.Stores.AddRange(firstStore, secondStore);
        db.Warehouses.AddRange(
            firstWarehouse, secondWarehouse, additionalWarehouse);

        db.AuditRuns.AddRange(
            older, latest, pending, foreign, additionalAudit);

        await db.SaveChangesAsync();

        try
        {
            await using var session =
                await AuthenticatedTestSession.CreateAsync(
                    _factory,
                    first.Id,
                    OrganizationRole.Viewer);

            var route =
                $"/api/organizations/{first.Id:D}" +
                "/analytics/inventory/summary";

            var foreignRoute =
                $"/api/organizations/{second.Id:D}" +
                "/analytics/inventory/summary";

            async Task<JsonElement> ReadAsync(string url)
            {
                using var response =
                    await session.Client.GetAsync(url);

                Assert.Equal(
                    HttpStatusCode.OK,
                    response.StatusCode);

                Assert.True(
                    response.Headers.CacheControl?.NoStore
                    == true);

                using var document = JsonDocument.Parse(
                    await response.Content.ReadAsStringAsync());

                return document.RootElement.Clone();
            }


            var filterOptionsRoute =
                $"/api/organizations/{first.Id:D}" +
                "/analytics/inventory/filter-options";

            var foreignFilterOptionsRoute =
                $"/api/organizations/{second.Id:D}" +
                "/analytics/inventory/filter-options";

            var filterOptions =
                await ReadAsync(filterOptionsRoute);

            var availableStores = filterOptions
                .GetProperty("stores")
                .EnumerateArray()
                .ToArray();

            var availableWarehouses = filterOptions
                .GetProperty("warehouses")
                .EnumerateArray()
                .ToArray();

            var availableStore = Assert.Single(availableStores);

            Assert.Equal(
                firstStore.Id,
                availableStore.GetProperty("id").GetGuid());

            Assert.Equal(
                firstStore.Name,
                availableStore.GetProperty("name").GetString());

            Assert.True(
                availableStore.GetProperty("isActive").GetBoolean());

            Assert.Equal(2, availableWarehouses.Length);

            Assert.Contains(
                availableWarehouses,
                warehouse => warehouse
                    .GetProperty("id").GetGuid()
                    == firstWarehouse.Id);

            Assert.Contains(
                availableWarehouses,
                warehouse => warehouse
                    .GetProperty("id").GetGuid()
                    == additionalWarehouse.Id);

            Assert.DoesNotContain(
                availableWarehouses,
                warehouse => warehouse
                    .GetProperty("id").GetGuid()
                    == secondWarehouse.Id);

            using var foreignFilterResponse =
                await session.Client.GetAsync(
                    foreignFilterOptionsRoute);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                foreignFilterResponse.StatusCode);

            using var anonymousFilterClient =
                _factory.CreateClient(
                    new WebApplicationFactoryClientOptions
                    {
                        BaseAddress = new Uri("https://localhost"),
                        AllowAutoRedirect = false
                    });

            using var anonymousFilterResponse =
                await anonymousFilterClient.GetAsync(
                    filterOptionsRoute);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                anonymousFilterResponse.StatusCode);

            var analytics =
                new StockGuard.Infrastructure.Data
                    .InventoryAnalyticsService(db);

            var consolidated =
                await analytics.GetConsolidatedSummaryAsync(
                    new StockGuard.Core.Models.Analytics
                        .InventoryAnalyticsQuery(first.Id));

            Assert.True(consolidated.HasData);
            Assert.Equal(1L, consolidated.AuditedStoreCount);
            Assert.Equal(2L, consolidated.AuditedWarehouseCount);
            Assert.Equal(
                2L, consolidated.AuditedStoreWarehousePairCount);

            Assert.Equal(
                1500L, consolidated.TotalProductComparisons);
            Assert.Equal(
                1415L, consolidated.MatchingProductComparisons);
            Assert.Equal(
                65L, consolidated.MismatchedProductComparisons);
            Assert.Equal(
                20L, consolidated.MissingProductComparisons);
            Assert.Equal(
                152L, consolidated.TotalUnitsDiscrepancy);

            Assert.Equal(
                94.33m, consolidated.InventoryAccuracyPercentage);
            Assert.Equal(
                4.33m, consolidated.MismatchPercentage);
            Assert.Equal(
                1.33m, consolidated.MissingProductPercentage);

            var consolidatedHistorical =
                await analytics.GetConsolidatedSummaryAsync(
                    new StockGuard.Core.Models.Analytics
                        .InventoryAnalyticsQuery(
                            first.Id,
                            ToUtcExclusive: now.AddDays(-2)));

            Assert.Equal(
                1L,
                consolidatedHistorical.AuditedStoreWarehousePairCount);
            Assert.Equal(
                100L,
                consolidatedHistorical.TotalProductComparisons);
            Assert.Equal(
                90m,
                consolidatedHistorical.InventoryAccuracyPercentage);

            var consolidatedEmpty =
                await analytics.GetConsolidatedSummaryAsync(
                    new StockGuard.Core.Models.Analytics
                        .InventoryAnalyticsQuery(
                            first.Id,
                            StoreId: secondStore.Id));

            Assert.False(consolidatedEmpty.HasData);
            Assert.Equal(
                0L, consolidatedEmpty.TotalProductComparisons);
            Assert.Null(
                consolidatedEmpty.InventoryAccuracyPercentage);
            Assert.Null(
                consolidatedEmpty.LatestSelectedAuditCompletedAtUtc);


            var financialUsdCase = new FinancialLossCase
            {
                OrganizationId = first.Id,
                StoreId = firstStore.Id,
                WarehouseId = firstWarehouse.Id,
                SKU = "FIN-USD",
                IncidentKey = Guid.NewGuid().ToString("N"),
                CurrencyCode = "USD",
                PotentialLossAmount = 1200m,
                ConfirmedLossAmount = 1000m,
                RecoverableAmount = 800m,
                ConfirmationReference = "Verified inventory evidence",
                ConfirmedByUserId = session.UserId,
                ConfirmedAtUtc = now,
                FirstObservedAtUtc = now.AddDays(-1),
                LastObservedAtUtc = now
            };

            var financialEurCase = new FinancialLossCase
            {
                OrganizationId = first.Id,
                StoreId = firstStore.Id,
                WarehouseId = additionalWarehouse.Id,
                SKU = "FIN-EUR",
                IncidentKey = Guid.NewGuid().ToString("N"),
                CurrencyCode = "EUR",
                PotentialLossAmount = 300m,
                FirstObservedAtUtc = now.AddDays(-2),
                LastObservedAtUtc = now
            };

            var valuation = new InventoryValuation
            {
                OrganizationId = first.Id,
                StoreId = firstStore.Id,
                SKU = "FIN-USD",
                UnitCost = 30m,
                CurrencyCode = "USD",
                Source = "Manual",
                EffectiveFromUtc = now.AddDays(-10)
            };

            var financialResult = new AuditResultEntity
            {
                AuditRunId = latest.Id,
                SKU = "FIN-USD",
                ShopifyQuantity = 100,
                WarehouseQuantity = 50,
                Difference = 50,
                Status = "Mismatch",
                Severity = "High"
            };

            var exposure = new FinancialExposure
            {
                OrganizationId = first.Id,
                StoreId = firstStore.Id,
                WarehouseId = firstWarehouse.Id,
                AuditRunId = latest.Id,
                AuditResultId = financialResult.Id,
                InventoryValuationId = valuation.Id,
                FinancialLossCaseId = financialUsdCase.Id,
                SKU = "FIN-USD",
                DiscrepancyUnits = 50,
                ExposureType = "Shortage",
                UnitCostSnapshot = 30m,
                CurrencyCode = "USD",
                EstimatedExposureAmount = 1500m,
                ObservedAtUtc = latest.CompletedAtUtc!.Value
            };

            var verifiedRecovery =
                new FinancialRecoveryTransaction
                {
                    OrganizationId = first.Id,
                    FinancialLossCaseId = financialUsdCase.Id,
                    Amount = 600m,
                    CurrencyCode = "USD",
                    RecoveryType = "Reimbursement",
                    Source = "Manual",
                    TransactionReference = Guid.NewGuid().ToString("N"),
                    EvidenceReference = "Verified reimbursement",
                    RecoveredAtUtc = now,
                    RecordedAtUtc = now,
                    RecordedByUserId = session.UserId,
                    VerifiedByUserId = session.UserId,
                    VerifiedAtUtc = now
                };

            var unverifiedRecovery =
                new FinancialRecoveryTransaction
                {
                    OrganizationId = first.Id,
                    FinancialLossCaseId = financialUsdCase.Id,
                    Amount = 100m,
                    CurrencyCode = "USD",
                    RecoveryType = "Reimbursement",
                    Source = "Manual",
                    TransactionReference = Guid.NewGuid().ToString("N"),
                    RecoveredAtUtc = now,
                    RecordedAtUtc = now,
                    RecordedByUserId = session.UserId
                };

            try
            {
                db.Set<FinancialLossCase>().AddRange(
                    financialUsdCase, financialEurCase);

                db.Set<InventoryValuation>().Add(valuation);
                db.Set<AuditResultEntity>().Add(financialResult);
                db.Set<FinancialExposure>().Add(exposure);

                db.Set<FinancialRecoveryTransaction>().AddRange(
                    verifiedRecovery, unverifiedRecovery);

                await db.SaveChangesAsync();

                var financialHistoryRoute = route.Replace(
                "/summary", "/history",
                StringComparison.Ordinal);

            foreach (var recoveryInterval in new[]
            {
                "Daily", "Weekly", "Monthly"
            })
            {
                var recoveryHistory = await ReadAsync(
                    $"{financialHistoryRoute}?interval={recoveryInterval}");

                Assert.True(
                    recoveryHistory.GetProperty("hasFinancialData")
                        .GetBoolean());

                var recoveryPeriod = Assert.Single(
                    recoveryHistory.GetProperty("recoveryPeriods")
                        .EnumerateArray()
                        .ToArray());

                Assert.Equal(
                    "USD",
                    recoveryPeriod.GetProperty("currencyCode")
                        .GetString());

                Assert.Equal(
                    600m,
                    recoveryPeriod.GetProperty("recoveredAmount")
                        .GetDecimal());

                Assert.Equal(
                    1L,
                    recoveryPeriod
                        .GetProperty("verifiedRecoveryTransactionCount")
                        .GetInt64());

                var expectedStart = verifiedRecovery.RecoveredAtUtc.Date;

                if (recoveryInterval == "Weekly")
                {
                    expectedStart = expectedStart.AddDays(
                        -(((int)expectedStart.DayOfWeek + 6) % 7));
                }

                if (recoveryInterval == "Monthly")
                {
                    expectedStart = expectedStart.AddDays(
                        1 - expectedStart.Day);
                }

                var actualStart = recoveryPeriod
                    .GetProperty("periodStartUtc")
                    .GetDateTime();

                Assert.Equal(DateTimeKind.Utc, actualStart.Kind);
                Assert.Equal(expectedStart, actualStart);
            }

            var matchingRecoveryHistory = await ReadAsync(
                $"{financialHistoryRoute}?interval=Daily" +
                $"&storeId={firstStore.Id:D}" +
                $"&warehouseId={firstWarehouse.Id:D}");

            Assert.True(
                matchingRecoveryHistory
                    .GetProperty("hasFinancialData").GetBoolean());

            Assert.Equal(
                600m,
                Assert.Single(
                    matchingRecoveryHistory
                        .GetProperty("recoveryPeriods")
                        .EnumerateArray()
                        .ToArray())
                    .GetProperty("recoveredAmount")
                    .GetDecimal());

            var recoveryCutoff = Uri.EscapeDataString(
                verifiedRecovery.RecoveredAtUtc
                    .AddDays(-1).ToString("O"));

            foreach (var recoveryFilter in new[]
            {
                $"warehouseId={additionalWarehouse.Id:D}",
                $"storeId={secondStore.Id:D}",
                $"warehouseId={secondWarehouse.Id:D}",
                $"toUtcExclusive={recoveryCutoff}"
            })
            {
                var excludedRecoveryHistory = await ReadAsync(
                    $"{financialHistoryRoute}?{recoveryFilter}");

                Assert.False(
                    excludedRecoveryHistory
                        .GetProperty("hasFinancialData")
                        .GetBoolean());

                Assert.Equal(
                    0,
                    excludedRecoveryHistory
                        .GetProperty("recoveryPeriods")
                        .GetArrayLength());
            }

            var financialResponse = await ReadAsync(route);

                var severity = financialResponse
                    .GetProperty("severity");

                Assert.True(
                    severity.GetProperty("hasData").GetBoolean());

                Assert.Equal(
                    1L,
                    severity.GetProperty("highRiskCount").GetInt64());

                Assert.Equal(
                    1L,
                    severity.GetProperty("totalResultCount").GetInt64());

                foreach (var property in new[]
                {
                    "mediumRiskCount",
                    "lowRiskCount",
                    "missingCount",
                    "matchingCount",
                    "unclassifiedCount"
                })
                {
                    Assert.Equal(
                        0L,
                        severity.GetProperty(property).GetInt64());
                }

                var pairs = financialResponse
                    .GetProperty("pairPerformance")
                    .EnumerateArray()
                    .ToArray();

                Assert.Equal(2, pairs.Length);

                var primaryPair = Assert.Single(
                    pairs,
                    item => item.GetProperty("warehouseId")
                        .GetGuid() == firstWarehouse.Id);

                var additionalPair = Assert.Single(
                    pairs,
                    item => item.GetProperty("warehouseId")
                        .GetGuid() == additionalWarehouse.Id);

                Assert.Equal(
                    latest.Id,
                    primaryPair.GetProperty("auditId").GetGuid());

                Assert.Equal(
                    firstStore.Id,
                    primaryPair.GetProperty("storeId").GetGuid());

                Assert.Equal(
                    firstStore.Name,
                    primaryPair.GetProperty("storeName").GetString());

                Assert.Equal(
                    firstWarehouse.Name,
                    primaryPair.GetProperty("warehouseName").GetString());

                Assert.Equal(
                    1000L,
                    primaryPair.GetProperty("totalProductComparisons")
                        .GetInt64());

                Assert.Equal(
                    965L,
                    primaryPair.GetProperty("matchingProductComparisons")
                        .GetInt64());

                Assert.Equal(
                    25L,
                    primaryPair.GetProperty("mismatchedProductComparisons")
                        .GetInt64());

                Assert.Equal(
                    10L,
                    primaryPair.GetProperty("missingProductComparisons")
                        .GetInt64());

                Assert.Equal(
                    87L,
                    primaryPair.GetProperty("totalUnitsDiscrepancy")
                        .GetInt64());

                Assert.Equal(
                    96.50m,
                    primaryPair.GetProperty("inventoryAccuracyPercentage")
                        .GetDecimal());

                Assert.Equal(
                    additionalAudit.Id,
                    additionalPair.GetProperty("auditId").GetGuid());

                Assert.Equal(
                    90m,
                    additionalPair.GetProperty("inventoryAccuracyPercentage")
                        .GetDecimal());


                var financial =
                    financialResponse.GetProperty("financial");

                Assert.True(
                    financial.GetProperty("hasData").GetBoolean());

                Assert.Equal(
                    1L,
                    financial.GetProperty("totalExposureCount")
                        .GetInt64());

                Assert.Equal(
                    100m,
                    financial.GetProperty("valuationCoveragePercentage")
                        .GetDecimal());

                Assert.Equal(
                    2L,
                    financial.GetProperty("financialCaseCount")
                        .GetInt64());

                var currencies = financial
                    .GetProperty("currencies")
                    .EnumerateArray()
                    .ToArray();

                Assert.Equal(2, currencies.Length);

                var usd = Assert.Single(
                    currencies,
                    item => item.GetProperty("currencyCode")
                        .GetString() == "USD");

                var eur = Assert.Single(
                    currencies,
                    item => item.GetProperty("currencyCode")
                        .GetString() == "EUR");

                Assert.Equal(
                    1500m,
                    usd.GetProperty("estimatedExposureAmount")
                        .GetDecimal());

                Assert.Equal(
                    1200m,
                    usd.GetProperty("potentialLossAmount")
                        .GetDecimal());

                Assert.Equal(
                    1000m,
                    usd.GetProperty("confirmedLossAmount")
                        .GetDecimal());

                Assert.Equal(
                    800m,
                    usd.GetProperty("recoverableAmount")
                        .GetDecimal());

                Assert.Equal(
                    600m,
                    usd.GetProperty("recoveredAmount")
                        .GetDecimal());

                Assert.Equal(
                    200m,
                    usd.GetProperty("outstandingRecoveryAmount")
                        .GetDecimal());

                Assert.Equal(
                    75m,
                    usd.GetProperty("recoveryRatePercentage")
                        .GetDecimal());

                Assert.Equal(
                    1L,
                    usd.GetProperty("verifiedRecoveryTransactionCount")
                        .GetInt64());

                Assert.Equal(
                    0L,
                    usd.GetProperty("casesWithRecoveryIntegrityIssues")
                        .GetInt64());

                Assert.Equal(
                    300m,
                    eur.GetProperty("potentialLossAmount")
                        .GetDecimal());

                Assert.Equal(
                    JsonValueKind.Null,
                    eur.GetProperty("confirmedLossAmount")
                        .ValueKind);

                Assert.Equal(
                    JsonValueKind.Null,
                    eur.GetProperty("recoveryRatePercentage")
                        .ValueKind);

                var filteredFinancial = await ReadAsync(
                    $"{route}?warehouseId={additionalWarehouse.Id:D}");

                var filteredPairs = filteredFinancial
                    .GetProperty("pairPerformance")
                    .EnumerateArray()
                    .ToArray();

                Assert.Equal(
                    additionalAudit.Id,
                    Assert.Single(filteredPairs)
                        .GetProperty("auditId").GetGuid());

                Assert.False(
                    filteredFinancial.GetProperty("severity")
                        .GetProperty("hasData").GetBoolean());

                var filteredCurrencies = filteredFinancial
                    .GetProperty("financial")
                    .GetProperty("currencies")
                    .EnumerateArray()
                    .ToArray();

                Assert.Equal(
                    "EUR",
                    Assert.Single(filteredCurrencies)
                        .GetProperty("currencyCode").GetString());
            }
            finally
            {
                await db.Set<FinancialRecoveryTransaction>()
                    .Where(x => x.OrganizationId == first.Id)
                    .ExecuteDeleteAsync();

                await db.Set<FinancialExposure>()
                    .Where(x => x.OrganizationId == first.Id)
                    .ExecuteDeleteAsync();

                await db.Set<FinancialLossCase>()
                    .Where(x => x.OrganizationId == first.Id)
                    .ExecuteDeleteAsync();

                await db.Set<InventoryValuation>()
                    .Where(x => x.OrganizationId == first.Id)
                    .ExecuteDeleteAsync();

                await db.Set<AuditResultEntity>()
                    .Where(x => x.Id == financialResult.Id)
                    .ExecuteDeleteAsync();
            }

            var summary = await ReadAsync(route);

            Assert.True(
                summary.GetProperty("hasData").GetBoolean());

            var audit = summary.GetProperty("latestAudit");

            Assert.Equal(
                latest.Id,
                audit.GetProperty("auditId").GetGuid());

            Assert.Equal(
                1000,
                audit.GetProperty("totalProducts").GetInt32());

            Assert.Equal(
                965,
                audit.GetProperty("matchingProducts").GetInt32());

            Assert.Equal(
                25,
                audit.GetProperty("mismatchedProducts").GetInt32());

            Assert.Equal(
                10,
                audit.GetProperty("missingProducts").GetInt32());

            Assert.Equal(
                87L,
                audit.GetProperty("totalUnitsDiscrepancy")
                    .GetInt64());

            Assert.Equal(
                96.50m,
                audit.GetProperty("inventoryAccuracyPercentage")
                    .GetDecimal());

            var filtered = await ReadAsync(
                $"{route}?storeId={firstStore.Id:D}" +
                $"&warehouseId={firstWarehouse.Id:D}");

            Assert.Equal(
                latest.Id,
                filtered.GetProperty("latestAudit")
                    .GetProperty("auditId").GetGuid());

            var cutoff = Uri.EscapeDataString(
                now.AddDays(-2).ToString("O"));

            var historical = await ReadAsync(
                $"{route}?toUtcExclusive={cutoff}");

            Assert.Equal(
                older.Id,
                historical.GetProperty("latestAudit")
                    .GetProperty("auditId").GetGuid());

            var historicalPairs = historical
                .GetProperty("pairPerformance")
                .EnumerateArray()
                .ToArray();

            Assert.Equal(
                older.Id,
                Assert.Single(historicalPairs)
                    .GetProperty("auditId").GetGuid());

            foreach (var filter in new[]
            {
                $"storeId={secondStore.Id:D}",
                $"warehouseId={secondWarehouse.Id:D}"
            })
            {
                var empty = await ReadAsync(
                    $"{route}?{filter}");

                Assert.False(
                    empty.GetProperty("hasData").GetBoolean());

                Assert.Equal(
                    JsonValueKind.Null,
                    empty.GetProperty("latestAudit").ValueKind);

                Assert.Equal(
                    0,
                    empty.GetProperty("pairPerformance")
                        .GetArrayLength());

                Assert.False(
                    empty.GetProperty("severity")
                        .GetProperty("hasData").GetBoolean());

            }

            var historyRoute = route.Replace(
                "/summary", "/history",
                StringComparison.Ordinal);

            foreach (var interval in new[]
            {
                "Daily", "Weekly", "Monthly"
            })
            {
                var history = await ReadAsync(
                    $"{historyRoute}?interval={interval}");

                Assert.True(
                    history.GetProperty("hasData").GetBoolean());

                Assert.Equal(
                    interval,
                    history.GetProperty("interval").GetString());

                var periods = history.GetProperty("periods")
                    .EnumerateArray()
                    .ToArray();

                Assert.NotEmpty(periods);

                Assert.Equal(
                    3L,
                    periods.Sum(item =>
                        item.GetProperty("completedAuditCount")
                            .GetInt64()));

                Assert.Equal(
                    1600L,
                    periods.Sum(item =>
                        item.GetProperty("totalProductComparisons")
                            .GetInt64()));

                Assert.Equal(
                    1505L,
                    periods.Sum(item =>
                        item.GetProperty("matchingProductComparisons")
                            .GetInt64()));

                Assert.Equal(
                    75L,
                    periods.Sum(item =>
                        item.GetProperty("mismatchedProductComparisons")
                            .GetInt64()));

                Assert.Equal(
                    20L,
                    periods.Sum(item =>
                        item.GetProperty("missingProductComparisons")
                            .GetInt64()));

                Assert.Equal(
                    172L,
                    periods.Sum(item =>
                        item.GetProperty("totalUnitsDiscrepancy")
                            .GetInt64()));

                DateTime? previousPeriod = null;

                foreach (var period in periods)
                {
                    var start = period
                        .GetProperty("periodStartUtc")
                        .GetDateTime();

                    Assert.Equal(DateTimeKind.Utc, start.Kind);
                    Assert.Equal(TimeSpan.Zero, start.TimeOfDay);

                    if (previousPeriod.HasValue)
                    {
                        Assert.True(start > previousPeriod.Value);
                    }

                    if (interval == "Weekly")
                    {
                        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
                    }

                    if (interval == "Monthly")
                    {
                        Assert.Equal(1, start.Day);
                    }

                    var total = period
                        .GetProperty("totalProductComparisons")
                        .GetInt64();

                    var matching = period
                        .GetProperty("matchingProductComparisons")
                        .GetInt64();

                    Assert.Equal(
                        Math.Round(
                            (decimal)matching / total * 100m,
                            2,
                            MidpointRounding.AwayFromZero),
                        period.GetProperty("inventoryAccuracyPercentage")
                            .GetDecimal());

                    previousPeriod = start;
                }
            }

            var warehouseHistory = await ReadAsync(
                $"{historyRoute}?interval=Daily" +
                $"&storeId={firstStore.Id:D}" +
                $"&warehouseId={firstWarehouse.Id:D}");

            Assert.Equal(
                2L,
                warehouseHistory.GetProperty("periods")
                    .EnumerateArray()
                    .Sum(item =>
                        item.GetProperty("completedAuditCount")
                            .GetInt64()));

            var earlierHistory = await ReadAsync(
                $"{historyRoute}?interval=Daily" +
                $"&toUtcExclusive={cutoff}");

            var earlierPeriod = Assert.Single(
                earlierHistory.GetProperty("periods")
                    .EnumerateArray()
                    .ToArray());

            Assert.Equal(
                100L,
                earlierPeriod.GetProperty("totalProductComparisons")
                    .GetInt64());

            var emptyHistory = await ReadAsync(
                $"{historyRoute}?storeId={secondStore.Id:D}");

            Assert.False(
                emptyHistory.GetProperty("hasData").GetBoolean());

            Assert.Equal(
                0,
                emptyHistory.GetProperty("periods").GetArrayLength());

            using var invalidInterval =
                await session.Client.GetAsync(
                    $"{historyRoute}?interval=999");

            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalidInterval.StatusCode);

            using var forbiddenHistory =
                await session.Client.GetAsync(
                    foreignRoute.Replace(
                        "/summary", "/history",
                        StringComparison.Ordinal));

            Assert.Equal(
                HttpStatusCode.Forbidden,
                forbiddenHistory.StatusCode);

            using var invalid = await session.Client.GetAsync(
                $"{route}?fromUtc={cutoff}" +
                $"&toUtcExclusive={cutoff}");

            Assert.Equal(
                HttpStatusCode.BadRequest,
                invalid.StatusCode);

            using var forbidden =
                await session.Client.GetAsync(foreignRoute);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                forbidden.StatusCode);

            using var anonymous = _factory.CreateClient(
                new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost"),
                    AllowAutoRedirect = false,
                    HandleCookies = false
                });

            using var unauthorized =
                await anonymous.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                unauthorized.StatusCode);

            await db.OrganizationMemberships
                .Where(x =>
                    x.UserId == session.UserId &&
                    x.OrganizationId == first.Id)
                .ExecuteUpdateAsync(setters =>
                    setters.SetProperty(x => x.IsActive, false));

            using var revoked =
                await session.Client.GetAsync(route);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                revoked.StatusCode);
        }
        finally
        {
            await using var cleanup =
                TestDatabase.CreateContext();

            Assert.Equal(
                "stockguard_test",
                cleanup.Database.GetDbConnection().Database);

            await using var transaction =
                await cleanup.Database.BeginTransactionAsync();

            var ids = new[] { first.Id, second.Id };

            await cleanup.AuditRuns
                .Where(x => ids.Contains(x.OrganizationId))
                .ExecuteDeleteAsync();

            await cleanup.Stores
                .Where(x => ids.Contains(x.OrganizationId))
                .ExecuteDeleteAsync();

            await cleanup.Warehouses
                .Where(x => ids.Contains(x.OrganizationId))
                .ExecuteDeleteAsync();

            await cleanup.Organizations
                .Where(x => ids.Contains(x.Id))
                .ExecuteDeleteAsync();

            await transaction.CommitAsync();
        }
    }
}

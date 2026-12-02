export interface InventoryAnalyticsSummary {
  readonly auditId: string;
  readonly storeId: string;
  readonly warehouseId: string;
  readonly startedAtUtc: string;
  readonly completedAtUtc: string;
  readonly totalProducts: number;
  readonly matchingProducts: number;
  readonly mismatchedProducts: number;
  readonly missingProducts: number;
  readonly totalUnitsDiscrepancy: number;
  readonly inventoryAccuracyPercentage: number | null;
}

export interface ConsolidatedInventoryAnalyticsSummary {
  readonly hasData: boolean;
  readonly auditedStoreCount: number;
  readonly auditedWarehouseCount: number;
  readonly auditedStoreWarehousePairCount: number;
  readonly totalProductComparisons: number;
  readonly matchingProductComparisons: number;
  readonly mismatchedProductComparisons: number;
  readonly missingProductComparisons: number;
  readonly totalUnitsDiscrepancy: number;
  readonly oldestSelectedAuditCompletedAtUtc: string | null;
  readonly latestSelectedAuditCompletedAtUtc: string | null;
  readonly inventoryAccuracyPercentage: number | null;
  readonly mismatchPercentage: number | null;
  readonly missingProductPercentage: number | null;
}

export interface FinancialCurrencySummary {
  readonly currencyCode: string;
  readonly valuedExposureCount: number;
  readonly estimatedExposureAmount: number | null;
  readonly financialCaseCount: number;
  readonly casesWithPotentialLoss: number;
  readonly potentialLossAmount: number | null;
  readonly casesWithConfirmedLoss: number;
  readonly confirmedLossAmount: number | null;
  readonly casesWithRecoverableAmount: number;
  readonly recoverableAmount: number | null;
  readonly verifiedRecoveryTransactionCount: number;
  readonly recoveredAmount: number | null;
  readonly outstandingRecoveryAmount: number | null;
  readonly recoveryRatePercentage: number | null;
  readonly casesWithRecoveryIntegrityIssues: number;
}

export interface FinancialAnalyticsSummary {
  readonly hasData: boolean;
  readonly totalExposureCount: number;
  readonly valuedExposureCount: number;
  readonly unvaluedExposureCount: number;
  readonly financialCaseCount: number;
  readonly valuationCoveragePercentage: number | null;
  readonly currencies: readonly FinancialCurrencySummary[];
}

export interface InventorySeveritySummary {
  readonly highRiskCount: number;
  readonly mediumRiskCount: number;
  readonly lowRiskCount: number;
  readonly missingCount: number;
  readonly matchingCount: number;
  readonly unclassifiedCount: number;
  readonly totalResultCount: number;
  readonly hasData: boolean;
}

export interface InventoryPairPerformance {
  readonly auditId: string;
  readonly storeId: string;
  readonly storeName: string;
  readonly warehouseId: string;
  readonly warehouseName: string;
  readonly completedAtUtc: string;
  readonly totalProductComparisons: number;
  readonly matchingProductComparisons: number;
  readonly mismatchedProductComparisons: number;
  readonly missingProductComparisons: number;
  readonly totalUnitsDiscrepancy: number;
  readonly inventoryAccuracyPercentage: number | null;
}

export interface AnalyticsSummaryResponse {
  readonly pairPerformance: readonly InventoryPairPerformance[];
  readonly severity: InventorySeveritySummary;
  readonly hasData: boolean;
  readonly latestAudit: InventoryAnalyticsSummary | null;
  readonly consolidatedInventory:
    ConsolidatedInventoryAnalyticsSummary;
  readonly financial: FinancialAnalyticsSummary;
}

export interface AnalyticsFilters {
  readonly storeId?: string;
  readonly warehouseId?: string;
  readonly fromUtc?: string;
  readonly toUtcExclusive?: string;
}

export type AnalyticsReportingInterval =
  | 'Daily'
  | 'Weekly'
  | 'Monthly';

export interface InventoryHistoricalPeriod {
  readonly periodStartUtc: string;
  readonly completedAuditCount: number;
  readonly totalProductComparisons: number;
  readonly matchingProductComparisons: number;
  readonly mismatchedProductComparisons: number;
  readonly missingProductComparisons: number;
  readonly totalUnitsDiscrepancy: number;
  readonly inventoryAccuracyPercentage: number | null;
  readonly mismatchPercentage: number | null;
  readonly missingProductPercentage: number | null;
}

export interface FinancialRecoveryHistoricalPeriod {
  readonly periodStartUtc: string;
  readonly currencyCode: string;
  readonly verifiedRecoveryTransactionCount: number;
  readonly recoveredAmount: number;
}

export interface InventoryHistoryResponse {
  readonly hasData: boolean;
  readonly hasFinancialData: boolean;
  readonly interval: AnalyticsReportingInterval;
  readonly fromUtc: string | null;
  readonly toUtcExclusive: string | null;
  readonly periods: readonly InventoryHistoricalPeriod[];
  readonly recoveryPeriods:
    readonly FinancialRecoveryHistoricalPeriod[];
}

export interface AnalyticsResourceOption {
  readonly id: string;
  readonly name: string;
  readonly isActive: boolean;
}

export interface AnalyticsFilterOptions {
  readonly stores: readonly AnalyticsResourceOption[];
  readonly warehouses: readonly AnalyticsResourceOption[];
}

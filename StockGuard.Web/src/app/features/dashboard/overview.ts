import {
  Component,
  computed,
  inject,
} from '@angular/core';

import { DecimalPipe, DatePipe } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';

import {
  AnalyticsStateService,
} from '../../core/analytics/analytics-state.service';

import {
  InventoryHistoryStateService,
} from '../../core/analytics/inventory-history-state.service';

@Component({
  selector: 'sg-overview',
  imports: [
    DecimalPipe,
    DatePipe,
    MatCardModule,
    MatButtonModule,
    MatProgressSpinnerModule,
  ],
  providers: [
    AnalyticsStateService,
    InventoryHistoryStateService,
  ],
  templateUrl: './overview.html',
  styleUrl: './overview.scss',
})
export class Overview {
  protected readonly analytics = inject(AnalyticsStateService);

  protected readonly history =
    inject(InventoryHistoryStateService);

  protected readonly historicalPeriods = computed(
    () => this.history.history()?.periods ?? [],
  );

  protected readonly historicalChart = computed(() => {
    const periods = this.historicalPeriods();

    if (periods.length === 0) {
      return null;
    }

    const timestamps = periods.map(period =>
      Date.parse(period.periodStartUtc)
    );

    const firstTimestamp = timestamps[0];
    const lastTimestamp = timestamps[timestamps.length - 1];
    const duration = lastTimestamp - firstTimestamp;

    const maximumDiscrepancy = periods.reduce(
      (maximum, period) =>
        Math.max(maximum, period.totalUnitsDiscrepancy),
      0
    );

    const points = periods.map((period, index) => {
      const x = duration > 0
        ? 48 + (timestamps[index] - firstTimestamp) /
            duration * 624
        : 360;

      const accuracy = period.inventoryAccuracyPercentage;

      return {
        ...period,
        x,
        accuracyY: accuracy === null
          ? null
          : 20 + (100 - accuracy) / 100 * 180,
        discrepancyY: maximumDiscrepancy > 0
          ? 200 - period.totalUnitsDiscrepancy /
              maximumDiscrepancy * 180
          : 200,
      };
    });

    const interval = this.history.interval();

    const isAdjacent = (
      previous: string,
      current: string
    ): boolean => {
      const expected = new Date(previous);

      switch (interval) {
        case 'Daily':
          expected.setUTCDate(expected.getUTCDate() + 1);
          break;

        case 'Weekly':
          expected.setUTCDate(expected.getUTCDate() + 7);
          break;

        case 'Monthly':
          expected.setUTCMonth(expected.getUTCMonth() + 1);
          break;
      }

      return expected.getTime() === Date.parse(current);
    };

    const accuracySegments: string[] = [];
    const discrepancySegments: string[] = [];

    for (let index = 1; index < points.length; index++) {
      const previous = points[index - 1];
      const current = points[index];

      if (!isAdjacent(
        previous.periodStartUtc,
        current.periodStartUtc
      )) {
        continue;
      }

      if (
        previous.accuracyY !== null &&
        current.accuracyY !== null
      ) {
        accuracySegments.push(
          `M ${previous.x} ${previous.accuracyY} ` +
          `L ${current.x} ${current.accuracyY}`
        );
      }

      discrepancySegments.push(
        `M ${previous.x} ${previous.discrepancyY} ` +
        `L ${current.x} ${current.discrepancyY}`
      );
    }

    return {
      points,
      accuracyPath: accuracySegments.join(' '),
      discrepancyPath: discrepancySegments.join(' '),
      maximumDiscrepancy,
      firstPeriod: periods[0].periodStartUtc,
      lastPeriod: periods[periods.length - 1].periodStartUtc,
      completedAuditCount: periods.reduce(
        (total, period) =>
          total + period.completedAuditCount,
        0
      ),
    };
  });

  protected readonly historicalRecoveryPeriods = computed(
    () => this.history.history()?.recoveryPeriods ?? [],
  );

  protected readonly historicalRecoveryCharts = computed(() => {
    const periods = this.historicalRecoveryPeriods();

    const currencies = Array.from(
      new Set(periods.map(period => period.currencyCode))
    ).sort();

    return currencies.map(currencyCode => {
      const rows = periods
        .filter(period => period.currencyCode === currencyCode)
        .sort((left, right) =>
          Date.parse(left.periodStartUtc) -
          Date.parse(right.periodStartUtc)
        );

      const maximumAmount = rows.reduce(
        (maximum, row) =>
          Math.max(maximum, row.recoveredAmount),
        0
      );

      const totalRecoveredAmount = rows.reduce(
        (total, row) => total + row.recoveredAmount,
        0
      );

      const transactionCount = rows.reduce(
        (total, row) =>
          total + row.verifiedRecoveryTransactionCount,
        0
      );

      return {
        currencyCode,
        totalRecoveredAmount,
        transactionCount,
        observedPeriodCount: rows.length,
        maximumAmount,
        firstPeriod: rows[0].periodStartUtc,
        lastPeriod: rows[rows.length - 1].periodStartUtc,
        rows: rows.map(row => ({
          ...row,
          percentage: maximumAmount > 0
            ? row.recoveredAmount / maximumAmount * 100
            : 0
        }))
      };
    });
  });

  protected refreshDashboard(): void {
    this.analytics.refresh();
    this.history.refresh();
  }

  protected readonly inventory = computed(
    () => this.analytics.summary()?.consolidatedInventory ?? null,
  );

  protected readonly financial = computed(
    () => this.analytics.summary()?.financial ?? null,
  );

  protected readonly severity = computed(
    () => this.analytics.summary()?.severity ?? null
  );

  protected readonly distributionSegments = computed(() => {
    const inventory = this.inventory();

    if (!inventory?.hasData ||
        inventory.totalProductComparisons <= 0) {
      return [];
    }

    const total = inventory.totalProductComparisons;

    const items = [
      {
        label: 'Matching',
        count: inventory.matchingProductComparisons,
        tone: 'matching'
      },
      {
        label: 'Mismatched',
        count: inventory.mismatchedProductComparisons,
        tone: 'mismatched'
      },
      {
        label: 'Missing',
        count: inventory.missingProductComparisons,
        tone: 'missing'
      }
    ];

    let offset = 0;

    return items.map(item => {
      const percentage = item.count / total * 100;

      const segment = {
        ...item,
        percentage,
        offset: -offset
      };

      offset += percentage;

      return segment;
    });
  });

  protected readonly severityRows = computed(() => {
    const severity = this.severity();

    if (!severity?.hasData) {
      return [];
    }

    const rows = [
      {
        label: 'High risk',
        count: severity.highRiskCount,
        tone: 'high'
      },
      {
        label: 'Medium risk',
        count: severity.mediumRiskCount,
        tone: 'medium'
      },
      {
        label: 'Low risk',
        count: severity.lowRiskCount,
        tone: 'low'
      },
      {
        label: 'Missing',
        count: severity.missingCount,
        tone: 'missing'
      }
    ];

    if (severity.unclassifiedCount > 0) {
      rows.push({
        label: 'Unclassified',
        count: severity.unclassifiedCount,
        tone: 'unclassified'
      });
    }

    const total = rows.reduce(
      (sum, row) => sum + row.count,
      0
    );

    return rows.map(row => ({
      ...row,
      percentage: total > 0
        ? row.count / total * 100
        : 0
    }));
  });

  protected readonly financialCharts = computed(() =>
    (this.financial()?.currencies ?? []).map(currency => {
      const amounts = [
        {
          label: 'Estimated exposure',
          amount: currency.estimatedExposureAmount,
          tone: 'exposure',
          coverage: `${currency.valuedExposureCount} valued exposures`
        },
        {
          label: 'Potential loss',
          amount: currency.potentialLossAmount,
          tone: 'potential',
          coverage: `${currency.casesWithPotentialLoss} of ${currency.financialCaseCount} cases`
        },
        {
          label: 'Confirmed loss',
          amount: currency.confirmedLossAmount,
          tone: 'confirmed',
          coverage: `${currency.casesWithConfirmedLoss} of ${currency.financialCaseCount} cases`
        },
        {
          label: 'Recoverable amount',
          amount: currency.recoverableAmount,
          tone: 'recoverable',
          coverage: `${currency.casesWithRecoverableAmount} of ${currency.financialCaseCount} cases`
        },
        {
          label: 'Verified recovery',
          amount: currency.recoveredAmount,
          tone: 'recovered',
          coverage: `${currency.verifiedRecoveryTransactionCount} verified transactions`
        }
      ];

      const maximum = Math.max(
        0,
        ...amounts.map(item => item.amount ?? 0)
      );

      return {
        ...currency,
        amounts: amounts.map(item => ({
          ...item,
          percentage:
            item.amount !== null && maximum > 0
              ? item.amount / maximum * 100
              : 0
        }))
      };
    })
  );

  protected formatMoney(
    amount: number | null,
    currency: string,
  ): string {
    if (amount === null || !Number.isFinite(amount)) {
      return 'Unavailable';
    }

    return new Intl.NumberFormat(undefined, {
      style: 'currency',
      currency,
      currencyDisplay: 'code',
    }).format(amount);
  }
}

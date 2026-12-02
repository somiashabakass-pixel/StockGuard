import { formatMoney } from '../../format-money';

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
  InventoryHistoryStateService,
} from '../../../../core/analytics/inventory-history-state.service';

@Component({
  selector: 'sg-historical-analytics',
  imports: [
    DecimalPipe,
    DatePipe,
    MatCardModule,
    MatButtonModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './historical-analytics.html',
  styleUrl: './historical-analytics.scss',
})
export class HistoricalAnalytics {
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

  protected readonly formatMoney = formatMoney;
}

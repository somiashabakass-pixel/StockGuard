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

@Component({
  selector: 'sg-overview',
  imports: [
    DecimalPipe,
    DatePipe,
    MatCardModule,
    MatButtonModule,
    MatProgressSpinnerModule,
  ],
  providers: [AnalyticsStateService],
  templateUrl: './overview.html',
  styleUrl: './overview.scss',
})
export class Overview {
  protected readonly analytics = inject(AnalyticsStateService);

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

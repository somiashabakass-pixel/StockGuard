import {
  Component,
  computed,
  inject,
} from '@angular/core';

import { DecimalPipe } from '@angular/common';
import { MatCardModule } from '@angular/material/card';

import {
  AnalyticsStateService,
} from '../../../../core/analytics/analytics-state.service';

@Component({
  selector: 'sg-inventory-discrepancies',
  imports: [
    DecimalPipe,
    MatCardModule,
  ],
  templateUrl: './inventory-discrepancies.html',
  styleUrl: './inventory-discrepancies.scss',
})
export class InventoryDiscrepancies {
  protected readonly analytics =
    inject(AnalyticsStateService);

  protected readonly inventory = computed(
    () => this.analytics.summary()?.consolidatedInventory ?? null,
  );

  protected readonly severity = computed(
    () => this.analytics.summary()?.severity ?? null,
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
}

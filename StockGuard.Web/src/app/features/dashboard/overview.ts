import { formatMoney } from './format-money';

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

import {
  AnalyticsFilterStateService,
} from '../../core/analytics/analytics-filter-state.service';

import {
  AnalyticsResourceStateService,
} from '../../core/analytics/analytics-resource-state.service';

import { ReportingFilters } from './components/reporting-filters/reporting-filters';

import { InventoryDiscrepancies } from './components/inventory-discrepancies/inventory-discrepancies';

import { HistoricalAnalytics } from './components/historical-analytics/historical-analytics';

import { FinancialIntelligence } from './components/financial-intelligence/financial-intelligence';

import { PairPerformance } from './components/pair-performance/pair-performance';

@Component({
  selector: 'sg-overview',
  imports: [
    DecimalPipe,
    DatePipe,
    MatCardModule,
    MatButtonModule,
    MatProgressSpinnerModule,
    ReportingFilters,
    InventoryDiscrepancies,
    HistoricalAnalytics,
    FinancialIntelligence,
    PairPerformance,
  ],
  providers: [
    AnalyticsFilterStateService,
    AnalyticsResourceStateService,
    AnalyticsStateService,
    InventoryHistoryStateService,
  ],
  templateUrl: './overview.html',
  styleUrl: './overview.scss',
})
export class Overview {
protected readonly filterState =
    inject(AnalyticsFilterStateService);
  protected readonly analytics = inject(AnalyticsStateService);

  protected readonly history =
    inject(InventoryHistoryStateService);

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

  protected readonly formatMoney = formatMoney;
}

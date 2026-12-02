import {
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';

import { DatePipe } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatButtonModule } from '@angular/material/button';

import {
  AnalyticsFilterStateService,
} from '../../../../core/analytics/analytics-filter-state.service';

import {
  AnalyticsResourceStateService,
} from '../../../../core/analytics/analytics-resource-state.service';

import {
  AnalyticsDatePreset,
  resolveAnalyticsDateRange,
  withAnalyticsDateRange,
} from '../../../../core/analytics/analytics-date-range';

@Component({
  selector: 'sg-reporting-filters',
  imports: [
    DatePipe,
    MatCardModule,
    MatButtonModule,
  ],
  templateUrl: './reporting-filters.html',
  styleUrl: './reporting-filters.scss',
})
export class ReportingFilters {
  protected readonly resources =
    inject(AnalyticsResourceStateService);

  protected readonly filterState =
    inject(AnalyticsFilterStateService);

  protected readonly datePresets: readonly {
    value: AnalyticsDatePreset;
    label: string;
  }[] = [
    { value: 'last7Days', label: 'Last 7 days' },
    { value: 'last30Days', label: 'Last 30 days' },
    { value: 'last90Days', label: 'Last 90 days' },
    { value: 'last12Months', label: 'Last 12 months' },
    { value: 'allTime', label: 'All time' },
    { value: 'custom', label: 'Custom date range' },
  ];

  protected readonly datePreset =
    signal<AnalyticsDatePreset>('allTime');

  protected readonly customStart = signal('');
  protected readonly customEnd = signal('');

  protected readonly dateError =
    signal<string | null>(null);

  protected readonly appliedDateRange = computed(() => {
    const filters = this.filterState.filters();

    return {
      from: filters.fromUtc ?? null,
      to: filters.toUtcExclusive
        ? new Date(
            Date.parse(filters.toUtcExclusive) - 1
          ).toISOString()
        : null,
    };
  });

  protected selectDatePreset(value: string): void {
    const preset = this.datePresets.find(
      option => option.value === value,
    );

    if (!preset) {
      return;
    }

    this.datePreset.set(preset.value);
    this.dateError.set(null);

    if (preset.value !== 'custom') {
      this.applyDateRange();
    }
  }

  protected applyDateRange(): void {
    try {
      const range = resolveAnalyticsDateRange(
        this.datePreset(),
        this.customStart(),
        this.customEnd(),
      );

      this.filterState.apply(
        withAnalyticsDateRange(
          this.filterState.filters(),
          range,
        ),
      );

      this.dateError.set(null);
    } catch (error: unknown) {
      this.dateError.set(
        error instanceof RangeError
          ? error.message
          : 'Unable to apply the reporting period.',
      );
    }
  }

  protected resetDateRange(): void {
    this.datePreset.set('allTime');
    this.customStart.set('');
    this.customEnd.set('');
    this.applyDateRange();
  }

  protected selectStore(value: string): void {
    if (
      this.resources.status() !== 'ready' ||
      (value && !this.resources.stores().some(
        store => store.id === value
      ))
    ) {
      return;
    }

    this.filterState.apply({
      ...this.filterState.filters(),
      storeId: value || undefined,
    });
  }

  protected selectWarehouse(value: string): void {
    if (
      this.resources.status() !== 'ready' ||
      (value && !this.resources.warehouses().some(
        warehouse => warehouse.id === value
      ))
    ) {
      return;
    }

    this.filterState.apply({
      ...this.filterState.filters(),
      warehouseId: value || undefined,
    });
  }

  protected resetAllFilters(): void {
    this.filterState.reset();
    this.datePreset.set('allTime');
    this.customStart.set('');
    this.customEnd.set('');
    this.dateError.set(null);
  }
}

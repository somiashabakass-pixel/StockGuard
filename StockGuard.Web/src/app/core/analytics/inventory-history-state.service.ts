import {
  computed,
  effect,
  inject,
  Injectable,
  signal,
} from '@angular/core';

import { HttpErrorResponse } from '@angular/common/http';

import { OrganizationService } from '../organizations/organization.service';
import { AuthService } from '../auth/auth.service';
import { AnalyticsApiService } from './analytics-api.service';
import { AnalyticsFilterStateService } from './analytics-filter-state.service';
import { AnalyticsFilters } from './analytics.models';

import {
  AnalyticsReportingInterval,
  InventoryHistoryResponse,
} from './analytics.models';

type HistoryStatus =
  | 'idle'
  | 'loading'
  | 'ready'
  | 'forbidden'
  | 'error';

interface HistoryState {
  readonly organizationId: string | null;
  readonly userId: string | null;
  readonly requestVersion: number;
  readonly filters?: AnalyticsFilters;
  readonly interval: AnalyticsReportingInterval;
  readonly status: HistoryStatus;
  readonly history: InventoryHistoryResponse | null;
  readonly error: string | null;
}

@Injectable()
export class InventoryHistoryStateService {
  private readonly api = inject(AnalyticsApiService);
  private readonly filterState = inject(AnalyticsFilterStateService);
  private readonly organizations = inject(OrganizationService);
  private readonly auth = inject(AuthService);

  private readonly requestVersion = signal(0);

  private readonly selectedInterval =
    signal<AnalyticsReportingInterval>('Daily');

  readonly interval = this.selectedInterval.asReadonly();

  private readonly state = signal<HistoryState>({
    organizationId: null,
    userId: null,
    requestVersion: 0,
    interval: 'Daily',
    status: 'idle',
    history: null,
    error: null,
  });

  private readonly activeState = computed(() => {
    const state = this.state();

    if (
      !this.auth.isAuthenticated() ||
      !state.organizationId ||
      !state.userId ||
      state.organizationId !==
        this.organizations.context()?.organizationId ||
      state.userId !== this.auth.user()?.userId ||
      state.filters !== this.filterState.filters() ||
      state.requestVersion !== this.requestVersion() ||
      state.interval !== this.selectedInterval()
    ) {
      return null;
    }

    return state;
  });

  readonly history = computed(
    () => this.activeState()?.history ?? null,
  );

  readonly status = computed<HistoryStatus>(() => {
    if (
      !this.organizations.context() ||
      !this.auth.isAuthenticated()
    ) {
      return 'idle';
    }

    return this.activeState()?.status ?? 'loading';
  });

  readonly error = computed(
    () => this.activeState()?.error ?? null,
  );

  constructor() {
    effect(onCleanup => {
      const organizationId =
        this.organizations.context()?.organizationId ?? null;

      const userId = this.auth.user()?.userId ?? null;
      const requestVersion = this.requestVersion();
      const filters = this.filterState.filters();
      const interval = this.selectedInterval();

      if (
        !organizationId ||
        !userId ||
        !this.auth.isAuthenticated()
      ) {
        this.state.set({
          organizationId: null,
          userId: null,
          requestVersion,
          interval,
          status: 'idle',
          history: null,
          error: null,
        });

        return;
      }

      const requestContext = {
        filters,
        organizationId,
        userId,
        requestVersion,
        interval,
      };

      this.state.set({
        ...requestContext,
        status: 'loading',
        history: null,
        error: null,
      });

      const isCurrentRequest = () =>
        this.auth.isAuthenticated() &&
        this.auth.user()?.userId === userId &&
        this.organizations.context()?.organizationId ===
          organizationId &&
        this.filterState.filters() === filters &&
        this.requestVersion() === requestVersion &&
        this.selectedInterval() === interval;

      const subscription = this.api
        .getHistory(organizationId, interval, filters)
        .subscribe({
          next: history => {
            if (!isCurrentRequest()) {
              return;
            }

            this.state.set({
              ...requestContext,
              status: 'ready',
              history,
              error: null,
            });
          },

          error: (error: unknown) => {
            if (!isCurrentRequest()) {
              return;
            }

            const forbidden =
              error instanceof HttpErrorResponse &&
              error.status === 403;

            this.state.set({
              ...requestContext,
              status: forbidden ? 'forbidden' : 'error',
              history: null,
              error: forbidden
                ? 'You do not have permission to view historical analytics.'
                : 'Unable to load historical analytics. Please try again.',
            });
          },
        });

      onCleanup(() => subscription.unsubscribe());
    });
  }

  selectInterval(interval: AnalyticsReportingInterval): void {
    if (this.selectedInterval() === interval) {
      return;
    }

    this.requestVersion.update(version => version + 1);
    this.selectedInterval.set(interval);
  }

  refresh(): void {
    this.requestVersion.update(version => version + 1);
  }
}

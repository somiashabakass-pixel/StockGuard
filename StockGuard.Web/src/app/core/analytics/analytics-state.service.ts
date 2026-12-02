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
  AnalyticsSummaryResponse,
} from './analytics.models';

type AnalyticsStatus =
  | 'idle'
  | 'loading'
  | 'ready'
  | 'forbidden'
  | 'error';

interface AnalyticsState {
  readonly organizationId: string | null;
  readonly userId: string | null;
  readonly requestVersion: number;
  readonly filters?: AnalyticsFilters;
  readonly status: AnalyticsStatus;
  readonly summary: AnalyticsSummaryResponse | null;
  readonly error: string | null;
}

@Injectable()
export class AnalyticsStateService {
  private readonly api = inject(AnalyticsApiService);
  private readonly filterState = inject(AnalyticsFilterStateService);
  private readonly organizations = inject(OrganizationService);
  private readonly auth = inject(AuthService);

  private readonly requestVersion = signal(0);

  private readonly state = signal<AnalyticsState>({
    organizationId: null,
    userId: null,
    requestVersion: 0,
    status: 'idle',
    summary: null,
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
      state.requestVersion !== this.requestVersion()
    ) {
      return null;
    }

    return state;
  });

  readonly summary = computed(
    () => this.activeState()?.summary ?? null,
  );

  readonly status = computed(() => {
    if (!this.organizations.context() ||
        !this.auth.isAuthenticated()) {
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

      if (
        !organizationId ||
        !userId ||
        !this.auth.isAuthenticated()
      ) {
        this.state.set({
          organizationId: null,
          userId: null,
          requestVersion,
          status: 'idle',
          summary: null,
          error: null,
        });

        return;
      }

      const requestContext = {
        filters,
        organizationId,
        userId,
        requestVersion,
      };

      this.state.set({
        ...requestContext,
        status: 'loading',
        summary: null,
        error: null,
      });

      const isCurrentRequest = () =>
        this.auth.isAuthenticated() &&
        this.auth.user()?.userId === userId &&
        this.organizations.context()?.organizationId ===
          organizationId &&
        this.filterState.filters() === filters &&
        this.requestVersion() === requestVersion;

      const subscription = this.api
        .getSummary(organizationId, filters)
        .subscribe({
          next: summary => {
            if (!isCurrentRequest()) {
              return;
            }

            this.state.set({
              ...requestContext,
              status: 'ready',
              summary,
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
              summary: null,
              error: forbidden
                ? 'You do not have permission to view analytics.'
                : 'Unable to load analytics. Please try again.',
            });
          },
        });

      onCleanup(() => subscription.unsubscribe());
    });
  }

  refresh(): void {
    this.requestVersion.update(version => version + 1);
  }
}

import {
  computed,
  effect,
  inject,
  Injectable,
  signal,
} from '@angular/core';

import { HttpErrorResponse } from '@angular/common/http';
import { AuthService } from '../auth/auth.service';
import { OrganizationService } from '../organizations/organization.service';
import { AnalyticsApiService } from './analytics-api.service';
import { AnalyticsFilterOptions } from './analytics.models';

type ResourceStatus =
  | 'idle'
  | 'loading'
  | 'ready'
  | 'forbidden'
  | 'error';

interface ResourceState {
  readonly organizationId: string;
  readonly userId: string;
  readonly requestVersion: number;
  readonly status: ResourceStatus;
  readonly options: AnalyticsFilterOptions | null;
}

@Injectable()
export class AnalyticsResourceStateService {
  private readonly api = inject(AnalyticsApiService);
  private readonly auth = inject(AuthService);
  private readonly organizations = inject(OrganizationService);

  private readonly requestVersion = signal(0);

  private readonly state =
    signal<ResourceState | null>(null);

  private readonly activeState = computed(() => {
    const state = this.state();

    if (
      !state ||
      !this.auth.isAuthenticated() ||
      state.userId !== this.auth.user()?.userId ||
      state.organizationId !==
        this.organizations.context()?.organizationId ||
      state.requestVersion !== this.requestVersion()
    ) {
      return null;
    }

    return state;
  });

  readonly status = computed<ResourceStatus>(() => {
    if (
      !this.auth.isAuthenticated() ||
      !this.organizations.context()
    ) {
      return 'idle';
    }

    return this.activeState()?.status ?? 'loading';
  });

  readonly stores = computed(
    () => this.activeState()?.options?.stores ?? [],
  );

  readonly warehouses = computed(
    () => this.activeState()?.options?.warehouses ?? [],
  );

  constructor() {
    effect(onCleanup => {
      const organizationId =
        this.organizations.context()?.organizationId;

      const userId = this.auth.user()?.userId;
      const requestVersion = this.requestVersion();

      if (
        !organizationId ||
        !userId ||
        !this.auth.isAuthenticated()
      ) {
        this.state.set(null);
        return;
      }

      const context = {
        organizationId,
        userId,
        requestVersion,
      };

      this.state.set({
        ...context,
        status: 'loading',
        options: null,
      });

      const isCurrentRequest = () =>
        this.auth.isAuthenticated() &&
        this.auth.user()?.userId === userId &&
        this.organizations.context()?.organizationId ===
          organizationId &&
        this.requestVersion() === requestVersion;

      const subscription = this.api
        .getFilterOptions(organizationId)
        .subscribe({
          next: options => {
            if (!isCurrentRequest()) {
              return;
            }

            this.state.set({
              ...context,
              status: 'ready',
              options,
            });
          },

          error: (error: unknown) => {
            if (!isCurrentRequest()) {
              return;
            }

            this.state.set({
              ...context,
              status:
                error instanceof HttpErrorResponse &&
                error.status === 403
                  ? 'forbidden'
                  : 'error',
              options: null,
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

import {
  computed,
  effect,
  inject,
  Injectable,
  signal,
} from '@angular/core';

import { AuthService } from '../auth/auth.service';
import { OrganizationService } from '../organizations/organization.service';
import { AnalyticsFilters } from './analytics.models';

interface FilterSelection {
  readonly organizationId: string;
  readonly userId: string;
  readonly filters: AnalyticsFilters;
}

const EMPTY_FILTERS: AnalyticsFilters = Object.freeze({});

@Injectable()
export class AnalyticsFilterStateService {
  private readonly auth = inject(AuthService);
  private readonly organizations = inject(OrganizationService);

  private readonly selection =
    signal<FilterSelection | null>(null);

  readonly filters = computed<AnalyticsFilters>(() => {
    const selection = this.selection();

    if (
      !selection ||
      !this.auth.isAuthenticated() ||
      selection.userId !== this.auth.user()?.userId ||
      selection.organizationId !==
        this.organizations.context()?.organizationId
    ) {
      return EMPTY_FILTERS;
    }

    return selection.filters;
  });

  constructor() {
    effect(() => {
      const selection = this.selection();

      if (
        selection &&
        (
          !this.auth.isAuthenticated() ||
          selection.userId !== this.auth.user()?.userId ||
          selection.organizationId !==
            this.organizations.context()?.organizationId
        )
      ) {
        this.selection.set(null);
      }
    });
  }

  apply(filters: AnalyticsFilters): void {
    const organizationId =
      this.organizations.context()?.organizationId;

    const userId = this.auth.user()?.userId;

    if (
      !organizationId ||
      !userId ||
      !this.auth.isAuthenticated()
    ) {
      this.selection.set(null);
      return;
    }

    const from = filters.fromUtc
      ? Date.parse(filters.fromUtc)
      : null;

    const to = filters.toUtcExclusive
      ? Date.parse(filters.toUtcExclusive)
      : null;

    if (
      (from !== null && !Number.isFinite(from)) ||
      (to !== null && !Number.isFinite(to)) ||
      (from !== null && to !== null && from >= to)
    ) {
      throw new RangeError('Invalid analytics date range.');
    }

    const normalized: AnalyticsFilters = Object.freeze({
      storeId: filters.storeId || undefined,
      warehouseId: filters.warehouseId || undefined,
      fromUtc: from === null
        ? undefined
        : new Date(from).toISOString(),
      toUtcExclusive: to === null
        ? undefined
        : new Date(to).toISOString(),
    });

    const current = this.filters();

    if (
      current.storeId === normalized.storeId &&
      current.warehouseId === normalized.warehouseId &&
      current.fromUtc === normalized.fromUtc &&
      current.toUtcExclusive === normalized.toUtcExclusive
    ) {
      return;
    }

    this.selection.set({
      organizationId,
      userId,
      filters: normalized,
    });
  }

  reset(): void {
    this.selection.set(null);
  }
}

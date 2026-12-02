import {
  HttpClient,
  HttpParams,
} from '@angular/common/http';

import {
  inject,
  Injectable,
} from '@angular/core';

import { Observable } from 'rxjs';

import {
  AnalyticsFilters,
  AnalyticsFilterOptions,
  AnalyticsReportingInterval,
  AnalyticsSummaryResponse,
  InventoryHistoryResponse,
} from './analytics.models';

@Injectable({ providedIn: 'root' })
export class AnalyticsApiService {
  private readonly http = inject(HttpClient);

  getFilterOptions(
    organizationId: string,
  ): Observable<AnalyticsFilterOptions> {
    return this.http.get<AnalyticsFilterOptions>(
      `/api/organizations/${encodeURIComponent(organizationId)}/analytics/inventory/filter-options`,
    );
  }

  getSummary(
    organizationId: string,
    filters: AnalyticsFilters = {},
  ): Observable<AnalyticsSummaryResponse> {
    let params = new HttpParams();

    if (filters.storeId) {
      params = params.set('storeId', filters.storeId);
    }

    if (filters.warehouseId) {
      params = params.set(
        'warehouseId',
        filters.warehouseId,
      );
    }

    if (filters.fromUtc) {
      params = params.set('fromUtc', filters.fromUtc);
    }

    if (filters.toUtcExclusive) {
      params = params.set(
        'toUtcExclusive',
        filters.toUtcExclusive,
      );
    }

    const organizationPath =
      encodeURIComponent(organizationId);

    return this.http.get<AnalyticsSummaryResponse>(
      `/api/organizations/${organizationPath}/analytics/inventory/summary`,
      { params },
    );
  }

  getHistory(
    organizationId: string,
    interval: AnalyticsReportingInterval = 'Daily',
    filters: AnalyticsFilters = {},
  ): Observable<InventoryHistoryResponse> {
    let params = new HttpParams()
      .set('interval', interval);

    if (filters.storeId) {
      params = params.set('storeId', filters.storeId);
    }

    if (filters.warehouseId) {
      params = params.set(
        'warehouseId',
        filters.warehouseId,
      );
    }

    if (filters.fromUtc) {
      params = params.set('fromUtc', filters.fromUtc);
    }

    if (filters.toUtcExclusive) {
      params = params.set(
        'toUtcExclusive',
        filters.toUtcExclusive,
      );
    }

    const organizationPath =
      encodeURIComponent(organizationId);

    return this.http.get<InventoryHistoryResponse>(
      `/api/organizations/${organizationPath}/analytics/inventory/history`,
      { params },
    );
  }
}

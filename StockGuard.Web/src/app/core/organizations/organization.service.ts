import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../auth/auth.service';

import {
  Organization,
  OrganizationContext,
} from './organization.models';

@Injectable({ providedIn: 'root' })
export class OrganizationService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  private readonly organizationsState =
    signal<readonly Organization[]>([]);

  private readonly contextState =
    signal<OrganizationContext | null>(null);

  private readonly ownerState = signal<string | null>(null);
  private readonly loadingState = signal(false);
  private readonly errorState = signal('');

  private generation = 0;

  private readonly ownsState = computed(() =>
    this.auth.isAuthenticated() &&
    this.auth.user()?.userId === this.ownerState()
  );

  readonly organizations = computed(() =>
    this.ownsState() ? this.organizationsState() : []
  );

  readonly context = computed(() =>
    this.ownsState() ? this.contextState() : null
  );

  readonly loading = this.loadingState.asReadonly();
  readonly error = this.errorState.asReadonly();

  readonly selectedOrganization = computed(() =>
    this.organizations().find(
      item => item.organizationId ===
        this.context()?.organizationId
    ) ?? null
  );

  clear(): void {
    this.generation++;
    this.organizationsState.set([]);
    this.contextState.set(null);
    this.ownerState.set(null);
    this.loadingState.set(false);
    this.errorState.set('');
  }

  async load(): Promise<void> {
    this.clear();

    const userId = this.auth.user()?.userId;

    if (!userId || !this.auth.isAuthenticated()) {
      return;
    }

    this.ownerState.set(userId);
    const generation = this.generation;
    this.loadingState.set(true);

    try {
      const organizations = await firstValueFrom(
        this.http.get<Organization[]>(
          '/api/organizations'
        )
      );

      if (generation !== this.generation ||
          !this.ownsState()) {
        return;
      }

      this.organizationsState.set(organizations);

      if (organizations.length === 1) {
        await this.verify(
          organizations[0].organizationId,
          generation
        );
      }
    } catch {
      if (generation === this.generation) {
        this.errorState.set(
          'Unable to load your organizations.'
        );
      }
    } finally {
      if (generation === this.generation) {
        this.loadingState.set(false);
      }
    }
  }

  async select(organizationId: string): Promise<void> {
    if (this.loading() || !this.ownsState()) {
      return;
    }

    if (!this.organizations().some(
      item => item.organizationId === organizationId
    )) {
      return;
    }

    const generation = ++this.generation;
    this.loadingState.set(true);
    this.contextState.set(null);
    this.errorState.set('');

    try {
      await this.verify(organizationId, generation);
    } catch {
      if (generation === this.generation) {
        this.errorState.set(
          'Unable to access this organization.'
        );
      }
    } finally {
      if (generation === this.generation) {
        this.loadingState.set(false);
      }
    }
  }

  private async verify(
    organizationId: string,
    generation: number
  ): Promise<void> {
    const context = await firstValueFrom(
      this.http.get<OrganizationContext>(
        `/api/organizations/${encodeURIComponent(organizationId)}`
      )
    );

    if (generation !== this.generation ||
        !this.ownsState()) {
      return;
    }

    if (context.organizationId !== organizationId) {
      throw new Error('Organization context mismatch.');
    }

    this.contextState.set(context);
  }
}

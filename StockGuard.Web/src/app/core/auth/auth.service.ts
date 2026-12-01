import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { AuthApiService } from './auth-api.service';
import {
  AuthenticationStatus,
  CurrentUser,
  LoginRequest,
  SessionExpiration,
} from './auth.models';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(AuthApiService);

  private readonly userState = signal<CurrentUser | null>(null);

  private readonly statusState =
    signal<AuthenticationStatus>('unknown');

  private readonly expirationState =
    signal<SessionExpiration | null>(null);

  private readonly busyState = signal(false);

  readonly user = this.userState.asReadonly();
  readonly status = this.statusState.asReadonly();
  readonly expiration = this.expirationState.asReadonly();
  readonly busy = this.busyState.asReadonly();

  readonly isAuthenticated = computed(
    () => this.status() === 'authenticated' && this.user() !== null,
  );

  private async refreshAntiforgery(): Promise<void> {
    try {
      await firstValueFrom(this.api.refreshAntiforgery());
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 401) {
        await firstValueFrom(this.api.refreshAntiforgery());
        return;
      }

      throw error;
    }
  }

  private clearState(status: AuthenticationStatus): void {
    this.userState.set(null);
    this.expirationState.set(null);
    this.statusState.set(status);
  }

  private handleFailure(error: unknown): void {
    if (error instanceof HttpErrorResponse && error.status === 401) {
      this.clearState('anonymous');
    } else {
      this.clearState('unavailable');
    }
  }

  async restoreSession(): Promise<void> {
    if (this.busy()) {
      return;
    }

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      const user = await firstValueFrom(this.api.getCurrentUser());

      this.userState.set(user);
      this.statusState.set('authenticated');
    } catch (error) {
      this.handleFailure(error);
    } finally {
      this.busyState.set(false);
    }
  }

  async login(request: LoginRequest): Promise<void> {
    if (this.busy()) {
      throw new Error('Authentication operation already in progress.');
    }

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      await firstValueFrom(this.api.login(request));

      await this.refreshAntiforgery();

      const user = await firstValueFrom(this.api.getCurrentUser());

      this.expirationState.set(null);
      this.userState.set(user);
      this.statusState.set('authenticated');
    } catch (error) {
      this.handleFailure(error);
      throw error;
    } finally {
      this.busyState.set(false);
    }
  }

  async renewSession(): Promise<void> {
    if (this.busy() || !this.isAuthenticated()) {
      return;
    }

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      const expiration = await firstValueFrom(
        this.api.renewSession(),
      );

      this.expirationState.set(expiration);
    } catch (error) {
      this.handleFailure(error);
      throw error;
    } finally {
      this.busyState.set(false);
    }
  }

  async logout(): Promise<void> {
    if (this.busy()) {
      throw new Error('Authentication operation already in progress.');
    }

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      await firstValueFrom(this.api.logout());

      this.clearState('anonymous');

      await this.refreshAntiforgery();
    } catch (error) {
      this.handleFailure(error);
      throw error;
    } finally {
      this.busyState.set(false);
    }
  }
}

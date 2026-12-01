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

  private stateVersion = 0;
  private readonly logoutStorageKey =
    'stockguard.pending-sign-out';

  private logoutPending = this.readPendingLogout();

  private readPendingLogout(): boolean {
    try {
      return sessionStorage.getItem(
        this.logoutStorageKey,
      ) === 'true';
    } catch {
      return false;
    }
  }

  private setPendingLogout(pending: boolean): void {
    this.logoutPending = pending;

    try {
      if (pending) {
        sessionStorage.setItem(
          this.logoutStorageKey,
          'true',
        );
      } else {
        sessionStorage.removeItem(
          this.logoutStorageKey,
        );
      }
    } catch {
      // Retain the logout intention in memory.
    }
  }

  suspendForConnectivity(): void {
    if (this.isAuthenticated() || this.busy()) {
      this.clearState('unavailable');
    }
  }

  async recoverSession(): Promise<void> {
    if (
      this.busy() ||
      this.status() !== 'unavailable'
    ) {
      return;
    }

    if (this.logoutPending) {
      try {
        await this.logout();
      } catch {
        // Keep protected content unavailable until sign-out is confirmed.
      }

      return;
    }

    await this.restoreSession();
  }

  private expirationTimer: ReturnType<typeof setTimeout> | null = null;

  private cancelExpirationTimer(): void {
    if (this.expirationTimer !== null) {
      clearTimeout(this.expirationTimer);
      this.expirationTimer = null;
    }
  }

  private updateExpiration(expiration: SessionExpiration): void {
    const idle = Date.parse(expiration.idleExpiresAtUtc);
    const absolute = Date.parse(expiration.absoluteExpiresAtUtc);

    if (
      !Number.isFinite(idle) ||
      !Number.isFinite(absolute) ||
      idle > absolute
    ) {
      throw new Error('Invalid session expiration data.');
    }

    if (Math.min(idle, absolute) <= Date.now()) {
      throw new HttpErrorResponse({ status: 401 });
    }

    this.expirationState.set({
      idleExpiresAtUtc: expiration.idleExpiresAtUtc,
      absoluteExpiresAtUtc: expiration.absoluteExpiresAtUtc,
    });

    this.scheduleExpiration();
  }

  checkExpiration(): boolean {
    if (!this.isAuthenticated()) {
      return false;
    }

    const expiration = this.expiration();

    if (!expiration) {
      this.clearState('unavailable');
      return false;
    }

    const deadline = Math.min(
      Date.parse(expiration.idleExpiresAtUtc),
      Date.parse(expiration.absoluteExpiresAtUtc),
    );

    if (!Number.isFinite(deadline) || deadline <= Date.now()) {
      this.clearState('anonymous');
      return false;
    }

    return true;
  }

  private scheduleExpiration(): void {
    this.cancelExpirationTimer();

    const expiration = this.expiration();

    if (!expiration) {
      return;
    }

    const deadline = Math.min(
      Date.parse(expiration.idleExpiresAtUtc),
      Date.parse(expiration.absoluteExpiresAtUtc),
    );

    const version = this.stateVersion;

    const delay = Math.min(
      Math.max(deadline - Date.now(), 0),
      2_147_483_647,
    );

    this.expirationTimer = setTimeout(() => {
      this.expirationTimer = null;

      if (version !== this.stateVersion) {
        return;
      }

      if (this.checkExpiration()) {
        this.scheduleExpiration();
      }
    }, delay);
  }

  get authenticationVersion(): number {
    return this.stateVersion;
  }

  handleProtectedApiFailure(
    error: HttpErrorResponse,
    requestVersion: number,
  ): void {
    if (
      requestVersion !== this.stateVersion ||
      !this.isAuthenticated()
    ) {
      return;
    }

    if (error.status === 401) {
      this.clearState('anonymous');
    } else if (
      error.status === 0 ||
      error.status === 502 ||
      error.status === 503 ||
      error.status === 504
    ) {
      this.clearState('unavailable');
    }
  }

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
    this.cancelExpirationTimer();
    this.stateVersion++;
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
    if (this.logoutPending) {
      this.clearState('unavailable');

      if (!this.busy()) {
        try {
          await this.logout();
        } catch {
          // Sign-out remains pending until confirmed.
        }
      }

      return;
    }
    if (this.busy()) {
      return;
    }

    const version = this.stateVersion;

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      if (version !== this.stateVersion) {
        throw new Error('Authentication operation interrupted.');
      }

      const user = await firstValueFrom(this.api.getCurrentUser());

      if (version !== this.stateVersion) {
        throw new Error('Authentication operation interrupted.');
      }

      this.updateExpiration(user);
      this.stateVersion++;
      this.scheduleExpiration();
      this.userState.set(user);
      this.statusState.set('authenticated');
    } catch (error) {
      if (version === this.stateVersion) {
        this.handleFailure(error);
      }
    } finally {
      this.busyState.set(false);
    }
  }

  async login(request: LoginRequest): Promise<void> {
    if (this.logoutPending) {
      throw new Error('Previous sign-out has not been confirmed.');
    }
    if (this.busy()) {
      throw new Error('Authentication operation already in progress.');
    }

    const version = this.stateVersion;

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      if (version !== this.stateVersion) {
        throw new Error('Authentication operation interrupted.');
      }

      await firstValueFrom(this.api.login(request));

      await this.refreshAntiforgery();

      if (version !== this.stateVersion) {
        throw new Error('Authentication operation interrupted.');
      }

      const user = await firstValueFrom(this.api.getCurrentUser());


      if (version !== this.stateVersion) {
        throw new Error('Authentication operation interrupted.');
      }

      this.updateExpiration(user);
      this.stateVersion++;
      this.scheduleExpiration();
      this.userState.set(user);
      this.statusState.set('authenticated');
    } catch (error) {
      if (version === this.stateVersion) {
        this.handleFailure(error);
      }
      throw error;
    } finally {
      this.busyState.set(false);
    }
  }

  async renewSession(): Promise<void> {
    if (this.busy() || !this.checkExpiration()) {
      return;
    }

    const version = this.stateVersion;

    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();

      if (version !== this.stateVersion) {
        return;
      }

      const expiration = await firstValueFrom(
        this.api.renewSession(),
      );

      if (version !== this.stateVersion) {
        return;
      }

      this.updateExpiration(expiration);
    } catch (error) {
      if (version === this.stateVersion) {
        this.handleFailure(error);
      }

      throw error;
    } finally {
      this.busyState.set(false);
    }
  }

  async logout(): Promise<void> {
    if (this.busy()) {
      throw new Error('Authentication operation already in progress.');
    }

    this.setPendingLogout(true);
    this.clearState('unavailable');
    this.busyState.set(true);

    try {
      await this.refreshAntiforgery();
      await firstValueFrom(this.api.logout());

      this.setPendingLogout(false);
      this.clearState('anonymous');
    } catch (error) {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401
      ) {
        this.setPendingLogout(false);
        this.clearState('anonymous');
        return;
      }

      this.clearState('unavailable');
      throw error;
    } finally {
      this.busyState.set(false);
    }
  }
}

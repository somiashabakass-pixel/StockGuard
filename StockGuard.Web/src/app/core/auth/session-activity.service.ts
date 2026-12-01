import { DOCUMENT } from '@angular/common';
import {
  DestroyRef,
  inject,
  Injectable,
} from '@angular/core';

import { AuthService } from './auth.service';

@Injectable({ providedIn: 'root' })
export class SessionActivityService {
  private readonly auth = inject(AuthService);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);

  private readonly renewalIntervalMs = 5 * 60 * 1000;

  private lastAttemptAt = 0;
  private started = false;

  private readonly events = [
    'pointerdown',
    'keydown',
    'touchstart',
  ] as const;

  private readonly handleOffline = (): void => {
    this.auth.suspendForConnectivity();
  };

  private recoveryTimer: ReturnType<typeof setTimeout> | null = null;

  private readonly handleOnline = (): void => {
    this.requestRecovery();
  };

  private readonly handleVisibility = (): void => {
    if (this.document.visibilityState === 'visible') {
      this.auth.checkExpiration();
      this.requestRecovery();
    }
  };

  private requestRecovery(): void {
    if (
      this.auth.status() !== 'unavailable' ||
      this.document.defaultView?.navigator.onLine === false
    ) {
      return;
    }

    if (this.recoveryTimer !== null) {
      return;
    }

    if (this.auth.busy()) {
      this.recoveryTimer = setTimeout(() => {
        this.recoveryTimer = null;
        this.requestRecovery();
      }, 1000);

      return;
    }

    void this.auth.recoverSession();
  }

  private readonly handleActivity = (event: Event): void => {
    if (
      !event.isTrusted ||
      this.document.visibilityState !== 'visible' ||
      !this.auth.checkExpiration() ||
      this.auth.busy()
    ) {
      return;
    }

    const now = Date.now();

    if (now - this.lastAttemptAt < this.renewalIntervalMs) {
      return;
    }

    this.lastAttemptAt = now;

    void this.auth.renewSession().catch(() => {
      // AuthService handles authentication failure state.
    });
  };

  start(): void {
    if (this.started) {
      return;
    }

    this.started = true;

    this.document.defaultView?.addEventListener(
      'offline',
      this.handleOffline,
    );

    this.document.defaultView?.addEventListener(
      'online',
      this.handleOnline,
    );

    this.document.addEventListener(
      'visibilitychange',
      this.handleVisibility,
    );

    this.document.defaultView?.addEventListener(
      'focus',
      this.handleVisibility,
    );

    this.document.defaultView?.addEventListener(
      'pageshow',
      this.handleVisibility,
    );

    for (const event of this.events) {
      this.document.addEventListener(
        event,
        this.handleActivity,
        { passive: true },
      );
    }

    this.destroyRef.onDestroy(() => {
      if (this.recoveryTimer !== null) {
        clearTimeout(this.recoveryTimer);
        this.recoveryTimer = null;
      }
      this.document.defaultView?.removeEventListener(
        'offline',
        this.handleOffline,
      );

      this.document.defaultView?.removeEventListener(
        'online',
        this.handleOnline,
      );
      this.document.removeEventListener(
        'visibilitychange',
        this.handleVisibility,
      );

      this.document.defaultView?.removeEventListener(
        'focus',
        this.handleVisibility,
      );

      this.document.defaultView?.removeEventListener(
        'pageshow',
        this.handleVisibility,
      );
      for (const event of this.events) {
        this.document.removeEventListener(
          event,
          this.handleActivity,
        );
      }

      this.started = false;
    });
  }
}

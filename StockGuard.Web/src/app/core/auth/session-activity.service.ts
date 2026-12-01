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

  private readonly handleActivity = (event: Event): void => {
    if (
      !event.isTrusted ||
      this.document.visibilityState !== 'visible' ||
      !this.auth.isAuthenticated() ||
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

    for (const event of this.events) {
      this.document.addEventListener(
        event,
        this.handleActivity,
        { passive: true },
      );
    }

    this.destroyRef.onDestroy(() => {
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

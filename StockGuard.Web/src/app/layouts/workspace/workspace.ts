import { OrganizationService } from '../../core/organizations/organization.service';
import { DestroyRef, effect, untracked } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { PLATFORM_CONTEXT } from '../../platform/platform-context';

@Component({
  selector: 'sg-workspace',
  imports: [
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    MatButtonModule,
  ],
  templateUrl: './workspace.html',
  styleUrl: './workspace.scss',
})
export class Workspace {
  protected readonly organizations = inject(OrganizationService);
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    effect(() => {
      const authenticated = this.auth.isAuthenticated();
      const userId = this.auth.user()?.userId;

      untracked(() => {
        if (authenticated && userId) {
          void this.organizations.load();
        } else {
          this.organizations.clear();
        }
      });
    });

    effect(() => {
      const status = this.auth.status();
      const busy = this.auth.busy();

      if (status === 'anonymous' && !busy) {
        untracked(() => {
          void this.router.navigateByUrl('/login', {
            replaceUrl: true,
          });
        });
      }
    });

    this.destroyRef.onDestroy(() => {
      this.organizations.clear();
    });
  }

  protected selectOrganization(event: Event): void {
    const organizationId =
      (event.target as HTMLSelectElement).value;

    void this.organizations.select(organizationId);
  }

  protected reloadOrganizations(): void {
    void this.organizations.load();
  }
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly logoutError = signal('');

  protected readonly initials = computed(() => {
    const user = this.auth.user();

    if (!user) {
      return 'SG';
    }

    const first = user.firstName.trim().charAt(0);
    const last = user.lastName.trim().charAt(0);

    return (first + last).toUpperCase() || 'SG';
  });

  protected async signOut(): Promise<void> {
    if (this.auth.busy()) {
      return;
    }

    this.logoutError.set('');

    try {
      await this.auth.logout();
    } catch {
      this.logoutError.set(
        'Sign-out could not be confirmed. Please try again.',
      );
    }
  }

  protected readonly platform = inject(PLATFORM_CONTEXT);

  protected readonly menuOpen = signal(false);

  protected readonly navigation = [
    { label: 'Overview', symbol: '01', route: '/overview' },
    { label: 'Inventory audits', symbol: '02', route: null },
    { label: 'Discrepancies', symbol: '03', route: null },
    { label: 'Investigations', symbol: '04', route: null },
    { label: 'Financial recovery', symbol: '05', route: null },
    { label: 'Automation', symbol: '06', route: null },
    { label: 'Integrations', symbol: '07', route: null },
    { label: 'Reports', symbol: '08', route: null },
  ] as const;

  protected toggleMenu(): void {
    this.menuOpen.update(open => !open);
  }

  protected closeMenu(): void {
    this.menuOpen.set(false);
  }
}


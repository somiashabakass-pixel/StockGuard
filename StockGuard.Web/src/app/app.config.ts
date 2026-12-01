import { SessionActivityService } from './core/auth/session-activity.service';
import { inject, provideAppInitializer } from '@angular/core';
import { AuthService } from './core/auth/auth.service';

import {
  provideHttpClient,
  withXsrfConfiguration,
} from '@angular/common/http';

import { PLATFORM_CONTEXT } from './platform/platform-context';
import { STANDALONE_PLATFORM } from './platform/standalone/standalone-platform';

import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter } from '@angular/router';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideAppInitializer(async () => {
      const auth = inject(AuthService);
      const activity = inject(SessionActivityService);

      await auth.restoreSession();

      activity.start();
    }),
    provideHttpClient(
      withXsrfConfiguration({
        cookieName: 'XSRF-TOKEN',
        headerName: 'X-XSRF-TOKEN',
      }),
    ),
    { provide: PLATFORM_CONTEXT, useValue: STANDALONE_PLATFORM },
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes)
  ]
};

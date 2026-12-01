import {
  HttpErrorResponse,
  HttpInterceptorFn,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';

import { AuthService } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (
  request,
  next,
) => {
  const path = request.url.split(/[?#]/, 1)[0];

  if (
    !path.startsWith('/api/') ||
    path.startsWith('/api/auth/') ||
    path.startsWith('/api/health')
  ) {
    return next(request);
  }

  const auth = inject(AuthService);
  const version = auth.authenticationVersion;

  return next(request).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse) {
        auth.handleProtectedApiFailure(error, version);
      }

      return throwError(() => error);
    }),
  );
};
import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

import {
  CurrentUser,
  LoginRequest,
  SessionExpiration,
} from './auth.models';

@Injectable({ providedIn: 'root' })
export class AuthApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/auth';

  refreshAntiforgery(): Observable<void> {
    return this.http.get<void>(
      `${this.baseUrl}/antiforgery`,
    );
  }

  login(request: LoginRequest): Observable<void> {
    return this.http.post<void>(
      `${this.baseUrl}/login`,
      request,
    );
  }

  getCurrentUser(): Observable<CurrentUser> {
    return this.http.get<CurrentUser>(
      `${this.baseUrl}/me`,
    );
  }

  renewSession(): Observable<SessionExpiration> {
    return this.http.post<SessionExpiration>(
      `${this.baseUrl}/session/renew`,
      null,
    );
  }

  logout(): Observable<void> {
    return this.http.post<void>(
      `${this.baseUrl}/logout`,
      null,
    );
  }
}

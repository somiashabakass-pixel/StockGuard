export interface LoginRequest {
  readonly email: string;
  readonly password: string;
  readonly rememberMe: boolean;
}

export interface CurrentUser extends SessionExpiration {
  readonly userId: string;
  readonly firstName: string;
  readonly lastName: string;
  readonly email: string | null;
}

export interface SessionExpiration {
  readonly idleExpiresAtUtc: string;
  readonly absoluteExpiresAtUtc: string;
}

export type AuthenticationStatus =
  | 'unknown'
  | 'authenticated'
  | 'anonymous'
  | 'unavailable';

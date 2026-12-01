import { InjectionToken } from '@angular/core';

export type PlatformMode = 'standalone' | 'shopify';

export interface PlatformContext {
  readonly mode: PlatformMode;
  readonly displayName: string;
  readonly embedded: boolean;
}

export const PLATFORM_CONTEXT =
  new InjectionToken<PlatformContext>('StockGuard platform context');

import { Routes } from '@angular/router';
import { Workspace } from './layouts/workspace/workspace';
import { authGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () =>
      import('./features/auth/login/login')
        .then(module => module.Login),
    title: 'Sign in | StockGuard Audit',
  },
  {
    path: '',
    component: Workspace,
    canActivate: [authGuard],
    canActivateChild: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'overview',
      },
      {
        path: 'overview',
        title: 'Overview | StockGuard Audit',
        loadComponent: () =>
          import('./features/dashboard/overview')
            .then(module => module.Overview),
      },
    ],
  },
  {
    path: '**',
    redirectTo: 'overview',
  },
];

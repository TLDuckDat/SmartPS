import { Routes } from '@angular/router';
import { customerGuard, customerGuestGuard, staffGuard } from './core/auth/guards';

/** Khu vực tải lười (lazy-load) theo ADR-009: công khai, đăng nhập khách/nhân viên, cổng khách, quản trị. */
export const routes: Routes = [
  {
    path: 'receive-ticket',
    loadComponent: () => import('./features/exit-ticket').then(m => m.ReceiveTicketPage),
  },
  {
    path: 'login',
    canActivate: [customerGuestGuard],
    loadComponent: () =>
      import('./features/auth/customer/customer-login.page').then((m) => m.CustomerLoginPage),
    title: 'auth.customer.loginTitle',
  },
  {
    path: 'register',
    canActivate: [customerGuestGuard],
    loadComponent: () =>
      import('./features/auth/customer/customer-register.page').then((m) => m.CustomerRegisterPage),
    title: 'auth.customer.registerTitle',
  },
  {
    path: 'forgot-password',
    canActivate: [customerGuestGuard],
    loadComponent: () =>
      import('./features/auth/customer/customer-forgot-password.page').then(
        (m) => m.CustomerForgotPasswordPage,
      ),
    title: 'auth.customer.forgotTitle',
  },
  {
    path: 'portal',
    canActivate: [customerGuard],
    loadComponent: () => import('./features/portal/portal-shell').then((m) => m.PortalShell),
    loadChildren: () => import('./features/portal/portal.routes').then((m) => m.PORTAL_ROUTES),
  },
  {
    path: 'admin/login',
    loadChildren: () =>
      import('./features/auth/staff/staff-auth.routes').then((m) => m.STAFF_AUTH_ROUTES),
  },
  {
    path: 'admin',
    canActivate: [staffGuard],
    loadComponent: () => import('./core/layout/admin-shell').then((m) => m.AdminShell),
    loadChildren: () => import('./features/admin/admin.routes').then((m) => m.ADMIN_ROUTES),
  },
  {
    path: '',
    loadComponent: () => import('./core/layout/public-shell').then((m) => m.PublicShell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        loadComponent: () => import('./features/public/home.page').then((m) => m.HomePage),
        title: 'home.title',
      },
      {
        path: 'services',
        loadComponent: () => import('./features/public/services.page').then((m) => m.ServicesPage),
        title: 'public.nav.services',
      },
      {
        path: 'lookup',
        loadComponent: () => import('./features/public/lookup.page').then((m) => m.LookupPage),
        title: 'lookup.title',
      },
      {
        path: 'about',
        loadComponent: () => import('./features/public/about.page').then((m) => m.AboutPage),
        title: 'public.nav.about',
      },
      {
        path: 'news',
        loadComponent: () => import('./features/public/news.page').then((m) => m.NewsPage),
        title: 'public.nav.news',
      },
      {
        path: 'careers',
        loadComponent: () => import('./features/public/careers.page').then((m) => m.CareersPage),
        title: 'public.nav.careers',
      },
      {
        path: 'privacy',
        loadComponent: () => import('./features/public/legal.page').then((m) => m.LegalPage),
        data: { document: 'privacy' },
        title: 'public.nav.privacy',
      },
      {
        path: 'terms',
        loadComponent: () => import('./features/public/legal.page').then((m) => m.LegalPage),
        data: { document: 'terms' },
        title: 'public.nav.terms',
      },
    ],
  },
  { path: '**', redirectTo: '' },
];

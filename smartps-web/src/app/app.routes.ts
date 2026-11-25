import { Routes } from '@angular/router';
import { customerGuard, customerGuestGuard, staffGuard } from './core/auth/guards';

/** Khu vực tải lười (lazy-load) theo ADR-009: công khai, đăng nhập khách/nhân viên, cổng khách, quản trị. */
export const routes: Routes = [
  {
    path: 'login',
    canActivate: [customerGuestGuard],
    loadComponent: () =>
      import('./features/auth/customer/customer-login.page').then((m) => m.CustomerLoginPage),
    title: 'Đăng nhập – SmartPS',
  },
  {
    path: 'register',
    canActivate: [customerGuestGuard],
    loadComponent: () =>
      import('./features/auth/customer/customer-register.page').then((m) => m.CustomerRegisterPage),
    title: 'Đăng ký – SmartPS',
  },
  {
    path: 'forgot-password',
    canActivate: [customerGuestGuard],
    loadComponent: () =>
      import('./features/auth/customer/customer-forgot-password.page').then(
        (m) => m.CustomerForgotPasswordPage,
      ),
    title: 'Quên mật khẩu – SmartPS',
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
        title: 'SmartPS – Bãi đỗ xe thông minh',
      },
      {
        path: 'lookup',
        loadComponent: () => import('./features/public/lookup.page').then((m) => m.LookupPage),
        title: 'Tra cứu lượt gửi – SmartPS',
      },
      {
        path: 'privacy',
        loadComponent: () => import('./features/public/legal.page').then((m) => m.LegalPage),
        data: { document: 'privacy' },
        title: 'Chính sách quyền riêng tư – SmartPS',
      },
      {
        path: 'terms',
        loadComponent: () => import('./features/public/legal.page').then((m) => m.LegalPage),
        data: { document: 'terms' },
        title: 'Điều khoản sử dụng – SmartPS',
      },
    ],
  },
  { path: '**', redirectTo: '' },
];

import { MatPaginatorIntl } from '@angular/material/paginator';
import { Routes } from '@angular/router';
import { TranslocoPaginatorIntl } from '../../core/i18n/paginator-intl';

/** /portal/...: cổng khách. Mọi dữ liệu do server lọc theo tài khoản của phiên (SEC-21). */
export const PORTAL_ROUTES: Routes = [
  {
    path: '',
    providers: [{ provide: MatPaginatorIntl, useClass: TranslocoPaginatorIntl }],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        loadComponent: () => import('./dashboard.page').then((m) => m.PortalDashboardPage),
        title: 'Tổng quan – SmartPS',
      },
      {
        path: 'tickets',
        loadComponent: () => import('./tickets.page').then((m) => m.PortalTicketsPage),
        title: 'Vé tháng – SmartPS',
      },
      {
        path: 'registrations',
        loadComponent: () => import('./registrations.page').then((m) => m.PortalRegistrationsPage),
        title: 'Đơn đăng ký – SmartPS',
      },
      {
        path: 'registrations/new',
        loadComponent: () =>
          import('./registration-new.page').then((m) => m.PortalRegistrationNewPage),
        title: 'Đăng ký vé tháng – SmartPS',
      },
      {
        path: 'registrations/:requestCode',
        loadComponent: () =>
          import('./registration-detail.page').then((m) => m.PortalRegistrationDetailPage),
        title: 'Đơn đăng ký – SmartPS',
      },
      {
        path: 'vehicles',
        loadComponent: () => import('./vehicles.page').then((m) => m.PortalVehiclesPage),
        title: 'Xe của tôi – SmartPS',
      },
      {
        path: 'sessions',
        loadComponent: () => import('./sessions.page').then((m) => m.PortalSessionsPage),
        title: 'Lịch sử gửi xe – SmartPS',
      },
      {
        path: 'notifications',
        loadComponent: () => import('./notifications.page').then((m) => m.PortalNotificationsPage),
        title: 'Thông báo – SmartPS',
      },
      {
        path: 'account',
        loadComponent: () => import('./account.page').then((m) => m.PortalAccountPage),
        title: 'Tài khoản – SmartPS',
      },
    ],
  },
];

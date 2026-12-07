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
        title: 'portal.nav.dashboard',
      },
      {
        path: 'tickets',
        loadComponent: () => import('./tickets.page').then((m) => m.PortalTicketsPage),
        title: 'portal.nav.tickets',
      },
      {
        path: 'registrations',
        loadComponent: () => import('./registrations.page').then((m) => m.PortalRegistrationsPage),
        title: 'portal.nav.registrations',
      },
      {
        path: 'registrations/new',
        loadComponent: () =>
          import('./registration-new.page').then((m) => m.PortalRegistrationNewPage),
        title: 'portal.registrations.newTitle',
      },
      {
        path: 'registrations/:requestCode',
        loadComponent: () =>
          import('./registration-detail.page').then((m) => m.PortalRegistrationDetailPage),
        title: 'portal.nav.registrations',
      },
      {
        path: 'vehicles',
        loadComponent: () => import('./vehicles.page').then((m) => m.PortalVehiclesPage),
        title: 'portal.nav.vehicles',
      },
      {
        path: 'sessions',
        loadComponent: () => import('./sessions.page').then((m) => m.PortalSessionsPage),
        title: 'portal.nav.sessions',
      },
      {
        path: 'notifications',
        loadComponent: () => import('./notifications.page').then((m) => m.PortalNotificationsPage),
        title: 'portal.nav.notifications',
      },
      {
        path: 'account',
        loadComponent: () => import('./account.page').then((m) => m.PortalAccountPage),
        title: 'portal.nav.account',
      },
    ],
  },
];

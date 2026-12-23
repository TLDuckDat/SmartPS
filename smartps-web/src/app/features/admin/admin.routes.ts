import { MatPaginatorIntl } from '@angular/material/paginator';
import { inject } from '@angular/core';
import { Router, Routes } from '@angular/router';
import { PERMISSIONS, firstAllowedArea, permissionGuard } from '../../core/auth/permissions';
import { TranslocoPaginatorIntl } from '../../core/i18n/paginator-intl';

/** /admin/...: mỗi khu tải lười và có guard theo permission (API vẫn kiểm tra lại – guard chỉ phục vụ trải nghiệm). */
export const ADMIN_ROUTES: Routes = [
  {
    path: '',
    // Chỉ khu quản trị dùng bộ phân trang: provider đặt ở đây để không làm nặng gói tải ban đầu
    providers: [{ provide: MatPaginatorIntl, useClass: TranslocoPaginatorIntl }],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'welcome' },
      {
        path: 'welcome',
        // Evaluate permissions after the parent staff guard, including restored return URLs.
        canActivate: [
          () => {
            const target = firstAllowedArea();
            return target === '/admin/welcome' || inject(Router).parseUrl(target);
          },
        ],
        loadComponent: () => import('./dashboard/welcome.page').then((m) => m.WelcomePage),
        title: 'app.name',
      },
      {
        path: 'dashboard',
        canActivate: [permissionGuard(PERMISSIONS.parkingView)],
        loadComponent: () => import('./dashboard/dashboard.page').then((m) => m.DashboardPage),
        title: 'nav.dashboard',
      },
      {
        path: 'parking-map',
        canActivate: [permissionGuard(PERMISSIONS.parkingView)],
        loadComponent: () => import('./parking-map/parking-map.page').then((m) => m.ParkingMapPage),
        title: 'nav.parkingMap',
      },
      {
        path: 'sessions',
        canActivate: [permissionGuard(PERMISSIONS.parkingView)],
        loadComponent: () => import('./sessions/sessions.page').then((m) => m.SessionsPage),
        title: 'nav.sessions',
      },
      {
        path: 'customer-accounts',
        canActivate: [permissionGuard(PERMISSIONS.manageCustomerAccounts)],
        loadComponent: () =>
          import('./system/customer-accounts.page').then((m) => m.CustomerAccountsPage),
        title: 'nav.customerAccounts',
      },
      {
        path: 'users',
        canActivate: [permissionGuard(PERMISSIONS.userView)],
        loadComponent: () => import('./system/users.page').then((m) => m.UsersPage),
        title: 'nav.users',
      },
      {
        path: 'roles',
        canActivate: [permissionGuard(PERMISSIONS.roleView)],
        loadComponent: () => import('./system/roles.page').then((m) => m.RolesPage),
        title: 'nav.roles',
      },
      {
        path: 'pricing',
        canActivate: [permissionGuard(PERMISSIONS.pricingManage)],
        loadComponent: () => import('./system/pricing.page').then((m) => m.PricingPage),
        title: 'nav.pricing',
      },
      {
        path: 'settings',
        canActivate: [permissionGuard(PERMISSIONS.settingsManage)],
        loadComponent: () => import('./system/settings.page').then((m) => m.SettingsPage),
        title: 'nav.settings',
      },
      {
        path: 'account',
        loadComponent: () => import('./system/my-account.page').then((m) => m.MyAccountPage),
        title: 'nav.myAccount',
      },
      {
        path: 'registrations',
        canActivate: [permissionGuard(PERMISSIONS.registrationView)],
        loadComponent: () =>
          import('./registrations/registrations.page').then((m) => m.RegistrationsPage),
        title: 'nav.registrations',
      },
      {
        path: 'registrations/:requestCode',
        canActivate: [permissionGuard(PERMISSIONS.registrationView)],
        loadComponent: () =>
          import('./registrations/registration-detail.page').then((m) => m.RegistrationDetailPage),
        title: 'nav.registrations',
      },
      {
        path: 'customers',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./customers/customers.page').then((m) => m.CustomersPage),
        title: 'nav.customers',
      },
      {
        path: 'customers/:customerId',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () =>
          import('./customers/customer-detail.page').then((m) => m.CustomerDetailPage),
        title: 'nav.customers',
      },
      {
        path: 'households',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./customers/households.page').then((m) => m.HouseholdsPage),
        title: 'nav.households',
      },
      {
        path: 'tickets',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./tickets/tickets.page').then((m) => m.TicketsPage),
        title: 'nav.tickets',
      },
      {
        path: 'blacklist',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./blacklist/blacklist.page').then((m) => m.BlacklistPage),
        title: 'nav.blacklist',
      },
      {
        path: 'shifts',
        canActivate: [permissionGuard(PERMISSIONS.shiftView)],
        loadComponent: () => import('./shifts/shifts.page').then((m) => m.ShiftsPage),
        title: 'nav.shifts',
      },
      {
        path: 'incidents',
        canActivate: [permissionGuard(PERMISSIONS.incidentManage)],
        loadComponent: () => import('./incidents/incidents.page').then((m) => m.IncidentsPage),
        title: 'nav.incidents',
      },
      {
        path: 'reports',
        canActivate: [permissionGuard(PERMISSIONS.reportView)],
        loadComponent: () => import('./reports/reports.page').then((m) => m.ReportsPage),
        title: 'nav.reports',
      },
      {
        path: 'audit',
        canActivate: [permissionGuard(PERMISSIONS.auditView)],
        loadComponent: () => import('./audit/audit.page').then((m) => m.AuditPage),
        title: 'nav.audit',
      },
      {
        path: 'chatbot-questions',
        canActivate: [permissionGuard(PERMISSIONS.auditView)],
        loadComponent: () =>
          import('./chatbot/chatbot-questions.page').then((m) => m.ChatbotQuestionsPage),
        title: 'nav.chatbotQuestions',
      },
    ],
  },
];

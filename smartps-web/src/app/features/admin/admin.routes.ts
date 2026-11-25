import { MatPaginatorIntl } from '@angular/material/paginator';
import { Routes } from '@angular/router';
import { PERMISSIONS, firstAllowedArea, permissionGuard } from '../../core/auth/permissions';
import { TranslocoPaginatorIntl } from '../../core/i18n/paginator-intl';

/** /admin/...: mỗi khu tải lười và có guard theo permission (API vẫn kiểm tra lại – guard chỉ phục vụ trải nghiệm). */
export const ADMIN_ROUTES: Routes = [
  {
    path: '',
    // Chỉ khu quản trị dùng bộ phân trang: provider đặt ở đây để không làm nặng gói tải ban đầu
    providers: [{ provide: MatPaginatorIntl, useClass: TranslocoPaginatorIntl }],
    children: [
      { path: '', pathMatch: 'full', redirectTo: () => firstAllowedArea() },
      {
        path: 'welcome',
        loadComponent: () => import('./dashboard/welcome.page').then((m) => m.WelcomePage),
        title: 'SmartPS',
      },
      {
        path: 'dashboard',
        canActivate: [permissionGuard(PERMISSIONS.parkingView)],
        loadComponent: () => import('./dashboard/dashboard.page').then((m) => m.DashboardPage),
        title: 'Tổng quan – SmartPS',
      },
      {
        path: 'parking-map',
        canActivate: [permissionGuard(PERMISSIONS.parkingView)],
        loadComponent: () => import('./parking-map/parking-map.page').then((m) => m.ParkingMapPage),
        title: 'Sơ đồ bãi – SmartPS',
      },
      {
        path: 'sessions',
        canActivate: [permissionGuard(PERMISSIONS.parkingView)],
        loadComponent: () => import('./sessions/sessions.page').then((m) => m.SessionsPage),
        title: 'Lượt gửi xe – SmartPS',
      },
      {
        path: 'customer-accounts',
        canActivate: [permissionGuard(PERMISSIONS.manageCustomerAccounts)],
        loadComponent: () =>
          import('./system/customer-accounts.page').then((m) => m.CustomerAccountsPage),
        title: 'Tài khoản khách – SmartPS',
      },
      {
        path: 'users',
        canActivate: [permissionGuard(PERMISSIONS.userView)],
        loadComponent: () => import('./system/users.page').then((m) => m.UsersPage),
        title: 'Nhân viên – SmartPS',
      },
      {
        path: 'roles',
        canActivate: [permissionGuard(PERMISSIONS.roleView)],
        loadComponent: () => import('./system/roles.page').then((m) => m.RolesPage),
        title: 'Phân quyền – SmartPS',
      },
      {
        path: 'pricing',
        canActivate: [permissionGuard(PERMISSIONS.pricingManage)],
        loadComponent: () => import('./system/pricing.page').then((m) => m.PricingPage),
        title: 'Bảng giá – SmartPS',
      },
      {
        path: 'settings',
        canActivate: [permissionGuard(PERMISSIONS.settingsManage)],
        loadComponent: () => import('./system/settings.page').then((m) => m.SettingsPage),
        title: 'Cài đặt – SmartPS',
      },
      {
        path: 'account',
        loadComponent: () => import('./system/my-account.page').then((m) => m.MyAccountPage),
        title: 'Tài khoản của tôi – SmartPS',
      },
      {
        path: 'registrations',
        canActivate: [permissionGuard(PERMISSIONS.registrationView)],
        loadComponent: () =>
          import('./registrations/registrations.page').then((m) => m.RegistrationsPage),
        title: 'Đơn đăng ký – SmartPS',
      },
      {
        path: 'registrations/:requestCode',
        canActivate: [permissionGuard(PERMISSIONS.registrationView)],
        loadComponent: () =>
          import('./registrations/registration-detail.page').then((m) => m.RegistrationDetailPage),
        title: 'Đơn đăng ký – SmartPS',
      },
      {
        path: 'customers',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./customers/customers.page').then((m) => m.CustomersPage),
        title: 'Khách hàng – SmartPS',
      },
      {
        path: 'customers/:customerId',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () =>
          import('./customers/customer-detail.page').then((m) => m.CustomerDetailPage),
        title: 'Khách hàng – SmartPS',
      },
      {
        path: 'households',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./customers/households.page').then((m) => m.HouseholdsPage),
        title: 'Hộ dân – SmartPS',
      },
      {
        path: 'tickets',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./tickets/tickets.page').then((m) => m.TicketsPage),
        title: 'Vé tháng – SmartPS',
      },
      {
        path: 'blacklist',
        canActivate: [permissionGuard(PERMISSIONS.parkingConfigure)],
        loadComponent: () => import('./blacklist/blacklist.page').then((m) => m.BlacklistPage),
        title: 'Danh sách đen – SmartPS',
      },
      {
        path: 'shifts',
        canActivate: [permissionGuard(PERMISSIONS.shiftView)],
        loadComponent: () => import('./shifts/shifts.page').then((m) => m.ShiftsPage),
        title: 'Ca trực – SmartPS',
      },
      {
        path: 'incidents',
        canActivate: [permissionGuard(PERMISSIONS.incidentManage)],
        loadComponent: () => import('./incidents/incidents.page').then((m) => m.IncidentsPage),
        title: 'Sự cố – SmartPS',
      },
      {
        path: 'reports',
        canActivate: [permissionGuard(PERMISSIONS.reportView)],
        loadComponent: () => import('./reports/reports.page').then((m) => m.ReportsPage),
        title: 'Báo cáo – SmartPS',
      },
      {
        path: 'audit',
        canActivate: [permissionGuard(PERMISSIONS.auditView)],
        loadComponent: () => import('./audit/audit.page').then((m) => m.AuditPage),
        title: 'Nhật ký hệ thống – SmartPS',
      },
    ],
  },
];

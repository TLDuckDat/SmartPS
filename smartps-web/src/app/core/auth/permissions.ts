import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { SessionStore } from './session.store';

/** Tên permission dạng Module.Action – khớp SmartPS.Core/Constants/Permissions.cs. */
export const PERMISSIONS = {
  parkingView: 'Parking.View',
  parkingConfigure: 'Parking.Configure',
  shiftView: 'Shift.View',
  incidentManage: 'Incident.Manage',
  reportView: 'Report.View',
  reportExport: 'Report.Export',
  auditView: 'Audit.View',
  auditVerify: 'Audit.Verify',
  registrationView: 'Registration.View',
  webAdminPortal: 'Web.AdminPortal',
  manageCustomerAccounts: 'Web.ManageCustomerAccounts',
  viewIdentityCard: 'Web.ViewIdentityCard',
  userView: 'User.View',
  userCreate: 'User.Create',
  userEdit: 'User.Edit',
  userDelete: 'User.Delete',
  roleView: 'Role.View',
  roleManage: 'Role.Manage',
  pricingManage: 'Pricing.Manage',
  settingsManage: 'Settings.Manage',
  shiftReview: 'Shift.Review',
  shiftAdjust: 'Shift.Adjust',
  registrationReview: 'Registration.Review',
} as const;

export interface AdminArea {
  readonly path: string;
  readonly labelKey: string;
  readonly permission: string;
}

/** Các khu của trang quản trị theo thứ tự trên menu; mỗi khu cần một permission. */
export const ADMIN_AREAS: readonly AdminArea[] = [
  { path: 'dashboard', labelKey: 'nav.dashboard', permission: PERMISSIONS.parkingView },
  { path: 'parking-map', labelKey: 'nav.parkingMap', permission: PERMISSIONS.parkingView },
  { path: 'sessions', labelKey: 'nav.sessions', permission: PERMISSIONS.parkingView },
  {
    path: 'registrations',
    labelKey: 'nav.registrations',
    permission: PERMISSIONS.registrationView,
  },
  { path: 'customers', labelKey: 'nav.customers', permission: PERMISSIONS.parkingConfigure },
  { path: 'households', labelKey: 'nav.households', permission: PERMISSIONS.parkingConfigure },
  { path: 'tickets', labelKey: 'nav.tickets', permission: PERMISSIONS.parkingConfigure },
  { path: 'blacklist', labelKey: 'nav.blacklist', permission: PERMISSIONS.parkingConfigure },
  { path: 'shifts', labelKey: 'nav.shifts', permission: PERMISSIONS.shiftView },
  { path: 'incidents', labelKey: 'nav.incidents', permission: PERMISSIONS.incidentManage },
  { path: 'reports', labelKey: 'nav.reports', permission: PERMISSIONS.reportView },
  { path: 'audit', labelKey: 'nav.audit', permission: PERMISSIONS.auditView },
  {
    path: 'chatbot-questions',
    labelKey: 'nav.chatbotQuestions',
    permission: PERMISSIONS.auditView,
  },
  {
    path: 'customer-accounts',
    labelKey: 'nav.customerAccounts',
    permission: PERMISSIONS.manageCustomerAccounts,
  },
  { path: 'users', labelKey: 'nav.users', permission: PERMISSIONS.userView },
  { path: 'roles', labelKey: 'nav.roles', permission: PERMISSIONS.roleView },
  { path: 'pricing', labelKey: 'nav.pricing', permission: PERMISSIONS.pricingManage },
  { path: 'settings', labelKey: 'nav.settings', permission: PERMISSIONS.settingsManage },
  { path: 'account', labelKey: 'nav.myAccount', permission: PERMISSIONS.webAdminPortal },
];

/** Chặn trang khi thiếu permission (chỉ phục vụ trải nghiệm – API vẫn kiểm tra lại). */
export function permissionGuard(permission: string): CanActivateFn {
  return () =>
    inject(SessionStore).hasPermission(permission)
      ? true
      : inject(Router).createUrlTree(['/admin']);
}

/** /admin: chuyển tới khu đầu tiên người dùng được phép xem; không có khu nào thì ở lại trang chào. */
export function firstAllowedArea(): string {
  const session = inject(SessionStore);
  const area = ADMIN_AREAS.find((a) => session.hasPermission(a.permission));
  return area ? `/admin/${area.path}` : '/admin/welcome';
}

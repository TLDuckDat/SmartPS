import { Routes } from '@angular/router';
import { staffGuestGuard, staffStageGuard } from '../../../core/auth/guards';

/** /admin/login/...: các bước đăng nhập nhân viên, mỗi bước chỉ mở khi server đang chờ đúng bước đó. */
export const STAFF_AUTH_ROUTES: Routes = [
  {
    path: '',
    canActivate: [staffGuestGuard],
    loadComponent: () => import('./staff-login.page').then((m) => m.StaffLoginPage),
    title: 'Đăng nhập – SmartPS',
  },
  {
    path: 'password',
    canActivate: [staffStageGuard('ChangePassword')],
    loadComponent: () =>
      import('./staff-change-password.page').then((m) => m.StaffChangePasswordPage),
    title: 'Đổi mật khẩu – SmartPS',
  },
  {
    path: 'mfa-setup',
    canActivate: [staffStageGuard('SetupMfa')],
    loadComponent: () => import('./staff-mfa-setup.page').then((m) => m.StaffMfaSetupPage),
    title: 'Xác thực hai lớp – SmartPS',
  },
  {
    path: 'mfa',
    canActivate: [staffStageGuard('VerifyMfa')],
    loadComponent: () => import('./staff-mfa-verify.page').then((m) => m.StaffMfaVerifyPage),
    title: 'Xác thực hai lớp – SmartPS',
  },
];

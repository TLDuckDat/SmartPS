import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { StaffSignInStage } from '../../api/models';
import { SessionStore } from './session.store';

/** Khu quản trị: cần phiên nhân viên đầy đủ. Chỉ phục vụ trải nghiệm – server mới là nơi kiểm soát truy cập. */
export const staffGuard: CanActivateFn = (_route, state) => {
  const session = inject(SessionStore);
  return session.isStaff()
    ? true
    : inject(Router).createUrlTree(['/admin/login'], { queryParams: { returnUrl: state.url } });
};

/** Trang đăng nhập: người đã đăng nhập được đưa thẳng vào khu quản trị. */
export const staffGuestGuard: CanActivateFn = () =>
  inject(SessionStore).isStaff() ? inject(Router).createUrlTree(['/admin']) : true;

/** Mỗi bước đăng nhập chỉ mở khi server đang chờ đúng bước đó. */
export function staffStageGuard(stage: NonNullable<StaffSignInStage>): CanActivateFn {
  return () => {
    const session = inject(SessionStore);
    return session.kind() === 'StaffPending' && session.stage() === stage
      ? true
      : inject(Router).createUrlTree(['/admin/login']);
  };
}

/** Cổng khách: cần phiên khách hàng. */
export const customerGuard: CanActivateFn = (_route, state) =>
  inject(SessionStore).isCustomer()
    ? true
    : inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });

/** Trang đăng nhập/đăng ký của khách: người đã đăng nhập được đưa thẳng vào cổng khách. */
export const customerGuestGuard: CanActivateFn = () =>
  inject(SessionStore).isCustomer() ? inject(Router).createUrlTree(['/portal']) : true;

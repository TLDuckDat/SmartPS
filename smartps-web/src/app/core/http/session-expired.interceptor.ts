import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injector, inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { SessionStore } from '../auth/session.store';

const LOGIN_PAGES = [
  { api: '/api/v1/admin', login: '/admin/login' },
  { api: '/api/v1/portal', login: '/login' },
] as const;

/**
 * Khu quản trị / cổng khách trả 401 khi phiên hết hạn hoặc bị huỷ (đổi mật khẩu, khoá tài khoản...): xoá trạng thái phiên
 * và đưa về trang đăng nhập, giữ lại trang đang xem để quay lại sau.
 */
export const sessionExpiredInterceptor: HttpInterceptorFn = (request, next) => {
  // Lấy store lúc cần để tránh vòng phụ thuộc HttpClient → interceptor → store → Api → HttpClient
  const injector = inject(Injector);

  return next(request).pipe(
    catchError((error: unknown) => {
      const loginPage =
        error instanceof HttpErrorResponse && error.status === 401
          ? LOGIN_PAGES.find((area) => request.url.startsWith(area.api))?.login
          : undefined;
      if (loginPage) {
        injector.get(SessionStore).clear();
        const router = injector.get(Router);
        void router.navigate([loginPage], { queryParams: { returnUrl: router.url } });
      }

      return throwError(() => error);
    }),
  );
};

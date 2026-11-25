import { inject } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';

export type QueryValue = string | number | boolean | null | undefined;

/**
 * Bộ lọc/phân trang của trang danh sách nằm trên URL (CONVENTIONS.md §3.3): chia sẻ được link, Back/Forward đúng.
 * Component đọc giá trị qua input() (withComponentInputBinding) và gọi update() để đổi.
 * Phải gọi trong injection context (field initializer của component).
 */
export function injectListQuery() {
  const router = inject(Router);
  const route = inject(ActivatedRoute);

  return {
    /** Đổi một phần query; mặc định quay về trang 1 vì bộ lọc thay đổi. Giá trị rỗng bị xoá khỏi URL. */
    update(patch: Record<string, QueryValue>, resetPage = true): void {
      const queryParams: Record<string, QueryValue> = {};
      for (const [key, value] of Object.entries(patch)) {
        queryParams[key] = value === '' || value === false ? null : value;
      }

      if (resetPage) {
        queryParams['page'] = null;
      }

      void router.navigate([], {
        relativeTo: route,
        queryParams,
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    },
  };
}

/** Số từ query string (input là chuỗi); không hợp lệ thì undefined. */
export function toNumber(value: string | undefined): number | undefined {
  if (value === undefined || value === '') {
    return undefined;
  }

  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : undefined;
}

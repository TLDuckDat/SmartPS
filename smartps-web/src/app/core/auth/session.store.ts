import { computed, inject } from '@angular/core';
import { patchState, signalStore, withComputed, withMethods, withState } from '@ngrx/signals';
import { Api } from '../../api/api';
import { getSession, logout } from '../../api/functions';
import { PortalProfile, SessionKind, StaffProfile, StaffSignInStage } from '../../api/models';

interface SessionState {
  readonly kind: SessionKind;
  readonly stage: StaffSignInStage;
  readonly staff: StaffProfile | null;
  readonly customer: PortalProfile | null;
  readonly loaded: boolean;
}

const ANONYMOUS: SessionState = {
  kind: 'Anonymous',
  stage: null,
  staff: null,
  customer: null,
  loaded: true,
};

/**
 * Trạng thái phiên đăng nhập phía trình duyệt – chỉ trong bộ nhớ, không lưu storage (SEC-02).
 * Nguồn sự thật là cookie HttpOnly ở server; store chỉ phản chiếu để hiển thị và điều hướng (guard chỉ phục vụ UX).
 */
export const SessionStore = signalStore(
  { providedIn: 'root' },
  withState<SessionState>({ ...ANONYMOUS, loaded: false }),
  withComputed(({ kind, staff, customer }) => ({
    isStaff: computed(() => kind() === 'Staff' && staff() !== null),
    isCustomer: computed(() => kind() === 'Customer' && customer() !== null),
    permissions: computed(() => new Set(staff()?.permissions ?? [])),
  })),
  withMethods((store, api = inject(Api)) => ({
    /** Đọc phiên hiện tại từ server (đồng thời nhận cookie XSRF mới). */
    async load(): Promise<void> {
      const session = await api.invoke(getSession);
      patchState(store, {
        kind: session.kind,
        stage: session.stage,
        staff: session.staff,
        customer: session.customer ?? null,
        loaded: true,
      });
    },
    /** Ghi nhận bước tiếp theo của luồng đăng nhập nhân viên. */
    setPendingStage(stage: StaffSignInStage): void {
      patchState(store, { kind: 'StaffPending', stage, staff: null });
    },
    hasPermission(permission: string): boolean {
      return store.staff()?.isSystemAdmin === true || store.permissions().has(permission);
    },
    async logout(): Promise<void> {
      try {
        await api.invoke(logout);
      } finally {
        patchState(store, ANONYMOUS);
      }
    },
    /** Server đã từ chối phiên (401): xoá trạng thái phía trình duyệt. */
    clear(): void {
      patchState(store, ANONYMOUS);
    },
  })),
);

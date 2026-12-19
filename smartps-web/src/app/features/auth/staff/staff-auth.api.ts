import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Api } from '../../../api/api';
import {
  beginStaffMfaSetup,
  changeStaffPassword,
  enableStaffMfa,
  rescanStaffMfa,
  staffLogin,
  verifyStaffMfa,
} from '../../../api/functions';
import { StaffMfaSetup, StaffSignInStage } from '../../../api/models';
import { SessionStore } from '../../../core/auth/session.store';
import { safeReturnUrl } from '../../../core/navigation/safe-return-url';

const STAGE_ROUTES: Record<NonNullable<StaffSignInStage>, string> = {
  ChangePassword: '/admin/login/password',
  SetupMfa: '/admin/login/mfa-setup',
  VerifyMfa: '/admin/login/mfa',
};

/**
 * Các bước đăng nhập nhân viên: gọi API, cập nhật trạng thái phiên và điều hướng tới bước tiếp theo.
 * returnUrl chỉ nhận đường dẫn nội bộ (chống open redirect).
 */
@Injectable({ providedIn: 'root' })
export class StaffAuthApi {
  private readonly api = inject(Api);
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);

  async login(username: string, password: string, returnUrl?: string): Promise<void> {
    const result = await this.api.invoke(staffLogin, { body: { username, password } });
    await this.continueWith(result.stage, returnUrl);
  }

  async changePassword(
    currentPassword: string,
    newPassword: string,
    returnUrl?: string,
  ): Promise<void> {
    const result = await this.api.invoke(changeStaffPassword, {
      body: { currentPassword, newPassword },
    });
    await this.continueWith(result.stage, returnUrl);
  }

  beginMfaSetup(): Promise<StaffMfaSetup> {
    return this.api.invoke(beginStaffMfaSetup);
  }

  /** Kích hoạt MFA; trả mã khôi phục để hiển thị một lần. Phiên đầy đủ đã được cấp ở server. */
  async enableMfa(code: string): Promise<readonly string[]> {
    const result = await this.api.invoke(enableStaffMfa, { body: { code } });
    await this.session.load();
    return result.recoveryCodes;
  }

  async verifyMfa(
    input: { code?: string; recoveryCode?: string },
    returnUrl?: string,
  ): Promise<void> {
    await this.api.invoke(verifyStaffMfa, {
      body: { code: input.code ?? null, recoveryCode: input.recoveryCode ?? null },
    });
    await this.continueWith(null, returnUrl);
  }

  /** Mất điện thoại: dùng một mã khôi phục để quét lại mã QR mới (huỷ ứng dụng cũ). */
  async rescanMfa(recoveryCode: string, returnUrl?: string): Promise<void> {
    const result = await this.api.invoke(rescanStaffMfa, { body: { recoveryCode } });
    await this.continueWith(result.stage, returnUrl);
  }

  async enterAdminArea(returnUrl?: string): Promise<void> {
    await this.router.navigateByUrl(safeReturnUrl(returnUrl, '/admin'));
  }

  private async continueWith(stage: StaffSignInStage, returnUrl?: string): Promise<void> {
    if (stage === null) {
      await this.session.load();
      await this.enterAdminArea(returnUrl);
      return;
    }

    this.session.setPendingStage(stage);
    await this.router.navigate([STAGE_ROUTES[stage]], {
      queryParams: returnUrl ? { returnUrl } : {},
    });
  }
}

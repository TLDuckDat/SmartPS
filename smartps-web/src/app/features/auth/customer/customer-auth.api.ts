import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Api } from '../../../api/api';
import {
  customerLogin,
  forgotCustomerPassword,
  registerCustomer,
  resetCustomerPassword,
  verifyCustomerResetCode,
  verifyCustomerEmail,
} from '../../../api/functions';
import { RegisterCustomerCommand } from '../../../api/models';
import { SessionStore } from '../../../core/auth/session.store';
import { safeReturnUrl } from '../../../core/navigation/safe-return-url';

const PORTAL_URL = /^\/portal(?:[/?#]|$)/;

/** Đăng ký / đăng nhập / quên mật khẩu của khách; sau khi có phiên thì nạp lại session và vào cổng khách. */
@Injectable({ providedIn: 'root' })
export class CustomerAuthApi {
  private readonly api = inject(Api);
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);

  /** Server luôn trả 202 (không cho biết email đã có tài khoản hay chưa). */
  register(command: RegisterCustomerCommand): Promise<unknown> {
    return this.api.invoke(registerCustomer, { body: command });
  }

  async verifyEmail(email: string, code: string): Promise<void> {
    await this.api.invoke(verifyCustomerEmail, { body: { email, code } });
    await this.enterPortal('/portal');
  }

  async login(
    email: string,
    password: string,
    captchaToken: string | null,
    rememberMe: boolean,
    returnUrl?: string,
  ): Promise<void> {
    await this.api.invoke(customerLogin, { body: { email, password, captchaToken, rememberMe } });
    await this.enterPortal(returnUrl);
  }

  forgotPassword(email: string, captchaToken: string | null): Promise<unknown> {
    return this.api.invoke(forgotCustomerPassword, { body: { email, captchaToken } });
  }

  /** Kiểm tra mã đặt lại (không tiêu hao mã) trước khi cho nhập mật khẩu mới. */
  verifyResetCode(email: string, code: string): Promise<unknown> {
    return this.api.invoke(verifyCustomerResetCode, { body: { email, code } });
  }

  resetPassword(email: string, code: string, newPassword: string): Promise<unknown> {
    return this.api.invoke(resetCustomerPassword, { body: { email, code, newPassword } });
  }

  private async enterPortal(returnUrl?: string): Promise<void> {
    await this.session.load();
    // Chỉ quay về trang trong cổng khách (chống open redirect và không lạc sang khu quản trị)
    const target = safeReturnUrl(returnUrl, '/portal');
    await this.router.navigateByUrl(PORTAL_URL.test(target) ? target : '/portal');
  }
}

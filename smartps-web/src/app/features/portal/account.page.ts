import { personNameValidator } from '../../shared/credential-normalize';
import { ChangeDetectionStrategy, Component, effect, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { Router } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import {
  changeCustomerPassword,
  confirmCustomerEmailChange,
  customerLogoutAll,
  linkCustomerProfile,
  requestCustomerEmailChange,
  updatePortalProfile,
} from '../../api/functions';
import { LinkProofType } from '../../api/models';
import { SessionStore } from '../../core/auth/session.store';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { LANGUAGES } from '../../core/i18n/languages';
import {
  collapsePasswordSpaces,
  normalizedEmailValidator,
  normalizedPasswordMinLengthValidator,
  normalizedRequiredValidator,
  normalizeEmailInput,
  normalizePasswordInput,
} from '../../shared/credential-normalize';
import { SpsPasswordToggle } from '../../shared/ui/password-toggle';
import {
  CUSTOMER_PASSWORD_MIN,
  OTP_PATTERN,
  VN_MOBILE_PATTERN,
} from '../auth/customer/customer-rules';

/** Trạng thái của một biểu mẫu trên trang: đang gửi, lỗi, thông báo thành công. */
class FormState {
  readonly busy = signal(false);
  readonly error = signal<AppError | null>(null);
  readonly done = signal(false);

  async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.done.set(false);
    try {
      await action();
      this.done.set(true);
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.busy.set(false);
    }
  }
}

/**
 * Tài khoản khách: thông tin & tuỳ chọn, liên kết hồ sơ ở bãi xe (CCCD đầy đủ hoặc biển số – PLAN 3.4),
 * đổi email (mã gửi tới email mới), đổi mật khẩu, đăng xuất mọi thiết bị.
 * CCCD chỉ gửi lên server để so khớp, không được giữ lại trên trình duyệt.
 */
@Component({
  selector: 'sps-portal-account-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatSlideToggleModule,
    TranslocoDirective,
    SpsPasswordToggle,
  ],
  templateUrl: './account.page.html',
  styleUrl: './account.page.scss',
})
export class PortalAccountPage {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);

  protected readonly languages = LANGUAGES;
  protected readonly passwordMin = CUSTOMER_PASSWORD_MIN;

  protected readonly profileForm = this.fb.group({
    displayName: [
      '',
      [Validators.required, Validators.maxLength(100), personNameValidator],
    ],
    contactPhone: ['', [Validators.required, Validators.pattern(VN_MOBILE_PATTERN)]],
    preferredLanguage: ['vi'],
    notifyByEmail: [true],
  });
  protected readonly linkForm = this.fb.group({
    proofType: this.fb.control<LinkProofType>('IdentityCard'),
    value: ['', [Validators.required, Validators.maxLength(20)]],
  });
  protected readonly emailForm = this.fb.group({
    newEmail: [
      '',
      [
        normalizedRequiredValidator(normalizeEmailInput),
        normalizedEmailValidator,
        Validators.maxLength(254),
      ],
    ],
    currentPassword: [
      '',
      [normalizedRequiredValidator(normalizePasswordInput), Validators.maxLength(128)],
    ],
  });
  protected readonly emailCodeForm = this.fb.group({
    code: ['', [Validators.required, Validators.pattern(OTP_PATTERN)]],
  });
  protected readonly passwordForm = this.fb.group({
    currentPassword: [
      '',
      [normalizedRequiredValidator(normalizePasswordInput), Validators.maxLength(128)],
    ],
    newPassword: [
      '',
      [
        normalizedRequiredValidator(normalizePasswordInput),
        normalizedPasswordMinLengthValidator(CUSTOMER_PASSWORD_MIN),
        Validators.maxLength(128),
      ],
    ],
  });

  protected readonly profile = new FormState();
  protected readonly linking = new FormState();
  protected readonly emailChange = new FormState();
  protected readonly password = new FormState();
  protected readonly revoke = new FormState();
  /** Email mới đang chờ nhập mã xác nhận. */
  protected readonly pendingEmail = signal<string | null>(null);

  constructor() {
    // Điền biểu mẫu từ phiên khi có dữ liệu (và sau mỗi lần nạp lại phiên)
    effect(() => {
      const me = this.session.customer();
      if (me) {
        this.profileForm.reset({
          displayName: me.displayName,
          contactPhone: me.contactPhone,
          preferredLanguage: me.preferredLanguage,
          notifyByEmail: me.notifyByEmail,
        });
      }
    });
  }

  protected async saveProfile(): Promise<void> {
    if (this.profileForm.invalid || this.profile.busy()) {
      this.profileForm.markAllAsTouched();
      return;
    }

    await this.profile.run(async () => {
      const value = this.profileForm.getRawValue();
      await this.api.invoke(updatePortalProfile, {
        body: {
          ...value,
          displayName: value.displayName.trim(),
          contactPhone: value.contactPhone.trim(),
        },
      });
      await this.session.load();
    });
  }

  protected async link(): Promise<void> {
    if (this.linkForm.invalid || this.linking.busy()) {
      this.linkForm.markAllAsTouched();
      return;
    }

    const { proofType, value } = this.linkForm.getRawValue();
    // Không giữ số CCCD trong form sau khi gửi (ADR-012)
    this.linkForm.controls.value.reset();
    await this.linking.run(async () => {
      await this.api.invoke(linkCustomerProfile, { body: { proofType, value: value.trim() } });
      await this.session.load();
    });
  }

  protected async requestEmailChange(): Promise<void> {
    if (this.emailForm.invalid || this.emailChange.busy()) {
      this.emailForm.markAllAsTouched();
      return;
    }

    const { newEmail, currentPassword } = this.emailForm.getRawValue();
    const email = normalizeEmailInput(newEmail);
    this.emailForm.controls.currentPassword.reset();
    await this.emailChange.run(async () => {
      await this.api.invoke(requestCustomerEmailChange, {
        body: { newEmail: email, currentPassword: collapsePasswordSpaces(currentPassword) },
      });
      this.pendingEmail.set(email);
    });
    this.emailChange.done.set(false);
  }

  protected async confirmEmailChange(newEmail: string): Promise<void> {
    if (this.emailCodeForm.invalid || this.emailChange.busy()) {
      this.emailCodeForm.markAllAsTouched();
      return;
    }

    const { code } = this.emailCodeForm.getRawValue();
    this.emailCodeForm.reset();
    await this.emailChange.run(async () => {
      await this.api.invoke(confirmCustomerEmailChange, { body: { newEmail, code } });
      await this.session.load();
      this.pendingEmail.set(null);
      this.emailForm.reset();
    });
  }

  protected cancelEmailChange(): void {
    this.pendingEmail.set(null);
    this.emailChange.error.set(null);
    this.emailCodeForm.reset();
  }

  protected async changePassword(): Promise<void> {
    if (this.passwordForm.invalid || this.password.busy()) {
      this.passwordForm.markAllAsTouched();
      return;
    }

    const { currentPassword, newPassword } = this.passwordForm.getRawValue();
    this.passwordForm.reset();
    await this.password.run(async () => {
      await this.api.invoke(changeCustomerPassword, {
        body: {
          currentPassword: collapsePasswordSpaces(currentPassword),
          newPassword: normalizePasswordInput(newPassword),
        },
      });
      // Server cấp lại phiên (các thiết bị khác bị đăng xuất) và token XSRF mới
      await this.session.load();
    });
  }

  protected async signOutEverywhere(): Promise<void> {
    await this.revoke.run(async () => {
      await this.api.invoke(customerLogoutAll);
      this.session.clear();
      await this.router.navigateByUrl('/login');
    });
  }
}

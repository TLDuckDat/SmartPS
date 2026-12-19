import { ChangeDetectionStrategy, Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { AppError, errorKey, fieldErrorCode, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import { Captcha } from '../../../shared/ui/captcha';
import {
  normalizedEmailValidator,
  normalizedPasswordMinLengthValidator,
  normalizedRequiredValidator,
  normalizeEmailInput,
  normalizePasswordInput,
  personNameValidator,
} from '../../../shared/credential-normalize';
import { SpsPasswordToggle } from '../../../shared/ui/password-toggle';
import { CustomerAuthApi } from './customer-auth.api';
import { CUSTOMER_PASSWORD_MIN, OTP_PATTERN, VN_MOBILE_PATTERN } from './customer-rules';

/**
 * Đăng ký khách (2 bước): thông tin + đồng ý chính sách → mã 6 số gửi qua email. Xác minh xong là có phiên;
 * liên kết với hồ sơ ở bãi xe làm trong trang Tài khoản của cổng khách.
 */
@Component({
  selector: 'sps-customer-register-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    RouterLink,
    TranslocoDirective,
    AuthCard,
    Captcha,
    SpsPasswordToggle,
  ],
  template: `
    <ng-container *transloco="let t">
      <sps-auth-card
        [heading]="sentTo() ? t('auth.customer.stepOtpTitle') : t('auth.customer.registerTitle')"
      >
        @if (sentTo(); as email) {
          <form [formGroup]="codeForm" (ngSubmit)="verify(email)" novalidate>
            <p class="intro" role="status">{{ t('auth.customer.codeSent', { email }) }}</p>
            <mat-form-field appearance="outline" class="field sps-otp-field">
              <mat-label>{{ t('auth.customer.code') }}</mat-label>
              <input
                matInput
                formControlName="code"
                inputmode="numeric"
                autocomplete="one-time-code"
                maxlength="6"
                placeholder="000000"
                (input)="normalizeCode($event)"
                required
              />
              @if (codeForm.controls.code.invalid) {
                <mat-error>{{ t('errors.codeFormat') }}</mat-error>
              }
            </mat-form-field>
            <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>
            <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
              {{ submitting() ? t('common.loading') : t('auth.customer.verify') }}
            </button>
            <button mat-button type="button" class="link" (click)="restart()">
              {{ t('auth.customer.changeEmail') }}
            </button>
          </form>
        } @else {
          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <mat-form-field appearance="outline" class="field" subscriptSizing="dynamic">
              <mat-label>{{ t('auth.customer.displayName') }}</mat-label>
              <input
                matInput
                formControlName="displayName"
                autocomplete="name"
                required
                maxlength="100"
              />
              @if (form.controls.displayName.hasError('required')) {
                <mat-error>{{ t('errors.required') }}</mat-error>
              } @else if (form.controls.displayName.invalid) {
                <mat-error>{{ t('errors.Contact.InvalidName') }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline" class="field" subscriptSizing="dynamic">
              <mat-label>{{ t('common.email') }}</mat-label>
              <input
                matInput
                type="email"
                formControlName="email"
                autocomplete="email"
                (blur)="normalizeEmail()"
                required
                maxlength="254"
              />
              @if (form.controls.email.invalid) {
                <mat-error>{{ t('errors.Contact.InvalidEmail') }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline" class="field" subscriptSizing="dynamic">
              <mat-label>{{ t('common.phone') }}</mat-label>
              <input
                matInput
                type="tel"
                formControlName="contactPhone"
                autocomplete="tel"
                required
                maxlength="20"
              />
              <mat-hint>{{ t('auth.customer.phoneHint') }}</mat-hint>
              @if (form.controls.contactPhone.invalid) {
                <mat-error>{{ t('errors.Contact.InvalidPhone') }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline" class="field" subscriptSizing="dynamic">
              <mat-label>{{ t('auth.customer.password') }}</mat-label>
              <input
                #regPwd
                matInput
                name="password"
                type="password"
                formControlName="password"
                autocomplete="new-password"
                (input)="clearServerPasswordError()"
                required
                maxlength="128"
              />
              <sps-password-toggle matSuffix [target]="regPwd" />
              <mat-hint>{{ t('auth.customer.passwordHint', { min: passwordMin }) }}</mat-hint>
              @if (passwordErrorKey(); as errKey) {
                <mat-error>{{ t(errKey) }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline" class="field" subscriptSizing="dynamic">
              <mat-label>{{ t('auth.customer.confirmPassword') }}</mat-label>
              <input
                #regPwd2
                matInput
                name="confirmPassword"
                type="password"
                formControlName="confirmPassword"
                autocomplete="new-password"
                required
                maxlength="128"
              />
              <sps-password-toggle matSuffix [target]="regPwd2" />
              @if (form.controls.confirmPassword.hasError('required')) {
                <mat-error>{{ t('errors.required') }}</mat-error>
              } @else if (form.controls.confirmPassword.invalid) {
                <mat-error>{{ t('errors.passwordMismatch') }}</mat-error>
              }
            </mat-form-field>
            <mat-checkbox formControlName="acceptPrivacyPolicy" class="consent">
              {{ t('auth.customer.consentBefore') }}
              <a routerLink="/privacy" target="_blank">{{ t('public.nav.privacy') }}</a>
              {{ t('auth.customer.consentAnd') }}
              <a routerLink="/terms" target="_blank">{{ t('public.nav.terms') }}</a>.
            </mat-checkbox>
            @if (
              form.controls.acceptPrivacyPolicy.invalid && form.controls.acceptPrivacyPolicy.touched
            ) {
              <p class="error">{{ t('errors.Auth.ConsentRequired') }}</p>
            }
            <sps-captcha [(token)]="captchaToken" />
            <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>
            <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
              {{ submitting() ? t('common.loading') : t('auth.customer.register') }}
            </button>
            <p class="switch">
              {{ t('auth.customer.haveAccount') }}
              <a routerLink="/login">{{ t('common.signIn') }}</a>
            </p>
          </form>
        }
      </sps-auth-card>
    </ng-container>
  `,
  styleUrl: '../staff/staff-auth.scss',
})
export class CustomerRegisterPage {
  private readonly auth = inject(CustomerAuthApi);
  protected readonly errorText = inject(ErrorText);
  private readonly captcha = viewChild(Captcha);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly transloco = inject(TranslocoService);

  protected readonly passwordMin = CUSTOMER_PASSWORD_MIN;
  protected readonly form = this.fb.group({
    displayName: [
      '',
      [normalizedRequiredValidator((v) => v.trim()), personNameValidator, Validators.maxLength(100)],
    ],
    email: [
      '',
      [
        normalizedRequiredValidator(normalizeEmailInput),
        normalizedEmailValidator,
        Validators.maxLength(254),
      ],
    ],
    contactPhone: ['', [Validators.required, Validators.pattern(VN_MOBILE_PATTERN)]],
    password: [
      '',
      [
        normalizedRequiredValidator(normalizePasswordInput),
        normalizedPasswordMinLengthValidator(CUSTOMER_PASSWORD_MIN),
        Validators.maxLength(128),
      ],
    ],
    confirmPassword: ['', [Validators.required]],
    acceptPrivacyPolicy: [false, Validators.requiredTrue],
  });
  private readonly passwordsMatch = this.form.valueChanges.subscribe(() => this.syncConfirm());
  protected readonly codeForm = this.fb.group({
    code: ['', [Validators.required, Validators.pattern(OTP_PATTERN)]],
  });
  protected readonly captchaToken = signal<string | null>(null);
  protected readonly sentTo = signal<string | null>(null);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  protected passwordErrorKey(): string | null {
    const serverCode = this.form.controls.password.getError('server') as string | undefined;
    if (serverCode) {
      return errorKey(serverCode);
    }
    if (this.form.controls.password.invalid) {
      return 'errors.Password.TooShort';
    }
    return null;
  }

  private syncConfirm(): void {
    const { password, confirmPassword } = this.form.controls;
    const mismatch = confirmPassword.value !== '' && confirmPassword.value !== password.value;
    const errors = { ...(confirmPassword.errors ?? {}) };
    if (mismatch) {
      errors['mismatch'] = true;
    } else {
      delete errors['mismatch'];
    }
    const next = Object.keys(errors).length ? errors : null;
    if (JSON.stringify(next) !== JSON.stringify(confirmPassword.errors)) {
      confirmPassword.setErrors(next);
    }
  }

  protected clearServerPasswordError(): void {
    if (this.form.controls.password.hasError('server')) {
      const next = { ...(this.form.controls.password.errors ?? {}) };
      delete next['server'];
      this.form.controls.password.setErrors(Object.keys(next).length ? next : null);
    }
  }

  protected normalizeEmail(): void {
    const normalized = normalizeEmailInput(this.form.controls.email.value);
    if (normalized !== this.form.controls.email.value) {
      this.form.controls.email.setValue(normalized);
    }
  }

  protected async submit(): Promise<void> {
    this.normalizeEmail();
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      const value = this.form.getRawValue();
      const email = normalizeEmailInput(value.email);
      await this.auth.register({
        displayName: value.displayName.trim(),
        acceptPrivacyPolicy: value.acceptPrivacyPolicy,
        email,
        password: normalizePasswordInput(value.password),
        contactPhone: value.contactPhone.trim(),
        captchaToken: this.captchaToken(),
        // Email xác minh và các thư sau này dùng ngôn ngữ khách đang xem
        preferredLanguage: this.transloco.getActiveLang(),
      });
      this.sentTo.set(email);
    } catch (error) {
      const appErr = toAppError(error);
      this.error.set(appErr);
      const pwdCode =
        fieldErrorCode(appErr, 'password') ??
        (appErr.code.startsWith('Password.') ? appErr.code : null);
      if (pwdCode) {
        this.form.controls.password.setErrors({
          ...(this.form.controls.password.errors ?? {}),
          server: pwdCode,
        });
        this.form.controls.password.markAsTouched();
      }
      this.captcha()?.reset();
    } finally {
      this.submitting.set(false);
    }
  }

  protected normalizeCode(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const digits = inputEl.value.replace(/\D/g, '').slice(0, 6);
    if (digits !== inputEl.value) {
      inputEl.value = digits;
      this.codeForm.controls.code.setValue(digits);
    }
  }

  protected async verify(email: string): Promise<void> {
    if (this.codeForm.invalid || this.submitting()) {
      this.codeForm.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      await this.auth.verifyEmail(email, this.codeForm.getRawValue().code);
    } catch (error) {
      this.error.set(toAppError(error));
      this.codeForm.reset();
      this.codeForm.markAsUntouched();
    } finally {
      this.submitting.set(false);
    }
  }

  protected restart(): void {
    this.sentTo.set(null);
    this.error.set(null);
    this.codeForm.reset();
    this.form.controls.password.reset();
  }
}

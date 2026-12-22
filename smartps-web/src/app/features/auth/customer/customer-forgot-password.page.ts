import { ChangeDetectionStrategy, Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import { Captcha } from '../../../shared/ui/captcha';
import {
  normalizedEmailValidator,
  normalizedPasswordMinLengthValidator,
  normalizedRequiredValidator,
  normalizeEmailInput,
  normalizePasswordInput,
} from '../../../shared/credential-normalize';
import { SpsPasswordToggle } from '../../../shared/ui/password-toggle';
import { CustomerAuthApi } from './customer-auth.api';
import { CUSTOMER_PASSWORD_MIN, OTP_PATTERN } from './customer-rules';

/** Quên mật khẩu (3 bước): nhập email → nhập mã 6 số (xác minh) → nhập mật khẩu mới. Đặt lại xong mọi phiên cũ bị đăng xuất. */
@Component({
  selector: 'sps-customer-forgot-password-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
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
      <sps-auth-card [heading]="t('auth.customer.forgotTitle')">
        @if (sentTo(); as email) {
          <form [formGroup]="resetForm" (ngSubmit)="codeVerified() ? reset(email) : verifyCode(email)" novalidate>
            @if (!codeVerified()) {
            <p class="intro" role="status">{{ t('auth.customer.resetCodeSent', { email }) }}</p>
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
              @if (resetForm.controls.code.invalid) {
                <mat-error>{{ t('errors.codeFormat') }}</mat-error>
              }
            </mat-form-field>
            } @else {
            <p class="intro" role="status">{{ t('auth.customer.resetCodeOk') }}</p>
            <mat-form-field appearance="outline" class="field" subscriptSizing="dynamic">
              <mat-label>{{ t('auth.customer.newPassword') }}</mat-label>
              <input
                #newPwd
                matInput
                name="newPassword"
                type="password"
                formControlName="newPassword"
                autocomplete="new-password"
                required
                maxlength="128"
              />
              <sps-password-toggle matSuffix [target]="newPwd" />
              <mat-hint>{{ t('auth.customer.passwordHint', { min: passwordMin }) }}</mat-hint>
              @if (resetForm.controls.newPassword.invalid) {
                <mat-error>{{ t('errors.Password.TooShort') }}</mat-error>
              }
            </mat-form-field>
            }
            <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>
            <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
              {{ submitting() ? t('common.loading') : codeVerified() ? t('auth.customer.resetSubmit') : t('auth.customer.verifyCode') }}
            </button>
          </form>
        } @else {
          <form [formGroup]="form" (ngSubmit)="request()" novalidate>
            <p class="intro">{{ t('auth.customer.forgotIntro') }}</p>
            <mat-form-field appearance="outline" class="field">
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
            <sps-captcha [(token)]="captchaToken" />
            <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>
            <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
              {{ submitting() ? t('common.loading') : t('auth.customer.sendCode') }}
            </button>
          </form>
        }
        <a mat-button routerLink="/login" class="link back">{{ t('common.back') }}</a>
      </sps-auth-card>
    </ng-container>
  `,
  styleUrl: '../staff/staff-auth.scss',
})
export class CustomerForgotPasswordPage {
  private readonly auth = inject(CustomerAuthApi);
  private readonly router = inject(Router);
  protected readonly errorText = inject(ErrorText);
  private readonly captcha = viewChild(Captcha);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly passwordMin = CUSTOMER_PASSWORD_MIN;
  protected readonly form = this.fb.group({
    email: [
      '',
      [
        normalizedRequiredValidator(normalizeEmailInput),
        normalizedEmailValidator,
        Validators.maxLength(254),
      ],
    ],
  });
  protected readonly resetForm = this.fb.group({
    code: ['', [Validators.required, Validators.pattern(OTP_PATTERN)]],
    newPassword: [
      '',
      [
        normalizedRequiredValidator(normalizePasswordInput),
        normalizedPasswordMinLengthValidator(CUSTOMER_PASSWORD_MIN),
        Validators.maxLength(128),
      ],
    ],
  });
  protected readonly captchaToken = signal<string | null>(null);
  protected readonly sentTo = signal<string | null>(null);
  protected readonly codeVerified = signal(false);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  protected normalizeEmail(): void {
    const normalized = normalizeEmailInput(this.form.controls.email.value);
    if (normalized !== this.form.controls.email.value) {
      this.form.controls.email.setValue(normalized);
    }
  }

  protected async request(): Promise<void> {
    this.normalizeEmail();
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      const email = normalizeEmailInput(this.form.getRawValue().email);
      await this.auth.forgotPassword(email, this.captchaToken());
      this.sentTo.set(email);
    } catch (error) {
      this.error.set(toAppError(error));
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
      this.resetForm.controls.code.setValue(digits);
    }
  }

  protected async verifyCode(email: string): Promise<void> {
    const codeControl = this.resetForm.controls.code;
    if (codeControl.invalid || this.submitting()) {
      codeControl.markAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      await this.auth.verifyResetCode(email, codeControl.value);
      this.codeVerified.set(true);
    } catch (error) {
      this.error.set(toAppError(error));
      codeControl.reset();
      codeControl.markAsUntouched();
    } finally {
      this.submitting.set(false);
    }
  }

  protected async reset(email: string): Promise<void> {
    if (this.resetForm.invalid || this.submitting()) {
      this.resetForm.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      const { code, newPassword } = this.resetForm.getRawValue();
      await this.auth.resetPassword(email, code, normalizePasswordInput(newPassword));
      await this.router.navigate(['/login'], { queryParams: { reset: 'done' } });
    } catch (error) {
      // Mã sai/hết hạn ở bước cuối: quay lại bước nhập mã.
      this.error.set(toAppError(error));
      this.codeVerified.set(false);
      this.resetForm.controls.code.reset();
      this.resetForm.controls.code.markAsUntouched();
    } finally {
      this.submitting.set(false);
    }
  }
}

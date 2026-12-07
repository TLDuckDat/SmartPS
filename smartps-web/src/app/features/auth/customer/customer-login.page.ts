import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import {
  FormGroupDirective,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import { Captcha } from '../../../shared/ui/captcha';
import {
  collapsePasswordSpaces,
  normalizedEmailValidator,
  normalizedRequiredValidator,
  normalizeEmailInput,
  normalizePasswordInput,
} from '../../../shared/credential-normalize';
import { SpsPasswordToggle } from '../../../shared/ui/password-toggle';
import { CustomerAuthApi } from './customer-auth.api';

/** Đăng nhập khách bằng email + mật khẩu. */
@Component({
  selector: 'sps-customer-login-page',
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
      <sps-auth-card [heading]="t('auth.customer.loginTitle')">
        @if (reset() === 'done') {
          <p class="notice" role="status">{{ t('auth.customer.resetDone') }}</p>
        }
        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <mat-form-field appearance="outline" class="field">
            <mat-label>{{ t('common.email') }}</mat-label>
            <input
              matInput
              name="email"
              type="email"
              formControlName="email"
              autocomplete="username"
              (blur)="normalizeEmail()"
              required
              maxlength="254"
            />
            @if (form.controls.email.invalid) {
              <mat-error>{{ t('errors.Contact.InvalidEmail') }}</mat-error>
            }
          </mat-form-field>
          <mat-form-field appearance="outline" class="field">
            <mat-label>{{ t('auth.customer.password') }}</mat-label>
            <input
              #pwdInput
              matInput
              name="password"
              type="password"
              formControlName="password"
              autocomplete="current-password"
              required
              maxlength="128"
            />
            <sps-password-toggle matSuffix [target]="pwdInput" />
            @if (form.controls.password.hasError('required')) {
              <mat-error>{{ t('errors.required') }}</mat-error>
            }
          </mat-form-field>
          <div class="login-options">
            <mat-checkbox formControlName="rememberMe">
              {{ t('auth.customer.rememberMe') }}
            </mat-checkbox>
            <a routerLink="/forgot-password" class="forgot-link">
              {{ t('auth.customer.forgot') }}
            </a>
          </div>
          <sps-captcha [(token)]="captchaToken" />
          <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>
          <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
            {{ submitting() ? t('common.loading') : t('common.signIn') }}
          </button>
          <p class="switch">
            {{ t('auth.customer.noAccount') }}
            <a routerLink="/register">{{ t('auth.customer.registerLink') }}</a>
          </p>
        </form>
      </sps-auth-card>
    </ng-container>
  `,
  styleUrl: '../staff/staff-auth.scss',
})
export class CustomerLoginPage {
  private readonly auth = inject(CustomerAuthApi);
  protected readonly errorText = inject(ErrorText);
  private readonly captcha = viewChild.required(Captcha);
  private readonly formDir = viewChild.required(FormGroupDirective);

  readonly returnUrl = input<string>();
  /** ?reset=done sau khi đặt lại mật khẩu thành công. */
  readonly reset = input<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: [
      '',
      [
        normalizedRequiredValidator(normalizeEmailInput),
        normalizedEmailValidator,
        Validators.maxLength(254),
      ],
    ],
    password: ['', [normalizedRequiredValidator(normalizePasswordInput), Validators.maxLength(128)]],
    rememberMe: [true],
  });
  protected readonly captchaToken = signal<string | null>(null);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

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
    const { email, password, rememberMe } = this.form.getRawValue();
    const cleanEmail = normalizeEmailInput(email);
    const cleanPassword = collapsePasswordSpaces(password);
    try {
      await this.auth.login(
        cleanEmail,
        cleanPassword,
        this.captchaToken(),
        rememberMe,
        this.returnUrl(),
      );
    } catch (error) {
      this.error.set(toAppError(error));
      this.formDir().resetForm({ email: cleanEmail, password: '', rememberMe });
      this.captcha().reset();
    } finally {
      this.submitting.set(false);
    }
  }
}

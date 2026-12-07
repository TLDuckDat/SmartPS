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
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoDirective } from '@jsverse/transloco';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import {
  collapsePasswordSpaces,
  normalizedRequiredValidator,
  normalizePasswordInput,
  normalizeUsernameInput,
} from '../../../shared/credential-normalize';
import { SpsPasswordToggle } from '../../../shared/ui/password-toggle';
import { StaffAuthApi } from './staff-auth.api';

/** Bước 1 đăng nhập nhân viên: tên đăng nhập + mật khẩu. */
@Component({
  selector: 'sps-staff-login-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    TranslocoDirective,
    AuthCard,
    SpsPasswordToggle,
  ],
  template: `
    <ng-container *transloco="let t">
      <sps-auth-card [heading]="t('auth.staff.title')" context="staff">
        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <mat-form-field appearance="outline" class="field">
            <mat-label>{{ t('auth.staff.username') }}</mat-label>
            <input
              matInput
              name="username"
              formControlName="username"
              autocomplete="username"
              (blur)="normalizeUsername()"
              required
              maxlength="50"
            />
            @if (form.controls.username.hasError('required')) {
              <mat-error>{{ t('errors.required') }}</mat-error>
            }
          </mat-form-field>

          <mat-form-field appearance="outline" class="field">
            <mat-label>{{ t('auth.staff.password') }}</mat-label>
            <input
              #staffPwd
              matInput
              name="password"
              type="password"
              formControlName="password"
              autocomplete="current-password"
              required
              maxlength="128"
            />
            <sps-password-toggle matSuffix [target]="staffPwd" />
            @if (form.controls.password.hasError('required')) {
              <mat-error>{{ t('errors.required') }}</mat-error>
            }
          </mat-form-field>

          <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>

          <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
            {{ submitting() ? t('common.loading') : t('auth.staff.submit') }}
          </button>
        </form>
      </sps-auth-card>
    </ng-container>
  `,
  styleUrl: './staff-auth.scss',
})
export class StaffLoginPage {
  private readonly auth = inject(StaffAuthApi);
  protected readonly errorText = inject(ErrorText);
  private readonly formDir = viewChild.required(FormGroupDirective);

  /** Từ query string (?returnUrl=...) nhờ withComponentInputBinding. */
  readonly returnUrl = input<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({
    username: ['', [normalizedRequiredValidator(normalizeUsernameInput), Validators.maxLength(50)]],
    password: ['', [normalizedRequiredValidator(normalizePasswordInput), Validators.maxLength(128)]],
  });
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  protected normalizeUsername(): void {
    const normalized = normalizeUsernameInput(this.form.controls.username.value);
    if (normalized !== this.form.controls.username.value) {
      this.form.controls.username.setValue(normalized);
    }
  }

  protected async submit(): Promise<void> {
    this.normalizeUsername();
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    const { username, password } = this.form.getRawValue();
    const cleanUsername = normalizeUsernameInput(username);
    const cleanPassword = collapsePasswordSpaces(password);
    try {
      await this.auth.login(cleanUsername, cleanPassword, this.returnUrl());
    } catch (error) {
      this.error.set(toAppError(error));
      this.formDir().resetForm({ username: cleanUsername, password: '' });
    } finally {
      this.submitting.set(false);
    }
  }
}

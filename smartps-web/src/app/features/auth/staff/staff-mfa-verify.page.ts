import { ChangeDetectionStrategy, Component, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoDirective } from '@jsverse/transloco';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import { StaffAuthApi } from './staff-auth.api';
import { TOTP_CODE_PATTERN } from './staff-mfa-setup.page';

/** Bước 2 đăng nhập: mã 6 số từ ứng dụng xác thực, hoặc một mã khôi phục khi mất điện thoại. */
@Component({
  selector: 'sps-staff-mfa-verify-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    TranslocoDirective,
    AuthCard,
  ],
  template: `
    <ng-container *transloco="let t">
      <sps-auth-card [heading]="t('auth.staff.mfaVerify.title')" context="staff">
        <p class="intro">{{ t('auth.staff.mfaVerify.intro') }}</p>
        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          @if (useRecovery()) {
            <mat-form-field appearance="outline" class="field">
              <mat-label>{{ t('auth.staff.mfaVerify.recoveryCode') }}</mat-label>
              <input
                matInput
                formControlName="recoveryCode"
                autocomplete="off"
                maxlength="16"
                required
              />
            </mat-form-field>
          } @else {
            <mat-form-field appearance="outline" class="field sps-otp-field">
              <mat-label>{{ t('auth.staff.mfaVerify.code') }}</mat-label>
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
              @if (form.controls.code.hasError('pattern')) {
                <mat-error>{{ t('errors.codeFormat') }}</mat-error>
              }
            </mat-form-field>
          }

          <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>

          <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
            {{ submitting() ? t('common.loading') : t('auth.staff.mfaVerify.submit') }}
          </button>
          @if (useRecovery()) {
            <p class="hint">{{ t('auth.staff.mfaVerify.rescanHint') }}</p>
            <button
              mat-stroked-button
              type="button"
              class="link"
              [disabled]="submitting()"
              (click)="rescan()"
            >
              {{ t('auth.staff.mfaVerify.rescan') }}
            </button>
          }
          <button mat-button type="button" class="link" (click)="toggleMode()">
            {{
              useRecovery()
                ? t('auth.staff.mfaVerify.useCode')
                : t('auth.staff.mfaVerify.useRecovery')
            }}
          </button>
        </form>
      </sps-auth-card>
    </ng-container>
  `,
  styleUrl: './staff-auth.scss',
})
export class StaffMfaVerifyPage {
  private readonly auth = inject(StaffAuthApi);
  protected readonly errorText = inject(ErrorText);

  readonly returnUrl = input<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({
    code: ['', [Validators.required, Validators.pattern(TOTP_CODE_PATTERN)]],
    recoveryCode: [{ value: '', disabled: true }, [Validators.required, Validators.maxLength(16)]],
  });
  protected readonly useRecovery = signal(false);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  protected normalizeCode(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const digits = inputEl.value.replace(/\D/g, '').slice(0, 6);
    if (digits !== inputEl.value) {
      inputEl.value = digits;
      this.form.controls.code.setValue(digits);
    }
  }

  protected toggleMode(): void {
    const recovery = !this.useRecovery();
    this.useRecovery.set(recovery);
    this.error.set(null);
    if (recovery) {
      this.form.controls.code.disable();
      this.form.controls.recoveryCode.enable();
    } else {
      this.form.controls.recoveryCode.disable();
      this.form.controls.code.enable();
    }
  }

  protected async rescan(): Promise<void> {
    const ctrl = this.form.controls.recoveryCode;
    if (ctrl.invalid || !ctrl.value.trim() || this.submitting()) {
      ctrl.markAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      await this.auth.rescanMfa(ctrl.value.trim(), this.returnUrl());
    } catch (error) {
      this.error.set(toAppError(error));
      ctrl.reset();
    } finally {
      this.submitting.set(false);
    }
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      const value = this.form.getRawValue();
      await this.auth.verifyMfa(
        this.useRecovery() ? { recoveryCode: value.recoveryCode.trim() } : { code: value.code },
        this.returnUrl(),
      );
    } catch (error) {
      this.error.set(toAppError(error));
      this.form.controls.code.reset();
      this.form.controls.code.markAsUntouched();
      this.form.controls.recoveryCode.reset();
      this.form.controls.recoveryCode.markAsUntouched();
    } finally {
      this.submitting.set(false);
    }
  }
}

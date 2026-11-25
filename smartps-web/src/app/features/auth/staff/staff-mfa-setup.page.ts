import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoDirective } from '@jsverse/transloco';
import { StaffMfaSetup } from '../../../api/models';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import { StaffAuthApi } from './staff-auth.api';

export const TOTP_CODE_PATTERN = /^[0-9]{6}$/;

/** Thiết lập xác thực hai lớp bắt buộc: quét QR, nhập mã đầu tiên, rồi lưu mã khôi phục (chỉ hiển thị một lần). */
@Component({
  selector: 'sps-staff-mfa-setup-page',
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
      @if (recoveryCodes(); as codes) {
        <sps-auth-card [heading]="t('auth.staff.mfaSetup.recoveryTitle')">
          <p class="intro">{{ t('auth.staff.mfaSetup.recoveryIntro') }}</p>
          <ul class="codes">
            @for (code of codes; track code) {
              <li>{{ code }}</li>
            }
          </ul>
          <button mat-flat-button type="button" class="submit" (click)="continue()">
            {{ t('auth.staff.mfaSetup.recoveryDone') }}
          </button>
        </sps-auth-card>
      } @else {
        <sps-auth-card [heading]="t('auth.staff.mfaSetup.title')">
          <p class="intro">{{ t('auth.staff.mfaSetup.intro') }}</p>
          @if (setup(); as s) {
            <img
              class="qr"
              [src]="s.qrCodeDataUri"
              [alt]="t('auth.staff.mfaSetup.qrAlt')"
              width="200"
              height="200"
            />
            <p>{{ t('auth.staff.mfaSetup.secretLabel') }}</p>
            <p class="secret">{{ s.secret }}</p>
          }

          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <mat-form-field appearance="outline" class="field">
              <mat-label>{{ t('auth.staff.mfaSetup.code') }}</mat-label>
              <input
                matInput
                formControlName="code"
                inputmode="numeric"
                autocomplete="one-time-code"
                maxlength="6"
                required
              />
              @if (form.controls.code.hasError('pattern')) {
                <mat-error>{{ t('errors.codeFormat') }}</mat-error>
              }
            </mat-form-field>

            <p class="error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>

            <button
              mat-flat-button
              type="submit"
              class="submit"
              [disabled]="submitting() || !setup()"
            >
              {{ submitting() ? t('common.loading') : t('auth.staff.mfaSetup.submit') }}
            </button>
          </form>
        </sps-auth-card>
      }
    </ng-container>
  `,
  styleUrl: './staff-auth.scss',
})
export class StaffMfaSetupPage implements OnInit {
  private readonly auth = inject(StaffAuthApi);
  protected readonly errorText = inject(ErrorText);

  readonly returnUrl = input<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({
    code: ['', [Validators.required, Validators.pattern(TOTP_CODE_PATTERN)]],
  });
  protected readonly setup = signal<StaffMfaSetup | null>(null);
  protected readonly recoveryCodes = signal<readonly string[] | null>(null);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  async ngOnInit(): Promise<void> {
    try {
      this.setup.set(await this.auth.beginMfaSetup());
    } catch (error) {
      this.error.set(toAppError(error));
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
      this.recoveryCodes.set(await this.auth.enableMfa(this.form.getRawValue().code));
      // Secret không còn cần hiển thị sau khi đã kích hoạt
      this.setup.set(null);
    } catch (error) {
      this.error.set(toAppError(error));
      this.form.controls.code.reset();
    } finally {
      this.submitting.set(false);
    }
  }

  protected continue(): Promise<void> {
    this.recoveryCodes.set(null);
    return this.auth.enterAdminArea(this.returnUrl());
  }
}

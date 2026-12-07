import { ChangeDetectionStrategy, Component, OnInit, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoDirective } from '@jsverse/transloco';
import { StaffMfaSetup } from '../../../api/models';
import { SessionStore } from '../../../core/auth/session.store';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import { downloadRecoveryCodesTxt } from '../../../shared/recovery-codes-export';
import { SpsIcon } from '../../../shared/ui/icon';
import { StaffAuthApi } from './staff-auth.api';

export const TOTP_CODE_PATTERN = /^[0-9]{6}$/;

/** Thiết lập xác thực hai lớp bắt buộc: Bước 1 quét QR / sao chép khoá → Bước 2 nhập mã 6 số → lưu mã khôi phục. */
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
    SpsIcon,
  ],
  template: `
    <ng-container *transloco="let t">
      @if (recoveryCodes(); as codes) {
        <sps-auth-card [heading]="t('auth.staff.mfaSetup.recoveryTitle')" context="staff">
          <p class="intro">{{ t('auth.staff.mfaSetup.recoveryIntro') }}</p>
          <ul class="codes">
            @for (code of codes; track code) {
              <li>{{ code }}</li>
            }
          </ul>
          <div class="recovery-actions">
            <button
              mat-stroked-button
              type="button"
              class="copy-all"
              (click)="downloadRecovery(codes)"
            >
              <span class="copy-btn-inner">
                <sps-icon [name]="downloaded() ? 'check' : 'download'" [size]="16" />
                <span>{{
                  downloaded()
                    ? t('auth.staff.mfaSetup.downloaded')
                    : t('auth.staff.mfaSetup.downloadRecovery')
                }}</span>
              </span>
            </button>
            <button
              mat-stroked-button
              type="button"
              class="copy-all"
              (click)="copyText(codes.join('\n'), 'recovery')"
            >
              <span class="copy-btn-inner">
                <sps-icon [name]="copiedTarget() === 'recovery' ? 'check' : 'copy'" [size]="16" />
                <span>{{
                  copiedTarget() === 'recovery'
                    ? t('common.copied')
                    : t('auth.staff.mfaSetup.copyRecovery')
                }}</span>
              </span>
            </button>
          </div>
          <button mat-flat-button type="button" class="submit" (click)="continue()">
            {{ t('auth.staff.mfaSetup.recoveryDone') }}
          </button>
        </sps-auth-card>
      } @else {
        <sps-auth-card [heading]="t('auth.staff.mfaSetup.title')" context="staff">
          <p class="intro">{{ t('auth.staff.mfaSetup.intro') }}</p>

          @if (setup(); as s) {
            <div class="mfa-step">
              <div class="step-heading">
                <span class="step-badge">1</span>
                <span>{{ t('auth.staff.mfaSetup.step1Title') }}</span>
              </div>
              <div class="qr-frame">
                <img
                  class="qr"
                  [src]="s.qrCodeDataUri"
                  [alt]="t('auth.staff.mfaSetup.qrAlt')"
                  width="192"
                  height="192"
                />
              </div>
              <p class="secret-label">{{ t('auth.staff.mfaSetup.secretLabel') }}</p>
              <div class="secret-box">
                <code class="secret">{{ s.secret }}</code>
                <button
                  mat-stroked-button
                  type="button"
                  class="copy-btn"
                  (click)="copyText(s.secret, 'secret')"
                >
                  <span class="copy-btn-inner">
                    <sps-icon [name]="copiedTarget() === 'secret' ? 'check' : 'copy'" [size]="14" />
                    <span>{{
                      copiedTarget() === 'secret' ? t('common.copied') : t('common.copy')
                    }}</span>
                  </span>
                </button>
              </div>
            </div>
          }

          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <div class="step-heading">
              <span class="step-badge">2</span>
              <span>{{ t('auth.staff.mfaSetup.step2Title') }}</span>
            </div>

            <mat-form-field appearance="outline" class="field sps-otp-field">
              <mat-label>{{ t('auth.staff.mfaSetup.code') }}</mat-label>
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
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);

  readonly returnUrl = input<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({
    code: ['', [Validators.required, Validators.pattern(TOTP_CODE_PATTERN)]],
  });
  protected readonly setup = signal<StaffMfaSetup | null>(null);
  protected readonly recoveryCodes = signal<readonly string[] | null>(null);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);
  protected readonly copiedTarget = signal<'secret' | 'recovery' | null>(null);
  protected readonly downloaded = signal(false);

  private copyTimer: ReturnType<typeof setTimeout> | null = null;
  private downloadTimer: ReturnType<typeof setTimeout> | null = null;

  async ngOnInit(): Promise<void> {
    try {
      this.setup.set(await this.auth.beginMfaSetup());
    } catch (error) {
      this.error.set(toAppError(error));
    }
  }

  protected normalizeCode(event: Event): void {
    const inputEl = event.target as HTMLInputElement;
    const digits = inputEl.value.replace(/\D/g, '').slice(0, 6);
    if (digits !== inputEl.value) {
      inputEl.value = digits;
      this.form.controls.code.setValue(digits);
    }
  }

  protected async copyText(text: string, target: 'secret' | 'recovery'): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.copiedTarget.set(target);
      if (this.copyTimer) {
        clearTimeout(this.copyTimer);
      }
      this.copyTimer = setTimeout(() => this.copiedTarget.set(null), 2000);
    } catch {
      // Trình duyệt không cấp quyền clipboard: người dùng vẫn có thể bôi đen khoá thủ công
    }
  }

  protected downloadRecovery(codes: readonly string[]): void {
    downloadRecoveryCodesTxt(codes, this.session.staff()?.username);
    this.downloaded.set(true);
    if (this.downloadTimer) {
      clearTimeout(this.downloadTimer);
    }
    this.downloadTimer = setTimeout(() => this.downloaded.set(false), 2500);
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
      this.form.controls.code.markAsUntouched();
    } finally {
      this.submitting.set(false);
    }
  }

  protected continue(): Promise<void> {
    this.recoveryCodes.set(null);
    return this.auth.enterAdminArea(this.returnUrl());
  }
}

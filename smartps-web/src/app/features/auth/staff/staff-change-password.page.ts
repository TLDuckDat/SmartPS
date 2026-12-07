import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoDirective } from '@jsverse/transloco';
import { AppError, fieldErrorCode, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { AuthCard } from '../../../core/layout/auth-card';
import {
  collapsePasswordSpaces,
  normalizedPasswordMinLengthValidator,
  normalizedRequiredValidator,
  normalizePasswordInput,
} from '../../../shared/credential-normalize';
import { SpsPasswordToggle } from '../../../shared/ui/password-toggle';
import { StaffAuthApi } from './staff-auth.api';

/** Khớp PasswordPolicy.StaffMinLength của backend; backend vẫn là nơi kiểm tra cuối cùng. */
const STAFF_MIN_PASSWORD_LENGTH = 6;

/** Bước bắt buộc đổi mật khẩu ở lần đăng nhập web đầu tiên. */
@Component({
  selector: 'sps-staff-change-password-page',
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
      <sps-auth-card [heading]="t('auth.staff.changePassword.title')" context="staff">
        <p class="intro">{{ t('auth.staff.changePassword.intro') }}</p>
        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <mat-form-field appearance="outline" class="field">
            <mat-label>{{ t('auth.staff.changePassword.current') }}</mat-label>
            <input
              #curPwd
              matInput
              type="password"
              formControlName="currentPassword"
              autocomplete="current-password"
              required
            />
            <sps-password-toggle matSuffix [target]="curPwd" />
            @if (currentError()) {
              <mat-hint class="error">{{ errorText.forCode(currentError()!) }}</mat-hint>
            }
          </mat-form-field>

          <mat-form-field appearance="outline" class="field">
            <mat-label>{{ t('auth.staff.changePassword.new') }}</mat-label>
            <input
              #nextPwd
              matInput
              type="password"
              formControlName="newPassword"
              autocomplete="new-password"
              required
              maxlength="128"
            />
            <sps-password-toggle matSuffix [target]="nextPwd" />
            <mat-hint>{{ t('auth.staff.changePassword.hint') }}</mat-hint>
            @if (form.controls.newPassword.hasError('minlength')) {
              <mat-error>{{ errorText.forCode('Password.TooShort') }}</mat-error>
            }
          </mat-form-field>

          @if (newError()) {
            <p class="error" role="alert">{{ errorText.forCode(newError()!) }}</p>
          } @else {
            <p class="error" role="alert" aria-live="assertive">{{ generalError() }}</p>
          }

          <button mat-flat-button type="submit" class="submit" [disabled]="submitting()">
            {{ submitting() ? t('common.loading') : t('auth.staff.changePassword.submit') }}
          </button>
        </form>
      </sps-auth-card>
    </ng-container>
  `,
  styleUrl: './staff-auth.scss',
})
export class StaffChangePasswordPage {
  private readonly auth = inject(StaffAuthApi);
  protected readonly errorText = inject(ErrorText);

  readonly returnUrl = input<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({
    currentPassword: ['', [normalizedRequiredValidator(normalizePasswordInput)]],
    newPassword: [
      '',
      [
        normalizedRequiredValidator(normalizePasswordInput),
        normalizedPasswordMinLengthValidator(STAFF_MIN_PASSWORD_LENGTH),
        Validators.maxLength(128),
      ],
    ],
  });
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  protected readonly currentError = computed(() => fieldErrorCode(this.error(), 'currentPassword'));
  protected readonly newError = computed(() => fieldErrorCode(this.error(), 'newPassword'));
  protected readonly generalError = computed(() =>
    this.currentError() || this.newError() ? null : this.errorText.message(this.error()),
  );

  protected async submit(): Promise<void> {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    try {
      const { currentPassword, newPassword } = this.form.getRawValue();
      await this.auth.changePassword(
        collapsePasswordSpaces(currentPassword),
        normalizePasswordInput(newPassword),
        this.returnUrl(),
      );
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.submitting.set(false);
    }
  }
}

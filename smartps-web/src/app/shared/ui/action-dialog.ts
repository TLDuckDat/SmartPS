import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import {
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidatorFn,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogModule,
  MatDialogRef,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { TranslocoDirective } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { SpsIcon } from './icon';

export interface ActionOption {
  readonly value: string | number;
  /** Nhãn đã dịch sẵn hoặc dữ liệu (biển số…); <see cref="labelKey"/> ưu tiên nếu có. */
  readonly label?: string;
  readonly labelKey?: string;
}

export interface ActionField {
  readonly key: string;
  readonly labelKey: string;
  readonly kind: 'text' | 'password' | 'textarea' | 'number' | 'select';
  readonly required?: boolean;
  readonly maxLength?: number;
  readonly min?: number;
  readonly max?: number;
  readonly options?: readonly ActionOption[];
  readonly value?: string | number | null;
  readonly hintKey?: string;
}

export interface ActionDialogData {
  readonly titleKey: string;
  readonly titleParams?: Record<string, unknown>;
  readonly messageKey?: string;
  readonly confirmKey: string;
  readonly danger?: boolean;
  readonly fields: readonly ActionField[];
}

export type ActionValues = Record<string, string | number | null>;

/**
 * Hộp thoại nhập liệu dùng chung cho thao tác ghi của khu quản trị (lý do, số tháng, chọn xe…). Chỉ kiểm tra cơ bản
 * phía trình duyệt; server kiểm lại toàn bộ bằng validator + quy tắc nghiệp vụ.
 */
@Component({
  selector: 'sps-action-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    TranslocoDirective,
    SpsIcon,
  ],
  template: `
    <ng-container *transloco="let t">
      <h2 mat-dialog-title>{{ t(data.titleKey, data.titleParams ?? {}) }}</h2>
      <form [formGroup]="form" (ngSubmit)="confirm()" novalidate>
        <mat-dialog-content class="content">
          @if (data.messageKey) {
            <p>{{ t(data.messageKey) }}</p>
          }
          @for (f of data.fields; track f.key) {
            <mat-form-field appearance="outline">
              <mat-label>{{ t(f.labelKey) }}</mat-label>
              @switch (f.kind) {
                @case ('select') {
                  <mat-select [formControlName]="f.key">
                    @for (o of f.options ?? []; track o.value) {
                      <mat-option [value]="o.value">{{
                        o.labelKey ? t(o.labelKey) : o.label
                      }}</mat-option>
                    }
                  </mat-select>
                }
                @case ('textarea') {
                  <textarea
                    matInput
                    rows="3"
                    [formControlName]="f.key"
                    [attr.maxlength]="f.maxLength ?? 500"
                  ></textarea>
                }
                @case ('password') {
                  <input
                    matInput
                    [type]="isVisible(f.key) ? 'text' : 'password'"
                    autocomplete="off"
                    [formControlName]="f.key"
                    [attr.maxlength]="f.maxLength ?? 128"
                  />
                }
                @case ('number') {
                  <input
                    matInput
                    type="number"
                    [formControlName]="f.key"
                    [attr.min]="f.min"
                    [attr.max]="f.max"
                  />
                }
                @default {
                  <input
                    matInput
                    [formControlName]="f.key"
                    [attr.maxlength]="f.maxLength ?? 100"
                    autocomplete="off"
                  />
                }
              }
              @if (f.kind === 'password') {
                <button
                  mat-icon-button
                  matSuffix
                  type="button"
                  (click)="toggleVisibility(f.key)"
                  [attr.aria-label]="isVisible(f.key) ? t('auth.hidePassword') : t('auth.showPassword')"
                  [attr.aria-pressed]="isVisible(f.key)"
                >
                  <sps-icon [name]="isVisible(f.key) ? 'eye-off' : 'eye'" [size]="18" />
                </button>
              }
              @if (f.hintKey) {
                <mat-hint>{{ t(f.hintKey) }}</mat-hint>
              }
              @if (form.controls[f.key].invalid) {
                @if (form.controls[f.key].hasError('min')) {
                  <mat-error>{{ t('errors.min', { min: f.min }) }}</mat-error>
                } @else if (form.controls[f.key].hasError('max')) {
                  <mat-error>{{ t('errors.max', { max: f.max }) }}</mat-error>
                } @else if (form.controls[f.key].hasError('maxlength')) {
                  <mat-error>{{ t('errors.maxLength', { max: f.maxLength }) }}</mat-error>
                } @else {
                  <mat-error>{{ t('errors.required') }}</mat-error>
                }
              }
            </mat-form-field>
          }
        </mat-dialog-content>
        <mat-dialog-actions align="end">
          <button mat-button type="button" mat-dialog-close>{{ t('common.close') }}</button>
          <button mat-flat-button type="submit" [class.danger]="data.danger">
            {{ t(data.confirmKey) }}
          </button>
        </mat-dialog-actions>
      </form>
    </ng-container>
  `,
  styles: `
    .content {
      display: grid;
      gap: 4px;
      min-width: min(420px, 80vw);
    }
    .danger {
      background: var(--sps-danger);
    }
  `,
})
export class ActionDialog {
  protected readonly data = inject<ActionDialogData>(MAT_DIALOG_DATA);
  private readonly ref = inject<MatDialogRef<ActionDialog, ActionValues>>(MatDialogRef);

  protected readonly form = new FormGroup<Record<string, FormControl<string | number | null>>>(
    Object.fromEntries(
      this.data.fields.map((f) => {
        const validators: ValidatorFn[] = [];
        if (f.required) {
          validators.push(Validators.required);
        }
        if (f.maxLength) {
          validators.push(Validators.maxLength(f.maxLength));
        }
        if (f.min !== undefined) {
          validators.push(Validators.min(f.min));
        }
        if (f.max !== undefined) {
          validators.push(Validators.max(f.max));
        }
        return [f.key, new FormControl<string | number | null>(f.value ?? null, validators)];
      }),
    ),
  );

  private readonly visiblePasswords = signal<Record<string, boolean>>({});

  protected isVisible(key: string): boolean {
    return this.visiblePasswords()[key] === true;
  }

  protected toggleVisibility(key: string): void {
    this.visiblePasswords.update((current) => ({ ...current, [key]: !current[key] }));
  }

  protected confirm(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.ref.close(this.form.getRawValue());
  }
}

/** Mở hộp thoại và chờ kết quả; undefined khi người dùng đóng. */
export function openActionDialog(
  dialog: MatDialog,
  data: ActionDialogData,
): Promise<ActionValues | undefined> {
  return firstValueFrom(
    dialog
      .open<ActionDialog, ActionDialogData, ActionValues>(ActionDialog, { data, maxWidth: '95vw' })
      .afterClosed(),
  );
}

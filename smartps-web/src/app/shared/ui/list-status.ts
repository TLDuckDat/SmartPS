import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { TranslocoDirective } from '@jsverse/transloco';
import { toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';

/** Trạng thái chung của vùng dữ liệu: đang tải, lỗi (thông báo theo mã lỗi), hoặc không có dữ liệu. */
@Component({
  selector: 'sps-list-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatProgressBarModule, TranslocoDirective],
  template: `
    <ng-container *transloco="let t">
      @if (loading()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="t('common.loading')" />
      } @else if (errorMessage(); as message) {
        <p class="sps-error" role="alert">{{ message }}</p>
      } @else if (empty()) {
        <p class="sps-muted">{{ t('common.empty') }}</p>
      }
    </ng-container>
  `,
})
export class ListStatus {
  private readonly errorText = inject(ErrorText);

  readonly loading = input(false);
  readonly error = input<unknown>(undefined);
  readonly empty = input(false);

  protected readonly errorMessage = computed(() => {
    const error = this.error();
    return error ? this.errorText.message(toAppError(error)) : null;
  });
}

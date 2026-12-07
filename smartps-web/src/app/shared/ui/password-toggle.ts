import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoDirective } from '@jsverse/transloco';
import { SpsIcon } from './icon';

/** Nút ẩn/hiện mật khẩu gắn vào matSuffix của mat-form-field. */
@Component({
  selector: 'sps-password-toggle',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, TranslocoDirective, SpsIcon],
  template: `
    <ng-container *transloco="let t">
      <button
        mat-icon-button
        type="button"
        class="pwd-toggle"
        (click)="toggle()"
        [attr.aria-label]="visible() ? t('auth.hidePassword') : t('auth.showPassword')"
        [attr.aria-pressed]="visible()"
        [title]="visible() ? t('auth.hidePassword') : t('auth.showPassword')"
      >
        <sps-icon [name]="visible() ? 'eye-off' : 'eye'" [size]="18" />
      </button>
    </ng-container>
  `,
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
    }
    .pwd-toggle {
      color: var(--sps-text-secondary);
    }
  `,
})
export class SpsPasswordToggle {
  readonly target = input.required<HTMLInputElement>();
  protected readonly visible = signal(false);

  protected toggle(): void {
    const next = !this.visible();
    this.visible.set(next);
    this.target().type = next ? 'text' : 'password';
  }
}

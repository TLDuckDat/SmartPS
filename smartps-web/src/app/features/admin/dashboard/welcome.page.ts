import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { SessionStore } from '../../../core/auth/session.store';

/** Trang chào cho tài khoản vào được khu quản trị nhưng chưa được cấp khu nào (vd vai trò mới tạo). */
@Component({
  selector: 'sps-welcome-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslocoDirective],
  template: `
    <ng-container *transloco="let t">
      <h1>{{ t('admin.dashboard.welcome', { name: staff()?.fullName }) }}</h1>
      <p class="sps-muted">{{ t('errors.Security.Forbidden') }}</p>
    </ng-container>
  `,
})
export class WelcomePage {
  protected readonly staff = inject(SessionStore).staff;
}

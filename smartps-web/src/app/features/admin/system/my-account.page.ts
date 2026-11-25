import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { regenerateRecoveryCodes } from '../../../api/functions';
import { SessionStore } from '../../../core/auth/session.store';
import { ErrorText } from '../../../core/http/error-text';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { ActionRunner } from '../../../shared/ui/action-runner';

/** Tài khoản của tôi: tạo lại 10 mã khôi phục MFA (mã cũ hết hiệu lực) sau khi xác nhận mật khẩu + mã TOTP. */
@Component({
  selector: 'sps-my-account-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, TranslocoDirective],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('nav.myAccount') }}</h1>
      </header>
      @if (session.staff(); as me) {
        <section class="sps-card">
          <p>
            <strong>{{ me.fullName }}</strong> · {{ me.roleName }}
          </p>
          <h2>{{ t('admin.myAccount.recoveryTitle') }}</h2>
          <p>{{ t('admin.myAccount.recoveryIntro') }}</p>
          @if (codes(); as list) {
            <p class="warn" role="status">{{ t('auth.staff.mfaSetup.recoveryIntro') }}</p>
            <ul class="codes">
              @for (c of list; track c) {
                <li>{{ c }}</li>
              }
            </ul>
          } @else {
            <button
              mat-stroked-button
              type="button"
              (click)="regenerate()"
              [disabled]="actions.busy()"
            >
              {{ t('admin.myAccount.regenerate') }}
            </button>
          }
          <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
        </section>
      }
    </ng-container>
  `,
  styles: `
    .sps-card {
      max-width: 560px;
    }
    h2 {
      font-size: 1.05rem;
    }
    .codes {
      display: grid;
      grid-template-columns: repeat(2, 1fr);
      gap: 8px;
      padding: 0;
      list-style: none;
      font-family: ui-monospace, monospace;
    }
    .warn {
      font-weight: 600;
    }
  `,
})
export class MyAccountPage {
  private readonly api = inject(Api);
  private readonly dialog = inject(MatDialog);
  protected readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  protected readonly actions = new ActionRunner(() => undefined);
  protected readonly codes = signal<readonly string[] | null>(null);

  protected async regenerate(): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.myAccount.regenerate',
      messageKey: 'admin.users.reauthIntro',
      confirmKey: 'admin.actions.confirm',
      fields: [
        {
          key: 'password',
          labelKey: 'admin.users.yourPassword',
          kind: 'password',
          required: true,
          maxLength: 128,
        },
        {
          key: 'code',
          labelKey: 'auth.staff.mfaVerify.code',
          kind: 'text',
          required: true,
          maxLength: 6,
        },
      ],
    });
    if (values) {
      await this.actions.run(async () => {
        const result = await this.api.invoke(regenerateRecoveryCodes, {
          body: { password: String(values['password']), code: String(values['code']).trim() },
        });
        this.codes.set(result.recoveryCodes);
      });
    }
  }
}

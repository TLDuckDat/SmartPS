import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { regenerateRecoveryCodes } from '../../../api/functions';
import { SessionStore } from '../../../core/auth/session.store';
import { ErrorText } from '../../../core/http/error-text';
import { collapsePasswordSpaces } from '../../../shared/credential-normalize';
import { downloadRecoveryCodesTxt } from '../../../shared/recovery-codes-export';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { SpsIcon } from '../../../shared/ui/icon';

/** Tài khoản của tôi: tạo lại 10 mã khôi phục MFA (mã cũ hết hiệu lực) sau khi xác nhận mật khẩu + mã TOTP. */
@Component({
  selector: 'sps-my-account-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, TranslocoDirective, SpsIcon],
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
            <div class="code-actions">
              <button mat-stroked-button type="button" (click)="downloadCodes(list, me.username)">
                <span class="btn-inner">
                  <sps-icon [name]="downloaded() ? 'check' : 'download'" [size]="16" />
                  <span>{{
                    downloaded()
                      ? t('auth.staff.mfaSetup.downloaded')
                      : t('auth.staff.mfaSetup.downloadRecovery')
                  }}</span>
                </span>
              </button>
              <button mat-stroked-button type="button" (click)="copyCodes(list)">
                <span class="btn-inner">
                  <sps-icon [name]="copied() ? 'check' : 'copy'" [size]="16" />
                  <span>{{
                    copied() ? t('common.copied') : t('auth.staff.mfaSetup.copyRecovery')
                  }}</span>
                </span>
              </button>
            </div>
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
    .code-actions {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      margin-top: 12px;
    }
    .btn-inner {
      display: inline-flex;
      align-items: center;
      gap: 6px;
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
  protected readonly downloaded = signal(false);
  protected readonly copied = signal(false);

  protected downloadCodes(list: readonly string[], username: string): void {
    downloadRecoveryCodesTxt(list, username);
    this.downloaded.set(true);
    setTimeout(() => this.downloaded.set(false), 2500);
  }

  protected async copyCodes(list: readonly string[]): Promise<void> {
    try {
      await navigator.clipboard.writeText(list.join('\n'));
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), 2000);
    } catch {
      // Trình duyệt không cấp quyền clipboard
    }
  }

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
          body: {
            password: collapsePasswordSpaces(String(values['password'])),
            code: String(values['code']).trim(),
          },
        });
        this.codes.set(result.recoveryCodes);
      });
    }
  }
}

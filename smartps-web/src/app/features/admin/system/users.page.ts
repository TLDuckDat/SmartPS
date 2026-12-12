import { ChangeDetectionStrategy, Component, computed, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import {
  createStaff,
  deleteStaff,
  getRoleMatrix,
  listStaff,
  resetStaffMfa,
  resetStaffPassword,
  unlockStaff,
  updateStaff,
} from '../../../api/functions';
import { StaffUserItem } from '../../../api/models';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { SessionStore } from '../../../core/auth/session.store';
import { ErrorText } from '../../../core/http/error-text';
import {
  collapsePasswordSpaces,
  normalizePasswordInput,
  normalizeUsernameInput,
} from '../../../shared/credential-normalize';
import { VnDateTimePipe } from '../../../shared/format/format.pipes';
import { ActionField, openActionDialog } from '../../../shared/ui/action-dialog';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { ListStatus } from '../../../shared/ui/list-status';

/**
 * Nhân viên (PLAN 5.4–5.6): thêm, sửa vai trò/trạng thái, đặt mật khẩu tạm (buộc đổi), mở khoá đăng nhập, đặt lại MFA
 * (chỉ Admin, phải nhập lại mật khẩu + mã TOTP), xoá. Server áp dụng đủ quy tắc của desktop (Admin cuối cùng…).
 */
@Component({
  selector: 'sps-users-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, MatTableModule, TranslocoDirective, VnDateTimePipe, ListStatus],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('nav.users') }}</h1>
        @if (can(perm.userCreate)) {
          <button mat-flat-button type="button" (click)="create()" [disabled]="actions.busy()">
            {{ t('admin.users.add') }}
          </button>
        }
      </header>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <sps-list-status [loading]="users.isLoading()" [error]="users.error()" />
      @if (users.value(); as list) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="list">
            <ng-container matColumnDef="user">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.user') }}</th>
              <td mat-cell *matCellDef="let u" class="user-cell">
                <strong>{{ u.fullName }}</strong>
                <div class="sps-muted sps-mono">{{ u.username }}</div>
              </td>
            </ng-container>
            <ng-container matColumnDef="role">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.users.role') }}</th>
              <td mat-cell *matCellDef="let u">{{ u.roleName }}</td>
            </ng-container>
            <ng-container matColumnDef="state">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let u" class="state-cell">
                <div class="chip-group">
                  <span class="sps-chip" [class]="u.isActive ? 'ok' : 'bad'">{{
                    u.isActive ? t('admin.users.active') : t('admin.users.inactive')
                  }}</span>
                  @if (u.lockedUntil) {
                    <span class="sps-chip warn">{{ t('admin.users.locked') }}</span>
                  }
                  @if (!u.mfaEnabled) {
                    <span class="sps-chip warn">{{ t('admin.users.noMfa') }}</span>
                  }
                  @if (u.mustChangePassword) {
                    <span class="sps-chip">{{ t('admin.users.mustChange') }}</span>
                  }
                </div>
              </td>
            </ng-container>
            <ng-container matColumnDef="last">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.users.lastWebLogin') }}</th>
              <td mat-cell *matCellDef="let u">
                {{ u.lastWebLoginAt ? (u.lastWebLoginAt | vnDateTime) : '—' }}
              </td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let u" class="actions">
                @if (can(perm.userEdit)) {
                  <button mat-button type="button" (click)="edit(u)" [disabled]="actions.busy()">
                    {{ t('admin.users.edit') }}
                  </button>
                  <button
                    mat-button
                    type="button"
                    (click)="resetPassword(u)"
                    [disabled]="actions.busy()"
                  >
                    {{ t('admin.users.resetPassword') }}
                  </button>
                  @if (u.lockedUntil) {
                    <button
                      mat-button
                      type="button"
                      (click)="unlock(u)"
                      [disabled]="actions.busy()"
                    >
                      {{ t('admin.actions.unlock') }}
                    </button>
                  }
                  @if (isAdmin() && u.mfaEnabled) {
                    <button
                      mat-button
                      type="button"
                      (click)="resetMfa(u)"
                      [disabled]="actions.busy()"
                    >
                      {{ t('admin.users.resetMfa') }}
                    </button>
                  }
                }
                @if (can(perm.userDelete)) {
                  <button
                    mat-button
                    type="button"
                    class="danger"
                    (click)="remove(u)"
                    [disabled]="actions.busy()"
                  >
                    {{ t('admin.actions.delete') }}
                  </button>
                }
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: columns"
              [class.sps-muted]="!row.isActive"
            ></tr>
          </table>
        </div>
      }
    </ng-container>
  `,
  styles: `
    .user-cell {
      white-space: normal;
      min-width: 145px;
      max-width: 210px;
      line-height: 1.35;
    }
    .state-cell {
      white-space: normal;
      min-width: 150px;
      max-width: 240px;
    }
    .chip-group {
      display: flex;
      flex-wrap: wrap;
      gap: 4px;
      padding-block: 4px;
    }
    .actions {
      white-space: nowrap;
      text-align: right;

      button {
        padding: 0 8px;
        min-width: auto;
        font-size: 0.82rem;
      }
    }
    .danger {
      color: var(--sps-danger);
    }
  `,
})
export class UsersPage {
  private readonly api = inject(Api);
  private readonly dialog = inject(MatDialog);
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  protected readonly perm = PERMISSIONS;
  protected readonly columns = ['user', 'role', 'state', 'last', 'actions'];
  protected readonly isAdmin = computed(() => this.session.staff()?.isSystemAdmin === true);

  protected readonly users = resource({ loader: () => this.api.invoke(listStaff) });
  protected readonly actions = new ActionRunner(() => this.users.reload());

  protected can(permission: string): boolean {
    return this.session.hasPermission(permission);
  }

  private async roleField(value?: number): Promise<ActionField> {
    const matrix = await this.api.invoke(getRoleMatrix);
    return {
      key: 'role',
      labelKey: 'admin.users.role',
      kind: 'select',
      required: true,
      value: value ?? null,
      options: matrix.roles.map((r) => ({ value: r.roleId, label: r.roleName })),
    };
  }

  protected async create(): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.users.add',
      confirmKey: 'admin.actions.save',
      fields: [
        {
          key: 'username',
          labelKey: 'auth.staff.username',
          kind: 'text',
          required: true,
          maxLength: 50,
        },
        {
          key: 'name',
          labelKey: 'auth.customer.displayName',
          kind: 'text',
          required: true,
          maxLength: 100,
        },
        await this.roleField(),
        {
          key: 'password',
          labelKey: 'admin.users.tempPassword',
          kind: 'password',
          required: true,
          maxLength: 128,
          hintKey: 'admin.users.tempPasswordHint',
        },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(createStaff, {
          body: {
            username: normalizeUsernameInput(String(values['username'])),
            fullName: String(values['name']).trim(),
            roleId: Number(values['role']),
            password: normalizePasswordInput(String(values['password'])),
          },
        }),
      );
    }
  }

  protected async edit(user: StaffUserItem): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.users.edit',
      confirmKey: 'admin.actions.save',
      fields: [
        {
          key: 'name',
          labelKey: 'auth.customer.displayName',
          kind: 'text',
          required: true,
          maxLength: 100,
          value: user.fullName,
        },
        await this.roleField(user.roleId),
        {
          key: 'active',
          labelKey: 'common.status',
          kind: 'select',
          required: true,
          value: user.isActive ? 'true' : 'false',
          options: [
            { value: 'true', labelKey: 'admin.users.active' },
            { value: 'false', labelKey: 'admin.users.inactive' },
          ],
        },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(updateStaff, {
          userId: user.userId,
          body: {
            fullName: String(values['name']).trim(),
            roleId: Number(values['role']),
            isActive: values['active'] === 'true',
          },
        }),
      );
    }
  }

  protected async resetPassword(user: StaffUserItem): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.users.resetPasswordTitle',
      titleParams: { name: user.fullName },
      confirmKey: 'admin.users.resetPassword',
      fields: [
        {
          key: 'password',
          labelKey: 'admin.users.tempPassword',
          kind: 'password',
          required: true,
          maxLength: 128,
          hintKey: 'admin.users.tempPasswordHint',
        },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(resetStaffPassword, {
          userId: user.userId,
          body: { newPassword: normalizePasswordInput(String(values['password'])) },
        }),
      );
    }
  }

  protected unlock(user: StaffUserItem): Promise<boolean> {
    return this.actions.run(() => this.api.invoke(unlockStaff, { userId: user.userId }));
  }

  protected async resetMfa(user: StaffUserItem): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.users.resetMfaTitle',
      titleParams: { name: user.fullName },
      messageKey: 'admin.users.reauthIntro',
      confirmKey: 'admin.users.resetMfa',
      danger: true,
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
      await this.actions.run(() =>
        this.api.invoke(resetStaffMfa, {
          userId: user.userId,
          body: {
            password: collapsePasswordSpaces(String(values['password'])),
            code: String(values['code']).trim(),
          },
        }),
      );
    }
  }

  protected async remove(user: StaffUserItem): Promise<void> {
    const confirmed = await openActionDialog(this.dialog, {
      titleKey: 'admin.users.deleteConfirm',
      titleParams: { name: user.fullName },
      confirmKey: 'admin.actions.confirm',
      danger: true,
      fields: [],
    });
    if (confirmed) {
      await this.actions.run(() => this.api.invoke(deleteStaff, { userId: user.userId }));
    }
  }
}

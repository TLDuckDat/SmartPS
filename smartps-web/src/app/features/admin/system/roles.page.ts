import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  resource,
  signal,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getRoleMatrix, saveRoleMatrix } from '../../../api/functions';
import { PermissionInfo, RoleInfo } from '../../../api/models';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { SessionStore } from '../../../core/auth/session.store';
import { ErrorText } from '../../../core/http/error-text';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { ListStatus } from '../../../shared/ui/list-status';

/**
 * Ma trận vai trò × quyền (PLAN 5.5, dùng RolePermissionService của desktop). Vai trò Admin luôn có mọi quyền và không sửa
 * được. Lưu xong, người dùng thuộc vai trò bị đổi phải đăng nhập lại (SEC-23).
 */
@Component({
  selector: 'sps-roles-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, MatCheckboxModule, TranslocoDirective, ListStatus],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('nav.roles') }}</h1>
        @if (canManage()) {
          <button
            mat-flat-button
            type="button"
            (click)="save()"
            [disabled]="actions.busy() || !dirty()"
          >
            {{ t('admin.actions.save') }}
          </button>
        }
      </header>
      <p class="sps-muted">{{ t('admin.roles.intro') }}</p>
      @if (saved()) {
        <p class="ok" role="status">{{ t('admin.roles.saved') }}</p>
      }
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <sps-list-status [loading]="matrix.isLoading()" [error]="matrix.error()" />
      @if (matrix.value(); as m) {
        <div class="sps-table-wrap">
          <table class="matrix">
            <thead>
              <tr>
                <th>{{ t('admin.roles.permission') }}</th>
                @for (role of m.roles; track role.roleId) {
                  <th>{{ role.roleName }}</th>
                }
              </tr>
            </thead>
            <tbody>
              @for (p of m.permissions; track p.name) {
                <tr>
                  <td>
                    <div>{{ p.description }}</div>
                    <div class="sps-muted sps-mono">{{ p.name }}</div>
                  </td>
                  @for (role of m.roles; track role.roleId) {
                    <td class="cell">
                      <mat-checkbox
                        [checked]="role.isSystemAdmin || has(role, p)"
                        [disabled]="role.isSystemAdmin || !canManage()"
                        (change)="toggle(role, p, $event.checked)"
                        [attr.aria-label]="role.roleName + ' – ' + p.name"
                      />
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </ng-container>
  `,
  styles: `
    .matrix {
      border-collapse: collapse;
      th,
      td {
        padding: 6px 10px;
        border-bottom: 1px solid var(--sps-border);
        text-align: left;
      }
    }
    .cell {
      text-align: center !important;
    }
    .ok {
      color: var(--sps-success);
    }
  `,
})
export class RolesPage {
  private readonly api = inject(Api);
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  protected readonly canManage = computed(() => this.session.hasPermission(PERMISSIONS.roleManage));

  protected readonly matrix = resource({ loader: () => this.api.invoke(getRoleMatrix) });
  protected readonly actions = new ActionRunner(() => this.matrix.reload());
  /** Bản nháp quyền theo vai trò (chỉ vai trò đã chỉnh). */
  private readonly draft = signal<Record<number, Set<string>>>({});
  protected readonly dirty = computed(() => Object.keys(this.draft()).length > 0);
  protected readonly saved = signal(false);

  constructor() {
    effect(() => {
      if (this.matrix.hasValue()) {
        this.draft.set({});
      }
    });
  }

  protected has(role: RoleInfo, permission: PermissionInfo): boolean {
    const draft = this.draft()[role.roleId];
    return draft
      ? draft.has(permission.name)
      : (this.matrix.value()?.grantsByRoleId[role.roleId] ?? []).includes(permission.name);
  }

  protected toggle(role: RoleInfo, permission: PermissionInfo, checked: boolean): void {
    const current = new Set(
      this.draft()[role.roleId] ?? this.matrix.value()?.grantsByRoleId[role.roleId] ?? [],
    );
    if (checked) {
      current.add(permission.name);
    } else {
      current.delete(permission.name);
    }
    this.draft.update((d) => ({ ...d, [role.roleId]: current }));
    this.saved.set(false);
  }

  protected async save(): Promise<void> {
    const grantsByRoleId = Object.fromEntries(
      Object.entries(this.draft()).map(([roleId, set]) => [roleId, [...set]]),
    );
    const ok = await this.actions.run(() =>
      this.api.invoke(saveRoleMatrix, { body: { grantsByRoleId } }),
    );
    this.saved.set(ok);
  }
}

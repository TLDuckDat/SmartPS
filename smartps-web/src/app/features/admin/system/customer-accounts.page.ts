import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import {
  eraseCustomerAccount,
  lockCustomerAccount,
  searchCustomerAccounts,
  unlinkCustomerAccount,
  unlockCustomerAccount,
} from '../../../api/functions';
import { CustomerAccountItem, CustomerAccountStatus } from '../../../api/models';
import { ErrorText } from '../../../core/http/error-text';
import { VnDateTimePipe } from '../../../shared/format/format.pipes';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';

const STATUSES: readonly CustomerAccountStatus[] = [
  'Active',
  'PendingVerification',
  'Locked',
  'Disabled',
];
type AccountAction = 'lock' | 'unlock' | 'unlink' | 'erase';

/** Tài khoản web của khách (PLAN 5.7): khoá/mở, gỡ liên kết hồ sơ, xoá dữ liệu theo yêu cầu (SEC-83). Mỗi thao tác cần lý do. */
@Component({
  selector: 'sps-customer-accounts-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    RouterLink,
    TranslocoDirective,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('nav.customerAccounts') }}</h1>
      </header>
      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.search') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="100"
            [value]="search() ?? ''"
            (change)="query.update({ search: $any($event.target).value.trim() })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.status') }}</mat-label>
          <mat-select [value]="status() ?? ''" (valueChange)="query.update({ status: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (s of statuses; track s) {
              <mat-option [value]="s">{{ t('enums.CustomerAccountStatus.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
      </form>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.hasValue() && data.value().items.length === 0"
      />
      @if (data.value(); as page) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="account">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.email') }}</th>
              <td mat-cell *matCellDef="let a">
                <strong>{{ a.displayName }}</strong>
                <div class="sps-muted">{{ a.email }} · {{ a.contactPhone }}</div>
              </td>
            </ng-container>
            <ng-container matColumnDef="customer">
              <th mat-header-cell *matHeaderCellDef>{{ t('portal.account.linkedTo') }}</th>
              <td mat-cell *matCellDef="let a">
                @if (a.customerId) {
                  <a [routerLink]="['/admin/customers', a.customerId]">{{ a.customerName }}</a>
                } @else {
                  —
                }
              </td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let a">
                <span class="sps-chip" [class]="a.status === 'Active' ? 'ok' : 'warn'">{{
                  t('enums.CustomerAccountStatus.' + a.status)
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="created">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.createdAt') }}</th>
              <td mat-cell *matCellDef="let a">{{ a.createdAt | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let a" class="actions">
                @if (a.status === 'Active') {
                  <button
                    mat-button
                    type="button"
                    (click)="act(a, 'lock')"
                    [disabled]="actions.busy()"
                  >
                    {{ t('admin.actions.lock') }}
                  </button>
                }
                @if (a.status === 'Locked') {
                  <button
                    mat-button
                    type="button"
                    (click)="act(a, 'unlock')"
                    [disabled]="actions.busy()"
                  >
                    {{ t('admin.actions.unlock') }}
                  </button>
                }
                @if (a.customerId) {
                  <button
                    mat-button
                    type="button"
                    (click)="act(a, 'unlink')"
                    [disabled]="actions.busy()"
                  >
                    {{ t('admin.accounts.unlink') }}
                  </button>
                }
                @if (a.status !== 'Disabled') {
                  <button
                    mat-button
                    type="button"
                    class="danger"
                    (click)="act(a, 'erase')"
                    [disabled]="actions.busy()"
                  >
                    {{ t('admin.accounts.erase') }}
                  </button>
                }
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr mat-row *matRowDef="let row; columns: columns"></tr>
          </table>
        </div>
        <mat-paginator
          [length]="page.totalCount"
          [pageIndex]="page.page - 1"
          [pageSize]="page.pageSize"
          [pageSizeOptions]="[20, 50, 100]"
          (page)="changePage($event)"
        />
      }
    </ng-container>
  `,
  styles: `
    .actions {
      white-space: nowrap;
    }
    .danger {
      color: var(--sps-danger);
    }
  `,
})
export class CustomerAccountsPage {
  private readonly api = inject(Api);
  private readonly dialog = inject(MatDialog);
  protected readonly errorText = inject(ErrorText);
  protected readonly query = injectListQuery();

  readonly search = input<string>();
  readonly status = input<CustomerAccountStatus>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly statuses = STATUSES;
  protected readonly columns = ['account', 'customer', 'status', 'created', 'actions'];
  protected readonly data = resource({
    params: () => ({
      Search: this.search() || undefined,
      Status: this.status() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchCustomerAccounts, params),
  });
  protected readonly actions = new ActionRunner(() => this.data.reload());

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected async act(account: CustomerAccountItem, action: AccountAction): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.accounts.' + action + 'Title',
      titleParams: { email: account.email },
      messageKey: action === 'erase' ? 'admin.accounts.eraseWarning' : undefined,
      confirmKey: 'admin.actions.confirm',
      danger: action === 'erase' || action === 'lock',
      fields: [
        {
          key: 'reason',
          labelKey: 'admin.actions.reason',
          kind: 'textarea',
          required: true,
          maxLength: 500,
        },
      ],
    });
    if (!values) {
      return;
    }

    const params = {
      accountId: account.customerAccountId,
      body: { reason: String(values['reason']).trim() },
    };
    const call = {
      lock: () => this.api.invoke(lockCustomerAccount, params),
      unlock: () => this.api.invoke(unlockCustomerAccount, params),
      unlink: () => this.api.invoke(unlinkCustomerAccount, params),
      erase: () => this.api.invoke(eraseCustomerAccount, params),
    }[action];
    await this.actions.run(call);
  }
}

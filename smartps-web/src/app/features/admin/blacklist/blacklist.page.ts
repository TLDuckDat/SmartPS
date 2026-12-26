import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { MatDialog } from '@angular/material/dialog';
import { ErrorText } from '../../../core/http/error-text';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { MatButtonModule } from '@angular/material/button';
import { Api } from '../../../api/api';
import {
  addBlacklist,
  deleteBlacklist,
  searchBlacklist,
  toggleBlacklist,
} from '../../../api/functions';
import { BlacklistItem } from '../../../api/models';
import { PlatePipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';

/** Danh sách đen biển số – xe bị chặn vào bãi (cổng desktop kiểm tra khi soát vé). */
@Component({
  selector: 'sps-blacklist-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatTableModule,
    TranslocoDirective,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.blacklist.title') }}</h1>
        <button mat-flat-button type="button" (click)="add()" [disabled]="actions.busy()">
          {{ t('admin.actions.addBlacklist') }}
        </button>
      </header>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.search') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="50"
            [value]="search() ?? ''"
            (change)="query.update({ search: $any($event.target).value.trim() })"
          />
        </mat-form-field>
        <mat-checkbox
          [checked]="activeOnly() !== 'false'"
          (change)="query.update({ activeOnly: $event.checked ? null : 'false' })"
        >
          {{ t('common.activeOnly') }}
        </mat-checkbox>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.value()?.totalCount === 0"
      />

      @if (data.value(); as page) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let b" class="sps-mono">{{ b.licensePlate | plate }}</td>
            </ng-container>
            <ng-container matColumnDef="reason">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.blacklist.reason') }}</th>
              <td mat-cell *matCellDef="let b">{{ b.reason }}</td>
            </ng-container>
            <ng-container matColumnDef="customer">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.customer') }}</th>
              <td mat-cell *matCellDef="let b">{{ b.customerName ?? '—' }}</td>
            </ng-container>
            <ng-container matColumnDef="created">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.createdAt') }}</th>
              <td mat-cell *matCellDef="let b">{{ b.createdAt | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let b">
                <span class="sps-chip" [class]="b.isActive ? 'bad' : ''">{{
                  b.isActive ? t('common.yes') : t('common.no')
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let b" class="sps-num">
                <button mat-button type="button" (click)="toggle(b)" [disabled]="actions.busy()">
                  {{ b.isActive ? t('admin.actions.lock') : t('admin.actions.unlock') }}
                </button>
                <button mat-button type="button" (click)="remove(b)" [disabled]="actions.busy()">
                  {{ t('admin.actions.delete') }}
                </button>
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
})
export class BlacklistPage {
  private readonly api = inject(Api);
  protected readonly query = injectListQuery();

  readonly search = input<string>();
  readonly activeOnly = input<string>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly columns = ['plate', 'reason', 'customer', 'created', 'status', 'actions'];
  private readonly dialog = inject(MatDialog);
  protected readonly errorText = inject(ErrorText);
  protected readonly data = resource({
    params: () => ({
      Search: this.search() || undefined,
      ActiveOnly: this.activeOnly() !== 'false',
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchBlacklist, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected readonly actions = new ActionRunner(() => this.data.reload());

  protected async add(): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.addBlacklist',
      confirmKey: 'admin.actions.save',
      fields: [
        { key: 'plate', labelKey: 'common.plate', kind: 'text', required: true, maxLength: 20 },
        {
          key: 'reason',
          labelKey: 'admin.actions.reason',
          kind: 'text',
          required: true,
          maxLength: 200,
        },
        { key: 'notes', labelKey: 'common.notes', kind: 'textarea', maxLength: 500 },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(addBlacklist, {
          body: {
            licensePlate: String(values['plate']).trim(),
            reason: String(values['reason']).trim(),
            notes: String(values['notes'] ?? '').trim() || null,
            customerId: null,
          },
        }),
      );
    }
  }

  protected toggle(item: BlacklistItem): Promise<boolean> {
    return this.actions.run(() =>
      this.api.invoke(toggleBlacklist, { blacklistId: item.blacklistId }),
    );
  }

  protected async remove(item: BlacklistItem): Promise<void> {
    const confirmed = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.deleteBlacklistConfirm',
      titleParams: { plate: item.licensePlate },
      confirmKey: 'admin.actions.confirm',
      danger: true,
      fields: [],
    });
    if (confirmed) {
      await this.actions.run(() =>
        this.api.invoke(deleteBlacklist, { blacklistId: item.blacklistId }),
      );
    }
  }
}

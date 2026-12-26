import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { searchMonthlyTickets } from '../../../api/functions';
import { MonthlyTicketStatus, TicketListItem } from '../../../api/models';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { MoneyPipe, PlatePipe, VnDatePipe } from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';
import { TicketHistoryDialog } from './ticket-history.dialog';

const STATUSES: readonly MonthlyTicketStatus[] = ['Active', 'Expired', 'Suspended', 'Cancelled'];
const EXPIRING_DAYS = 7;

/** Vé tháng: tìm theo mã vé, biển số, tên hoặc SĐT khách; lọc vé sắp hết hạn để nhắc gia hạn. */
@Component({
  selector: 'sps-tickets-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyPipe,
    VnDatePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.tickets.title') }}</h1>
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
              <mat-option [value]="s">{{ t('enums.MonthlyTicketStatus.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-checkbox
          [checked]="expiring() === 'true'"
          (change)="query.update({ expiring: $event.checked })"
        >
          {{ t('admin.tickets.expiringSoon') }}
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
            <ng-container matColumnDef="code">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.code') }}</th>
              <td mat-cell *matCellDef="let tk" class="sps-mono">{{ tk.ticketCode }}</td>
            </ng-container>
            <ng-container matColumnDef="customer">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.customer') }}</th>
              <td mat-cell *matCellDef="let tk">{{ tk.customerName }}</td>
            </ng-container>
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let tk" class="sps-mono">{{ tk.licensePlate | plate }}</td>
            </ng-container>
            <ng-container matColumnDef="type">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.vehicleType') }}</th>
              <td mat-cell *matCellDef="let tk">{{ tk.vehicleTypeName | catalogName }}</td>
            </ng-container>
            <ng-container matColumnDef="period">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.period') }}</th>
              <td mat-cell *matCellDef="let tk">
                {{ tk.startDate | vnDate }} – {{ tk.endDate | vnDate }}
              </td>
            </ng-container>
            <ng-container matColumnDef="price">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.tickets.price') }}
              </th>
              <td mat-cell *matCellDef="let tk" class="sps-num">{{ tk.monthlyPrice | money }}</td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let tk">
                <span class="sps-chip" [class]="tone(tk.status)">{{
                  t('enums.MonthlyTicketStatus.' + tk.status)
                }}</span>
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: columns"
              class="sps-clickable"
              tabindex="0"
              (click)="openHistory(row)"
              (keydown.enter)="openHistory(row)"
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
export class TicketsPage {
  private readonly api = inject(Api);
  private readonly dialog = inject(MatDialog);
  protected readonly query = injectListQuery();

  readonly search = input<string>();
  readonly status = input<MonthlyTicketStatus>();
  readonly expiring = input<string>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly statuses = STATUSES;
  protected readonly columns = ['code', 'customer', 'plate', 'type', 'period', 'price', 'status'];
  protected readonly tone = statusTone;

  protected readonly data = resource({
    params: () => ({
      Search: this.search() || undefined,
      Status: this.status() || undefined,
      ExpiringWithinDays: this.expiring() === 'true' ? EXPIRING_DAYS : undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchMonthlyTickets, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected openHistory(ticket: TicketListItem): void {
    this.dialog.open(TicketHistoryDialog, { data: ticket, width: '860px', maxWidth: '95vw' });
  }
}

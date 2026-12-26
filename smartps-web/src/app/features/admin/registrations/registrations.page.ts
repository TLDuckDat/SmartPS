import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { Router } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { searchRegistrations } from '../../../api/functions';
import { AdminRegistrationItem, RegistrationStatus } from '../../../api/models';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { MoneyPipe, PlatePipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

export const REGISTRATION_STATUSES: readonly RegistrationStatus[] = [
  'Submitted',
  'UnderReview',
  'NeedsMoreInfo',
  'AwaitingPayment',
  'Paid',
  'Completed',
  'Rejected',
  'Cancelled',
  'Expired',
];

/** Hàng đợi đơn đăng ký online: đơn chờ duyệt lên đầu; lọc theo trạng thái, tìm theo mã đơn/biển số/tên. */
@Component({
  selector: 'sps-registrations-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyPipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.registrations.title') }}</h1>
      </header>

      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic" class="search">
          <mat-label>{{ t('common.search') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="100"
            [value]="search() ?? ''"
            [placeholder]="t('admin.registrations.searchHint')"
            (change)="query.update({ search: $any($event.target).value.trim() })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.status') }}</mat-label>
          <mat-select [value]="status() ?? ''" (valueChange)="query.update({ status: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (s of statuses; track s) {
              <mat-option [value]="s">{{ t('enums.RegistrationStatus.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.hasValue() && data.value().items.length === 0"
      />
      @if (data.hasValue()) {
        @let page = data.value();
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="code">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.registrations.code') }}</th>
              <td mat-cell *matCellDef="let r" class="sps-mono">{{ r.requestCode }}</td>
            </ng-container>
            <ng-container matColumnDef="type">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.registrations.type') }}</th>
              <td mat-cell *matCellDef="let r">{{ t('enums.RegistrationType.' + r.type) }}</td>
            </ng-container>
            <ng-container matColumnDef="applicant">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.customer') }}</th>
              <td mat-cell *matCellDef="let r">{{ r.applicantName }}</td>
            </ng-container>
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let r">
                {{ r.licensePlate | plate }} · {{ r.vehicleTypeName | catalogName }}
              </td>
            </ng-container>
            <ng-container matColumnDef="amount">
              <th mat-header-cell *matHeaderCellDef class="sps-num">{{ t('common.amount') }}</th>
              <td mat-cell *matCellDef="let r" class="sps-num">
                {{ r.quotedAmount | money }} · {{ r.appliedPercent }}%
                @if (r.isWaitlisted) {
                  <strong>Chờ suất</strong>
                }
              </td>
            </ng-container>
            <ng-container matColumnDef="submitted">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.registrations.submittedAt') }}</th>
              <td mat-cell *matCellDef="let r">{{ r.submittedAt | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let r">
                <span class="sps-chip" [class]="tone(r.status)">{{
                  t('enums.RegistrationStatus.' + r.status)
                }}</span>
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: columns"
              class="sps-clickable"
              tabindex="0"
              (click)="open(row)"
              (keydown.enter)="open(row)"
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
  styles: `
    .search {
      min-width: min(260px, 100%);
    }
  `,
})
export class RegistrationsPage {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  protected readonly query = injectListQuery();

  readonly search = input<string>();
  readonly status = input<RegistrationStatus>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly statuses = REGISTRATION_STATUSES;
  protected readonly columns = [
    'code',
    'type',
    'applicant',
    'plate',
    'amount',
    'submitted',
    'status',
  ];
  protected readonly tone = statusTone;

  protected readonly data = resource({
    params: () => ({
      Search: this.search() || undefined,
      Status: this.status() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchRegistrations, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected open(item: AdminRegistrationItem): void {
    void this.router.navigate(['/admin/registrations', item.requestCode]);
  }
}

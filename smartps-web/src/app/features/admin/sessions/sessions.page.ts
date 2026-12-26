import { OpenDatePicker } from '../../../shared/ui/date-picker-open';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  resource,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { searchParkingSessions } from '../../../api/functions';
import { CustomerType, SessionListItem, SessionStatus } from '../../../api/models';
import { RealtimeService } from '../../../core/realtime/realtime.service';
import { addDays, todayInVietnam } from '../../../shared/format/format';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import {
  DurationPipe,
  MoneyPipe,
  PlatePipe,
  VnDateTimePipe,
} from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';
import { SessionDetailDialog } from './session-detail.dialog';

const STATUSES: readonly SessionStatus[] = ['Active', 'Completed', 'Cancelled'];
const CUSTOMER_TYPES: readonly CustomerType[] = ['Resident', 'External'];

/** Tra cứu lượt gửi xe của toàn bãi; mặc định 7 ngày gần nhất theo giờ Việt Nam. */
@Component({
  selector: 'sps-sessions-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    OpenDatePicker,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    CatalogNamePipe,
    DurationPipe,
    MoneyPipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.sessions.title') }}</h1>
      </header>

      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.from') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="range().from"
            (change)="query.update({ fromDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.to') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="range().to"
            (change)="query.update({ toDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.plate') }}</mat-label>
          <input
            matInput
            [value]="plate() ?? ''"
            maxlength="20"
            (change)="query.update({ plate: $any($event.target).value.trim() })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.status') }}</mat-label>
          <mat-select [value]="status() ?? ''" (valueChange)="query.update({ status: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (s of statuses; track s) {
              <mat-option [value]="s">{{ t('enums.SessionStatus.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('admin.customers.type') }}</mat-label>
          <mat-select
            [value]="customerType() ?? ''"
            (valueChange)="query.update({ customerType: $event })"
          >
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (c of customerTypes; track c) {
              <mat-option [value]="c">{{ t('enums.CustomerType.' + c) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.value()?.totalCount === 0"
      />

      @if (data.value(); as page) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="ticket">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.ticketCode') }}</th>
              <td mat-cell *matCellDef="let s" class="sps-mono">{{ s.ticketCode }}</td>
            </ng-container>
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let s" class="sps-mono">{{ s.licensePlate | plate }}</td>
            </ng-container>
            <ng-container matColumnDef="type">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.vehicleType') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.vehicleTypeName | catalogName }}</td>
            </ng-container>
            <ng-container matColumnDef="checkIn">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.checkIn') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.checkInTime | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="checkOut">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.checkOut') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.checkOutTime | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="duration">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.duration') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.checkInTime | duration: s.checkOutTime }}</td>
            </ng-container>
            <ng-container matColumnDef="fee">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.sessions.fee') }}
              </th>
              <td mat-cell *matCellDef="let s" class="sps-num">{{ s.totalFee | money }}</td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let s">
                <span class="sps-chip" [class]="tone(s.status)">{{
                  t('enums.SessionStatus.' + s.status)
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
})
export class SessionsPage {
  private readonly api = inject(Api);
  private readonly dialog = inject(MatDialog);
  private readonly realtime = inject(RealtimeService);
  protected readonly query = injectListQuery();

  constructor() {
    effect(() => {
      if (this.realtime.parkingVersion() > 0) {
        this.data.reload();
      }
    });
  }

  readonly fromDate = input<string>();
  readonly toDate = input<string>();
  readonly plate = input<string>();
  readonly status = input<SessionStatus>();
  readonly customerType = input<CustomerType>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly statuses = STATUSES;
  protected readonly customerTypes = CUSTOMER_TYPES;
  protected readonly columns = [
    'ticket',
    'plate',
    'type',
    'checkIn',
    'checkOut',
    'duration',
    'fee',
    'status',
  ];
  protected readonly tone = statusTone;

  protected readonly range = computed(() => {
    const to = this.toDate() || todayInVietnam();
    return { from: this.fromDate() || addDays(to, -6), to };
  });

  protected readonly data = resource({
    params: () => ({
      FromDate: this.range().from,
      ToDate: this.range().to,
      Plate: this.plate() || undefined,
      Status: this.status() || undefined,
      CustomerType: this.customerType() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchParkingSessions, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected open(session: SessionListItem): void {
    this.dialog.open(SessionDetailDialog, {
      data: session.sessionId,
      width: '640px',
      maxWidth: '95vw',
    });
  }
}

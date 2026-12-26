import { OpenDatePicker } from '../../shared/ui/date-picker-open';
import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getMyParkingSessions } from '../../api/functions';
import {
  DurationPipe,
  MoneyPipe,
  PlatePipe,
  VnDateTimePipe,
} from '../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../shared/ui/list-query';
import { ListStatus } from '../../shared/ui/list-status';
import { statusTone } from '../../shared/ui/status-tone';

/** Lịch sử gửi xe của khách, lọc theo ngày; bộ lọc/trang nằm trên URL. */
@Component({
  selector: 'sps-portal-sessions-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    OpenDatePicker,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    TranslocoDirective,
    DurationPipe,
    MoneyPipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <h1 class="title">{{ t('portal.nav.sessions') }}</h1>
      <div class="sps-filters">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.from') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="fromDate() ?? ''"
            (change)="query.update({ fromDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.to') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="toDate() ?? ''"
            (change)="query.update({ toDate: $any($event.target).value })"
          />
        </mat-form-field>
      </div>
      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.hasValue() && data.value().items.length === 0"
      />
      @if (data.hasValue()) {
        @let page = data.value();
        <ul class="list">
          @for (s of page.items; track s.sessionId) {
            <li class="sps-card">
              <div class="row">
                <strong>{{ s.licensePlate | plate }}</strong>
                <span class="sps-chip" [class]="tone(s.status)">{{
                  t('enums.SessionStatus.' + s.status)
                }}</span>
              </div>
              <div class="row sps-muted">
                <span>{{ s.checkInTime | vnDateTime }}</span>
                @if (s.checkOutTime) {
                  <span>→ {{ s.checkOutTime | vnDateTime }}</span>
                }
                <span>({{ s.checkInTime | duration: s.checkOutTime }})</span>
              </div>
              <div class="row">
                <span class="sps-mono small">{{ s.ticketCode }}</span>
                <span class="fee">
                  {{ s.isMonthlyPass ? t('lookup.monthlyPass') : (s.totalFee | money) }}
                </span>
              </div>
            </li>
          }
        </ul>
        <mat-paginator
          [length]="page.totalCount"
          [pageIndex]="page.page - 1"
          [pageSize]="page.pageSize"
          [hidePageSize]="true"
          (page)="changePage($event)"
        />
      }
    </ng-container>
  `,
  styles: `
    .title {
      font-size: 1.4rem;
      margin: 4px 0 8px;
    }
    .list {
      list-style: none;
      padding: 0;
      display: grid;
      gap: 8px;
    }
    .row {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 4px 12px;
      margin: 2px 0;
    }
    .small {
      font-size: 0.85rem;
    }
    .fee {
      font-weight: 600;
    }
  `,
})
export class PortalSessionsPage {
  private readonly api = inject(Api);
  protected readonly query = injectListQuery();

  readonly fromDate = input<string>();
  readonly toDate = input<string>();
  readonly page = input<string>();

  protected readonly tone = statusTone;
  protected readonly data = resource({
    params: () => ({
      FromDate: this.fromDate() || undefined,
      ToDate: this.toDate() || undefined,
      Page: toNumber(this.page()),
      PageSize: 20,
    }),
    loader: ({ params }) => this.api.invoke(getMyParkingSessions, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1 }, false);
  }
}

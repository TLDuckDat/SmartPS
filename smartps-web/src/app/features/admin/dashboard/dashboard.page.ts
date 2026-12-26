import { ChangeDetectionStrategy, Component, effect, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getDashboard } from '../../../api/functions';
import { OverviewDailyRevenuePoint, OverviewHourlyPoint } from '../../../api/models';
import { SessionStore } from '../../../core/auth/session.store';
import { RealtimeService } from '../../../core/realtime/realtime.service';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { ExchangeRates } from '../../../shared/format/exchange-rates';
import { formatShortMoney } from '../../../shared/format/format';
import {
  DurationPipe,
  MoneyPipe,
  PlatePipe,
  VnDatePipe,
  VnDateTimePipe,
} from '../../../shared/format/format.pipes';
import { SpsIcon } from '../../../shared/ui/icon';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

/** Tổng quan vận hành trong ngày (giờ Việt Nam) – đồng bộ sức chứa khả dụng và biểu đồ xu hướng với Desktop. */
@Component({
  selector: 'sps-dashboard-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    MatTableModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    DurationPipe,
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    ListStatus,
    SpsIcon,
  ],
  template: `
    <ng-container *transloco="let t; currentLang as lang">
      <header class="sps-page-header">
        <div>
          <h1>{{ t('admin.dashboard.title') }}</h1>
          <span class="sps-muted">{{
            t('admin.dashboard.welcome', { name: staff()?.fullName })
          }}</span>
        </div>
        <div class="head-actions">
          @if (realtime.connected()) {
            <span class="live-pill">
              <i class="live-dot" aria-hidden="true"></i>
              {{ t('admin.dashboard.realtimeLive') }}
            </span>
          }
          <button
            mat-stroked-button
            type="button"
            class="refresh-btn"
            (click)="data.reload()"
            [attr.aria-label]="t('admin.dashboard.refresh')"
          >
            <sps-icon name="refresh" [size]="16" />
          </button>
        </div>
      </header>

      <sps-list-status [loading]="data.isLoading()" [error]="data.error()" />

      @if (data.value(); as d) {
        <!-- Lưới 6 thẻ KPI cân đối: 3 cột × 2 hàng trên desktop, 2 cột tablet, 1 cột mobile -->
        <section class="kpi-grid" aria-label="KPI">
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.occupancy') }}</div>
              <span class="tile-icon"><sps-icon name="chart" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.occupancyPercent }}%</div>
            <div class="sub">
              {{ d.overview.occupiedNow }} / {{ d.overview.totalSlots }}
              @if (d.overview.maintenanceSlots > 0) {
                · {{ t('admin.dashboard.maintenanceCount', { count: d.overview.maintenanceSlots }) }}
              }
            </div>
          </div>
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.available') }}</div>
              <span class="tile-icon ok"><sps-icon name="parking" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.availableSlots }}</div>
            <div class="sub">{{ t('admin.dashboard.usableCapacity', { total: d.overview.totalSlots }) }}</div>
          </div>
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.checkIns') }}</div>
              <span class="tile-icon slate"><sps-icon name="arrow-right" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.todayCheckIns }}</div>
          </div>
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.checkOuts') }}</div>
              <span class="tile-icon slate"><sps-icon name="arrow-left" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.todayCheckOuts }}</div>
          </div>
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.revenue') }}</div>
              <span class="tile-icon ok"><sps-icon name="wallet" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.todayNetRevenue | money }}</div>
          </div>
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.parkedNow') }}</div>
              <span class="tile-icon"><sps-icon name="car" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.occupiedNow }}</div>
            <div class="sub">
              {{ t('admin.dashboard.residents') }} {{ d.overview.parkedResidents }} ·
              {{ t('admin.dashboard.monthlyPass') }} {{ d.overview.parkedMonthlyPass }} ·
              {{ t('admin.dashboard.visitors') }} {{ d.overview.parkedVisitors }}
            </div>
          </div>
        </section>

        <!-- Biểu đồ xu hướng: Lưu lượng vào/ra theo giờ hôm nay & Doanh thu 7 ngày gần nhất -->
        <section class="charts-grid">
          <div class="chart-card">
            <div class="chart-head">
              <h2>{{ t('admin.dashboard.hourlyTraffic') }}</h2>
              <div class="legend">
                <span><i class="dot in"></i>{{ t('admin.dashboard.checkInsShort') }}</span>
                <span><i class="dot out"></i>{{ t('admin.dashboard.checkOutsShort') }}</span>
              </div>
            </div>
            @if (d.hourlyTrafficToday?.length) {
              <div class="hourly-bars" role="img" [attr.aria-label]="t('admin.dashboard.hourlyTraffic')">
                @for (p of d.hourlyTrafficToday; track p.hour) {
                  <div
                    class="h-col"
                    [title]="p.hour + 'h: ' + p.checkIns + ' / ' + p.checkOuts"
                  >
                    <div class="h-pair">
                      <span
                        class="bar in"
                        [style.height.%]="barPct(p.checkIns, maxHourly(d.hourlyTrafficToday!))"
                      ></span>
                      <span
                        class="bar out"
                        [style.height.%]="barPct(p.checkOuts, maxHourly(d.hourlyTrafficToday!))"
                      ></span>
                    </div>
                    <span class="h-lbl">{{ p.hour % 3 === 0 ? p.hour + 'h' : '' }}</span>
                  </div>
                }
              </div>
            } @else {
              <p class="sps-muted">{{ t('common.noData') }}</p>
            }
          </div>

          <div class="chart-card">
            <div class="chart-head">
              <h2>{{ t('admin.dashboard.revenue7Days') }}</h2>
            </div>
            @if (d.revenueLast7Days?.length) {
              <div class="rev-bars" role="img" [attr.aria-label]="t('admin.dashboard.revenue7Days')">
                @for (r of d.revenueLast7Days; track r.dateVn) {
                  <div class="r-col" [title]="(r.dateVn | vnDate) + ': ' + (r.netRevenue | money)">
                    <span class="r-val">{{ shortMoney(r.netRevenue, lang) }}</span>
                    <div class="r-track">
                      <span
                        class="bar rev"
                        [style.height.%]="barPct(r.netRevenue, maxRevenue(d.revenueLast7Days!))"
                      ></span>
                    </div>
                    <span class="r-lbl">{{ shortDate(r.dateVn, lang) }}</span>
                  </div>
                }
              </div>
            } @else {
              <p class="sps-muted">{{ t('common.noData') }}</p>
            }
          </div>
        </section>

        <!-- Vé tháng sắp hết hạn trong 7 ngày & Xe theo loại -->
        <section class="charts-grid">
          <div class="chart-card">
            <div class="chart-head">
              <h2>
                {{ t('admin.dashboard.expiringTickets7Days') }}
                <span class="badge">{{ d.expiringTickets7Days?.length ?? 0 }}</span>
              </h2>
              <a routerLink="/admin/tickets" class="view-all">{{ t('admin.dashboard.manageTickets') }}</a>
            </div>
            @if (d.expiringTickets7Days?.length) {
              <ul class="expiring-list">
                @for (tk of d.expiringTickets7Days; track tk.ticketId) {
                  <li>
                    <div class="exp-main">
                      <strong>{{ tk.customerName }}</strong>
                      <span class="sps-mono">{{ tk.licensePlate | plate }}</span>
                      @if (tk.apartmentCode) {
                        <span class="sps-muted">· {{ tk.apartmentCode }}</span>
                      }
                    </div>
                    <div class="exp-meta">
                      <span class="sps-chip" [class]="tk.daysRemaining <= 3 ? 'danger' : 'warn'">
                        {{ tk.endDate | vnDate }} ({{ t('admin.dashboard.daysLeft', { days: tk.daysRemaining }) }})
                      </span>
                    </div>
                  </li>
                }
              </ul>
            } @else {
              <p class="sps-muted">{{ t('admin.dashboard.noExpiringTickets') }}</p>
            }
          </div>

          @if (d.overview.parkedByVehicleType.length) {
            <div class="chart-card">
              <div class="chart-head">
                <h2>{{ t('admin.dashboard.byVehicleType') }}</h2>
              </div>
              <div class="type-list">
                @for (row of d.overview.parkedByVehicleType; track row.vehicleTypeId) {
                  <div class="type-row">
                    <span>{{ row.name | catalogName }}</span>
                    <div class="type-bar-wrap">
                      <span
                        class="type-bar"
                        [style.width.%]="barPct(row.count, d.overview.occupiedNow || 1)"
                      ></span>
                    </div>
                    <strong>{{ row.count }}</strong>
                  </div>
                }
              </div>
            </div>
          }
        </section>

        <!-- Cảnh báo vận hành: Xe gửi quá 48 giờ & Ca trực cần kiểm tra -->
        <section class="charts-grid">
          <div class="chart-card">
            <div class="chart-head">
              <h2>
                {{ t('admin.dashboard.overdueSessions48h') }}
                <span class="badge" [class.alert]="d.overdueSessions48h.length > 0">{{
                  d.overdueSessions48h.length
                }}</span>
              </h2>
              <a routerLink="/admin/sessions" class="view-all">{{ t('admin.dashboard.manageSessions') }}</a>
            </div>
            @if (d.overdueSessions48h.length) {
              <ul class="expiring-list">
                @for (ov of d.overdueSessions48h; track ov.sessionId) {
                  <li>
                    <div class="exp-main">
                      <strong class="sps-mono">{{ ov.licensePlate | plate }}</strong>
                      <span>{{ ov.vehicleTypeName | catalogName }}</span>
                      @if (ov.slotCode) {
                        <span class="sps-muted">· {{ ov.slotCode }}</span>
                      }
                    </div>
                    <div class="exp-meta">
                      <span class="sps-chip bad">
                        {{ t('admin.dashboard.hoursParked', { hours: ov.hoursParked }) }}
                      </span>
                    </div>
                  </li>
                }
              </ul>
            } @else {
              <p class="sps-muted">{{ t('admin.dashboard.noOverdueSessions') }}</p>
            }
          </div>

          <div class="chart-card">
            <div class="chart-head">
              <h2>
                {{ t('admin.dashboard.shiftAlerts') }}
                <span class="badge" [class.alert]="d.shiftDiscrepancies.length > 0">{{
                  d.shiftDiscrepancies.length
                }}</span>
              </h2>
              <a routerLink="/admin/shifts" class="view-all">{{ t('admin.dashboard.manageShifts') }}</a>
            </div>
            @if (d.shiftDiscrepancies.length) {
              <ul class="expiring-list">
                @for (sh of d.shiftDiscrepancies; track sh.shiftId) {
                  <li>
                    <div class="exp-main">
                      <strong class="sps-mono">{{ sh.shiftCode }}</strong>
                      <span>{{ sh.openedBy }}</span>
                    </div>
                    <div class="exp-meta">
                      @if (sh.hoursOpen !== null && sh.hoursOpen !== undefined) {
                        <span class="sps-chip warn">
                          {{ t('admin.dashboard.shiftOpenLong', { hours: sh.hoursOpen }) }}
                        </span>
                      } @else if (sh.difference !== null && sh.difference !== undefined) {
                        <span class="sps-chip bad sps-tabular">
                          {{ sh.difference | money }}
                        </span>
                      }
                    </div>
                  </li>
                }
              </ul>
            } @else {
              <p class="sps-muted">{{ t('admin.dashboard.noShiftAlerts') }}</p>
            }
          </div>
        </section>

        <h2 class="sps-section">{{ t('admin.dashboard.recent') }}</h2>
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="d.recentSessions">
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
              <td mat-cell *matCellDef="let s" class="sps-tabular">
                {{ s.checkInTime | vnDateTime }}
              </td>
            </ng-container>
            <ng-container matColumnDef="duration">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.duration') }}</th>
              <td mat-cell *matCellDef="let s" class="sps-tabular">
                {{ s.checkInTime | duration: s.checkOutTime }}
              </td>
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
            <tr mat-row *matRowDef="let row; columns: columns"></tr>
          </table>
        </div>
      }
    </ng-container>
  `,
  styles: `
    .kpi-grid {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 16px;
      margin-bottom: 20px;
    }
    .charts-grid {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 16px;
      margin-bottom: 20px;
    }
    .chart-card {
      background: var(--sps-surface-elevated);
      border: 1px solid var(--sps-border);
      border-radius: var(--sps-radius);
      padding: 18px 20px;
    }
    .chart-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      margin-bottom: 14px;
      h2 {
        margin: 0;
        font-size: 1rem;
        font-weight: 700;
        color: var(--sps-ink);
        display: inline-flex;
        align-items: center;
        gap: 8px;
      }
    }
    .badge {
      background: #fef3c7;
      color: #92400e;
      font-size: 0.78rem;
      padding: 2px 8px;
      border-radius: 999px;
    }
    .view-all {
      font-size: 0.85rem;
      font-weight: 600;
      color: var(--sps-brand);
      text-decoration: none;
      min-height: 40px;
      display: inline-flex;
      align-items: center;
    }
    .legend {
      display: inline-flex;
      gap: 12px;
      font-size: 0.78rem;
      color: var(--sps-text-secondary);
      span { display: inline-flex; align-items: center; gap: 5px; }
    }
    .dot {
      width: 8px;
      height: 8px;
      border-radius: 50%;
      display: inline-block;
      &.in { background: #e8735a; }
      &.out { background: #8e4479; }
    }
    .hourly-bars {
      display: grid;
      grid-template-columns: repeat(24, minmax(0, 1fr));
      gap: 3px;
      height: 150px;
      align-items: end;
    }
    .h-col {
      display: flex;
      flex-direction: column;
      align-items: center;
      height: 100%;
    }
    .h-pair {
      flex: 1;
      width: 100%;
      display: flex;
      align-items: flex-end;
      justify-content: center;
      gap: 1px;
    }
    .bar {
      width: 45%;
      min-height: 2px;
      border-radius: 2px 2px 0 0;
      &.in { background: #e8735a; }
      &.out { background: #8e4479; }
      &.rev { width: 100%; max-width: 32px; background: linear-gradient(180deg, #e8735a, #f0a63a); border-radius: 6px 6px 0 0; }
    }
    .h-lbl, .r-lbl {
      font-size: 0.7rem;
      color: var(--sps-text-secondary);
      margin-top: 6px;
      height: 14px;
    }
    .rev-bars {
      display: grid;
      grid-template-columns: repeat(7, minmax(0, 1fr));
      gap: 8px;
      height: 150px;
      align-items: end;
    }
    .r-col {
      display: flex;
      flex-direction: column;
      align-items: center;
      height: 100%;
    }
    .r-val {
      font-size: 0.7rem;
      color: var(--sps-text-secondary);
      margin-bottom: 4px;
      white-space: nowrap;
    }
    .r-track {
      flex: 1;
      width: 100%;
      display: flex;
      align-items: flex-end;
      justify-content: center;
    }
    .expiring-list {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: 10px;
      li {
        display: flex;
        flex-wrap: wrap;
        justify-content: space-between;
        align-items: center;
        gap: 8px;
        padding-bottom: 8px;
        border-bottom: 1px solid var(--sps-border);
        &:last-child { border-bottom: 0; padding-bottom: 0; }
      }
    }
    .exp-main {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
      font-size: 0.88rem;
    }
    .type-list {
      display: flex;
      flex-direction: column;
      gap: 12px;
    }
    .type-row {
      display: grid;
      grid-template-columns: 120px 1fr 40px;
      align-items: center;
      gap: 10px;
      font-size: 0.88rem;
      strong { text-align: right; }
    }
    .type-bar-wrap {
      height: 10px;
      background: var(--sps-surface);
      border-radius: 999px;
      overflow: hidden;
    }
    .type-bar {
      display: block;
      height: 100%;
      background: #e8735a;
      border-radius: 999px;
    }
    .head-actions {
      display: inline-flex;
      align-items: center;
      gap: 10px;
    }
    .live-pill {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 5px 11px;
      border-radius: 9999px;
      background: var(--sps-success-bg);
      border: 1px solid var(--sps-success-border);
      color: var(--sps-success-text);
      font-size: 0.78rem;
      font-weight: 600;
    }
    .live-dot {
      width: 7px;
      height: 7px;
      border-radius: 50%;
      background: var(--sps-success);
    }
    .refresh-btn {
      min-width: 40px;
      height: 38px;
      padding: 0 10px;
    }
    .badge.alert {
      background: var(--sps-danger-bg);
      color: var(--sps-danger-text);
    }
    @media (max-width: 960px) {
      .kpi-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .charts-grid { grid-template-columns: 1fr; }
    }
    @media (max-width: 600px) {
      .kpi-grid { grid-template-columns: 1fr; }
    }
  `,
})
export class DashboardPage {
  private readonly api = inject(Api);
  protected readonly realtime = inject(RealtimeService);
  private readonly rates = inject(ExchangeRates);

  protected readonly staff = inject(SessionStore).staff;
  protected readonly columns = ['plate', 'type', 'checkIn', 'duration', 'fee', 'status'];
  protected readonly tone = statusTone;
  protected readonly data = resource({ loader: () => this.api.invoke(getDashboard) });

  constructor() {
    effect(() => {
      if (this.realtime.parkingVersion() > 0) {
        this.data.reload();
      }
    });
  }

  protected maxHourly(points: readonly OverviewHourlyPoint[]): number {
    return Math.max(1, ...points.map((p) => Math.max(p.checkIns, p.checkOuts)));
  }

  protected maxRevenue(points: readonly OverviewDailyRevenuePoint[]): number {
    return Math.max(1, ...points.map((p) => p.netRevenue));
  }

  protected barPct(value: number, max: number): number {
    if (value <= 0 || max <= 0) return 0;
    return Math.max(4, Math.round((value / max) * 100));
  }

  protected shortDate(isoDate: string, lang: string): string {
    const parts = isoDate.split('-');
    if (parts.length !== 3) return isoDate;
    return lang === 'ja' ? `${parts[1]}/${parts[2]}` : `${parts[2]}/${parts[1]}`;
  }

  protected shortMoney(value: number, lang: string): string {
    return formatShortMoney(value, lang, this.rates.vndPer());
  }
}

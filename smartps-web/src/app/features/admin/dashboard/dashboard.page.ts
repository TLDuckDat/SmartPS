import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getDashboard } from '../../../api/functions';
import { SessionStore } from '../../../core/auth/session.store';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { DurationPipe, MoneyPipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { SpsIcon } from '../../../shared/ui/icon';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

/** Tổng quan vận hành trong ngày (giờ Việt Nam) – cùng số liệu với màn Tổng quan của desktop. */
@Component({
  selector: 'sps-dashboard-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatTableModule,
    TranslocoDirective,
    CatalogNamePipe,
    DurationPipe,
    MoneyPipe,
    VnDateTimePipe,
    ListStatus,
    SpsIcon,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.dashboard.title') }}</h1>
        <span class="sps-muted">{{
          t('admin.dashboard.welcome', { name: staff()?.fullName })
        }}</span>
      </header>

      <sps-list-status [loading]="data.isLoading()" [error]="data.error()" />

      @if (data.value(); as d) {
        <section class="sps-tiles" aria-label="KPI">
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.occupancy') }}</div>
              <span class="tile-icon"><sps-icon name="chart" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.occupancyPercent }}%</div>
            <div class="sub">{{ d.overview.occupiedNow }} / {{ d.overview.totalSlots }}</div>
          </div>
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('admin.dashboard.available') }}</div>
              <span class="tile-icon ok"><sps-icon name="parking" [size]="18" /></span>
            </div>
            <div class="value">{{ d.overview.availableSlots }}</div>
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

        @if (d.overview.parkedByVehicleType.length) {
          <h2 class="sps-section">{{ t('admin.dashboard.byVehicleType') }}</h2>
          <section class="sps-tiles">
            @for (row of d.overview.parkedByVehicleType; track row.vehicleTypeId) {
              <div class="sps-tile">
                <div class="label">{{ row.name | catalogName }}</div>
                <div class="value">{{ row.count }}</div>
              </div>
            }
          </section>
        }

        <h2 class="sps-section">{{ t('admin.dashboard.recent') }}</h2>
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="d.recentSessions">
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let s" class="sps-mono">{{ s.licensePlate }}</td>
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
})
export class DashboardPage {
  private readonly api = inject(Api);

  protected readonly staff = inject(SessionStore).staff;
  protected readonly columns = ['plate', 'type', 'checkIn', 'duration', 'fee', 'status'];
  protected readonly tone = statusTone;
  protected readonly data = resource({ loader: () => this.api.invoke(getDashboard) });
}

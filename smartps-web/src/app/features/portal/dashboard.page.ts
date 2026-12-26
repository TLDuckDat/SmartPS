import { ExitTicketPanel } from '../exit-ticket';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  resource,
  signal,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getPortalAvailability, getPortalDashboard } from '../../api/functions';
import { ZoneAvailability } from '../../api/models';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import { PlatePipe, VnDateTimePipe } from '../../shared/format/format.pipes';
import { SpsIcon, SpsIconName } from '../../shared/ui/icon';
import { ListStatus } from '../../shared/ui/list-status';
import { TicketCard } from './ticket-card';

type ZoneState = 'open' | 'low' | 'full';

/**
 * Dashboard Cư dân / Khách hàng sau khi đăng nhập:
 * - Thẻ KPI tổng quan (Chỗ trống toàn bãi, Vé còn hiệu lực, Sắp hết hạn, Xe trong bãi)
 * - Bảng kiểm tra Chỗ trống hiện tại theo khu vực theo thời gian thực (lọc từng khu + Làm mới)
 * - Xe đang trong bãi và danh sách Vé tháng
 */
@Component({
  selector: 'sps-portal-dashboard-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    ExitTicketPanel,
    MatButtonModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    VnDateTimePipe,
    ListStatus,
    TicketCard,
    SpsIcon,
  ],
  template: `
    <ng-container *transloco="let t">
      <sps-list-status [loading]="data.isLoading()" [error]="data.error()" />
      @if (data.hasValue()) {
        @let d = data.value();
        <header class="dash-head">
          <div>
            <h1 class="title">{{ t('portal.dashboard.hello', { name: d.profile.displayName }) }}</h1>
            <p class="dash-sub">{{ t('portal.dashboard.subtitle') }}</p>
          </div>
          <div class="dash-actions">
            <button
              mat-stroked-button
              type="button"
              (click)="refreshAll()"
              [disabled]="availability.isLoading() || data.isLoading()"
            >
              <span class="sps-btn-row">
                <sps-icon name="refresh" [size]="15" />
                <span>{{ t('portal.dashboard.refresh') }}</span>
              </span>
            </button>
            <a mat-flat-button routerLink="/portal/registrations/new">
              <span class="sps-btn-row">
                <sps-icon name="ticket" [size]="16" />
                <span>{{ t('portal.dashboard.quickApply') }}</span>
              </span>
            </a>
          </div>
        </header>

        @if (!d.profile.isLinked) {
          <section class="sps-card link-prompt">
            <h2>{{ t('portal.dashboard.linkTitle') }}</h2>
            <p>{{ t('portal.dashboard.linkIntro') }}</p>
            <div class="prompt-actions">
              <a mat-stroked-button routerLink="/portal/registrations/new" class="new-customer">{{
                t('portal.dashboard.applyAsNew')
              }}</a>
              <a mat-flat-button routerLink="/portal/account">{{
                t('portal.dashboard.linkAction')
              }}</a>
            </div>
          </section>
        }

        <section class="sps-tiles" [class.single-kpi]="!d.profile.isLinked" aria-label="KPI">
          <div class="sps-tile">
            <div class="tile-top">
              <div class="label">{{ t('portal.dashboard.totalAvailable') }}</div>
              <span class="tile-icon" [class]="summary().state === 'open' ? 'ok' : summary().state === 'low' ? 'warn' : 'bad'">
                <sps-icon name="parking" [size]="18" />
              </span>
            </div>
            <div class="value">
              @if (availability.hasValue()) {
                {{ summary().available }}
                <span class="kpi-denom">/ {{ summary().total }}</span>
              } @else {
                —
              }
            </div>
            @if (availability.hasValue()) {
              <div class="sub">{{ t('home.zoneStatus.' + summary().state) }}</div>
            }
          </div>

          @if (d.profile.isLinked) {
            <div class="sps-tile">
              <div class="tile-top">
                <div class="label">{{ t('portal.dashboard.activeTickets') }}</div>
                <span class="tile-icon ok"><sps-icon name="ticket" [size]="18" /></span>
              </div>
              <div class="value">{{ d.activeTickets }}</div>
            </div>
            <div class="sps-tile">
              <div class="tile-top">
                <div class="label">{{ t('portal.dashboard.expiringTickets') }}</div>
                <span
                  class="tile-icon"
                  [class.warn]="d.expiringTickets > 0"
                  [class.slate]="d.expiringTickets === 0"
                >
                  <sps-icon name="alert" [size]="18" />
                </span>
              </div>
              <div class="value" [class.warn-val]="d.expiringTickets > 0">
                {{ d.expiringTickets }}
              </div>
            </div>
            <div class="sps-tile">
              <div class="tile-top">
                <div class="label">{{ t('portal.dashboard.inLot') }}</div>
                <span class="tile-icon"><sps-icon name="car" [size]="18" /></span>
              </div>
              <div class="value">{{ d.vehiclesInLot.length }}</div>
            </div>
          }
        </section>

        <section class="avail-section" aria-labelledby="portal-availability-heading">
          <div class="section-row">
            <div>
              <h2 id="portal-availability-heading" class="section-title">
                {{ t('home.availability') }}
              </h2>
              <p class="section-sub">{{ t('home.availabilitySubtitle') }}</p>
            </div>
            <span class="sps-chip ok">
              <span class="dot" aria-hidden="true"></span>
              <span>{{ t('home.liveBadge') }}</span>
            </span>
          </div>

          <sps-list-status
            [loading]="availability.isLoading() && !availability.hasValue()"
            [error]="availability.error()"
            [empty]="availability.hasValue() && availability.value().length === 0"
          />

          @if (availability.hasValue() && availability.value().length > 0) {
            <div class="zone-tabs" role="tablist" [attr.aria-label]="t('home.availability')">
              <button
                type="button"
                role="tab"
                class="tab-pill"
                [class.active]="selectedZone() === null"
                [attr.aria-selected]="selectedZone() === null"
                (click)="selectedZone.set(null)"
              >
                {{ t('home.allZones') }}
              </button>
              @for (zone of availability.value(); track zone.zoneName) {
                <button
                  type="button"
                  role="tab"
                  class="tab-pill"
                  [class.active]="selectedZone() === zone.zoneName"
                  [attr.aria-selected]="selectedZone() === zone.zoneName"
                  (click)="selectedZone.set(zone.zoneName)"
                >
                  {{ zone.zoneName | catalogName }}
                </button>
              }
            </div>

            <div class="avail-shell">
              <div class="zones-grid">
                @for (zone of filteredZones(); track zone.zoneName) {
                  @let state = zoneState(zone);
                  <article class="sps-card zone-card">
                    <div class="zone-top">
                      <div class="zone-id">
                        <span class="sps-icon-badge" [class]="state">
                          <sps-icon [name]="vehicleIcon(zone.vehicleTypeName)" [size]="20" />
                        </span>
                        <div>
                          <h3 class="zone-name">{{ zone.zoneName | catalogName }}</h3>
                          <p class="zone-meta">
                            {{
                              zone.vehicleTypeName
                                ? (zone.vehicleTypeName | catalogName)
                                : t('home.allVehicles')
                            }}
                            ·
                            {{ t('enums.ZoneAudience.' + zone.audience) }}
                          </p>
                        </div>
                      </div>
                      <span class="sps-chip" [class]="chipTone(state)">
                        {{ t('home.zoneStatus.' + state) }}
                      </span>
                    </div>

                    <div class="zone-nums sps-tabular">
                      <span class="avail-num" [class.full]="zone.available === 0">{{
                        zone.available
                      }}</span>
                      <span class="total-num">/ {{ zone.total }}</span>
                      <span class="avail-label">{{
                        t('home.spacesAvailable', { count: zone.available })
                      }}</span>
                    </div>

                    <div class="sps-progress-track">
                      <div
                        class="sps-progress-fill"
                        [class]="state"
                        [style.width.%]="availablePercent(zone)"
                      ></div>
                    </div>
                  </article>
                }
              </div>
            </div>
          }
        </section>

        @if (d.profile.isLinked) {
          @if (d.vehiclesInLot.length > 0) {
            <h2 class="sps-section">{{ t('portal.dashboard.inLot') }}</h2>
            <ul class="in-lot">
              @for (s of d.vehiclesInLot; track s.sessionId) {
                <li class="sps-card">
                  <strong class="sps-mono">{{ s.licensePlate | plate }}</strong>
                  <span class="sps-muted sps-tabular">
                    {{ t('portal.dashboard.since', { time: (s.checkInTime | vnDateTime) }) }}
                  </span>
                  <sps-exit-ticket [id]="s.sessionId" [monthly]="s.isMonthlyPass" [locked]="s.locked ?? false"/>
                  @if (s.slotCode) {
                    <span class="sps-chip brand sps-mono">{{ s.slotCode }}</span>
                  }
                </li>
              }
            </ul>
          }

          <h2 class="sps-section">{{ t('portal.nav.tickets') }}</h2>
          @if (d.tickets.length === 0) {
            <p class="sps-muted">{{ t('portal.tickets.none') }}</p>
          }
          <div class="tickets">
            @for (ticket of d.tickets; track ticket.ticketId) {
              <sps-ticket-card [ticket]="ticket" />
            }
          </div>
        }
      }
    </ng-container>
  `,
  styles: `
    /* Máy tính bảng: 4 ô xếp 2x2, tránh hàng 3 + 1 */
    @media (min-width: 601px) and (max-width: 940px) {
      .sps-tiles:not(.single-kpi) {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }
    .dash-head {
      display: flex;
      flex-wrap: wrap;
      align-items: flex-start;
      justify-content: space-between;
      gap: 14px;
      margin-bottom: 20px;
    }
    .title {
      font-size: 1.55rem;
      font-weight: 700;
      margin: 0 0 4px;
    }
    .dash-sub,
    .section-sub {
      margin: 0;
      font-size: 0.92rem;
      color: var(--sps-text-secondary);
    }
    .dash-actions,
    .prompt-actions {
      display: flex;
      flex-wrap: wrap;
      gap: 10px;
    }
    .link-prompt {
      margin-bottom: 20px;
      border-color: var(--sps-brand-border);
      background: linear-gradient(135deg, #ffffff 0%, #fff4ed 100%);
      h2 {
        margin: 0 0 8px;
        font-size: 1.12rem;
        font-weight: 700;
      }
      p {
        line-height: 1.6;
        color: var(--sps-text-secondary);
        margin: 0 0 16px;
        max-width: 680px;
      }
    }
    .kpi-denom {
      font-size: 1rem;
      font-weight: 500;
      color: var(--sps-text-secondary);
    }
    .single-kpi {
      grid-template-columns: minmax(0, 320px);
    }
    .warn-val,
    .full {
      color: var(--sps-danger-text);
    }
    .warn-val {
      color: var(--sps-warn-text);
    }
    .avail-section {
      margin-top: 24px;
    }
    .section-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      margin-bottom: 14px;
    }
    .section-title {
      margin: 0 0 2px;
      font-size: 1.2rem;
      font-weight: 700;
    }
    .dot {
      width: 7px;
      height: 7px;
      border-radius: 9999px;
      background: var(--sps-success);
    }
    .zone-tabs {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      margin-bottom: 14px;
    }
    .tab-pill {
      font-family: inherit;
      cursor: pointer;
      border: 1px solid var(--sps-border);
      background: #ffffff;
      color: var(--sps-ink);
      padding: 7px 15px;
      border-radius: 9999px;
      font-size: 0.85rem;
      font-weight: 600;
      &.active {
        background: var(--sps-brand);
        border-color: var(--sps-brand);
        color: #ffffff;
      }
      &:hover:not(.active) {
        border-color: var(--sps-ink);
      }
    }
    .avail-shell {
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      border-radius: 24px;
      padding: 18px;
    }
    .zones-grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
      gap: 16px;
    }
    .zone-card {
      display: flex;
      flex-direction: column;
      gap: 14px;
      height: 100%;
    }
    .zone-top,
    .zone-id,
    .zone-nums {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .zone-top {
      justify-content: space-between;
      align-items: flex-start;
    }
    .zone-name {
      margin: 0;
      font-size: 0.98rem;
      font-weight: 700;
    }
    .zone-meta,
    .avail-label {
      margin: 2px 0 0;
      font-size: 0.8rem;
      color: var(--sps-text-secondary);
    }
    .zone-nums {
      margin-top: auto;
      align-items: baseline;
      gap: 6px;
    }
    .avail-num {
      font-size: 1.9rem;
      font-weight: 700;
      line-height: 1;
    }
    .total-num {
      color: var(--sps-text-secondary);
    }
    .avail-label {
      margin: 0 0 0 auto;
    }
    .in-lot {
      list-style: none;
      padding: 0;
      margin: 0;
      display: grid;
      gap: 10px;
      li {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: 8px 14px;
      }
    }
    .tickets {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
      gap: 16px;
    }
  `,
})
export class PortalDashboardPage {
  private readonly api = inject(Api);
  protected readonly data = resource({ loader: () => this.api.invoke(getPortalDashboard) });
  protected readonly availability = resource({
    loader: () => this.api.invoke(getPortalAvailability),
  });
  protected readonly selectedZone = signal<string | null>(null);

  protected readonly filteredZones = computed(() => {
    const zones = this.availability.value() ?? [];
    const selected = this.selectedZone();
    return selected ? zones.filter((z) => z.zoneName === selected) : zones;
  });

  protected readonly summary = computed(() => {
    const zones = this.availability.value() ?? [];
    const total = zones.reduce((acc, z) => acc + z.total, 0);
    const available = zones.reduce((acc, z) => acc + z.available, 0);
    const state: ZoneState =
      available <= 0 ? 'full' : total > 0 && available / total <= 0.25 ? 'low' : 'open';
    return { total, available, state };
  });

  protected refreshAll(): void {
    this.data.reload();
    this.availability.reload();
  }

  protected zoneState(zone: ZoneAvailability): ZoneState {
    if (zone.available <= 0) {
      return 'full';
    }
    if (zone.total > 0 && zone.available / zone.total <= 0.25) {
      return 'low';
    }
    return 'open';
  }

  protected chipTone(state: ZoneState): string {
    return state === 'open' ? 'ok' : state === 'low' ? 'warn' : 'bad';
  }

  protected availablePercent(zone: ZoneAvailability): number {
    if (zone.total <= 0) {
      return 0;
    }
    return Math.min(100, Math.max(0, Math.round((zone.available / zone.total) * 100)));
  }

  protected vehicleIcon(name: string | null | undefined): SpsIconName {
    const lower = (name ?? '').toLowerCase();
    if (lower.includes('ô tô') || lower.includes('oto') || lower.includes('car') || lower.includes('車')) {
      return 'car';
    }
    if (lower.includes('máy') || lower.includes('moto') || lower.includes('バイク')) {
      return 'motorbike';
    }
    if (lower.includes('đạp') || lower.includes('điện') || lower.includes('bike') || lower.includes('自転車')) {
      return 'bike';
    }
    return 'parking';
  }
}

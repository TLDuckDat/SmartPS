import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getPortalDashboard } from '../../api/functions';
import { VnDateTimePipe } from '../../shared/format/format.pipes';
import { ListStatus } from '../../shared/ui/list-status';
import { TicketCard } from './ticket-card';

/** Tổng quan của khách: lời nhắc liên kết hồ sơ, số vé còn hiệu lực/sắp hết hạn, xe đang trong bãi. */
@Component({
  selector: 'sps-portal-dashboard-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    RouterLink,
    TranslocoDirective,
    VnDateTimePipe,
    ListStatus,
    TicketCard,
  ],
  template: `
    <ng-container *transloco="let t">
      <sps-list-status [loading]="data.isLoading()" [error]="data.error()" />
      @if (data.hasValue()) {
        @let d = data.value();
        <h1 class="title">{{ t('portal.dashboard.hello', { name: d.profile.displayName }) }}</h1>

        @if (!d.profile.isLinked) {
          <section class="sps-card link-prompt">
            <h2>{{ t('portal.dashboard.linkTitle') }}</h2>
            <p>{{ t('portal.dashboard.linkIntro') }}</p>
            <a mat-stroked-button routerLink="/portal/registrations/new" class="new-customer">{{
              t('portal.dashboard.applyAsNew')
            }}</a>
            <a mat-flat-button routerLink="/portal/account">{{
              t('portal.dashboard.linkAction')
            }}</a>
          </section>
        } @else {
          <div class="sps-tiles">
            <div class="sps-tile">
              <div class="label">{{ t('portal.dashboard.activeTickets') }}</div>
              <div class="value">{{ d.activeTickets }}</div>
            </div>
            <div class="sps-tile">
              <div class="label">{{ t('portal.dashboard.expiringTickets') }}</div>
              <div class="value" [class.warn]="d.expiringTickets > 0">{{ d.expiringTickets }}</div>
            </div>
            <div class="sps-tile">
              <div class="label">{{ t('portal.dashboard.inLot') }}</div>
              <div class="value">{{ d.vehiclesInLot.length }}</div>
            </div>
          </div>

          @if (d.vehiclesInLot.length > 0) {
            <h2 class="sps-section">{{ t('portal.dashboard.inLot') }}</h2>
            <ul class="in-lot">
              @for (s of d.vehiclesInLot; track s.sessionId) {
                <li class="sps-card">
                  <strong>{{ s.licensePlate }}</strong>
                  <span class="sps-muted">
                    {{ t('portal.dashboard.since', { time: (s.checkInTime | vnDateTime) }) }}
                  </span>
                  @if (s.slotCode) {
                    <span class="sps-chip">{{ s.slotCode }}</span>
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
    .title {
      font-size: 1.4rem;
      margin: 4px 0 16px;
    }
    .link-prompt h2 {
      margin: 0 0 8px;
      font-size: 1.1rem;
    }
    .new-customer {
      margin: 0 8px 8px 0;
    }
    .link-prompt p {
      line-height: 1.5;
    }
    .warn {
      color: var(--sps-brand-strong);
    }
    .in-lot {
      list-style: none;
      padding: 0;
      margin: 0;
      display: grid;
      gap: 8px;
      li {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: 8px 12px;
      }
    }
    .tickets {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(280px, 1fr));
      gap: 12px;
    }
  `,
})
export class PortalDashboardPage {
  private readonly api = inject(Api);
  protected readonly data = resource({ loader: () => this.api.invoke(getPortalDashboard) });
}

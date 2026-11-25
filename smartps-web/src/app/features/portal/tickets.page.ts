import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getMyMonthlyTickets } from '../../api/functions';
import { ListStatus } from '../../shared/ui/list-status';
import { TicketCard } from './ticket-card';

/** Tất cả vé tháng của khách (kể cả đã hết hạn/huỷ) kèm lịch sử từng vé. */
@Component({
  selector: 'sps-portal-tickets-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslocoDirective, ListStatus, TicketCard],
  template: `
    <ng-container *transloco="let t">
      <h1 class="title">{{ t('portal.nav.tickets') }}</h1>
      <p class="sps-muted">{{ t('portal.tickets.counterNote') }}</p>
      <sps-list-status
        [loading]="tickets.isLoading()"
        [error]="tickets.error()"
        [empty]="tickets.hasValue() && tickets.value().length === 0"
      />
      @if (tickets.hasValue()) {
        <div class="tickets">
          @for (ticket of tickets.value(); track ticket.ticketId) {
            <sps-ticket-card [ticket]="ticket" [withHistory]="true" />
          }
        </div>
      }
    </ng-container>
  `,
  styles: `
    .title {
      font-size: 1.4rem;
      margin: 4px 0 8px;
    }
    .tickets {
      display: grid;
      gap: 12px;
    }
  `,
})
export class PortalTicketsPage {
  private readonly api = inject(Api);
  protected readonly tickets = resource({ loader: () => this.api.invoke(getMyMonthlyTickets) });
}

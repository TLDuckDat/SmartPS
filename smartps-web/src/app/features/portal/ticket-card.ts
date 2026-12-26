import { ChangeDetectionStrategy, Component, inject, input, resource, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getMyMonthlyTicketHistory } from '../../api/functions';
import { TicketListItem } from '../../api/models';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import {
  ConvertedHintPipe,
  MoneyPipe,
  PlatePipe,
  VnDatePipe,
  VnDateTimePipe,
} from '../../shared/format/format.pipes';
import { ListStatus } from '../../shared/ui/list-status';
import { statusTone } from '../../shared/ui/status-tone';

/** Thẻ vé tháng của khách; lịch sử (cấp, gia hạn, đổi biển số…) chỉ tải khi mở. */
@Component({
  selector: 'sps-ticket-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    ConvertedHintPipe,
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <article *transloco="let t" class="sps-card">
      <header class="head">
        <div>
          <div class="code sps-mono">{{ ticket().ticketCode }}</div>
          <div class="plate">
            {{ ticket().licensePlate | plate }} · {{ ticket().vehicleTypeName | catalogName }}
          </div>
        </div>
        <span class="sps-chip" [class]="tone(ticket().status)">
          {{ t('enums.MonthlyTicketStatus.' + ticket().status) }}
        </span>
      </header>
      <dl>
        <dt>{{ t('portal.tickets.period') }}</dt>
        <dd class="sps-tabular">{{ ticket().startDate | vnDate }} – {{ ticket().endDate | vnDate }}</dd>
        <dt>{{ t('portal.tickets.package') }}</dt>
        <dd class="sps-tabular">
          {{ t('portal.tickets.months', { count: ticket().durationMonths }) }} ·
          {{ ticket().monthlyPrice | money: 'VND'
          }}<span class="sps-muted">{{ ticket().monthlyPrice | convertedHint }}</span>
        </dd>
      </dl>
      @if (withHistory() && (ticket().status === 'Active' || ticket().status === 'Expired')) {
        <a
          mat-stroked-button
          routerLink="/portal/registrations/new"
          [queryParams]="{ type: 'Renew', ticket: ticket().ticketCode }"
          class="renew"
          >{{ t('portal.tickets.renew') }}</a
        >
      }
      @if (withHistory()) {
        <button mat-button type="button" (click)="open.set(!open())" [attr.aria-expanded]="open()">
          {{ open() ? t('portal.tickets.hideHistory') : t('portal.tickets.showHistory') }}
        </button>
        @if (open()) {
          <sps-list-status
            [loading]="history.isLoading()"
            [error]="history.error()"
            [empty]="history.hasValue() && history.value().length === 0"
          />
          @if (history.hasValue()) {
            <ul class="history">
              @for (h of history.value(); track h.historyId) {
                <li>
                  <span class="when">{{ h.createdAt | vnDateTime }}</span>
                  <span>{{ t('enums.TicketHistoryAction.' + h.action) }}</span>
                  @if (h.newEndDate) {
                    <span class="sps-muted">→ {{ h.newEndDate | vnDate }}</span>
                  }
                  @if (h.newLicensePlate) {
                    <span class="sps-muted">→ {{ h.newLicensePlate | plate }}</span>
                  }
                  @if (h.amount > 0) {
                    <span class="amount">{{ h.amount | money }}</span>
                  }
                </li>
              }
            </ul>
          }
        }
      }
    </article>
  `,
  styles: `
    .head {
      display: flex;
      justify-content: space-between;
      align-items: flex-start;
      gap: 8px;
    }
    .code {
      font-weight: 700;
      color: var(--sps-ink);
    }
    .plate {
      font-size: 0.88rem;
      color: var(--sps-text-secondary);
      margin-top: 2px;
    }
    dl {
      display: grid;
      grid-template-columns: auto 1fr;
      gap: 6px 14px;
      margin: 14px 0 8px;
      padding-top: 12px;
      border-top: 1px solid var(--sps-border);
      font-size: 0.9rem;
    }
    dt {
      color: var(--sps-text-secondary);
    }
    dd {
      margin: 0;
      font-weight: 500;
      color: var(--sps-ink);
    }
    .history {
      list-style: none;
      padding: 0;
      margin: 4px 0 0;
      li {
        display: flex;
        flex-wrap: wrap;
        gap: 4px 10px;
        padding: 6px 0;
        border-top: 1px solid var(--sps-border);
        font-size: 0.9rem;
      }
    }
    .renew {
      margin-right: 8px;
    }
    .when {
      opacity: 0.75;
    }
    .amount {
      margin-left: auto;
      font-weight: 600;
    }
  `,
})
export class TicketCard {
  private readonly api = inject(Api);

  readonly ticket = input.required<TicketListItem>();
  readonly withHistory = input(false);

  protected readonly open = signal(false);
  protected readonly tone = statusTone;
  protected readonly history = resource({
    params: () => (this.open() ? { ticketCode: this.ticket().ticketCode } : undefined),
    loader: ({ params }) => this.api.invoke(getMyMonthlyTicketHistory, params),
  });
}

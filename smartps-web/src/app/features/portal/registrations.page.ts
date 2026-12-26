import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getMyRegistrations } from '../../api/functions';
import { MoneyDuePipe, PlatePipe, VnDateTimePipe } from '../../shared/format/format.pipes';
import { ListStatus } from '../../shared/ui/list-status';
import { statusTone } from '../../shared/ui/status-tone';

/** Đơn đăng ký/gia hạn vé tháng của khách (mới nhất trước). */
@Component({
  selector: 'sps-portal-registrations-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    RouterLink,
    TranslocoDirective,
    MoneyDuePipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <div class="sps-page-header">
        <h1>{{ t('portal.nav.registrations') }}</h1>
        <a mat-flat-button routerLink="new">{{ t('portal.registrations.new') }}</a>
      </div>
      <p class="sps-muted">{{ t('portal.registrations.intro') }}</p>
      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.hasValue() && data.value().length === 0"
      />
      @if (data.hasValue()) {
        <ul class="list">
          @for (r of data.value(); track r.requestCode) {
            <li>
              <a class="sps-card item" [routerLink]="r.requestCode">
                <div class="row">
                  <strong class="sps-mono">{{ r.requestCode }}</strong>
                  <span class="sps-chip" [class]="tone(r.status)">{{
                    t('enums.RegistrationStatus.' + r.status)
                  }}</span>
                </div>
                <div class="row sps-muted">
                  <span>{{ t('enums.RegistrationType.' + r.type) }} · {{ r.licensePlate | plate }}</span>
                  <span>{{ r.submittedAt | vnDateTime }}</span>
                </div>
                @if (r.quotedAmount > 0) {
                  <div class="row">
                    <span>{{ t('portal.tickets.months', { count: r.durationMonths }) }}</span>
                    <strong>{{ r.quotedAmount | moneyDue }} · {{ r.appliedPercent }}%</strong>
                    @if (r.isWaitlisted) {
                      <strong>Chờ suất</strong>
                    }
                  </div>
                }
              </a>
            </li>
          }
        </ul>
      }
    </ng-container>
  `,
  styles: `
    .list {
      list-style: none;
      padding: 0;
      display: grid;
      gap: 8px;
    }
    .item {
      display: grid;
      gap: 4px;
      color: inherit;
      text-decoration: none;
    }
    .item:hover {
      border-color: var(--sps-brand);
    }
    .row {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 4px 12px;
    }
  `,
})
export class PortalRegistrationsPage {
  private readonly api = inject(Api);
  protected readonly tone = statusTone;
  protected readonly data = resource({ loader: () => this.api.invoke(getMyRegistrations) });
}

import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getAvailability, getPublicPricing } from '../../api/functions';
import { SessionStore } from '../../core/auth/session.store';
import { MoneyPipe } from '../../shared/format/format.pipes';
import { ListStatus } from '../../shared/ui/list-status';

/** Trang chủ công khai: giới thiệu, chỗ trống theo khu và bảng giá hiện hành (PLAN.md 3.7). */
@Component({
  selector: 'sps-home-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, RouterLink, TranslocoDirective, MoneyPipe, ListStatus],
  template: `
    <main *transloco="let t" class="page">
      <section class="hero">
        <h1>{{ t('home.title') }}</h1>
        <p>{{ t('home.subtitle') }}</p>
        <div class="actions">
          @if (session.isCustomer()) {
            <a mat-flat-button routerLink="/portal">{{ t('public.nav.portal') }}</a>
          } @else {
            <a mat-flat-button routerLink="/register">{{ t('home.register') }}</a>
          }
          <a mat-stroked-button routerLink="/lookup">{{ t('home.lookup') }}</a>
        </div>
      </section>

      <section aria-labelledby="availability-heading">
        <h2 id="availability-heading" class="sps-section">{{ t('home.availability') }}</h2>
        <sps-list-status
          [loading]="availability.isLoading()"
          [error]="availability.error()"
          [empty]="availability.hasValue() && availability.value().length === 0"
        />
        @if (availability.hasValue()) {
          <div class="sps-tiles">
            @for (zone of availability.value(); track zone.zoneName) {
              <div class="sps-tile">
                <div class="label">{{ zone.zoneName }}</div>
                <div class="value" [class.full]="zone.available === 0">
                  {{ zone.available }}<span class="total"> / {{ zone.total }}</span>
                </div>
                <div class="sub">
                  {{ zone.vehicleTypeName ?? t('home.allVehicles') }} ·
                  {{ t('enums.ZoneAudience.' + zone.audience) }}
                </div>
              </div>
            }
          </div>
        }
      </section>

      <section aria-labelledby="pricing-heading">
        <h2 id="pricing-heading" class="sps-section">{{ t('home.pricing') }}</h2>
        <sps-list-status
          [loading]="pricing.isLoading()"
          [error]="pricing.error()"
          [empty]="pricing.hasValue() && pricing.value().length === 0"
        />
        @if (pricing.hasValue()) {
          <div class="prices">
            @for (price of pricing.value(); track price.vehicleTypeId) {
              <article class="sps-card">
                <h3>{{ price.vehicleTypeName }}</h3>
                <dl>
                  <dt>{{ t('home.price.block4h') }}</dt>
                  <dd>{{ price.block4hPrice | money }}</dd>
                  <dt>{{ t('home.price.daily') }}</dt>
                  <dd>{{ price.dailyPrice | money }}</dd>
                  <dt>{{ t('home.price.overnight') }}</dt>
                  <dd>{{ price.overnightSurcharge | money }}</dd>
                  <dt>{{ t('home.price.monthly1') }}</dt>
                  <dd>{{ price.monthly1Price | money }}</dd>
                  <dt>{{ t('home.price.monthly3') }}</dt>
                  <dd>{{ price.monthly3Price | money }}</dd>
                  <dt>{{ t('home.price.monthly6') }}</dt>
                  <dd>{{ price.monthly6Price | money }}</dd>
                </dl>
                @if (price.gracePeriodMinutes > 0) {
                  <p class="sps-muted grace">
                    {{ t('home.price.grace', { minutes: price.gracePeriodMinutes }) }}
                  </p>
                }
              </article>
            }
          </div>
        }
      </section>
    </main>
  `,
  styles: `
    .page {
      width: 100%;
      max-width: 1080px;
      margin: 0 auto;
      padding: var(--sps-space);
    }
    .hero {
      text-align: center;
      padding: 6vh 0 3vh;
    }
    h1 {
      font-size: clamp(1.5rem, 4vw, 2.25rem);
      margin: 0 0 12px;
    }
    .hero p {
      line-height: 1.6;
      margin: 0 auto 20px;
      max-width: 640px;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      justify-content: center;
      gap: 12px;
    }
    /* Màu riêng (không dùng opacity) để đủ tương phản WCAG AA cả khi số chỗ trống tô đỏ */
    .total {
      font-size: 1rem;
      font-weight: 400;
      color: #5c4d5e;
    }
    .full {
      color: var(--sps-danger);
    }
    .prices {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
      gap: 12px;
    }
    h3 {
      margin: 0 0 8px;
      font-size: 1.05rem;
    }
    dl {
      display: grid;
      grid-template-columns: 1fr auto;
      gap: 6px 12px;
      margin: 0;
    }
    dd {
      margin: 0;
      text-align: right;
      font-weight: 600;
    }
    .grace {
      margin: 10px 0 0;
      font-size: 0.85rem;
    }
  `,
})
export class HomePage {
  private readonly api = inject(Api);
  protected readonly session = inject(SessionStore);

  protected readonly availability = resource({ loader: () => this.api.invoke(getAvailability) });
  protected readonly pricing = resource({ loader: () => this.api.invoke(getPublicPricing) });
}

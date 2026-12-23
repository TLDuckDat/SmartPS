import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  linkedSignal,
  resource,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getPublicPricing } from '../../api/functions';
import { SessionStore } from '../../core/auth/session.store';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import { DisplayCurrency, defaultCurrencyForLang } from '../../shared/format/format';
import { MoneyPipe } from '../../shared/format/format.pipes';
import { ExchangeRateNote } from '../../shared/ui/exchange-rate-note';
import { SpsIcon, SpsIconName } from '../../shared/ui/icon';
import { ListStatus } from '../../shared/ui/list-status';

interface ShowcaseItem {
  readonly id: string;
  readonly tab: string;
  readonly icon: SpsIconName;
  readonly title: string;
  readonly desc: string;
  readonly points: readonly string[];
}

/**
 * Trang chủ công khai (giới thiệu giải pháp, bảng giá và đăng ký):
 * Không hiển thị dữ liệu chỗ trống nội bộ – cư dân kiểm tra chỗ trống sau khi đăng nhập tại /portal/dashboard.
 */
@Component({
  selector: 'sps-home-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyPipe,
    ExchangeRateNote,
    ListStatus,
    SpsIcon,
  ],
  template: `
    <main *transloco="let t" class="home">
      <section class="sps-hero">
        <div class="sps-container hero-inner">
          <div class="hero-top">
            <div class="sps-live-badge">
              <sps-icon name="sparkles" [size]="14" />
              <span>{{ t('home.platformBadge') }}</span>
            </div>
          </div>

          <div class="hero-bottom">
            <h1>{{ t('home.title') }}</h1>
            <p class="hero-sub">{{ t('home.subtitle') }}</p>
            <div class="hero-actions">
              @if (session.isCustomer()) {
                <a mat-flat-button routerLink="/portal" class="btn-lg">
                  <span class="sps-btn-row">
                    <span>{{ t('public.nav.portal') }}</span>
                    <sps-icon name="arrow-right" [size]="17" />
                  </span>
                </a>
              } @else {
                <a mat-flat-button routerLink="/register" class="btn-lg">
                  <span class="sps-btn-row">
                    <span>{{ t('home.register') }}</span>
                    <sps-icon name="arrow-right" [size]="17" />
                  </span>
                </a>
              }
              <a routerLink="/lookup" class="sps-pill-link ghost">
                <sps-icon name="search" [size]="17" />
                <span>{{ t('home.lookup') }}</span>
              </a>
            </div>
          </div>
        </div>

        <div class="hero-notch" aria-hidden="true">
          <span class="sps-eyebrow">{{ t('home.welcomeTab') }}</span>
        </div>
      </section>

      <section class="band" aria-labelledby="showcase-heading">
        <div class="sps-container">
          <div class="center-head">
            <h2 id="showcase-heading">{{ t('home.showcaseHeading') }}</h2>
            <p>{{ t('home.showcaseSubtitle') }}</p>
          </div>

          @if (showcaseItems().length > 0) {
            <div class="zone-tabs" role="tablist" [attr.aria-label]="t('home.showcaseHeading')">
              @for (item of showcaseItems(); track item.id) {
                <button
                  type="button"
                  role="tab"
                  class="tab-pill"
                  [class.active]="activeItem().id === item.id"
                  [attr.aria-selected]="activeItem().id === item.id"
                  (click)="selectedTab.set(item.id)"
                >
                  {{ item.tab }}
                </button>
              }
            </div>

            @let current = activeItem();
            <div class="showcase-shell">
              <div class="showcase-split">
                <div class="showcase-copy">
                  <span class="sps-icon-badge">
                    <sps-icon [name]="current.icon" [size]="22" />
                  </span>
                  <h3>{{ current.title }}</h3>
                  <p>{{ current.desc }}</p>
                  <div class="hero-actions">
                    <a
                      mat-flat-button
                      [routerLink]="session.isCustomer() ? '/portal' : '/register'"
                      class="btn-md"
                    >
                      {{ session.isCustomer() ? t('public.nav.portal') : t('home.register') }}
                    </a>
                    <a mat-stroked-button routerLink="/services" class="btn-md">
                      {{ t('home.showcaseCta') }}
                    </a>
                  </div>
                </div>

                <div class="sps-card showcase-points">
                  <ul>
                    @for (pt of current.points; track pt) {
                      <li>
                        <sps-icon name="check-circle" [size]="18" class="pt-icon" />
                        <span>{{ pt }}</span>
                      </li>
                    }
                  </ul>
                </div>
              </div>
            </div>
          }
        </div>
      </section>

      <section class="band" aria-labelledby="bento-heading">
        <div class="sps-container">
          <div class="sps-dark-bento">
            <div>
              <span class="bento-eyebrow">{{ t('home.platformBadge') }}</span>
              <h2 id="bento-heading">{{ t('home.bentoTitle') }}</h2>
              <p>{{ t('home.bentoDesc') }}</p>
              <div class="hero-actions">
                <a
                  mat-flat-button
                  [routerLink]="session.isCustomer() ? '/portal' : '/register'"
                  class="btn-lg"
                >
                  {{ session.isCustomer() ? t('public.nav.portal') : t('home.register') }}
                </a>
                <a routerLink="/lookup" class="sps-pill-link orange-outline">
                  <span>{{ t('home.lookup') }}</span>
                  <sps-icon name="arrow-right" [size]="16" />
                </a>
              </div>
            </div>

            <div class="sps-bento-grid sps-tabular">
              <div class="sps-bento-tile orange">
                <span class="cap">{{ t('home.bentoCap1Label') }}</span>
                <span class="big">{{ t('home.bentoCap1Value') }}</span>
              </div>
              <div class="sps-bento-tile white">
                <span class="cap">{{ t('home.bentoCap2Label') }}</span>
                <span class="big">{{ t('home.bentoCap2Value') }}</span>
              </div>
              <div class="sps-bento-tile slate">
                <span class="cap">{{ t('home.bentoCap3Label') }}</span>
                <span class="big">{{ t('home.bentoCap3Value') }}</span>
              </div>
              <div class="sps-bento-tile cbc">
                <span class="cap">{{ t('home.bentoCap4Label') }}</span>
                <span class="big">{{ t('home.bentoCap4Value') }}</span>
              </div>
            </div>
          </div>
        </div>
      </section>

      <section class="band" aria-labelledby="pricing-heading">
        <div class="sps-container">
          <div class="sps-pricing-top">
            <div class="left-head">
              <span class="sps-eyebrow">{{ t('app.tagline') }}</span>
              <h2 id="pricing-heading">{{ t('home.pricing') }}</h2>
              <p>{{ t('home.pricingSubtitle') }}</p>
            </div>
            <div
              class="sps-curr-switch"
              role="radiogroup"
              [attr.aria-label]="t('home.price.currencyLabel')"
            >
              @for (code of currencies; track code) {
                <button
                  type="button"
                  role="radio"
                  class="sps-curr-btn"
                  [class.active]="currency() === code"
                  [attr.aria-checked]="currency() === code"
                  (click)="currency.set(code)"
                >
                  {{ code }}
                </button>
              }
            </div>
          </div>
          <sps-list-status
            [loading]="pricing.isLoading()"
            [error]="pricing.error()"
            [empty]="pricing.hasValue() && pricing.value().length === 0"
          />
          @if (pricing.hasValue()) {
            <div class="prices-grid">
              @for (price of pricing.value(); track price.vehicleTypeId) {
                <article class="price-card">
                  <header class="price-head">
                    <div class="zone-id">
                      <span class="sps-icon-badge">
                        <sps-icon [name]="vehicleIcon(price.vehicleTypeName)" [size]="20" />
                      </span>
                      <h3>{{ price.vehicleTypeName | catalogName }}</h3>
                    </div>
                    @if (price.gracePeriodMinutes > 0) {
                      <span class="sps-chip ok">
                        {{ t('home.price.grace', { minutes: price.gracePeriodMinutes }) }}
                      </span>
                    }
                  </header>

                  <div class="price-panel">
                    <div class="price-group">{{ t('home.price.groupHourly') }}</div>
                    <dl class="price-list">
                      <dt>{{ t('home.price.block4h') }}</dt>
                      <dd [class.free]="price.block4hPrice === 0" [title]="price.block4hPrice | money: 'VND'">
                        {{ price.block4hPrice | money: currency() }}
                      </dd>
                      <dt>{{ t('home.price.daily') }}</dt>
                      <dd [class.free]="price.dailyPrice === 0" [title]="price.dailyPrice | money: 'VND'">
                        {{ price.dailyPrice | money: currency() }}
                      </dd>
                      <dt>{{ t('home.price.overnight') }}</dt>
                      <dd
                        [class.free]="price.overnightSurcharge === 0"
                        [title]="price.overnightSurcharge | money: 'VND'"
                      >
                        {{ price.overnightSurcharge | money: currency() }}
                      </dd>
                    </dl>

                    <hr class="divider" />

                    <div class="price-group">{{ t('home.price.groupMonthly') }}</div>
                    <dl class="price-list">
                      <dt>{{ t('home.price.monthly1') }}</dt>
                      <dd
                        [class.free]="price.monthly1Price === 0"
                        [title]="price.monthly1Price | money: 'VND'"
                      >
                        {{ price.monthly1Price | money: currency() }}
                      </dd>
                      <dt>{{ t('home.price.monthly3') }}</dt>
                      <dd
                        [class.free]="price.monthly3Price === 0"
                        [title]="price.monthly3Price | money: 'VND'"
                      >
                        {{ price.monthly3Price | money: currency() }}
                      </dd>
                      <dt class="best-row">
                        <span>{{ t('home.price.monthly6') }}</span>
                        @if (price.monthly6Price > 0) {
                          <span class="save-tag">{{ t('home.price.saveBadge') }}</span>
                        }
                      </dt>
                      <dd
                        class="best-val"
                        [class.free]="price.monthly6Price === 0"
                        [title]="price.monthly6Price | money: 'VND'"
                      >
                        {{ price.monthly6Price | money: currency() }}
                      </dd>
                    </dl>
                  </div>
                </article>
              }
            </div>
            <sps-exchange-rate-note [currency]="currency()" />
          }
        </div>
      </section>

      <section class="band steps-band" aria-labelledby="steps-heading">
        <div class="sps-container">
          <div class="left-head">
            <span class="sps-eyebrow">01 · 02 · 03</span>
            <h2 id="steps-heading">{{ t('home.stepsHeading') }}</h2>
            <p>{{ t('home.stepsSubtitle') }}</p>
          </div>
          <ol class="sps-steps-grid">
            <li>
              <div class="step-pill">
                <span class="sps-tabular">01</span><sps-icon name="car" [size]="22" />
              </div>
              <h3>{{ t('home.steps.step1Title') }}</h3>
              <p>{{ t('home.steps.step1Desc') }}</p>
            </li>
            <li>
              <div class="step-pill">
                <span class="sps-tabular">02</span><sps-icon name="search" [size]="22" />
              </div>
              <h3>{{ t('home.steps.step2Title') }}</h3>
              <p>{{ t('home.steps.step2Desc') }}</p>
            </li>
            <li>
              <div class="step-pill">
                <span class="sps-tabular">03</span><sps-icon name="qr" [size]="22" />
              </div>
              <h3>{{ t('home.steps.step3Title') }}</h3>
              <p>{{ t('home.steps.step3Desc') }}</p>
            </li>
          </ol>
        </div>
      </section>

      <section class="sps-cta-band">
        <div class="sps-container cta-inner">
          <h2>{{ t('home.ctaTitle') }}</h2>
          <a
            [routerLink]="session.isCustomer() ? '/portal' : '/register'"
            class="sps-pill-link cta-white"
          >
            <span>{{ t('home.ctaAction') }}</span>
            <sps-icon name="arrow-right" [size]="18" />
          </a>
        </div>
      </section>
    </main>
  `,
  styles: `
    .hero-inner {
      display: flex;
      flex-direction: column;
      justify-content: flex-start;
      gap: 32px;
    }
    .hero-sub {
      margin: -8px 0 20px;
      max-width: 620px;
      font-size: clamp(1.05rem, 1.8vw, 1.28rem);
      line-height: 1.5;
      color: #e5e7eb;
    }
    .hero-actions {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 12px;
    }
    .btn-lg {
      height: 48px;
      padding: 0 26px;
      font-size: 0.96rem;
    }
    .btn-md {
      height: 44px;
      padding: 0 22px;
    }
    .hero-notch {
      position: absolute;
      left: 50%;
      bottom: 0;
      transform: translateX(-50%);
      background: #ffffff;
      padding: 13px 34px 8px;
      border-radius: 26px 26px 0 0;
      white-space: nowrap;
    }
    .band {
      padding: clamp(44px, 6vw, 76px) 0 0;
    }
    .center-head {
      text-align: center;
      max-width: 700px;
      margin: 0 auto 24px;
      h2 {
        margin: 0 0 10px;
        font-size: clamp(1.65rem, 3vw, 2.35rem);
        font-weight: 700;
      }
      p {
        margin: 0;
        color: var(--sps-text-secondary);
      }
    }
    .zone-tabs {
      display: flex;
      flex-wrap: wrap;
      justify-content: center;
      gap: 8px;
      margin-bottom: 24px;
    }
    .tab-pill {
      font-family: inherit;
      cursor: pointer;
      border: 1px solid var(--sps-border);
      background: #ffffff;
      color: var(--sps-ink);
      padding: 9px 18px;
      border-radius: 9999px;
      font-size: 0.88rem;
      font-weight: 600;
      transition: background-color 140ms ease, color 140ms ease, border-color 140ms ease;
      &.active {
        background: var(--sps-brand);
        border-color: var(--sps-brand);
        color: #ffffff;
      }
      &:hover:not(.active) {
        border-color: var(--sps-ink);
      }
    }
    .showcase-shell {
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      border-radius: var(--sps-radius-lg);
      padding: clamp(22px, 3.5vw, 40px);
    }
    .showcase-split {
      display: grid;
      grid-template-columns: minmax(0, 1.05fr) minmax(0, 0.95fr);
      gap: 28px;
      align-items: center;
    }
    .showcase-copy {
      h3 {
        margin: 16px 0 10px;
        font-size: clamp(1.3rem, 2.2vw, 1.7rem);
        line-height: 1.25;
      }
      p {
        margin: 0 0 24px;
        color: var(--sps-text-secondary);
        line-height: 1.65;
      }
    }
    .showcase-points {
      padding: 24px;
      ul {
        list-style: none;
        margin: 0;
        padding: 0;
        display: grid;
        gap: 16px;
      }
      li {
        display: flex;
        align-items: flex-start;
        gap: 12px;
        font-size: 0.94rem;
        line-height: 1.55;
        color: var(--sps-ink);
      }
    }
    .pt-icon {
      color: var(--sps-orange);
      margin-top: 2px;
    }
    .prices-grid {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 20px;
    }
    .zone-id,
    .best-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 2px 10px;
    }
    .price-head h3 {
      margin: 0;
      font-size: 1.05rem;
      font-weight: 700;
    }
    @media (max-width: 480px) {
      .sps-bento-tile .big {
        font-size: 1.6rem;
      }
    }
    .bento-eyebrow {
      font-size: 0.78rem;
      font-weight: 700;
      letter-spacing: 0.1em;
      text-transform: uppercase;
      color: #ff7a42;
    }
    .left-head {
      margin-bottom: 24px;
      h2 {
        margin: 6px 0 6px;
        font-size: clamp(1.6rem, 2.8vw, 2.2rem);
        font-weight: 700;
      }
      p {
        margin: 0;
        color: var(--sps-text-secondary);
      }
    }
    .price-card {
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      border-radius: 28px;
      padding: 20px;
      display: flex;
      flex-direction: column;
      gap: 14px;
    }
    .price-head {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 10px;
    }
    .price-panel {
      background: #ffffff;
      border: 1px solid var(--sps-border);
      border-radius: 20px;
      padding: 18px;
      flex: 1;
    }
    .price-group {
      font-size: 0.76rem;
      font-weight: 700;
      text-transform: uppercase;
      letter-spacing: 0.06em;
      color: var(--sps-text-secondary);
      margin-bottom: 10px;
    }
    .price-list {
      display: grid;
      grid-template-columns: 1fr auto;
      gap: 10px 14px;
      margin: 0;
      font-size: 0.92rem;
      dt {
        color: var(--sps-text-secondary);
      }
      dd {
        margin: 0;
        text-align: right;
        font-weight: 600;
        font-variant-numeric: tabular-nums;
      }
    }
    .free {
      color: var(--sps-text-secondary);
      font-weight: 500;
    }
    .divider {
      border: 0;
      border-top: 1px solid var(--sps-border);
      margin: 14px 0;
    }
    .save-tag {
      white-space: nowrap;
      padding: 2px 8px;
      border-radius: 9999px;
      font-size: 0.72rem;
      font-weight: 700;
      background: var(--sps-brand-tint);
      color: var(--sps-brand-strong);
    }
    .best-val {
      color: var(--sps-brand-strong);
    }
    .steps-band {
      padding-bottom: clamp(52px, 6vw, 84px);
    }
    .cta-inner {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 24px;
    }
    @media (max-width: 960px) {
      .showcase-split,
      .prices-grid {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class HomePage {
  private readonly api = inject(Api);
  private readonly transloco = inject(TranslocoService);
  protected readonly session = inject(SessionStore);

  protected readonly currencies: readonly DisplayCurrency[] = ['VND', 'USD', 'JPY'];
  private readonly activeLang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });
  protected readonly currency = linkedSignal<DisplayCurrency>(() =>
    defaultCurrencyForLang(this.activeLang()),
  );
  protected readonly pricing = resource({ loader: () => this.api.invoke(getPublicPricing) });
  protected readonly showcaseItems = toSignal(
    this.transloco.selectTranslateObject<readonly ShowcaseItem[]>('home.showcaseItems'),
    { initialValue: [] },
  );
  protected readonly selectedTab = signal<string>('gate');

  protected readonly activeItem = computed(() => {
    const items = this.showcaseItems();
    return items.find((i) => i.id === this.selectedTab()) ?? items[0];
  });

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

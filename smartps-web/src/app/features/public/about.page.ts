import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { SpsIcon, SpsIconName } from '../../shared/ui/icon';

interface AboutMetric {
  readonly label: string;
  readonly value: string;
}

interface AboutValue {
  readonly icon: SpsIconName;
  readonly title: string;
  readonly desc: string;
}

interface AboutContent {
  readonly eyebrow: string;
  readonly title: string;
  readonly subtitle: string;
  readonly metrics: readonly AboutMetric[];
  readonly valuesHeading: string;
  readonly values: readonly AboutValue[];
  readonly ctaTitle: string;
  readonly ctaAction: string;
}

/** Trang Về chúng tôi – giới thiệu CBC SmartPS, giá trị cốt lõi và năng lực nền tảng. */
@Component({
  selector: 'sps-about-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, SpsIcon],
  template: `
    @if (content(); as c) {
      <main>
        <section class="sps-hero sub-hero">
          <div class="sps-container">
            <span class="hero-eyebrow">{{ c.eyebrow }}</span>
            <h1>{{ c.title }}</h1>
            <p class="lead">{{ c.subtitle }}</p>
          </div>
        </section>

        <section class="section">
          <div class="sps-container">
            <div class="metrics-row sps-tabular">
              @for (m of c.metrics; track m.label; let i = $index) {
                <div class="metric-tile" [class.accent]="i === 0" [class.dark]="i === 2">
                  <span class="m-label">{{ m.label }}</span>
                  <span class="m-val">{{ m.value }}</span>
                </div>
              }
            </div>
          </div>
        </section>

        <section class="section values-wrap">
          <div class="sps-container">
            <h2>{{ c.valuesHeading }}</h2>
            <div class="values-grid">
              @for (v of c.values; track v.title) {
                <article class="sps-card value-card">
                  <span class="sps-icon-badge"><sps-icon [name]="v.icon" [size]="20" /></span>
                  <h3>{{ v.title }}</h3>
                  <p>{{ v.desc }}</p>
                </article>
              }
            </div>
          </div>
        </section>

        <section class="sps-cta-band">
          <div class="sps-container cta-row">
            <h2>{{ c.ctaTitle }}</h2>
            <a routerLink="/services" class="sps-pill-link cta-white">
              <span>{{ c.ctaAction }}</span>
              <sps-icon name="arrow-right" [size]="18" />
            </a>
          </div>
        </section>
      </main>
    }
  `,
  styles: `
    .sub-hero {
      padding: clamp(104px, 11vw, 132px) 0 clamp(48px, 6vw, 76px);
      h1 {
        margin: 12px 0 16px;
        font-size: clamp(1.9rem, 4vw, 3.1rem);
      }
    }
    .hero-eyebrow {
      font-size: 0.78rem;
      font-weight: 700;
      letter-spacing: 0.1em;
      text-transform: uppercase;
      color: #ff7a42;
    }
    .lead {
      margin: 0;
      max-width: 640px;
      font-size: 1.08rem;
      line-height: 1.6;
      color: #e5e7eb;
    }
    .section {
      padding: clamp(44px, 6vw, 72px) 0 0;
      h2 {
        margin: 0 0 24px;
        font-size: clamp(1.5rem, 2.6vw, 2.1rem);
      }
    }
    .values-wrap {
      padding-bottom: clamp(52px, 6vw, 80px);
    }
    .metrics-row {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      gap: 16px;
    }
    .metric-tile {
      border-radius: 22px;
      padding: 24px;
      min-height: 150px;
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      &.accent {
        background: #ff5811;
        border-color: #ff5811;
        color: #090c12;
      }
      &.dark {
        background: #090c12;
        border-color: #090c12;
        color: #ffffff;
      }
    }
    .m-label {
      font-size: 0.76rem;
      font-weight: 700;
      letter-spacing: 0.08em;
      text-transform: uppercase;
      opacity: 0.85;
    }
    .m-val {
      align-self: flex-end;
      font-size: 2.3rem;
      font-weight: 700;
      line-height: 1;
    }
    .values-grid {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 20px;
    }
    .value-card {
      h3 {
        margin: 16px 0 8px;
        font-size: 1.08rem;
      }
      p {
        margin: 0;
        color: var(--sps-text-secondary);
        line-height: 1.65;
        font-size: 0.94rem;
      }
    }
    .cta-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 24px;
    }
    @media (max-width: 900px) {
      .metrics-row {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
      .values-grid {
        grid-template-columns: 1fr;
      }
    }
    @media (max-width: 480px) {
      .metric-tile {
        padding: 18px;
      }
      .m-val {
        font-size: 1.7rem;
      }
    }
  `,
})
export class AboutPage {
  private readonly transloco = inject(TranslocoService);
  protected readonly content = toSignal(
    this.transloco.selectTranslateObject<AboutContent>('public.about'),
  );
}

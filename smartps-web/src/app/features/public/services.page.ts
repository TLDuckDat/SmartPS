import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { SpsIcon, SpsIconName } from '../../shared/ui/icon';

interface ServiceItem {
  readonly icon: SpsIconName;
  readonly tag: string;
  readonly title: string;
  readonly desc: string;
}

interface SectorItem {
  readonly code: string;
  readonly title: string;
  readonly desc: string;
}

interface ServicesContent {
  readonly eyebrow: string;
  readonly title: string;
  readonly subtitle: string;
  readonly ctaPrimary: string;
  readonly ctaSecondary: string;
  readonly solutionsHeading: string;
  readonly sectorsHeading: string;
  readonly items: readonly ServiceItem[];
  readonly sectors: readonly SectorItem[];
}

/** Trang Dịch vụ & Giải pháp (tham khảo Smart Parking UK – Our System & Industries). */
@Component({
  selector: 'sps-services-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, RouterLink, SpsIcon],
  template: `
    @if (content(); as c) {
      <main>
        <section class="sps-hero sub-hero">
          <div class="sps-container">
            <span class="hero-eyebrow">{{ c.eyebrow }}</span>
            <h1>{{ c.title }}</h1>
            <p class="lead">{{ c.subtitle }}</p>
            <div class="actions">
              <a mat-flat-button routerLink="/register" class="btn-lg">
                <span class="sps-btn-row">
                  <span>{{ c.ctaPrimary }}</span>
                  <sps-icon name="arrow-right" [size]="17" />
                </span>
              </a>
              <a routerLink="/" fragment="pricing-heading" class="sps-pill-link ghost">
                <span>{{ c.ctaSecondary }}</span>
              </a>
            </div>
          </div>
        </section>

        <section class="section">
          <div class="sps-container">
            <h2>{{ c.solutionsHeading }}</h2>
            <div class="grid-2">
              @for (item of c.items; track item.title) {
                <article class="solution-card">
                  <div class="card-top">
                    <span class="sps-icon-badge"><sps-icon [name]="item.icon" [size]="20" /></span>
                    <span class="sps-chip brand">{{ item.tag }}</span>
                  </div>
                  <h3>{{ item.title }}</h3>
                  <p>{{ item.desc }}</p>
                </article>
              }
            </div>
          </div>
        </section>

        <section class="section sectors-wrap">
          <div class="sps-container">
            <h2>{{ c.sectorsHeading }}</h2>
            <div class="grid-4">
              @for (sector of c.sectors; track sector.code) {
                <article class="sps-card sector-card">
                  <span class="sector-code sps-tabular">{{ sector.code }}</span>
                  <h3>{{ sector.title }}</h3>
                  <p>{{ sector.desc }}</p>
                </article>
              }
            </div>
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
      margin: 0 0 28px;
      max-width: 640px;
      font-size: 1.08rem;
      line-height: 1.6;
      color: #e5e7eb;
    }
    .actions {
      display: flex;
      flex-wrap: wrap;
      gap: 12px;
    }
    .btn-lg {
      height: 48px;
      padding: 0 26px;
    }
    .section {
      padding: clamp(44px, 6vw, 72px) 0 0;
      h2 {
        margin: 0 0 24px;
        font-size: clamp(1.5rem, 2.6vw, 2.1rem);
      }
    }
    .sectors-wrap {
      padding-bottom: 88px;
    }
    .grid-2 {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 20px;
    }
    .grid-4 {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      gap: 18px;
    }
    .solution-card {
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      border-radius: 26px;
      padding: 24px;
      h3 {
        margin: 16px 0 8px;
        font-size: 1.12rem;
      }
      p {
        margin: 0;
        color: var(--sps-text-secondary);
        line-height: 1.65;
        font-size: 0.94rem;
      }
    }
    .card-top {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
    }
    .sector-card {
      h3 {
        margin: 14px 0 8px;
        font-size: 1.02rem;
      }
      p {
        margin: 0;
        font-size: 0.9rem;
        color: var(--sps-text-secondary);
        line-height: 1.6;
      }
    }
    .sector-code {
      display: inline-flex;
      padding: 4px 10px;
      border-radius: 9999px;
      background: #090c12;
      color: #ff7a42;
      font-size: 0.78rem;
      font-weight: 700;
    }
    @media (max-width: 960px) {
      .grid-2,
      .grid-4 {
        grid-template-columns: repeat(2, minmax(0, 1fr));
      }
    }
    @media (max-width: 600px) {
      .grid-2,
      .grid-4 {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class ServicesPage {
  private readonly transloco = inject(TranslocoService);
  protected readonly content = toSignal(
    this.transloco.selectTranslateObject<ServicesContent>('public.services'),
  );
}

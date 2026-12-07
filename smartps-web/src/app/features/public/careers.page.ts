import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoService } from '@jsverse/transloco';
import { SpsIcon, SpsIconName } from '../../shared/ui/icon';

interface CareerPerk {
  readonly icon: SpsIconName;
  readonly title: string;
  readonly desc: string;
}

interface JobOpening {
  readonly title: string;
  readonly dept: string;
  readonly location: string;
  readonly type: string;
  readonly summary: string;
}

interface CareersContent {
  readonly eyebrow: string;
  readonly title: string;
  readonly subtitle: string;
  readonly perksHeading: string;
  readonly perks: readonly CareerPerk[];
  readonly openingsHeading: string;
  readonly applyAction: string;
  readonly applyHint: string;
  readonly jobs: readonly JobOpening[];
}

/** Trang Tuyển dụng – văn hóa kỹ thuật và danh sách vị trí đang mở tại CBC SmartPS. */
@Component({
  selector: 'sps-careers-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, SpsIcon],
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
            <h2>{{ c.perksHeading }}</h2>
            <div class="perks-grid">
              @for (perk of c.perks; track perk.title) {
                <article class="sps-card perk-card">
                  <span class="sps-icon-badge"><sps-icon [name]="perk.icon" [size]="20" /></span>
                  <h3>{{ perk.title }}</h3>
                  <p>{{ perk.desc }}</p>
                </article>
              }
            </div>
          </div>
        </section>

        <section class="section jobs-wrap">
          <div class="sps-container">
            <h2>{{ c.openingsHeading }}</h2>
            <div class="jobs-list">
              @for (job of c.jobs; track job.title) {
                <article class="job-card">
                  <div class="job-body">
                    <div class="job-tags">
                      <span class="sps-chip brand">{{ job.dept }}</span>
                      <span class="sps-chip">{{ job.location }}</span>
                      <span class="sps-chip ok">{{ job.type }}</span>
                    </div>
                    <h3>{{ job.title }}</h3>
                    <p>{{ job.summary }}</p>
                  </div>
                  <button
                    mat-flat-button
                    type="button"
                    class="apply-btn"
                    (click)="appliedRole.set(job.title)"
                  >
                    {{ c.applyAction }}
                  </button>
                </article>
              }
            </div>

            @if (appliedRole(); as role) {
              <div class="apply-note" role="status">
                <strong>{{ role }}</strong> — {{ c.applyHint }}
              </div>
            }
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
    .jobs-wrap {
      padding-bottom: 88px;
    }
    .perks-grid {
      display: grid;
      grid-template-columns: repeat(3, minmax(0, 1fr));
      gap: 20px;
    }
    .perk-card {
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
    .jobs-list {
      display: grid;
      gap: 16px;
    }
    .job-card {
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      border-radius: 24px;
      padding: 24px;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 18px;
      h3 {
        margin: 10px 0 6px;
        font-size: 1.15rem;
      }
      p {
        margin: 0;
        max-width: 700px;
        color: var(--sps-text-secondary);
        font-size: 0.94rem;
        line-height: 1.6;
      }
    }
    .job-tags {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }
    .apply-btn {
      height: 44px;
      padding: 0 24px;
      white-space: nowrap;
    }
    .apply-note {
      margin-top: 20px;
      padding: 16px 20px;
      border-radius: 16px;
      background: var(--sps-brand-tint);
      border: 1px solid var(--sps-brand-border);
      color: var(--sps-ink);
      font-size: 0.94rem;
    }
    @media (max-width: 900px) {
      .perks-grid {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class CareersPage {
  private readonly transloco = inject(TranslocoService);
  protected readonly content = toSignal(
    this.transloco.selectTranslateObject<CareersContent>('public.careers'),
  );
  protected readonly appliedRole = signal<string | null>(null);
}

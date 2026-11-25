import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';
import { switchMap } from 'rxjs';

interface LegalSection {
  readonly heading: string;
  readonly paragraphs: readonly string[];
}

interface LegalDocument {
  readonly title: string;
  readonly updated: string;
  readonly sections: readonly LegalSection[];
}

/**
 * Chính sách quyền riêng tư / Điều khoản sử dụng (PLAN 3.8, NĐ 13/2023/NĐ-CP). Nội dung nằm trong file i18n
 * (legal.privacy / legal.terms) và hiển thị dạng văn bản thuần – không dùng innerHTML.
 */
@Component({
  selector: 'sps-legal-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (content(); as doc) {
      <main class="page">
        <h1>{{ doc.title }}</h1>
        <p class="sps-muted">{{ doc.updated }}</p>
        @for (section of doc.sections; track section.heading) {
          <section>
            <h2>{{ section.heading }}</h2>
            @for (p of section.paragraphs; track $index) {
              <p>{{ p }}</p>
            }
          </section>
        }
      </main>
    }
  `,
  styles: `
    .page {
      width: 100%;
      max-width: 760px;
      margin: 0 auto;
      padding: var(--sps-space);
      line-height: 1.65;
    }
    h1 {
      font-size: 1.6rem;
      margin-bottom: 4px;
    }
    h2 {
      font-size: 1.1rem;
      margin: 24px 0 8px;
    }
    p {
      margin: 0 0 10px;
    }
  `,
})
export class LegalPage {
  private readonly transloco = inject(TranslocoService);

  /** Từ route data: "privacy" hoặc "terms". */
  readonly document = input.required<'privacy' | 'terms'>();

  protected readonly content = toSignal(
    toObservable(this.document).pipe(
      switchMap((doc) => this.transloco.selectTranslateObject<LegalDocument>(`legal.${doc}`)),
    ),
  );
}

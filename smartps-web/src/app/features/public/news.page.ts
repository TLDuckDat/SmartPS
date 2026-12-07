import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoService } from '@jsverse/transloco';

interface NewsPost {
  readonly id: string;
  readonly category: string;
  readonly date: string;
  readonly title: string;
  readonly summary: string;
}

interface NewsContent {
  readonly eyebrow: string;
  readonly title: string;
  readonly subtitle: string;
  readonly allCategory: string;
  readonly readMore: string;
  readonly posts: readonly NewsPost[];
}

/** Trang Tin tức & Cập nhật sản phẩm có bộ lọc chuyên mục dạng pill. */
@Component({
  selector: 'sps-news-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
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

        <section class="news-section">
          <div class="sps-container">
            <div class="cat-tabs" role="tablist" [attr.aria-label]="c.eyebrow">
              <button
                type="button"
                role="tab"
                class="tab-pill"
                [class.active]="selectedCategory() === null"
                [attr.aria-selected]="selectedCategory() === null"
                (click)="selectedCategory.set(null)"
              >
                {{ c.allCategory }}
              </button>
              @for (cat of categories(); track cat) {
                <button
                  type="button"
                  role="tab"
                  class="tab-pill"
                  [class.active]="selectedCategory() === cat"
                  [attr.aria-selected]="selectedCategory() === cat"
                  (click)="selectedCategory.set(cat)"
                >
                  {{ cat }}
                </button>
              }
            </div>

            <div class="posts-grid">
              @for (post of visiblePosts(); track post.id) {
                <article class="post-card">
                  <div class="post-meta">
                    <span class="sps-chip brand">{{ post.category }}</span>
                    <time class="post-date sps-tabular">{{ post.date }}</time>
                  </div>
                  <h2>{{ post.title }}</h2>
                  <p>{{ post.summary }}</p>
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
      margin: 0;
      max-width: 640px;
      font-size: 1.08rem;
      line-height: 1.6;
      color: #e5e7eb;
    }
    .news-section {
      padding: clamp(36px, 5vw, 60px) 0 88px;
    }
    .cat-tabs {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
      margin-bottom: 24px;
    }
    .tab-pill {
      font-family: inherit;
      cursor: pointer;
      border: 1px solid var(--sps-border);
      background: #ffffff;
      color: var(--sps-ink);
      padding: 8px 18px;
      border-radius: 9999px;
      font-size: 0.88rem;
      font-weight: 600;
      &.active {
        background: var(--sps-brand);
        border-color: var(--sps-brand);
        color: #ffffff;
      }
      &:hover:not(.active) {
        border-color: var(--sps-ink);
      }
    }
    .posts-grid {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 20px;
    }
    .post-card {
      background: var(--sps-surface);
      border: 1px solid var(--sps-border);
      border-radius: 26px;
      padding: 26px;
      display: flex;
      flex-direction: column;
      gap: 12px;
      h2 {
        margin: 0;
        font-size: 1.2rem;
        line-height: 1.35;
      }
      p {
        margin: 0;
        color: var(--sps-text-secondary);
        line-height: 1.65;
        font-size: 0.94rem;
      }
    }
    .post-meta {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
    }
    .post-date {
      font-size: 0.82rem;
      font-weight: 600;
      color: var(--sps-text-secondary);
    }
    @media (max-width: 760px) {
      .posts-grid {
        grid-template-columns: 1fr;
      }
    }
  `,
})
export class NewsPage {
  private readonly transloco = inject(TranslocoService);
  protected readonly content = toSignal(
    this.transloco.selectTranslateObject<NewsContent>('public.news'),
  );
  protected readonly selectedCategory = signal<string | null>(null);

  protected readonly categories = computed(() => {
    const posts = this.content()?.posts ?? [];
    return [...new Set(posts.map((p) => p.category))];
  });

  protected readonly visiblePosts = computed(() => {
    const posts = this.content()?.posts ?? [];
    const cat = this.selectedCategory();
    if (!cat || !posts.some((p) => p.category === cat)) {
      return posts;
    }
    return posts.filter((p) => p.category === cat);
  });
}

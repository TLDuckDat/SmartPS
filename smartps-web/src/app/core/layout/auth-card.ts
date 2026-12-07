import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { SpsIcon } from '../../shared/ui/icon';
import { LanguageSwitcher } from './language-switcher';

export type AuthContext = 'customer' | 'staff';

/**
 * Khung Split-Screen cho toàn bộ luồng xác thực:
 * - Desktop: panel thương hiệu Deep Slate (#0F172A) bên trái (~42%) + form căn giữa bên phải (~58%).
 * - Mobile: tự động thu gọn thành 1 cột sạch sẽ.
 */
@Component({
  selector: 'sps-auth-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, TranslocoDirective, LanguageSwitcher, SpsIcon],
  template: `
    <div *transloco="let t" class="split">
      <aside class="brand-panel" aria-hidden="false">
        <div class="panel-inner">
          <a routerLink="/" class="panel-brand">
            <img src="cbc-logo-dark.png" alt="CBC SmartPS" class="panel-logo" height="40" />
          </a>

          <div class="panel-body">
            <span class="panel-badge">
              <sps-icon [name]="context() === 'staff' ? 'shield' : 'sparkles'" [size]="15" />
              <span>{{
                context() === 'staff'
                  ? t('auth.panel.staffBadge')
                  : t('auth.panel.customerBadge')
              }}</span>
            </span>

            <p class="panel-headline">
              {{
                context() === 'staff'
                  ? t('auth.panel.staffHeadline')
                  : t('auth.panel.customerHeadline')
              }}
            </p>
            <p class="panel-desc">
              {{
                context() === 'staff' ? t('auth.panel.staffDesc') : t('auth.panel.customerDesc')
              }}
            </p>

            <ul class="panel-points">
              <li>
                <sps-icon name="check-circle" [size]="18" />
                <span>{{
                  context() === 'staff'
                    ? t('auth.panel.staffPoint1')
                    : t('auth.panel.customerPoint1')
                }}</span>
              </li>
              <li>
                <sps-icon name="check-circle" [size]="18" />
                <span>{{
                  context() === 'staff'
                    ? t('auth.panel.staffPoint2')
                    : t('auth.panel.customerPoint2')
                }}</span>
              </li>
              <li>
                <sps-icon name="check-circle" [size]="18" />
                <span>{{
                  context() === 'staff'
                    ? t('auth.panel.staffPoint3')
                    : t('auth.panel.customerPoint3')
                }}</span>
              </li>
            </ul>
          </div>

          <div class="panel-foot">© {{ year }} CBC · SmartPS by 2DTech</div>
        </div>
      </aside>

      <main class="form-pane">
        <div class="top-bar">
          <a routerLink="/" class="home-link">
            <sps-icon name="arrow-left" [size]="16" />
            <span>{{ t('auth.panel.backHome') }}</span>
          </a>
          <sps-language-switcher />
        </div>

        <div class="card-center">
          <section class="card" aria-labelledby="auth-card-heading">
            <a routerLink="/" class="mobile-brand">
              <img src="cbc-logo.png" alt="CBC SmartPS" class="mobile-logo" height="34" />
            </a>
            <h1 id="auth-card-heading">{{ heading() }}</h1>
            <ng-content />
          </section>
        </div>
      </main>
    </div>
  `,
  styles: `
    .split {
      min-height: 100dvh;
      display: grid;
      grid-template-columns: minmax(340px, 42%) minmax(0, 58%);
    }
    .brand-panel {
      position: relative;
      background-color: #090c12;
      background-image:
        radial-gradient(circle at 18% 18%, rgb(255 88 17 / 34%), transparent 52%),
        radial-gradient(circle at 86% 85%, rgb(14 165 233 / 24%), transparent 48%),
        linear-gradient(rgb(255 255 255 / 5%) 1px, transparent 1px),
        linear-gradient(90deg, rgb(255 255 255 / 5%) 1px, transparent 1px);
      background-size:
        auto,
        auto,
        36px 36px,
        36px 36px;
      color: #ffffff;
      padding: clamp(28px, 4vw, 48px);
      display: flex;
    }
    .panel-inner {
      display: flex;
      flex-direction: column;
      justify-content: space-between;
      width: 100%;
      max-width: 440px;
      margin: 0 auto;
      gap: 32px;
    }
    .panel-brand {
      display: inline-flex;
      align-items: center;
      text-decoration: none;
    }
    .panel-logo,
    .mobile-logo {
      display: block;
      width: auto;
      object-fit: contain;
    }
    .panel-badge {
      display: inline-flex;
      align-items: center;
      gap: 7px;
      padding: 6px 14px;
      border-radius: 9999px;
      background: rgb(255 88 17 / 20%);
      border: 1px solid rgb(255 122 66 / 40%);
      color: #ffd4bf;
      font-size: 0.8rem;
      font-weight: 600;
      margin-bottom: 18px;
    }
    .panel-headline {
      margin: 0 0 12px;
      font-size: clamp(1.45rem, 2.2vw, 1.9rem);
      font-weight: 700;
      line-height: 1.24;
      letter-spacing: -0.025em;
      color: #ffffff;
    }
    .panel-desc {
      margin: 0 0 26px;
      font-size: 0.94rem;
      line-height: 1.65;
      color: #cbd5e1;
    }
    .panel-points {
      list-style: none;
      margin: 0;
      padding: 0;
      display: grid;
      gap: 14px;
      li {
        display: flex;
        align-items: flex-start;
        gap: 10px;
        font-size: 0.9rem;
        line-height: 1.5;
        color: #e2e8f0;
      }
      sps-icon {
        color: #ff7a42;
        margin-top: 2px;
      }
    }
    .panel-foot {
      font-size: 0.8rem;
      color: #94a3b8;
    }
    .form-pane {
      display: flex;
      flex-direction: column;
      background: var(--sps-surface);
      padding: 20px clamp(16px, 4vw, 40px) 32px;
    }
    .top-bar {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      margin-bottom: 16px;
    }
    .home-link {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      font-size: 0.88rem;
      font-weight: 600;
      color: var(--sps-text-secondary);
      text-decoration: none;
      padding: 6px 10px;
      border-radius: 8px;
      transition:
        color 140ms ease,
        background-color 140ms ease;
      &:hover {
        color: var(--sps-ink);
        background: var(--sps-surface-muted);
      }
    }
    .card-center {
      flex: 1;
      display: grid;
      place-items: center;
    }
    .card {
      width: 100%;
      max-width: 460px;
      background: var(--sps-surface-elevated);
      border: 1px solid var(--sps-border);
      border-radius: var(--sps-radius);
      padding: clamp(22px, 3vw, 32px);
      box-shadow: var(--sps-shadow-md);
    }
    .mobile-brand {
      display: none;
      align-items: center;
      gap: 10px;
      color: var(--sps-ink);
      font-weight: 700;
      font-size: 1.05rem;
      text-decoration: none;
      margin-bottom: 14px;
      img {
        border-radius: 9px;
      }
    }
    h1 {
      font-size: 1.45rem;
      font-weight: 700;
      margin: 0 0 18px;
      color: var(--sps-ink);
    }
    @media (max-width: 959px) {
      .split {
        grid-template-columns: 1fr;
      }
      .brand-panel {
        display: none;
      }
      .mobile-brand {
        display: inline-flex;
      }
    }
  `,
})
export class AuthCard {
  readonly heading = input.required<string>();
  readonly context = input<AuthContext>('customer');
  protected readonly year = new Date().getFullYear();
}

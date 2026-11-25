import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { SessionStore } from '../auth/session.store';
import { LanguageSwitcher } from './language-switcher';

/** Khung trang công khai: thanh trên (thương hiệu, menu, ngôn ngữ, đăng nhập) và chân trang có link chính sách. */
@Component({
  selector: 'sps-public-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    TranslocoDirective,
    LanguageSwitcher,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="header">
        <a routerLink="/" class="brand">
          <img src="logo.svg" alt="" width="32" height="32" />
          <span>SmartPS</span>
        </a>
        <nav class="links" [attr.aria-label]="t('public.nav.label')">
          <a routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">
            {{ t('public.nav.home') }}
          </a>
          <a routerLink="/lookup" routerLinkActive="active">{{ t('public.nav.lookup') }}</a>
        </nav>
        <span class="spacer"></span>
        <sps-language-switcher />
        @if (session.isCustomer()) {
          <a mat-flat-button routerLink="/portal">{{ t('public.nav.portal') }}</a>
        } @else {
          <a mat-flat-button routerLink="/login">{{ t('common.signIn') }}</a>
        }
      </header>

      <router-outlet />

      <footer class="footer">
        <span>© {{ year }} SmartPS by 2DTech</span>
        <a routerLink="/privacy">{{ t('public.nav.privacy') }}</a>
        <a routerLink="/terms">{{ t('public.nav.terms') }}</a>
        <a routerLink="/admin/login">{{ t('home.staffSignIn') }}</a>
      </footer>
    </ng-container>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-height: 100dvh;
    }
    .header {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px 16px;
      padding: 8px var(--sps-space);
      background: #fff;
      border-bottom: 1px solid var(--sps-border);
    }
    .brand {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      font-weight: 600;
      color: var(--sps-brand-strong);
      text-decoration: none;
    }
    .links {
      display: flex;
      gap: 16px;
      a {
        color: inherit;
        text-decoration: none;
        padding: 6px 0;
        border-bottom: 2px solid transparent;
      }
      a.active {
        border-bottom-color: var(--sps-brand);
        font-weight: 600;
      }
    }
    .spacer {
      flex: 1;
    }
    router-outlet + * {
      flex: 1;
    }
    .footer {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 20px;
      justify-content: center;
      padding: 20px var(--sps-space);
      font-size: 0.85rem;
      border-top: 1px solid var(--sps-border);
      a {
        color: inherit;
      }
    }
    @media (max-width: 600px) {
      .links {
        order: 10;
        width: 100%;
      }
    }
  `,
})
export class PublicShell {
  protected readonly session = inject(SessionStore);
  protected readonly year = new Date().getFullYear();
}

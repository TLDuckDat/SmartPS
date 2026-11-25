import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { SessionStore } from '../../core/auth/session.store';
import { LanguageSwitcher } from '../../core/layout/language-switcher';
import { NotificationsStore } from './notifications.store';

const TABS = [
  { path: 'dashboard', labelKey: 'portal.nav.dashboard' },
  { path: 'tickets', labelKey: 'portal.nav.tickets' },
  { path: 'registrations', labelKey: 'portal.nav.registrations' },
  { path: 'vehicles', labelKey: 'portal.nav.vehicles' },
  { path: 'sessions', labelKey: 'portal.nav.sessions' },
  { path: 'notifications', labelKey: 'portal.nav.notifications' },
  { path: 'account', labelKey: 'portal.nav.account' },
] as const;

/** Khung cổng khách (mobile-first): thanh trên + thanh điều hướng cuộn ngang trên điện thoại. */
@Component({
  selector: 'sps-portal-shell',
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
          <span class="brand-name">SmartPS</span>
        </a>
        <span class="spacer"></span>
        <sps-language-switcher />
        <button mat-stroked-button type="button" class="sign-out" (click)="signOut()">
          {{ t('common.signOut') }}
        </button>
      </header>
      <nav class="tabs" [attr.aria-label]="t('portal.nav.label')">
        @for (tab of tabs; track tab.path) {
          <a [routerLink]="tab.path" routerLinkActive="active" ariaCurrentWhenActive="page">
            {{ t(tab.labelKey) }}
            @if (tab.path === 'notifications' && notifications.unread() > 0) {
              <span
                class="badge"
                [attr.aria-label]="
                  t('portal.notifications.unread', { count: notifications.unread() })
                "
                >{{ notifications.unread() }}</span
              >
            }
          </a>
        }
      </nav>
      <main class="content">
        <router-outlet />
      </main>
    </ng-container>
  `,
  styles: `
    .header {
      display: flex;
      align-items: center;
      gap: 12px;
      padding: 8px var(--sps-space);
      background: #fff;
    }
    .brand {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      font-weight: 600;
      color: var(--sps-brand-strong);
      text-decoration: none;
    }
    .spacer {
      flex: 1;
    }
    .badge {
      display: inline-block;
      min-width: 20px;
      margin-left: 4px;
      padding: 0 6px;
      border-radius: 999px;
      background: var(--sps-brand-strong);
      color: #fff;
      font-size: 0.75rem;
      line-height: 20px;
      text-align: center;
    }
    .sign-out {
      white-space: nowrap;
    }
    /* Cuộn ngang tự nhiên trên điện thoại (không có nút phân trang như mat-tab-nav-bar) */
    .tabs {
      display: flex;
      gap: 4px;
      overflow-x: auto;
      scrollbar-width: none;
      padding: 0 var(--sps-space);
      background: #fff;
      border-bottom: 1px solid var(--sps-border);
      a {
        flex: none;
        padding: 12px 14px;
        color: inherit;
        text-decoration: none;
        white-space: nowrap;
        border-bottom: 3px solid transparent;
      }
      a.active {
        border-bottom-color: var(--sps-brand);
        font-weight: 600;
        color: var(--sps-brand-strong);
      }
    }
    @media (max-width: 480px) {
      .brand-name {
        display: none;
      }
    }
    .content {
      max-width: 960px;
      margin: 0 auto;
      padding: var(--sps-space);
    }
  `,
})
export class PortalShell {
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);
  protected readonly notifications = inject(NotificationsStore);
  protected readonly tabs = TABS;

  constructor() {
    void this.notifications.refresh();
  }

  protected async signOut(): Promise<void> {
    await this.session.logout();
    await this.router.navigateByUrl('/');
  }
}

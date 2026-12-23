import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  effect,
  inject,
  viewChild,
  viewChildren,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ExchangeRateNote } from '../../shared/ui/exchange-rate-note';
import { TranslocoDirective } from '@jsverse/transloco';
import { SessionStore } from '../../core/auth/session.store';
import { LanguageSwitcher } from '../../core/layout/language-switcher';
import { ChatWidget } from '../chat/chat-widget';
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

/** Khung cổng khách (mobile-first): thanh trên kính mờ + thanh tab điều hướng cuộn ngang mượt mà. */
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
    ChatWidget,
    ExchangeRateNote,
  ],
  template: `
    <ng-container *transloco="let t">
      <div class="chrome">
        <header class="header">
          <div class="inner">
            <a routerLink="/" class="brand">
              <img src="cbc-logo.png" alt="CBC SmartPS" class="logo-img" height="34" />
            </a>
            <span class="spacer"></span>
            <sps-language-switcher />
            <button mat-stroked-button type="button" class="sign-out" (click)="signOut()">
              {{ t('common.signOut') }}
            </button>
          </div>
        </header>
        <nav #bar class="tabs" [attr.aria-label]="t('portal.nav.label')">
          <div class="tabs-inner">
            @for (tab of tabs; track tab.path) {
              <a
                #link
                [routerLink]="tab.path"
                routerLinkActive="active"
                ariaCurrentWhenActive="page"
                (isActiveChange)="$event && centerTab(link)"
              >
                {{ t(tab.labelKey) }}
                @if (tab.path === 'notifications' && notifications.unread() > 0) {
                  <span
                    class="badge sps-tabular"
                    [attr.aria-label]="
                      t('portal.notifications.unread', { count: notifications.unread() })
                    "
                    >{{ notifications.unread() }}</span
                  >
                }
              </a>
            }
          </div>
        </nav>
      </div>
      <main class="content">
        <router-outlet />
        <sps-exchange-rate-note />
      </main>
      <sps-chat-widget />
    </ng-container>
  `,
  styles: `
    .chrome {
      position: sticky;
      top: 0;
      z-index: 40;
      background: rgb(255 255 255 / 92%);
      backdrop-filter: blur(12px);
      border-bottom: 1px solid var(--sps-border);
    }
    .header {
      border-bottom: 1px solid var(--sps-surface-muted);
    }
    .inner {
      max-width: 1120px;
      margin: 0 auto;
      display: flex;
      align-items: center;
      gap: 10px;
      min-height: 60px;
      padding: 0 clamp(16px, 3vw, 28px);
    }
    .brand {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      text-decoration: none;
    }
    .logo-img {
      display: block;
      width: auto;
      object-fit: contain;
    }
    .spacer {
      flex: 1;
    }
    .badge {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      min-width: 20px;
      height: 20px;
      margin-left: 6px;
      padding: 0 6px;
      border-radius: 9999px;
      background: var(--sps-brand);
      color: #ffffff;
      font-size: 0.72rem;
      font-weight: 700;
    }
    .sign-out {
      height: 38px;
      white-space: nowrap;
    }
    .tabs {
      overflow-x: auto;
      scrollbar-width: none;
    }
    .tabs-inner {
      max-width: 1120px;
      margin: 0 auto;
      display: flex;
      gap: 4px;
      padding: 0 clamp(12px, 3vw, 24px);
      a {
        flex: none;
        display: inline-flex;
        align-items: center;
        padding: 12px 14px;
        color: var(--sps-text-secondary);
        font-size: 0.9rem;
        font-weight: 500;
        text-decoration: none;
        white-space: nowrap;
        border-bottom: 2px solid transparent;
        transition: color 140ms ease;
      }
      a:hover {
        color: var(--sps-ink);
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
      max-width: 1120px;
      margin: 0 auto;
      padding: clamp(20px, 3vw, 28px) clamp(16px, 3vw, 28px) 40px;
    }
    /* Chừa chỗ cho nút chat nổi để không che nút cuối trang */
    @media (max-width: 1200px) {
      .content {
        padding-bottom: 96px;
      }
    }
  `,
})
export class PortalShell {
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);
  protected readonly notifications = inject(NotificationsStore);
  protected readonly tabs = TABS;
  private readonly bar = viewChild<ElementRef<HTMLElement>>('bar');
  private readonly links = viewChildren<ElementRef<HTMLElement>>('link');

  constructor() {
    void this.notifications.refresh();
    // Font, số thông báo hay ngôn ngữ đổi làm tab dài ra: căn lại tab đang mở
    effect((onCleanup) => {
      const links = this.links().map((l) => l.nativeElement);
      const observer = new ResizeObserver(() => {
        const active = links.find((l) => l.classList.contains('active'));
        if (active) this.centerTab(active);
      });
      links.forEach((l) => observer.observe(l));
      onCleanup(() => observer.disconnect());
    });
  }

  /** Trên màn hẹp thanh tab cuộn ngang: đưa tab đang mở vào giữa để luôn nhìn thấy. */
  protected centerTab(link: HTMLElement): void {
    const bar = this.bar()?.nativeElement;
    if (!bar) return;
    const tab = link.getBoundingClientRect();
    const view = bar.getBoundingClientRect();
    bar.scrollLeft += tab.left + tab.width / 2 - (view.left + view.width / 2);
  }

  protected async signOut(): Promise<void> {
    await this.session.logout();
    await this.router.navigateByUrl('/');
  }
}

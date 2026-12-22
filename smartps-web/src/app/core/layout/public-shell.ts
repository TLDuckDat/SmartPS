import { DOCUMENT } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { filter, fromEvent, map, startWith } from 'rxjs';
import { SpsIcon } from '../../shared/ui/icon';
import { SessionStore } from '../auth/session.store';
import { ChatWidget } from '../../features/chat/chat-widget';
import { LanguageSwitcher } from './language-switcher';

const DARK_HERO_PATHS = new Set(['/', '/services', '/lookup', '/about', '/news', '/careers']);

/**
 * Khung trang công khai theo kiến trúc Smart Parking UK:
 * - Đầu trang có Hero tối: header trong suốt với khối tab trắng bo cong rủ xuống ở giữa & logo CBC bản tối.
 * - Khi cuộn xuống hoặc trên trang nền sáng: thanh trắng kính mờ tinh tế với link thoáng và vạch cam active.
 */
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
    SpsIcon,
    ChatWidget,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="header" [class.over-hero]="overHero()" [class.scrolled]="scrolled()">
        <div class="sps-container header-inner">
          <a routerLink="/" class="brand" (click)="menuOpen.set(false)">
            <img
              [src]="overHero() ? 'cbc-logo-dark.png' : 'cbc-logo.png'"
              alt="CBC SmartPS"
              class="logo-img"
              height="36"
            />
          </a>

          <nav class="nav-desktop" [attr.aria-label]="t('public.nav.label')">
            <a routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">
              {{ t('public.nav.home') }}
            </a>
            <a routerLink="/services" routerLinkActive="active">{{ t('public.nav.services') }}</a>
            <a routerLink="/lookup" routerLinkActive="active">{{ t('public.nav.lookup') }}</a>
            <a routerLink="/about" routerLinkActive="active">{{ t('public.nav.about') }}</a>
            <a routerLink="/news" routerLinkActive="active">{{ t('public.nav.news') }}</a>
            <a routerLink="/careers" routerLinkActive="active">{{ t('public.nav.careers') }}</a>
          </nav>

          <div class="header-actions">
            <sps-language-switcher [variant]="overHero() ? 'ghost' : 'minimal'" />
            @if (session.isCustomer()) {
              <a mat-flat-button routerLink="/portal" class="cta">{{ t('public.nav.portal') }}</a>
            } @else {
              <a mat-flat-button routerLink="/login" class="cta">{{ t('common.signIn') }}</a>
            }
            <button
              type="button"
              class="mobile-toggle"
              [class.ghost]="overHero()"
              [attr.aria-expanded]="menuOpen()"
              [attr.aria-label]="t('common.menu')"
              (click)="menuOpen.set(!menuOpen())"
            >
              <sps-icon name="menu" [size]="20" />
            </button>
          </div>
        </div>

        @if (menuOpen()) {
          <nav class="nav-mobile" [attr.aria-label]="t('public.nav.label')">
            <div class="sps-container mobile-links">
              <a
                routerLink="/"
                routerLinkActive="active"
                [routerLinkActiveOptions]="{ exact: true }"
                (click)="menuOpen.set(false)"
              >
                {{ t('public.nav.home') }}
              </a>
              <a routerLink="/services" routerLinkActive="active" (click)="menuOpen.set(false)">
                {{ t('public.nav.services') }}
              </a>
              <a routerLink="/lookup" routerLinkActive="active" (click)="menuOpen.set(false)">
                {{ t('public.nav.lookup') }}
              </a>
              <a routerLink="/about" routerLinkActive="active" (click)="menuOpen.set(false)">
                {{ t('public.nav.about') }}
              </a>
              <a routerLink="/news" routerLinkActive="active" (click)="menuOpen.set(false)">
                {{ t('public.nav.news') }}
              </a>
              <a routerLink="/careers" routerLinkActive="active" (click)="menuOpen.set(false)">
                {{ t('public.nav.careers') }}
              </a>
              <div class="mobile-cta-wrap">
                @if (session.isCustomer()) {
                  <a mat-flat-button routerLink="/portal" class="mobile-cta" (click)="menuOpen.set(false)">
                    {{ t('public.nav.portal') }}
                  </a>
                } @else {
                  <a mat-flat-button routerLink="/login" class="mobile-cta" (click)="menuOpen.set(false)">
                    {{ t('common.signIn') }}
                  </a>
                }
              </div>
            </div>
          </nav>
        }
      </header>

      <div class="main-slot">
        <router-outlet />
      </div>

      <footer class="sps-footer">
        <div class="footer-tab-wrap">
          <a routerLink="/" class="footer-tab">
            <img src="cbc-logo.png" alt="CBC SmartPS" class="footer-logo" height="38" />
          </a>
        </div>

        <div class="sps-container footer-body">
          <div class="footer-grid">
            <div class="footer-brand">
              <p class="footer-tagline">{{ t('public.footer.tagline') }}</p>
              <a mat-flat-button routerLink="/lookup" class="footer-cta">{{ t('home.lookup') }}</a>
            </div>

            <div class="footer-col">
              <div class="footer-heading">{{ t('public.footer.companyHeading') }}</div>
              <a routerLink="/services" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.services') }}</span>
              </a>
              <a routerLink="/about" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.about') }}</span>
              </a>
              <a routerLink="/news" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.news') }}</span>
              </a>
              <a routerLink="/careers" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.careers') }}</span>
              </a>
            </div>

            <div class="footer-col">
              <div class="footer-heading">{{ t('public.footer.legalHeading') }}</div>
              <a routerLink="/privacy" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.privacy') }}</span>
              </a>
              <a routerLink="/terms" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.terms') }}</span>
              </a>
            </div>

            <div class="footer-col">
              <div class="footer-heading">{{ t('public.footer.accessHeading') }}</div>
              <a routerLink="/lookup" class="chevron-link">
                <span class="chev" aria-hidden="true">›</span>
                <span>{{ t('public.nav.lookup') }}</span>
              </a>
              <a routerLink="/admin/login" class="chevron-link">
                <sps-icon name="shield" [size]="15" class="chev-icon" />
                <span>{{ t('home.staffSignIn') }}</span>
              </a>
            </div>
          </div>

          <div class="footer-bottom">
            <span>© {{ year }} CBC · SmartPS by 2DTech</span>
            <div class="bottom-links">
              <a routerLink="/privacy">{{ t('public.nav.privacy') }}</a>
              <span aria-hidden="true">·</span>
              <a routerLink="/terms">{{ t('public.nav.terms') }}</a>
            </div>
          </div>
        </div>
      </footer>
      <sps-chat-widget />
    </ng-container>
  `,
  styles: `
    :host {
      display: flex;
      flex-direction: column;
      min-height: 100dvh;
      max-width: 100%;
      overflow-x: clip;
    }
    .header {
      position: sticky;
      top: 0;
      z-index: 60;
      background: rgb(255 255 255 / 95%);
      backdrop-filter: blur(14px);
      -webkit-backdrop-filter: blur(14px);
      border-bottom: 1px solid rgb(15 23 42 / 9%);
      transition:
        background-color 200ms ease,
        border-color 200ms ease,
        box-shadow 200ms ease;

      &.scrolled {
        box-shadow: 0 6px 24px -10px rgb(9 12 18 / 12%);
      }

      &.over-hero {
        margin-bottom: -76px;
        background: transparent;
        backdrop-filter: none;
        -webkit-backdrop-filter: none;
        border-bottom-color: transparent;
      }
    }
    .header-inner {
      display: grid;
      grid-template-columns: 1fr auto 1fr;
      align-items: center;
      gap: 16px;
      height: 76px;
    }
    .brand {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      text-decoration: none;
      justify-self: start;
    }
    .logo-img,
    .footer-logo {
      display: block;
      width: auto;
      object-fit: contain;
    }
    .nav-desktop {
      justify-self: center;
      display: inline-flex;
      align-items: center;
      gap: 26px;
      height: 100%;
      transition:
        background-color 200ms ease,
        padding 200ms ease,
        box-shadow 200ms ease;

      a {
        position: relative;
        display: inline-flex;
        align-items: center;
        height: 100%;
        white-space: nowrap;
        color: #1f2937;
        text-decoration: none;
        font-size: 0.91rem;
        font-weight: 500;
        transition: color 150ms ease;

        &::after {
          content: '';
          position: absolute;
          left: 0;
          right: 0;
          bottom: 0;
          height: 2.5px;
          border-radius: 2px 2px 0 0;
          background: var(--sps-orange);
          transform: scaleX(0);
          transition: transform 180ms ease;
        }

        &:hover {
          color: var(--sps-ink);
        }

        &:hover::after,
        &.active::after {
          transform: scaleX(1);
        }

        &.active {
          color: var(--sps-brand);
          font-weight: 600;
        }
      }
    }
    /* Khối tab trắng bo cong rủ xuống đặc trưng của Smart Parking UK khi ở đầu Hero tối */
    .header.over-hero .nav-desktop {
      align-self: start;
      height: 62px;
      padding: 0 32px;
      background: #ffffff;
      border-radius: 0 0 28px 28px;
      box-shadow: 0 10px 28px -8px rgb(0 0 0 / 28%);

      a::after {
        bottom: 10px;
        border-radius: 9999px;
      }
    }
    .header-actions {
      justify-self: end;
      display: inline-flex;
      align-items: center;
      gap: 10px;
    }
    .cta {
      height: 40px;
      padding: 0 22px;
      white-space: nowrap;
    }
    .mobile-toggle {
      display: none;
      cursor: pointer;
      align-items: center;
      justify-content: center;
      width: 40px;
      height: 40px;
      border-radius: 9999px;
      border: 1px solid var(--sps-border);
      background: #ffffff;
      color: var(--sps-ink);

      &.ghost {
        border-color: rgb(255 255 255 / 28%);
        background: rgb(255 255 255 / 12%);
        color: #ffffff;
      }
    }
    .nav-mobile {
      background: #ffffff;
      border-top: 1px solid var(--sps-border);
      border-bottom: 1px solid var(--sps-border);
      box-shadow: 0 12px 28px -10px rgb(0 0 0 / 12%);
    }
    .mobile-links {
      display: grid;
      padding-block: 10px;
      a {
        padding: 11px 12px;
        border-radius: 10px;
        text-decoration: none;
        color: var(--sps-ink);
        font-size: 0.94rem;
        font-weight: 500;
        &.active {
          background: var(--sps-brand-tint);
          color: var(--sps-brand);
          font-weight: 600;
        }
      }
    }
    .mobile-cta-wrap {
      display: none;
      padding-top: 8px;
      margin-top: 4px;
      border-top: 1px solid var(--sps-border);
    }
    .mobile-cta {
      width: 100%;
      min-height: 44px;
    }
    .main-slot {
      flex: 1;
      display: flex;
      flex-direction: column;
      min-width: 0;
    }
    @media (max-width: 1080px) {
      .header-inner {
        grid-template-columns: auto 1fr;
        max-width: 100%;
      }
      .nav-desktop {
        display: none;
      }
      .mobile-toggle {
        display: inline-flex;
      }
    }
    @media (max-width: 480px) {
      .header-inner {
        height: 64px;
        gap: 8px;
      }
      .logo-img {
        height: 28px;
      }
      .header-actions {
        gap: 6px;
        min-width: 0;
      }
      .header-actions .cta {
        display: none;
      }
      .mobile-cta-wrap {
        display: block;
      }
    }
  `,
})
export class PublicShell {
  private readonly router = inject(Router);
  private readonly doc = inject(DOCUMENT);
  protected readonly session = inject(SessionStore);
  protected readonly year = new Date().getFullYear();
  protected readonly menuOpen = signal(false);

  private readonly currentPath = toSignal(
    this.router.events.pipe(
      filter((e): e is NavigationEnd => e instanceof NavigationEnd),
      map((e) => e.urlAfterRedirects.split('?')[0].split('#')[0]),
      startWith(this.router.url.split('?')[0].split('#')[0]),
    ),
    { initialValue: '/' },
  );

  protected readonly scrolled = toSignal(
    this.doc.defaultView
      ? fromEvent(this.doc.defaultView, 'scroll', { passive: true }).pipe(
          map(() => (this.doc.defaultView?.scrollY ?? 0) > 24),
          startWith(false),
        )
      : fromEvent(this.doc, 'scroll').pipe(map(() => false), startWith(false)),
    { initialValue: false },
  );

  protected readonly overHero = computed(
    () => DARK_HERO_PATHS.has(this.currentPath()) && !this.scrolled() && !this.menuOpen(),
  );
}

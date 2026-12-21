import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatMenuModule } from '@angular/material/menu';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { SpsIcon } from '../../shared/ui/icon';
import { LANGUAGES, rememberLanguage } from '../i18n/languages';

export type LanguageSwitcherVariant = 'default' | 'minimal' | 'ghost';

/** Chọn ngôn ngữ dạng nút gọn mở mat-menu (vi/en/ja); hỗ trợ biến thể minimal và ghost trên nền tối. */
@Component({
  selector: 'sps-language-switcher',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, MatMenuModule, TranslocoDirective, SpsIcon],
  template: `
    <ng-container *transloco="let t">
      <button
        type="button"
        class="lang-btn"
        [class]="variant()"
        [matMenuTriggerFor]="langMenu"
        [attr.aria-label]="t('common.language') + ': ' + activeLanguage().label"
      >
        <sps-icon name="globe" [size]="16" />
        <span class="lang-code">{{ activeLanguage().code.toUpperCase() }}</span>
        <sps-icon name="chevron-down" [size]="14" />
      </button>
      <mat-menu #langMenu="matMenu" xPosition="before">
        @for (language of languages; track language.code) {
          <button
            mat-menu-item
            type="button"
            (click)="change(language.code)"
            [class.active]="language.code === active()"
          >
            <span class="menu-row">
              <span class="menu-label">{{ language.label }}</span>
              @if (language.code === active()) {
                <sps-icon name="check" [size]="16" class="check" />
              }
            </span>
          </button>
        }
      </mat-menu>
    </ng-container>
  `,
  styles: `
    .lang-btn {
      font-family: inherit;
      cursor: pointer;
      display: inline-flex;
      align-items: center;
      gap: 6px;
      height: 38px;
      padding: 0 12px;
      border-radius: 9999px;
      font-size: 0.82rem;
      font-weight: 600;
      letter-spacing: 0.03em;
      transition:
        background-color 150ms ease,
        border-color 150ms ease,
        color 150ms ease;

      &.default {
        border: 1px solid var(--sps-border);
        background: var(--sps-surface-elevated);
        color: var(--sps-ink);

        &:hover {
          background: var(--sps-surface);
          border-color: var(--sps-border-strong);
        }
      }

      &.minimal {
        border: 1px solid transparent;
        background: transparent;
        color: var(--sps-ink);

        &:hover {
          background: var(--sps-surface);
        }
      }

      &.ghost {
        border: 1px solid rgb(255 255 255 / 26%);
        background: rgb(255 255 255 / 10%);
        color: #ffffff;

        &:hover {
          background: rgb(255 255 255 / 20%);
          border-color: rgb(255 255 255 / 45%);
        }
      }
    }
    .menu-row {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 16px;
      min-width: 112px;
    }
    .check {
      color: var(--sps-brand);
    }
    .active .menu-label {
      font-weight: 600;
      color: var(--sps-brand-strong);
    }
  `,
})
export class LanguageSwitcher {
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  readonly variant = input<LanguageSwitcherVariant>('default');

  protected readonly languages = LANGUAGES;
  protected readonly active = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });
  protected readonly activeLanguage = computed(
    () => this.languages.find((l) => l.code === this.active()) ?? this.languages[0],
  );

  protected change(code: string): void {
    this.transloco.setActiveLang(code);
    this.document.documentElement.lang = code;
    rememberLanguage(code);
  }
}

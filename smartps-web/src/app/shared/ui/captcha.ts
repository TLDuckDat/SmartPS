import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  effect,
  inject,
  model,
  viewChild,
} from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { TranslocoService } from '@jsverse/transloco';
import { PublicConfigStore } from '../../core/public-config';

/** Phần API Turnstile mà component dùng (https://developers.cloudflare.com/turnstile/). */
interface TurnstileApi {
  render(
    container: HTMLElement,
    options: {
      sitekey: string;
      language: string;
      callback: (token: string) => void;
      'expired-callback': () => void;
      'error-callback': () => void;
    },
  ): string;
  reset(widgetId: string): void;
  remove(widgetId: string): void;
}

const SCRIPT_URL = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
let scriptLoading: Promise<TurnstileApi> | null = null;

function loadTurnstile(document: Document): Promise<TurnstileApi> {
  scriptLoading ??= new Promise<TurnstileApi>((resolve, reject) => {
    const script = document.createElement('script');
    script.src = SCRIPT_URL;
    script.async = true;
    script.onload = () => {
      const api = (document.defaultView as (Window & { turnstile?: TurnstileApi }) | null)
        ?.turnstile;
      if (api) {
        resolve(api);
      } else {
        reject(new Error('Turnstile unavailable'));
      }
    };
    script.onerror = () => {
      scriptLoading = null;
      reject(new Error('Turnstile unavailable'));
    };
    document.head.appendChild(script);
  });
  return scriptLoading;
}

/**
 * Cloudflare Turnstile (SECURITY.md §4.6). Chỉ hiện khi server bật captcha (có site key); token đưa ra qua
 * [(token)] và bị xoá khi hết hạn. Gọi reset() sau mỗi lần gửi vì token chỉ dùng được một lần.
 */
@Component({
  selector: 'sps-captcha',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<div #host class="host"></div>`,
  styles: `
    .host:not(:empty) {
      min-height: 65px;
      margin: 4px 0 8px;
    }
  `,
})
export class Captcha {
  private readonly config = inject(PublicConfigStore);
  private readonly document = inject(DOCUMENT);
  private readonly transloco = inject(TranslocoService);
  private readonly host = viewChild.required<ElementRef<HTMLElement>>('host');
  private api: TurnstileApi | null = null;
  private widgetId: string | null = null;

  readonly token = model<string | null>(null);

  constructor() {
    effect(() => {
      const siteKey = this.config.captchaSiteKey();
      if (siteKey && this.widgetId === null) {
        void this.render(siteKey);
      }
    });

    inject(DestroyRef).onDestroy(() => {
      if (this.api && this.widgetId) {
        this.api.remove(this.widgetId);
      }
    });
  }

  reset(): void {
    this.token.set(null);
    if (this.api && this.widgetId) {
      this.api.reset(this.widgetId);
    }
  }

  private async render(siteKey: string): Promise<void> {
    try {
      this.api = await loadTurnstile(this.document);
      this.widgetId = this.api.render(this.host().nativeElement, {
        sitekey: siteKey,
        language: this.transloco.getActiveLang(),
        callback: (token) => this.token.set(token),
        'expired-callback': () => this.token.set(null),
        'error-callback': () => this.token.set(null),
      });
    } catch {
      // Không tải được Turnstile: server sẽ từ chối với Security.CaptchaFailed và trang hiển thị lỗi đó
      this.widgetId = null;
    }
  }
}

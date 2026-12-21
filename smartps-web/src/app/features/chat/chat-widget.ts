import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  DestroyRef,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { askChatbot } from '../../api/functions';
import { ChatAction, ChatReply } from '../../api/models';
import { SpsIcon } from '../../shared/ui/icon';

interface ChatMessage {
  readonly from: 'bot' | 'user';
  readonly text: string;
  readonly actions: readonly ChatAction[];
}

interface CareersContent {
  readonly openingsHeading: string;
  readonly applyHint: string;
  readonly jobs: readonly { readonly title: string; readonly dept: string; readonly type: string }[];
}

const MAX_LENGTH = 300;

/** Thời gian tối thiểu hiện "đang nhập" trước khi bot trả lời (cảm giác trò chuyện tự nhiên). */
const MIN_TYPING_MS = 1500;

/** Khách không hỏi gì trong khoảng này thì phiên trò chuyện kết thúc. */
const SESSION_TIMEOUT_MS = 5 * 60 * 1000;

/** Ý định không hỏi thêm "còn cần hỗ trợ gì không" vì chính câu trả lời đang chờ khách chọn. */
const NO_FOLLOW_UP = new Set(['Greeting', 'LostCard']);

/**
 * Gợi ý do server trả về (tiếng Việt, cũng là câu gửi lại cho bot). Nhãn hiển thị dịch theo ngôn ngữ
 * giao diện; câu gửi đi vẫn là tiếng Việt vì bot chỉ hiểu tiếng Việt.
 */
const SUGGESTION_LABEL_KEYS: Readonly<Record<string, string>> = {
  'Giá gửi xe và vé tháng': 'chat.suggestion.price',
  'Còn chỗ trống không': 'chat.suggestion.slots',
  'Thủ tục đăng ký vé tháng': 'chat.suggestion.register',
  'Giờ hoạt động và số điện thoại': 'chat.suggestion.contact',
  'Vé tháng của tôi hết hạn khi nào': 'chat.suggestion.expiry',
  'Hộ tôi còn mấy xe trong hạn mức': 'chat.suggestion.quota',
  'Hôm qua xe tôi vào ra lúc mấy giờ': 'chat.suggestion.yesterday',
  'Mất thẻ phải làm gì': 'chat.suggestion.lostCard',
  'Thông tin tuyển dụng': 'chat.suggestion.careers',
};

/**
 * Chatbot theo kịch bản. Mọi con số (giá, hạn vé, chỗ trống) do server trả; bot chỉ hiển thị.
 * Nút trong câu trả lời chỉ điều hướng tới trang có sẵn – bot không tự thanh toán hay sửa dữ liệu.
 */
@Component({
  selector: 'sps-chat-widget',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslocoDirective, SpsIcon],
  template: `
    <ng-container *transloco="let t">
      @if (open()) {
        <section class="panel" role="dialog" [attr.aria-label]="t('chat.title')">
          <header class="head">
            <strong>{{ t('chat.title') }}</strong>
            <span class="head-actions">
              @if (!ended() && messages().length > 0) {
                <button type="button" class="text-btn" [disabled]="busy()" (click)="endSession()">
                  {{ t('chat.endSession') }}
                </button>
              }
              <button type="button" class="icon-btn" [attr.aria-label]="t('chat.close')" (click)="open.set(false)">
                <sps-icon name="close" [size]="18" />
              </button>
            </span>
          </header>

          <div class="log" #log aria-live="polite">
            @for (m of messages(); track $index) {
              <div class="row" [class.user]="m.from === 'user'">
                <div class="bubble">{{ m.text }}</div>
                @if (m.actions.length > 0) {
                  <div class="actions">
                    @for (a of m.actions; track a.url) {
                      <button type="button" class="chip action" (click)="go(a)">{{ a.label }}</button>
                    }
                  </div>
                }
              </div>
            }
            @if (busy()) {
              <div class="row" role="status" [attr.aria-label]="t('chat.typing')">
                <div class="bubble typing" aria-hidden="true"><span></span><span></span><span></span></div>
              </div>
            }
          </div>

          @if (suggestions().length > 0) {
            <div class="suggestions">
              @for (s of suggestions(); track s) {
                <button type="button" class="chip" [disabled]="busy()" (click)="send(s, label(s))">{{ label(s) }}</button>
              }
            </div>
          }

          @if (ended()) {
            <div class="ended">
              <button type="button" class="send restart" (click)="restart()">
                {{ t('chat.restart') }}
              </button>
            </div>
          } @else {
            <form class="composer" (submit)="$event.preventDefault(); submit(draft)">
              <input
                #draft
                type="text"
                [maxLength]="maxLength"
                [placeholder]="t('chat.placeholder')"
                [attr.aria-label]="t('chat.placeholder')"
                autocomplete="off"
              />
              <button type="submit" class="send" [disabled]="busy()">{{ t('chat.send') }}</button>
            </form>
          }
          <p class="note">{{ t('chat.note') }}</p>
        </section>
      }

      <button type="button" class="fab" [attr.aria-label]="t('chat.open')" (click)="toggle()">
        <sps-icon [name]="open() ? 'close' : 'chat'" [size]="24" />
      </button>
    </ng-container>
  `,
  styles: `
    :host {
      position: fixed;
      right: 20px;
      bottom: 20px;
      z-index: 1000;
      display: flex;
      flex-direction: column;
      align-items: flex-end;
      gap: 12px;
    }
    .fab {
      width: 56px;
      height: 56px;
      border-radius: 50%;
      border: 0;
      cursor: pointer;
      color: #fff;
      background: var(--sps-brand);
      box-shadow: var(--sps-shadow-md);
      display: grid;
      place-items: center;
    }
    .fab:hover {
      background: var(--sps-brand-strong);
    }
    .panel {
      width: min(380px, calc(100vw - 40px));
      height: min(620px, calc(100vh - 120px));
      display: flex;
      flex-direction: column;
      background: var(--sps-surface-elevated);
      border: 1px solid var(--sps-border);
      border-radius: var(--sps-radius);
      box-shadow: var(--sps-shadow-md);
      overflow: hidden;
    }
    .head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      padding: 14px 16px;
      background: var(--sps-brand-tint);
      border-bottom: 1px solid var(--sps-brand-border);
    }
    .head-actions {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .text-btn {
      border: 0;
      background: transparent;
      cursor: pointer;
      color: var(--sps-brand);
      font-size: 0.82rem;
      font-weight: 600;
    }
    .text-btn:disabled {
      opacity: 0.5;
      cursor: default;
    }
    .icon-btn {
      border: 0;
      background: transparent;
      cursor: pointer;
      color: var(--sps-ink);
      display: grid;
      place-items: center;
    }
    .log {
      flex: 1;
      min-height: 80px;
      overflow-y: auto;
      padding: 14px;
      display: flex;
      flex-direction: column;
      gap: 10px;
    }
    .row {
      animation: sps-pop 0.28s ease-out both;
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 6px;
    }
    .row.user {
      align-items: flex-end;
    }
    .bubble {
      max-width: 88%;
      padding: 10px 14px;
      border-radius: 16px;
      background: var(--sps-surface);
      color: var(--sps-ink);
      font-size: 0.92rem;
      line-height: 1.5;
      white-space: pre-line;
      overflow-wrap: anywhere;
    }
    .row.user .bubble {
      background: var(--sps-brand);
      color: #fff;
    }
    .bubble.typing {
      display: inline-flex;
      align-items: center;
      gap: 5px;
      padding: 14px 16px;
    }
    .bubble.typing span {
      width: 7px;
      height: 7px;
      border-radius: 50%;
      background: var(--sps-text-subtle);
      animation: sps-typing 1.2s infinite ease-in-out;
    }
    .bubble.typing span:nth-child(2) {
      animation-delay: 0.2s;
    }
    .bubble.typing span:nth-child(3) {
      animation-delay: 0.4s;
    }
    @keyframes sps-pop {
      from {
        opacity: 0;
        transform: translateY(8px);
      }
      to {
        opacity: 1;
        transform: translateY(0);
      }
    }
    @keyframes sps-typing {
      0%,
      60%,
      100% {
        opacity: 0.3;
        transform: translateY(0);
      }
      30% {
        opacity: 1;
        transform: translateY(-4px);
      }
    }
    @media (prefers-reduced-motion: reduce) {
      .row {
        animation: none;
      }
      .bubble.typing span {
        animation: none;
        opacity: 0.6;
      }
    }
    .actions,
    .suggestions {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .suggestions {
      padding: 0 14px 10px;
    }
    .chip {
      border: 1px solid var(--sps-border-strong);
      background: var(--sps-surface-elevated);
      color: var(--sps-ink);
      border-radius: var(--sps-radius-pill);
      padding: 6px 12px;
      font-size: 0.82rem;
      cursor: pointer;
    }
    .chip.action {
      border-color: var(--sps-brand);
      color: var(--sps-brand);
      font-weight: 600;
    }
    .chip:disabled {
      opacity: 0.5;
      cursor: default;
    }
    .composer {
      display: flex;
      gap: 8px;
      padding: 10px 14px;
      border-top: 1px solid var(--sps-border);
    }
    .composer input {
      flex: 1;
      min-width: 0;
      border: 1px solid var(--sps-border-strong);
      border-radius: var(--sps-radius-pill);
      padding: 8px 14px;
      font: inherit;
    }
    .send {
      border: 0;
      border-radius: var(--sps-radius-pill);
      padding: 0 16px;
      background: var(--sps-brand);
      color: #fff;
      font-weight: 600;
      cursor: pointer;
    }
    .send:disabled {
      opacity: 0.5;
    }
    .ended {
      display: flex;
      justify-content: center;
      padding: 12px 14px;
      border-top: 1px solid var(--sps-border);
    }
    .send.restart {
      padding: 10px 18px;
    }
    .note {
      margin: 0;
      padding: 0 14px 10px;
      font-size: 0.72rem;
      color: var(--sps-text-subtle);
    }
  `,
})
export class ChatWidget {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private idleTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly maxLength = MAX_LENGTH;
  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly messages = signal<readonly ChatMessage[]>([]);
  protected readonly suggestions = signal<readonly string[]>([]);
  protected readonly ended = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.idleTimer));
    // Luôn cuộn tới tin mới nhất
    effect(() => {
      this.messages();
      const el = this.log()?.nativeElement;
      if (el) {
        queueMicrotask(() => el.scrollTo({ top: el.scrollHeight, behavior: 'smooth' }));
      }
    });
  }

  protected toggle(): void {
    this.open.update((v) => !v);
    if (this.open() && this.messages().length === 0) {
      void this.ask('xin chào', false);
    }
  }

  /** Gửi nội dung đang gõ rồi xoá ô nhập (chỉ xoá khi thực sự gửi đi). */
  protected submit(input: HTMLInputElement): void {
    if (this.send(input.value)) {
      input.value = '';
    }
  }

  protected send(text: string, display?: string): boolean {
    const message = text.trim().slice(0, MAX_LENGTH);
    if (message.length === 0 || this.busy()) {
      return false;
    }

    void this.ask(message, true, display);
    return true;
  }

  /** Khách chủ động kết thúc phiên (khác nút X chỉ thu nhỏ khung chat). */
  protected endSession(): void {
    clearTimeout(this.idleTimer);
    this.push({ from: 'bot', text: this.transloco.translate('chat.endedByUser'), actions: [] });
    this.suggestions.set([]);
    this.ended.set(true);
  }

  /** Bắt đầu lại sau khi phiên kết thúc: xoá hội thoại cũ và chào lại. */
  protected restart(): void {
    this.messages.set([]);
    this.suggestions.set([]);
    this.ended.set(false);
    void this.ask('xin chào', false);
  }

  protected go(action: ChatAction): void {
    void this.router.navigateByUrl(action.url);
    this.open.set(false);
  }

  private async ask(message: string, showUser: boolean, display?: string): Promise<void> {
    if (showUser) {
      this.push({ from: 'user', text: display ?? message, actions: [] });
    }

    // Ẩn gợi ý cũ ngay khi khách hỏi; gợi ý mới xuất hiện cùng câu trả lời
    const previousSuggestions = this.suggestions();
    this.suggestions.set([]);
    clearTimeout(this.idleTimer);
    this.busy.set(true);
    const startedAt = Date.now();
    try {
      const reply = await this.api.invoke(askChatbot, { body: { message } });
      await this.waitTyping(startedAt);
      this.push({ from: 'bot', text: this.textOf(reply), actions: reply.actions });
      this.suggestions.set(reply.suggestions);
      if (!NO_FOLLOW_UP.has(reply.intent)) {
        await new Promise((resolve) => setTimeout(resolve, 700));
        this.push({ from: 'bot', text: this.transloco.translate('chat.followUp'), actions: [] });
      }
    } catch {
      // Lỗi mạng hoặc vượt giới hạn tần suất: báo chung, không lộ mã kỹ thuật
      await this.waitTyping(startedAt);
      this.push({ from: 'bot', text: this.transloco.translate('chat.error'), actions: [] });
      this.suggestions.set(previousSuggestions);
    } finally {
      this.busy.set(false);
      this.startIdleTimer();
    }
  }

  /** Đếm 5 phút từ câu trả lời cuối của bot; quá hạn thì kết thúc phiên. */
  private startIdleTimer(): void {
    clearTimeout(this.idleTimer);
    this.idleTimer = setTimeout(() => {
      this.push({ from: 'bot', text: this.transloco.translate('chat.ended'), actions: [] });
      this.suggestions.set([]);
      this.ended.set(true);
    }, SESSION_TIMEOUT_MS);
  }

  private waitTyping(startedAt: number): Promise<void> {
    const remaining = MIN_TYPING_MS - (Date.now() - startedAt);
    return remaining > 0 ? new Promise((resolve) => setTimeout(resolve, remaining)) : Promise.resolve();
  }

  /** Ý định Tuyển dụng lấy nội dung từ trang /careers đã có thay vì để server giữ bản sao. */
  protected label(suggestion: string): string {
    const key = SUGGESTION_LABEL_KEYS[suggestion];
    return key ? this.transloco.translate(key) : suggestion;
  }

  private textOf(reply: ChatReply): string {
    if (reply.intent === 'Greeting') {
      return this.transloco.translate('chat.greeting');
    }

    if (reply.intent !== 'Careers') {
      return reply.text;
    }

    const c = this.transloco.translateObject<CareersContent>('public.careers');
    const jobs = c.jobs.map((j) => `• ${j.title} (${j.dept}, ${j.type})`).join('\n');
    return `${c.openingsHeading}:\n${jobs}\n${c.applyHint}`;
  }

  private push(message: ChatMessage): void {
    this.messages.update((m) => [...m, message]);
  }
}

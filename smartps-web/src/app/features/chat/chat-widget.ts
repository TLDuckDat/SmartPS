import {
  ChangeDetectionStrategy,
  Component,
  computed,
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
import { askChatbot, getChatbotMenu } from '../../api/functions';
import { ChatAction, ChatCategory, ChatQuestion } from '../../api/models';
import { SpsIcon } from '../../shared/ui/icon';

interface ChatMessage {
  readonly from: 'bot' | 'user';
  readonly text: string;
  readonly actions: readonly ChatAction[];
}

/** Thời gian tối thiểu hiện "đang nhập" trước khi bot trả lời (cảm giác trò chuyện tự nhiên). */
const MIN_TYPING_MS = 1500;

/** Khách không hỏi gì trong khoảng này thì phiên trò chuyện kết thúc. */
const SESSION_TIMEOUT_MS = 5 * 60 * 1000;

/**
 * Chatbot theo kịch bản: khách chỉ chọn câu hỏi trong menu (không gõ chữ). Mọi con số (giá, hạn vé, chỗ trống) do server trả; bot chỉ hiển thị.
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
              <button type="button" class="icon-btn" [attr.aria-label]="t('chat.close')" (click)="close()">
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

          @if (ended()) {
            <div class="ended">
              <button type="button" class="send restart" (click)="restart()">
                {{ t('chat.restart') }}
              </button>
            </div>
          } @else {
            <div class="picker">
              <button
                type="button"
                class="picker-head"
                [attr.aria-expanded]="pickerOpen()"
                (click)="pickerOpen.set(!pickerOpen())"
              >
                <span>{{ t('chat.pickTitle') }}</span>
                <sps-icon name="chevron-down" [size]="16" [class.flip]="!pickerOpen()" />
              </button>
              @if (pickerOpen()) {
                @if (menuFailed()) {
                  <p class="picker-error" role="alert">{{ t('chat.menuError') }}</p>
                  <button type="button" class="chip" (click)="loadMenu()">{{ t('chat.retry') }}</button>
                } @else {
                  <div class="cats" role="tablist" [attr.aria-label]="t('chat.pickTitle')">
                    @for (c of menu(); track c.id) {
                      <button
                        type="button"
                        role="tab"
                        class="cat"
                        [class.on]="c.id === category()?.id"
                        [attr.aria-selected]="c.id === category()?.id"
                        (click)="activeCategory.set(c.id)"
                      >
                        {{ categoryLabel(c) }}
                      </button>
                    }
                  </div>
                  <ul class="questions" role="list">
                    @for (q of category()?.questions ?? []; track q.id) {
                      <li>
                        <button type="button" class="question" [disabled]="busy()" (click)="pick(q)">
                          <span>{{ questionLabel(q) }}</span>
                          <sps-icon name="arrow-right" [size]="14" />
                        </button>
                      </li>
                    }
                  </ul>
                }
              }
            </div>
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
    .picker {
      border-top: 1px solid var(--sps-border);
      padding: 8px 14px 6px;
      display: flex;
      flex-direction: column;
      gap: 8px;
    }
    .picker-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      border: 0;
      background: transparent;
      padding: 2px 0;
      font: inherit;
      font-size: 0.82rem;
      font-weight: 600;
      color: var(--sps-ink);
      cursor: pointer;
    }
    .picker-head sps-icon {
      transition: transform 0.15s;
    }
    .picker-head sps-icon.flip {
      transform: rotate(180deg);
    }
    .picker-error {
      margin: 0;
      font-size: 0.85rem;
      color: var(--sps-danger);
    }
    .cats {
      display: flex;
      gap: 6px;
      overflow-x: auto;
      padding-bottom: 4px;
      scrollbar-width: thin;
    }
    .cat {
      flex: none;
      border: 1px solid var(--sps-border-strong);
      background: var(--sps-surface-elevated);
      color: var(--sps-ink);
      border-radius: var(--sps-radius-pill);
      padding: 6px 12px;
      font: inherit;
      font-size: 0.8rem;
      cursor: pointer;
      white-space: nowrap;
    }
    .cat.on {
      background: var(--sps-brand);
      border-color: var(--sps-brand);
      color: #fff;
      font-weight: 600;
    }
    .questions {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: 6px;
      max-height: 168px;
      overflow-y: auto;
    }
    .question {
      width: 100%;
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      text-align: left;
      border: 1px solid var(--sps-border);
      background: var(--sps-surface);
      color: var(--sps-ink);
      border-radius: var(--sps-radius);
      padding: 9px 12px;
      font: inherit;
      font-size: 0.86rem;
      cursor: pointer;
    }
    .question:hover:not(:disabled) {
      border-color: var(--sps-brand);
      color: var(--sps-brand);
    }
    .question:disabled {
      opacity: 0.5;
      cursor: default;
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

  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly messages = signal<readonly ChatMessage[]>([]);
  protected readonly ended = signal(false);
  protected readonly pickerOpen = signal(true);
  protected readonly menu = signal<readonly ChatCategory[]>([]);
  protected readonly menuFailed = signal(false);
  protected readonly activeCategory = signal<string | null>(null);
  protected readonly category = computed(() => {
    const all = this.menu();
    return all.find((c) => c.id === this.activeCategory()) ?? all[0];
  });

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

  /** Đóng bằng nút X: kết thúc hẳn cuộc trò chuyện, lần mở sau là cuộc mới. */
  protected close(): void {
    clearTimeout(this.idleTimer);
    this.messages.set([]);
    this.ended.set(false);
    this.open.set(false);
  }

  protected toggle(): void {
    if (this.open()) {
      this.close();
      return;
    }

    this.open.set(true);
    if (this.messages().length === 0) {
      this.greet();
    }
    if (this.menu().length === 0) {
      void this.loadMenu();
    }
  }

  protected async loadMenu(): Promise<void> {
    this.menuFailed.set(false);
    try {
      this.menu.set(await this.api.invoke(getChatbotMenu));
    } catch {
      this.menuFailed.set(true);
    }
  }

  protected categoryLabel(c: ChatCategory): string {
    return this.translated(`chat.cat.${c.id}`, c.title);
  }

  protected questionLabel(q: ChatQuestion): string {
    return this.translated(`chat.q.${q.id}`, q.text);
  }

  /** Khách chọn một câu hỏi: hiện câu hỏi (đúng ngôn ngữ giao diện) rồi hỏi server theo mã câu hỏi. */
  protected pick(question: ChatQuestion): void {
    if (this.busy()) {
      return;
    }

    void this.ask(question.id, this.questionLabel(question));
  }

  /** Khách chủ động kết thúc phiên (khác nút X chỉ thu nhỏ khung chat). */
  protected endSession(): void {
    clearTimeout(this.idleTimer);
    this.push({ from: 'bot', text: this.transloco.translate('chat.endedByUser'), actions: [] });
    this.ended.set(true);
  }

  /** Bắt đầu lại sau khi phiên kết thúc: xoá hội thoại cũ và chào lại. */
  protected restart(): void {
    this.messages.set([]);
    this.ended.set(false);
    this.greet();
  }

  protected go(action: ChatAction): void {
    void this.router.navigateByUrl(action.url);
    this.open.set(false);
  }

  private greet(): void {
    this.push({ from: 'bot', text: this.transloco.translate('chat.greeting'), actions: [] });
    this.startIdleTimer();
  }

  private translated(key: string, fallback: string): string {
    const value = this.transloco.translate(key);
    return value === key ? fallback : value;
  }

  private async ask(questionId: string, display: string): Promise<void> {
    this.push({ from: 'user', text: display, actions: [] });
    clearTimeout(this.idleTimer);
    this.busy.set(true);
    const startedAt = Date.now();
    try {
      const reply = await this.api.invoke(askChatbot, { body: { questionId, lang: this.transloco.getActiveLang() } });
      await this.waitTyping(startedAt);
      this.push({ from: 'bot', text: reply.text, actions: reply.actions });
      await new Promise((resolve) => setTimeout(resolve, 700));
      this.push({ from: 'bot', text: this.transloco.translate('chat.followUp'), actions: [] });
    } catch {
      // Lỗi mạng hoặc vượt giới hạn tần suất: báo chung, không lộ mã kỹ thuật
      await this.waitTyping(startedAt);
      this.push({ from: 'bot', text: this.transloco.translate('chat.error'), actions: [] });
    } finally {
      this.busy.set(false);
      this.startIdleTimer();
    }
  }

  /** Đếm 5 phút từ lần tương tác cuối của bot; quá hạn thì kết thúc phiên. */
  private startIdleTimer(): void {
    clearTimeout(this.idleTimer);
    this.idleTimer = setTimeout(() => {
      this.push({ from: 'bot', text: this.transloco.translate('chat.ended'), actions: [] });
      this.ended.set(true);
    }, SESSION_TIMEOUT_MS);
  }

  private waitTyping(startedAt: number): Promise<void> {
    const remaining = MIN_TYPING_MS - (Date.now() - startedAt);
    return remaining > 0 ? new Promise((resolve) => setTimeout(resolve, remaining)) : Promise.resolve();
  }

  private push(message: ChatMessage): void {
    this.messages.update((m) => [...m, message]);
  }
}

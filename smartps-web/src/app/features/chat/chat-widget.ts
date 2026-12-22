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
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { skip } from 'rxjs';
import { Api } from '../../api/api';
import { askChatbot, getChatbotMenu } from '../../api/functions';
import { ChatAction, ChatCategory, ChatQuestion } from '../../api/models';
import { SpsIcon } from '../../shared/ui/icon';

/** Lựa chọn hiện dưới tin nhắn mới nhất của bot: các chủ đề, nút mở lại chủ đề, hoặc các câu hỏi của một chủ đề. */
type ChatChoices = 'topics' | 'more' | { readonly category: string };

interface ChatMessage {
  readonly from: 'bot' | 'user';
  /** Chữ cố định (câu trả lời server, câu khách chọn/gõ). */
  readonly text?: string;
  /** Khoá i18n của câu hệ thống: dịch lúc hiển thị nên luôn đúng ngôn ngữ đang chọn. */
  readonly key?: string;
  readonly actions: readonly ChatAction[];
  readonly choices?: ChatChoices;
  /** Câu trả lời chứa dữ liệu riêng của khách (vé, xe, lượt gửi): không gửi kèm làm ngữ cảnh cho AI. */
  readonly personal?: boolean;
}

interface ChoiceChip {
  readonly label: string;
  readonly pick: () => void;
}

/** Thời gian tối thiểu hiện "đang nhập" trước khi bot trả lời (cảm giác trò chuyện tự nhiên). */
const MIN_TYPING_MS = 1500;

/** Khớp giới hạn của server (AskChatbotValidator.MaxLength). */
const MAX_LENGTH = 300;

/** Số tin gần nhất gửi kèm để bot hiểu câu hỏi nối tiếp (khớp AskChatbotValidator). */
const HISTORY_TURNS = 6;
const HISTORY_TEXT = 800;
const PERSONAL_INTENTS: readonly string[] = ['MyTicketExpiry', 'MyQuota', 'MyYesterdaySessions'];

/** Khách báo mất loại thẻ bãi không có: hiện ngay các lựa chọn mất thẻ để khách chọn đúng loại. */
const LOST_CARD_CLARIFY = 'UnsupportedLostCard';
const LOST_CARD_CATEGORY = 'lostcard';

/** Khách không hỏi gì trong khoảng này thì phiên trò chuyện kết thúc. */
const SESSION_TIMEOUT_MS = 5 * 60 * 1000;

/**
 * Chatbot lai: khách chọn chủ đề/câu hỏi ngay trong cuộc trò chuyện hoặc tự gõ. Mọi con số (giá, hạn vé, chỗ trống) do server trả; bot chỉ hiển thị.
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
              <button
                type="button"
                class="icon-btn"
                [attr.aria-label]="t('chat.close')"
                (click)="close()"
              >
                <sps-icon name="close" [size]="18" />
              </button>
            </span>
          </header>

          <div class="log" #log aria-live="polite">
            @for (m of messages(); track $index; let last = $last) {
              <div class="row" [class.user]="m.from === 'user'">
                <div class="bubble">{{ m.key ? t(m.key) : m.text }}</div>
                @if (m.actions.length > 0) {
                  <div class="actions">
                    @for (a of m.actions; track a.url) {
                      <button type="button" class="chip action" (click)="go(a)">
                        {{ a.label }}
                      </button>
                    }
                  </div>
                }
                @if (last && !busy() && !ended() && m.choices) {
                  <div class="choices">
                    @for (c of chipsOf(m.choices); track c.label) {
                      <button type="button" class="chip" (click)="c.pick()">{{ c.label }}</button>
                    }
                  </div>
                }
              </div>
            }
            @if (menuFailed()) {
              <div class="row">
                <p class="menu-error" role="alert">{{ t('chat.menuError') }}</p>
                <button type="button" class="chip" (click)="loadMenu()">
                  {{ t('chat.retry') }}
                </button>
              </div>
            }
            @if (busy()) {
              <div class="row" role="status" [attr.aria-label]="t('chat.typing')">
                <div class="bubble typing" aria-hidden="true">
                  <span></span><span></span><span></span>
                </div>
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

      <button type="button" class="fab" [class.opened]="open()" [attr.aria-label]="t('chat.open')" (click)="toggle()">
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
    .menu-error {
      margin: 0;
      font-size: 0.85rem;
      color: var(--sps-danger);
    }
    .choices {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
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
    .send.restart {
      padding: 10px 18px;
    }
    .note {
      margin: 0;
      padding: 0 14px 10px;
      font-size: 0.72rem;
      color: var(--sps-text-subtle);
    }
    .log {
      overscroll-behavior: contain;
    }
    .chip {
      font-family: inherit;
    }
    /* Điện thoại (dọc hoặc xoay ngang): khung chat kín màn hình, nút đủ lớn để bấm bằng ngón tay */
    @media (max-width: 600px), (max-height: 500px) {
      .panel {
        position: fixed;
        top: var(--chat-top, 0);
        left: 0;
        width: 100%;
        height: var(--chat-height, 100dvh);
        border: 0;
        border-radius: 0;
      }
      .fab.opened {
        display: none;
      }
      .head {
        padding: 4px 6px 4px 16px;
      }
      .head strong,
      .text-btn {
        white-space: nowrap;
      }
      .head-actions {
        gap: 0;
      }
      .text-btn {
        min-height: 44px;
        padding: 0 8px;
      }
      .icon-btn {
        width: 44px;
        height: 44px;
      }
      .choices,
      .actions {
        gap: 8px;
      }
      .chip {
        min-height: 40px;
        padding: 8px 14px;
        font-size: 0.88rem;
      }
      .composer .send {
        min-height: 44px;
      }
    }
    /* Màn thấp (bàn phím đang mở, xoay ngang): nhường chỗ cho tin nhắn */
    @media (max-height: 500px) {
      .composer {
        padding: 6px 14px;
      }
      .note {
        padding-bottom: 6px;
        font-size: 0.66rem;
        line-height: 1.3;
      }
    }
  `,
})
export class ChatWidget {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private idleTimer: ReturnType<typeof setTimeout> | undefined;
  /** Tăng mỗi khi cuộc trò chuyện bị xoá/bắt đầu lại: câu trả lời đến trễ của cuộc cũ sẽ bị bỏ. */
  private conversation = 0;
  /** Câu trong menu đã hỏi ở cuộc trò chuyện này: không gợi ý lại ngay sau câu trả lời. */
  private readonly asked = new Set<string>();
  /** Luân phiên cách nói để bot không lặp y một câu mỗi lần khách đổi chủ đề. */
  private variant = 0;

  protected readonly maxLength = MAX_LENGTH;
  protected readonly open = signal(false);
  protected readonly busy = signal(false);
  protected readonly messages = signal<readonly ChatMessage[]>([]);
  protected readonly ended = signal(false);
  protected readonly menu = signal<readonly ChatCategory[]>([]);
  protected readonly menuFailed = signal(false);

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.idleTimer));
    // Câu trả lời của server là chữ cố định theo ngôn ngữ lúc hỏi: đổi ngôn ngữ thì bắt đầu lại cuộc trò chuyện cho đồng nhất.
    this.transloco.langChanges$.pipe(skip(1), takeUntilDestroyed()).subscribe(() => {
      if (this.open()) {
        this.startOver();
      } else {
        this.messages.set([]);
      }
    });
    // Bàn phím điện thoại che một phần màn hình: khung chat co theo phần còn nhìn thấy và giữ tin mới nhất trong tầm mắt
    const viewport = typeof window === 'undefined' ? null : window.visualViewport;
    if (viewport) {
      const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
      const fit = () => {
        host.style.setProperty('--chat-height', `${viewport.height}px`);
        host.style.setProperty('--chat-top', `${viewport.offsetTop}px`);
        const el = this.log()?.nativeElement;
        el?.scrollTo({ top: el.scrollHeight });
      };
      fit();
      viewport.addEventListener('resize', fit);
      viewport.addEventListener('scroll', fit);
      inject(DestroyRef).onDestroy(() => {
        viewport.removeEventListener('resize', fit);
        viewport.removeEventListener('scroll', fit);
      });
    }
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
    this.conversation++;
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
    this.startOver();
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

  /** Các nút chọn dưới tin nhắn cuối: danh sách chủ đề, hoặc các câu hỏi của một chủ đề kèm nút quay lại chủ đề. */
  protected chipsOf(choices: ChatChoices): readonly ChoiceChip[] {
    if (choices === 'topics') {
      return this.menu().map((c) => ({
        label: this.translated(`chat.cat.${c.id}`, c.title),
        pick: () => this.pickCategory(c),
      }));
    }

    const more = {
      label: this.transloco.translate('chat.otherTopics'),
      pick: () => this.pickTopics(),
    };
    const category =
      choices === 'more' ? undefined : this.menu().find((c) => c.id === choices.category);
    if (!category) {
      return [more];
    }

    return [
      ...category.questions
        .filter((q) => !this.asked.has(q.id))
        .map((q) => ({
          label: this.translated(`chat.q.${q.id}`, q.text),
          pick: () => this.pickQuestion(q, category),
        })),
      more,
    ];
  }

  /** Tự gõ câu hỏi: khớp kịch bản thì trả câu mẫu, ngoài kịch bản thì server nhờ AI trả lời. */
  protected submit(input: HTMLInputElement): void {
    const message = input.value.trim().slice(0, MAX_LENGTH);
    if (message.length === 0 || this.busy()) {
      return;
    }

    input.value = '';
    void this.ask({ message }, message, 'more');
  }

  /** Khách chủ động kết thúc phiên (khác nút X chỉ thu nhỏ khung chat). */
  protected endSession(): void {
    clearTimeout(this.idleTimer);
    this.push({ from: 'bot', key: 'chat.endedByUser', actions: [] });
    this.ended.set(true);
  }

  /** Bắt đầu lại sau khi phiên kết thúc: xoá hội thoại cũ và chào lại. */
  protected restart(): void {
    this.ended.set(false);
    this.startOver();
  }

  protected go(action: ChatAction): void {
    void this.router.navigateByUrl(action.url);
    this.open.set(false);
  }

  /** Lời chào kèm danh sách chủ đề: hiện ngay lần đầu cuộc trò chuyện. */
  private startOver(): void {
    this.conversation++;
    this.asked.clear();
    this.variant = 0;
    clearTimeout(this.idleTimer);
    this.messages.set([{ from: 'bot', key: 'chat.greeting', actions: [], choices: 'topics' }]);
    this.startIdleTimer();
  }

  private pickCategory(category: ChatCategory): void {
    this.push({
      from: 'user',
      text: this.translated(`chat.cat.${category.id}`, category.title),
      actions: [],
    });
    // Khách chủ động mở lại chủ đề thì hiện đủ câu hỏi, kể cả câu đã hỏi
    category.questions.forEach((q) => this.asked.delete(q.id));
    this.push({
      from: 'bot',
      key: this.vary('chat.pickQuestion'),
      actions: [],
      choices: { category: category.id },
    });
    this.startIdleTimer();
  }

  private pickTopics(): void {
    this.push({ from: 'user', key: 'chat.otherTopics', actions: [] });
    this.push({ from: 'bot', key: this.vary('chat.pickTopic'), actions: [], choices: 'topics' });
    this.startIdleTimer();
  }

  private pickQuestion(question: ChatQuestion, category: ChatCategory): void {
    if (this.busy()) {
      return;
    }

    this.asked.add(question.id);
    void this.ask(
      { questionId: question.id },
      this.translated(`chat.q.${question.id}`, question.text),
      {
        category: category.id,
      },
    );
  }

  /** Mỗi câu dẫn có 3 cách nói (khoá .0, .1, .2), dùng lần lượt. */
  private vary(key: string): string {
    return `${key}.${this.variant++ % 3}`;
  }

  private translated(key: string, fallback: string): string {
    const value = this.transloco.translate(key);
    return value === key ? fallback : value;
  }

  /** Hỏi server; gợi ý hỏi tiếp gắn ngay dưới câu trả lời, không kèm lời dẫn để khỏi lặp. */
  private async ask(
    target: { questionId?: string; message?: string },
    display: string,
    next: ChatChoices,
  ): Promise<void> {
    const history = target.message ? this.history() : [];
    this.push({ from: 'user', text: display, actions: [] });
    clearTimeout(this.idleTimer);
    const conversation = this.conversation;
    this.busy.set(true);
    const startedAt = Date.now();
    try {
      const reply = await this.api.invoke(askChatbot, {
        body: { ...target, lang: this.transloco.getActiveLang(), history },
      });
      await this.waitTyping(startedAt);
      if (conversation !== this.conversation) {
        return;
      }

      this.push({
        from: 'bot',
        text: reply.text,
        actions: reply.actions,
        choices: reply.intent === LOST_CARD_CLARIFY ? { category: LOST_CARD_CATEGORY } : next,
        personal: PERSONAL_INTENTS.includes(reply.intent),
      });
    } catch {
      // Lỗi mạng hoặc vượt giới hạn tần suất: báo chung, không lộ mã kỹ thuật
      await this.waitTyping(startedAt);
      if (conversation === this.conversation) {
        this.push({ from: 'bot', key: 'chat.error', actions: [], choices: next });
      }
    } finally {
      this.busy.set(false);
      if (conversation === this.conversation) {
        this.startIdleTimer();
      }
    }
  }

  private history(): { from: string; text: string }[] {
    return this.messages()
      .filter((m) => m.text && !m.personal)
      .slice(-HISTORY_TURNS)
      .map((m) => ({ from: m.from, text: (m.text ?? '').slice(0, HISTORY_TEXT) }));
  }

  /** Đếm 5 phút từ lần tương tác cuối của bot; quá hạn thì kết thúc phiên. */
  private startIdleTimer(): void {
    clearTimeout(this.idleTimer);
    this.idleTimer = setTimeout(() => {
      this.push({ from: 'bot', key: 'chat.ended', actions: [] });
      this.ended.set(true);
    }, SESSION_TIMEOUT_MS);
  }

  private waitTyping(startedAt: number): Promise<void> {
    const remaining = MIN_TYPING_MS - (Date.now() - startedAt);
    return remaining > 0
      ? new Promise((resolve) => setTimeout(resolve, remaining))
      : Promise.resolve();
  }

  private push(message: ChatMessage): void {
    this.messages.update((m) => [...m, message]);
  }
}

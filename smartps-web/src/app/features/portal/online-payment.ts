import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getRegistrationPayment, startRegistrationPayment } from '../../api/functions';
import { OnlinePaymentInfo } from '../../api/models';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { MoneyDuePipe } from '../../shared/format/format.pipes';

const POLL_MS = 5_000;
const POLL_LIMIT = 120;

/**
 * Thanh toán VietQR cho đơn đã duyệt (PLAN 4.6): mở giao dịch, hiện mã QR (ảnh SVG từ server, không dùng innerHTML)
 * rồi hỏi trạng thái mỗi 5 giây tới khi tiền về. Webhook là nguồn xác nhận chính; hỏi lại chỉ để cập nhật giao diện.
 */
@Component({
  selector: 'sps-online-payment',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, TranslocoDirective, MoneyDuePipe],
  template: `
    <section *transloco="let t" class="sps-card pay">
      <h2>{{ t('portal.payment.title') }}</h2>
      @if (info(); as p) {
        @if (p.qrImage) {
          <img
            [src]="p.qrImage"
            [alt]="t('portal.payment.qrAlt')"
            width="220"
            height="220"
            class="qr"
          />
        }
        <p>
          {{ t('portal.payment.amount') }}: <strong>{{ p.amount | moneyDue }}</strong>
        </p>
        @if (p.checkoutUrl) {
          <a mat-stroked-button [href]="p.checkoutUrl" target="_blank" rel="noopener noreferrer">
            {{ t('portal.payment.openBank') }}
          </a>
        }
        <p class="sps-muted" role="status">{{ t('portal.payment.waiting') }}</p>
      } @else {
        <p>{{ t('portal.payment.intro') }}</p>
        <button mat-flat-button type="button" (click)="start()" [disabled]="busy()">
          {{ t('portal.payment.start') }}
        </button>
      }
      <p class="sps-error" role="alert">{{ errorText.message(error()) }}</p>
    </section>
  `,
  styles: `
    .pay {
      margin-top: 12px;
    }
    h2 {
      font-size: 1.05rem;
      margin: 0 0 8px;
    }
    .qr {
      display: block;
      margin: 8px auto;
      background: #fff;
    }
  `,
})
export class OnlinePayment implements OnInit {
  private readonly api = inject(Api);
  protected readonly errorText = inject(ErrorText);

  readonly requestCode = input.required<string>();
  /** Khách đã chọn thanh toán QR: hiện mã ngay, không bắt bấm thêm một nút nữa. */
  readonly autoStart = input(false);
  /** Phát khi đơn đã hoàn tất để trang cha tải lại. */
  readonly completed = output();

  protected readonly info = signal<OnlinePaymentInfo | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<AppError | null>(null);
  private timer: ReturnType<typeof setTimeout> | null = null;
  private polls = 0;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stop());
  }

  ngOnInit(): void {
    if (this.autoStart()) {
      void this.start();
    }
  }

  protected async start(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      this.info.set(
        await this.api.invoke(startRegistrationPayment, { requestCode: this.requestCode() }),
      );
      this.schedule();
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.busy.set(false);
    }
  }

  private schedule(): void {
    this.stop();
    if (this.polls++ < POLL_LIMIT) {
      this.timer = setTimeout(() => void this.poll(), POLL_MS);
    }
  }

  private async poll(): Promise<void> {
    try {
      const status = await this.api.invoke(getRegistrationPayment, {
        requestCode: this.requestCode(),
      });
      if (status.requestStatus === 'Completed' || status.status === 'Paid') {
        this.completed.emit();
        return;
      }
    } catch {
      // Mất mạng tạm thời: thử lại ở lượt sau
    }

    this.schedule();
  }

  private stop(): void {
    if (this.timer) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }
}

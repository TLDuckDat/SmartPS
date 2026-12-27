import { Component, DestroyRef, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Api } from '../api/api';
import { generateExitQr, lockMyVehicle, receiveParkingTicket } from '../api/functions';
import { ExitTicket } from '../api/models';

/** Ghi biển số và giờ vào lên ảnh QR để khách tìm lại đúng vé trong thư viện ảnh. */
async function labelledTicket(t: ExitTicket): Promise<string> {
  const plain = 'data:image/png;base64,' + t.png;
  try {
    const qr = new Image();
    qr.src = plain;
    await qr.decode();
    const canvas = document.createElement('canvas');
    canvas.width = 720;
    canvas.height = 860;
    const g = canvas.getContext('2d');
    if (!g) return plain;
    g.fillStyle = 'white';
    g.fillRect(0, 0, canvas.width, canvas.height);
    g.drawImage(qr, 40, 180, 640, 640);
    g.fillStyle = '#142c42';
    g.textAlign = 'center';
    g.font = 'bold 64px sans-serif';
    g.fillText(t.plate, 360, 90);
    g.font = '30px sans-serif';
    const entered = new Intl.DateTimeFormat('vi-VN', {
      dateStyle: 'short',
      timeStyle: 'short',
      timeZone: 'Asia/Ho_Chi_Minh',
    }).format(new Date(t.entered));
    g.fillText(`SmartPS · Vé lấy xe · ${entered}`, 360, 145);
    return canvas.toDataURL('image/png');
  } catch {
    return plain;
  }
}

@Component({
  selector: 'sps-receive-ticket',
  imports: [DatePipe],
  template: ` <main>
    <small>SmartPS · VÉ GỬI XE ĐIỆN TỬ</small>
    @if (ticket(); as t) {
      <h1>{{ t.plate }}</h1>
      <p>{{ t.vehicleType }} · {{ t.entered | date: 'dd/MM/yyyy HH:mm' : '+0700' }}</p>
      <img [src]="image()" alt="Mã QR lấy xe" />
      <p class="save">
        <strong>Cách chắc nhất: chụp màn hình ngay bây giờ.</strong>
        Đây là vé lấy xe, đưa cho nhân viên quét khi ra.
      </p>
      @if (shareable()) {
        <button type="button" class="primary" (click)="share()">Lưu ảnh vé</button>
        <p>Bấm nút trên rồi chọn <strong>Lưu hình ảnh</strong> trong bảng chia sẻ.</p>
      } @else {
        <a [href]="image()" [download]="fileName()" (click)="hint.set(true)">Tải ảnh vé</a>
      }
      @if (hint()) {
        <p role="status">
          Không thấy ảnh trong thư viện? Hãy chụp màn hình, hoặc nhấn giữ ảnh QR rồi chọn Lưu ảnh.
        </p>
      }
    } @else {
      <p role="status">{{ message() }}</p>
    }
  </main>`,
  styles: `
    main {
      max-width: 390px;
      margin: 5vh auto;
      text-align: center;
      padding: 24px;
      background: white;
      color: #142c42;
      border-radius: 20px;
      box-shadow: 0 12px 40px #1232;
    }
    small {
      font-weight: 700;
      letter-spacing: 1px;
      color: #106858;
    }
    h1 {
      margin: 18px 0 0;
    }
    p {
      font-size: 14px;
      line-height: 1.6;
    }
    img {
      width: min(100%, 310px);
    }
    .save {
      background: #fff6dd;
      border-radius: 10px;
      padding: 12px;
    }
    .save strong {
      display: block;
    }
    a,
    button {
      display: block;
      padding: 14px;
      border-radius: 10px;
      font-weight: 600;
      text-decoration: none;
      background: #006b57;
      color: white;
    }
    button {
      margin: 10px auto;
      border: 0;
      background: #eef7f4;
      color: #006b57;
    }
    button.primary {
      width: 100%;
      font-size: 16px;
      background: #006b57;
      color: white;
    }
  `,
})
export class ReceiveTicketPage {
  private api = inject(Api);
  protected ticket = signal<ExitTicket | null>(null);
  protected message = signal('Đang nhận vé…');
  protected shareable = signal(false);
  protected hint = signal(false);
  protected image = signal('');
  private file?: File;
  protected fileName() {
    return `SmartPS-${this.ticket()?.plate.replace(/[^0-9A-Za-z]/g, '') ?? ''}.png`;
  }
  constructor() {
    const code = location.hash.slice(1);
    history.replaceState(history.state, '', location.pathname);
    if (!/^[0-9A-F]{64}$/.test(code)) {
      this.message.set('Quét mã tại cổng vào để nhận vé.');
      return;
    }
    this.api
      .invoke(receiveParkingTicket, { body: { code } })
      .then((t) => this.show(t))
      .catch(() =>
        this.message.set(
          'Không nhận được vé. Mã có thể đã dùng hoặc hết hạn. Vui lòng liên hệ nhân viên tại cổng.',
        ),
      );
  }
  private async show(t: ExitTicket) {
    this.image.set('data:image/png;base64,' + t.png);
    this.ticket.set(t);
    this.image.set(await labelledTicket(t));
    const bytes = Uint8Array.from(atob(this.image().split(',')[1]), (c) => c.charCodeAt(0));
    this.file = new File([bytes], this.fileName(), { type: 'image/png' });
    this.shareable.set(navigator.canShare?.({ files: [this.file] }) ?? false);
  }
  protected async share() {
    this.hint.set(true);
    if (this.file) await navigator.share({ files: [this.file] }).catch(() => undefined);
  }
}

@Component({
  selector: 'sps-exit-ticket',
  template: ` @if (locked() || held()) {
      <strong>Xe đang khóa • liên hệ quản lý</strong>
    } @else {
      @if (monthly()) {
        <button [disabled]="busy()" (click)="show()">
          {{ png() ? 'Đóng QR' : 'Mã QR lấy xe' }}
        </button>
      }
      <button class="danger" (click)="lock()">Khóa xe khẩn cấp</button>
      @if (png()) {
        <div>
          <img [src]="'data:image/png;base64,' + png()" alt="QR lấy xe" />
          <p>Mã tự đổi sau 60 giây. Mở tại cổng ra.</p>
        </div>
      }
      <span role="status">{{ message() }}</span>
    }`,
  styles: `
    button {
      border: 0;
      background: #006b57;
      color: white;
      padding: 10px;
      border-radius: 8px;
      margin: 4px;
      cursor: pointer;
    }
    .danger {
      background: #a42032;
    }
    img {
      width: min(100%, 270px);
    }
    div {
      text-align: center;
    }
  `,
})
export class ExitTicketPanel {
  id = input.required<number>();
  locked = input(false);
  monthly = input(false);
  protected held = signal(false);
  protected busy = signal(false);
  protected png = signal('');
  protected message = signal('');
  private api = inject(Api);
  private timer?: ReturnType<typeof setTimeout>;
  private destroyed = false;
  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.destroyed = true;
      this.stop();
    });
  }
  private stop() {
    clearTimeout(this.timer);
    this.png.set('');
  }
  protected async show() {
    if (this.png()) {
      this.stop();
      return;
    }
    this.busy.set(true);
    this.message.set('');
    try {
      const t = await this.api.invoke(generateExitQr, { id: this.id() });
      if (this.destroyed || this.held() || this.locked()) return;
      this.png.set(t.png);
      this.timer = setTimeout(() => {
        this.stop();
        void this.show();
      }, 60000);
    } catch {
      this.message.set('Không cấp được mã. Kiểm tra trạng thái xe hoặc liên hệ nhân viên.');
    } finally {
      this.busy.set(false);
    }
  }
  protected async lock() {
    if (!confirm('Khóa xe ngay? Chỉ quản lý có thể gỡ khóa sau khi xác minh.')) return;
    this.stop();
    try {
      await this.api.invoke(lockMyVehicle, { id: this.id() });
      this.held.set(true);
      this.stop();
    } catch {
      this.message.set('Chưa xác nhận khóa xe. Hãy báo ngay cho bảo vệ.');
    }
  }
}

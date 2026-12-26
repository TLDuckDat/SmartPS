import { approveExitException, unlockExit } from '../../../api/functions';
import { ChangeDetectionStrategy, Component, computed, inject, resource } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getParkingSession } from '../../../api/functions';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import {
  DurationPipe,
  MoneyPipe,
  PlatePipe,
  VnDateTimePipe,
} from '../../../shared/format/format.pipes';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

/** Chi tiết một lượt gửi xe: thông tin vào/ra, chi tiết cước đã chốt và các giao dịch thanh toán. */
@Component({
  selector: 'sps-session-detail-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatDialogModule,
    MatButtonModule,
    TranslocoDirective,
    CatalogNamePipe,
    DurationPipe,
    MoneyPipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <h2 mat-dialog-title>{{ t('admin.sessions.title') }}</h2>
      <mat-dialog-content>
        <sps-list-status [loading]="detail.isLoading()" [error]="detail.error()" />
        @if (detail.value(); as d) {
          <dl class="grid">
            <dt>{{ t('admin.sessions.ticketCode') }}</dt>
            <dd class="sps-mono">{{ d.session.ticketCode }}</dd>
            <dt>{{ t('common.plate') }}</dt>
            <dd class="sps-mono">{{ d.session.licensePlate | plate }}</dd>
            <dt>{{ t('common.vehicleType') }}</dt>
            <dd>{{ d.session.vehicleTypeName | catalogName }}</dd>
            <dt>{{ t('admin.sessions.slot') }}</dt>
            <dd>{{ d.session.slotCode ?? '—' }}</dd>
            <dt>{{ t('common.customer') }}</dt>
            <dd>
              {{ d.session.customerName ?? '—' }} ({{
                t('enums.CustomerType.' + d.session.customerType)
              }})
            </dd>
            <dt>{{ t('admin.sessions.checkIn') }}</dt>
            <dd>{{ d.session.checkInTime | vnDateTime }}</dd>
            <dt>{{ t('admin.sessions.checkOut') }}</dt>
            <dd>{{ d.session.checkOutTime | vnDateTime }}</dd>
            <dt>{{ t('admin.sessions.duration') }}</dt>
            <dd>{{ d.session.checkInTime | duration: d.session.checkOutTime }}</dd>
            <dt>{{ t('admin.sessions.fee') }}</dt>
            <dd>{{ d.session.totalFee | money }}</dd>
            <dt>{{ t('admin.sessions.payment') }}</dt>
            <dd>{{ t('enums.PaymentMethod.' + d.session.paymentMethod) }}</dd>
            <dt>{{ t('common.status') }}</dt>
            <dd>
              <span class="sps-chip" [class]="tone(d.session.status)">{{
                t('enums.SessionStatus.' + d.session.status)
              }}</span>
            </dd>
            <dt>{{ t('admin.sessions.createdBy') }}</dt>
            <dd>{{ d.createdBy ?? '—' }}</dd>
          </dl>

          @if (d.session.locked || d.session.awaitingApproval) {
            <button mat-button (click)="review(!!d.session.locked)">
              {{ d.session.locked ? 'Xe đang khóa • Gỡ khóa' : 'Duyệt ngoại lệ 5 phút' }}
            </button>
          }
          @if (feeBreakdown(); as breakdown) {
            <h3>{{ t('admin.sessions.feeBreakdown') }}</h3>
            <pre class="breakdown">{{ breakdown }}</pre>
          }

          @if (d.payments.length) {
            <h3>{{ t('admin.sessions.payments') }}</h3>
            <ul class="payments">
              @for (p of d.payments; track p.paymentId) {
                <li>
                  {{ p.createdAt | vnDateTime }} · {{ t('enums.PaymentMethod.' + p.method) }} ·
                  {{ p.amount | money }} ·
                  <span class="sps-chip" [class]="tone(p.status)">{{
                    t('enums.PaymentStatus.' + p.status)
                  }}</span>
                </li>
              }
            </ul>
          }
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button mat-dialog-close type="button">{{ t('common.close') }}</button>
      </mat-dialog-actions>
    </ng-container>
  `,
  styles: `
    .grid {
      display: grid;
      grid-template-columns: max-content 1fr;
      gap: 6px 16px;
      margin: 0;
    }
    dt {
      opacity: 0.7;
    }
    dd {
      margin: 0;
    }
    .breakdown {
      background: var(--sps-surface);
      padding: 8px;
      border-radius: 8px;
      white-space: pre-wrap;
      font-size: 0.8rem;
    }
    .payments {
      padding-left: 18px;
    }
  `,
})
export class SessionDetailDialog {
  protected async review(unlock: boolean) {
    const reason = prompt('Xác nhận đã đối chiếu giấy tờ và ảnh xe vào. Nhập lý do');
    if (!reason?.trim()) return;
    const params = { id: this.sessionId, body: { reason } };
    try {
      if (unlock) await this.api.invoke(unlockExit, params);
      else await this.api.invoke(approveExitException, params);
      this.detail.reload();
    } catch {
      alert('Không thể xử lý. Kiểm tra quyền quản lý và trạng thái yêu cầu.');
    }
  }
  private readonly api = inject(Api);
  private readonly sessionId = inject<number>(MAT_DIALOG_DATA);

  protected readonly tone = statusTone;
  protected readonly detail = resource({
    loader: () => this.api.invoke(getParkingSession, { sessionId: this.sessionId }),
  });

  /** Chi tiết cước là JSON do server chốt lúc xe ra; hiển thị dạng thụt lề (text – không render HTML). */
  protected readonly feeBreakdown = computed(() => {
    const raw = this.detail.value()?.feeBreakdownJson;
    if (!raw) {
      return null;
    }

    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  });
}

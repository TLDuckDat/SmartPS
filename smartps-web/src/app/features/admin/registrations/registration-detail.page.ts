import { MatDialog } from '@angular/material/dialog';
import { confirmTransfer } from '../ticket-qr.dialog';
import { ticketShiftError } from '../ticket-shift';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  resource,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatRadioModule } from '@angular/material/radio';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import {
  confirmRegistrationPayment,
  quoteRegistrationQr,
  getRegistration,
  reviewRegistration,
} from '../../../api/functions';
import { ReviewDecision } from '../../../api/models';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { SessionStore } from '../../../core/auth/session.store';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { FileDownload } from '../../../shared/files/file-download';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { MoneyDuePipe, PlatePipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { ListStatus } from '../../../shared/ui/list-status';
import { AttachmentList } from '../../../shared/ui/attachment-list';
import { statusTone } from '../../../shared/ui/status-tone';

const REJECT_REASONS = [
  'Blacklisted',
  'InvalidInformation',
  'PlateConflict',
  'QuotaExceeded',
  'Duplicate',
  'Other',
] as const;

/**
 * Chi tiết đơn + kết quả kiểm tra tự động; duyệt / yêu cầu bổ sung / từ chối và xác nhận thu tiền tại quầy.
 * Mỗi thao tác gửi kèm rowVersion – người khác xử lý trước thì server trả 409 và trang tải lại.
 */
@Component({
  selector: 'sps-registration-detail-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    FormsModule,
    MatButtonModule,
    MatRadioModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyDuePipe,
    VnDateTimePipe,
    ListStatus,
    AttachmentList,
  ],
  templateUrl: './registration-detail.page.html',
  styles: `
    .grid {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
      gap: 12px;
      margin-bottom: 12px;
    }
    dl {
      display: grid;
      grid-template-columns: auto 1fr;
      gap: 6px 16px;
      margin: 0;
    }
    dt {
      opacity: 0.75;
    }
    dd {
      margin: 0;
      word-break: break-word;
    }
    h2 {
      font-size: 1.05rem;
      margin: 0 0 10px;
    }
    .checks {
      list-style: none;
      padding: 0;
      margin: 0;
      display: grid;
      gap: 6px;
    }
    .actions {
      display: grid;
      gap: 8px;
      max-width: 520px;
    }
    .pay-method {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 24px;
      margin-bottom: 12px;
    }
    .buttons {
      display: flex;
      flex-wrap: wrap;
      gap: 8px;
    }
    .ok {
      color: var(--sps-success);
    }
  `,
})
export class RegistrationDetailPage {
  private readonly dialog = inject(MatDialog);
  private readonly api = inject(Api);
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  private readonly files = inject(FileDownload);

  readonly requestCode = input.required<string>();

  protected readonly reasons = REJECT_REASONS;
  protected readonly tone = statusTone;
  protected readonly canReview = computed(() =>
    this.session.hasPermission(PERMISSIONS.registrationReview),
  );

  protected readonly data = resource({
    params: () => ({ requestCode: this.requestCode() }),
    loader: ({ params }) => this.api.invoke(getRegistration, params),
  });
  protected readonly blocked = computed(
    () => this.data.hasValue() && this.data.value().checks.some((c) => c.level === 'Blocking'),
  );

  protected note = '';
  protected reason: (typeof REJECT_REASONS)[number] | '' = '';
  protected readonly busy = signal(false);
  protected readonly error = signal<AppError | null>(null);
  protected readonly issuedTicket = signal<string | null>(null);

  protected review(decision: ReviewDecision): Promise<void> {
    return this.act(async (rowVersion) => {
      if (decision === 'Approve' && this.data.value()?.request.quotedAmount === 0) {
        const error = await ticketShiftError(this.api);
        if (error) {
          this.error.set(error);
          return;
        }
      }
      await this.api.invoke(reviewRegistration, {
        requestCode: this.requestCode(),
        body: {
          decision,
          reasonCode: decision === 'Reject' ? this.reason || null : null,
          note: this.note.trim() || null,
          rowVersion,
        },
      });
    });
  }

  protected readonly counterMethod = signal<'Cash' | 'VietQR'>('Cash');

  protected confirmPayment(): Promise<void> {
    return this.act(async (rowVersion) => {
      const error = await ticketShiftError(this.api);
      if (error) {
        this.error.set(error);
        return;
      }
      const method = this.counterMethod();
      if (method === 'VietQR') {
        const quote = await this.api.invoke(quoteRegistrationQr, { requestCode: this.requestCode() });
        if (!(await confirmTransfer(this.dialog, quote))) return;
      }
      const result = await this.api.invoke(confirmRegistrationPayment, {
        requestCode: this.requestCode(),
        body: { rowVersion, method },
      });
      this.issuedTicket.set(result.ticketCode);
    });
  }

  protected async downloadReceipt(): Promise<void> {
    const code = this.requestCode();
    this.error.set(null);
    try {
      await this.files.get(
        `/api/v1/admin/registrations/${encodeURIComponent(code)}/receipt?lang=vi`,
        `bien-nhan-${code}.pdf`,
      );
    } catch (error) {
      this.error.set(toAppError(error));
    }
  }

  private async act(action: (rowVersion: string) => Promise<void>): Promise<void> {
    if (!this.data.hasValue() || this.busy()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      await action(this.data.value().rowVersion);
      this.note = '';
      this.reason = '';
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.busy.set(false);
      this.data.reload();
    }
  }
}

import { ChangeDetectionStrategy, Component, inject, input, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import {
  cancelMyRegistration,
  getMyRegistration,
  resubmitMyRegistration,
} from '../../api/functions';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { FileDownload } from '../../shared/files/file-download';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import { MoneyDuePipe, PlatePipe, VnDateTimePipe } from '../../shared/format/format.pipes';
import { ListStatus } from '../../shared/ui/list-status';
import { statusTone } from '../../shared/ui/status-tone';
import { PublicConfigStore } from '../../core/public-config';
import { OnlinePayment } from './online-payment';
import { AttachmentList } from '../../shared/ui/attachment-list';

/** Chi tiết một đơn của khách: trạng thái, hướng dẫn bước tiếp theo, huỷ hoặc bổ sung khi được yêu cầu. */
@Component({
  selector: 'sps-portal-registration-detail-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    FormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyDuePipe,
    VnDateTimePipe,
    ListStatus,
    OnlinePayment,
    AttachmentList,
  ],
  template: `
    <ng-container *transloco="let t">
      <div class="sps-page-header">
        <h1 class="sps-mono">{{ requestCode() }}</h1>
        <a mat-button routerLink="/portal/registrations">{{ t('common.back') }}</a>
      </div>
      <sps-list-status [loading]="data.isLoading() && !data.hasValue()" [error]="data.error()" />
      @if (data.hasValue()) {
        @let r = data.value();
        <section class="sps-card">
          <p class="status">
            <span class="sps-chip" [class]="tone(r.status)">{{
              t('enums.RegistrationStatus.' + r.status)
            }}</span>
          </p>
          <p class="next">
            {{ t('portal.registrations.next.' + r.status, { ticket: r.resultTicketCode }) }}
          </p>
          @if (r.status === 'AwaitingPayment' && r.expiresAt) {
            <p class="deadline">
              {{ t('portal.registrations.payBy', { time: (r.expiresAt | vnDateTime) }) }}
            </p>
          }
          <dl>
            <dt>{{ t('admin.registrations.type') }}</dt>
            <dd>{{ t('enums.RegistrationType.' + r.type) }}</dd>
            <dt>{{ t('common.plate') }}</dt>
            <dd>{{ r.licensePlate | plate }} · {{ r.vehicleTypeName | catalogName }}</dd>
            @if (r.existingTicketCode) {
              <dt>{{ t('admin.registrations.ticket') }}</dt>
              <dd class="sps-mono">{{ r.existingTicketCode }}</dd>
            }
            @if (r.durationMonths > 0) {
              <dt>{{ t('portal.tickets.package') }}</dt>
              <dd>{{ t('portal.tickets.months', { count: r.durationMonths }) }}</dd>
            }
            <dt>{{ t('common.amount') }}</dt>
            <dd>{{ r.quotedAmount | moneyDue }}</dd>
            <dt>{{ t('admin.registrations.submittedAt') }}</dt>
            <dd>{{ r.submittedAt | vnDateTime }}</dd>
            @if (r.reviewNote) {
              <dt>{{ t('portal.registrations.staffNote') }}</dt>
              <dd>{{ r.reviewNote }}</dd>
            }
            @if (r.rejectReasonCode) {
              <dt>{{ t('admin.registrations.reason') }}</dt>
              <dd>{{ t('enums.RejectReason.' + r.rejectReasonCode) }}</dd>
            }
          </dl>
          @if (r.status === 'Completed' && r.quotedAmount > 0) {
            <button mat-stroked-button type="button" class="receipt" (click)="downloadReceipt()">
              {{ t('portal.registrations.receipt') }}
            </button>
          }
        </section>

        <sps-attachment-list
          [requestCode]="requestCode()"
          mode="customer"
          [editable]="
            r.status === 'Submitted' || r.status === 'UnderReview' || r.status === 'NeedsMoreInfo'
          "
        />

        @if (r.paymentPreference === 'Deferred' && (r.status === 'Submitted' || r.status === 'UnderReview' || r.status === 'AwaitingPayment')) {
          <p class="sps-muted">{{ t('portal.registrations.payDeferred') }}</p>
        }
        @if (r.status === 'AwaitingPayment' && config.onlinePaymentsEnabled()) {
          <sps-online-payment
            [requestCode]="requestCode()"
            [autoStart]="r.paymentPreference === 'Online'"
            (completed)="data.reload()"
          />
        } @else if (
          r.paymentPreference === 'Online' &&
          config.onlinePaymentsEnabled() &&
          (r.status === 'Submitted' || r.status === 'UnderReview' || r.status === 'NeedsMoreInfo')
        ) {
          <p class="sps-muted">{{ t('portal.registrations.qrAfterApproval') }}</p>
        }

        @if (r.status === 'NeedsMoreInfo') {
          <section class="sps-card form">
            <mat-form-field appearance="outline">
              <mat-label>{{ t('portal.registrations.reply') }}</mat-label>
              <textarea matInput rows="3" maxlength="500" [(ngModel)]="reply"></textarea>
            </mat-form-field>
            <button mat-flat-button type="button" (click)="resubmit()" [disabled]="busy()">
              {{ t('portal.registrations.resubmit') }}
            </button>
          </section>
        }

        <p class="sps-error" role="alert">{{ errorText.message(error()) }}</p>
        @if (canCancel(r.status)) {
          <button
            mat-stroked-button
            type="button"
            class="cancel"
            (click)="cancel()"
            [disabled]="busy()"
          >
            {{ t('portal.registrations.cancel') }}
          </button>
        }
      }
    </ng-container>
  `,
  styles: `
    .status {
      margin: 0 0 8px;
    }
    .next {
      line-height: 1.5;
    }
    .deadline {
      font-weight: 600;
    }
    dl {
      display: grid;
      grid-template-columns: auto 1fr;
      gap: 6px 16px;
      margin: 12px 0 0;
    }
    dt {
      opacity: 0.75;
    }
    dd {
      margin: 0;
    }
    .form {
      display: grid;
      gap: 8px;
      margin-top: 12px;
    }
    .receipt {
      margin-top: 12px;
    }
    .cancel {
      color: var(--sps-danger);
    }
  `,
})
export class PortalRegistrationDetailPage {
  private readonly api = inject(Api);
  protected readonly errorText = inject(ErrorText);
  private readonly files = inject(FileDownload);
  protected readonly config = inject(PublicConfigStore);

  readonly requestCode = input.required<string>();

  protected readonly tone = statusTone;
  protected readonly data = resource({
    params: () => ({ requestCode: this.requestCode() }),
    loader: ({ params }) => this.api.invoke(getMyRegistration, params),
  });
  protected reply = '';
  protected readonly busy = signal(false);
  protected readonly error = signal<AppError | null>(null);

  protected downloadReceipt(): Promise<void> {
    const code = this.requestCode();
    return this.run(() =>
      this.files.get(
        `/api/v1/portal/registrations/${encodeURIComponent(code)}/receipt`,
        `bien-nhan-${code}.pdf`,
      ),
    );
  }

  protected canCancel(status: string): boolean {
    return ['Submitted', 'UnderReview', 'NeedsMoreInfo', 'AwaitingPayment'].includes(status);
  }

  protected cancel(): Promise<void> {
    return this.run(() =>
      this.api.invoke(cancelMyRegistration, { requestCode: this.requestCode() }),
    );
  }

  protected resubmit(): Promise<void> {
    return this.run(() =>
      this.api.invoke(resubmitMyRegistration, {
        requestCode: this.requestCode(),
        body: { note: this.reply.trim() || null },
      }),
    );
  }

  private async run(action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      this.reply = '';
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.busy.set(false);
      this.data.reload();
    }
  }
}

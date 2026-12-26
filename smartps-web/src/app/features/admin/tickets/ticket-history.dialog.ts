import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getMonthlyTicketHistory } from '../../../api/functions';
import { TicketListItem } from '../../../api/models';
import {
  MoneyPipe,
  PlatePipe,
  VnDatePipe,
  VnDateTimePipe,
} from '../../../shared/format/format.pipes';
import { ListStatus } from '../../../shared/ui/list-status';

/** Lịch sử một vé tháng: cấp, gia hạn, đổi biển, khoá/mở khoá, huỷ – ai làm, khi nào, lý do. */
@Component({
  selector: 'sps-ticket-history-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    MatDialogModule,
    MatTableModule,
    TranslocoDirective,
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <h2 mat-dialog-title>{{ t('admin.tickets.history') }} – {{ ticket.ticketCode }}</h2>
      <mat-dialog-content>
        <sps-list-status
          [loading]="history.isLoading()"
          [error]="history.error()"
          [empty]="history.value()?.length === 0"
        />
        @if (history.value(); as rows) {
          <div class="sps-table-wrap">
            <table mat-table [dataSource]="rows">
              <ng-container matColumnDef="time">
                <th mat-header-cell *matHeaderCellDef>{{ t('common.time') }}</th>
                <td mat-cell *matCellDef="let h">{{ h.createdAt | vnDateTime }}</td>
              </ng-container>
              <ng-container matColumnDef="action">
                <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.action') }}</th>
                <td mat-cell *matCellDef="let h">
                  {{ t('enums.TicketHistoryAction.' + h.action) }}
                </td>
              </ng-container>
              <ng-container matColumnDef="change">
                <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.change') }}</th>
                <td mat-cell *matCellDef="let h">
                  @if (h.oldLicensePlate || h.newLicensePlate) {
                    <div class="sps-mono">
                      {{ (h.oldLicensePlate | plate) || '—' }} → {{ (h.newLicensePlate | plate) || '—' }}
                    </div>
                  }
                  @if (h.newEndDate) {
                    <div>{{ h.oldEndDate | vnDate }} → {{ h.newEndDate | vnDate }}</div>
                  }
                </td>
              </ng-container>
              <ng-container matColumnDef="amount">
                <th mat-header-cell *matHeaderCellDef class="sps-num">{{ t('common.amount') }}</th>
                <td mat-cell *matCellDef="let h" class="sps-num">{{ h.amount | money }}</td>
              </ng-container>
              <ng-container matColumnDef="by">
                <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.performedBy') }}</th>
                <td mat-cell *matCellDef="let h">{{ h.performedBy ?? '—' }}</td>
              </ng-container>
              <ng-container matColumnDef="reason">
                <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.reason') }}</th>
                <td mat-cell *matCellDef="let h">{{ h.reason ?? '' }}</td>
              </ng-container>
              <tr mat-header-row *matHeaderRowDef="columns"></tr>
              <tr mat-row *matRowDef="let row; columns: columns"></tr>
            </table>
          </div>
        }
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button mat-dialog-close type="button">{{ t('common.close') }}</button>
      </mat-dialog-actions>
    </ng-container>
  `,
})
export class TicketHistoryDialog {
  private readonly api = inject(Api);
  protected readonly ticket = inject<TicketListItem>(MAT_DIALOG_DATA);

  protected readonly columns = ['time', 'action', 'change', 'amount', 'by', 'reason'];
  protected readonly history = resource({
    loader: () => this.api.invoke(getMonthlyTicketHistory, { ticketId: this.ticket.ticketId }),
  });
}

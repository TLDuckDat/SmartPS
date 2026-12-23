import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule } from '@angular/material/dialog';
import { TranslocoDirective } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { TicketQr } from '../../api/models';
import { MoneyDuePipe } from '../../shared/format/format.pipes';

@Component({
  selector: 'sps-ticket-qr-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatDialogModule, MatButtonModule, TranslocoDirective, MoneyDuePipe],
  template: `
    <ng-container *transloco="let t">
      <h2 mat-dialog-title>VietQR · {{ qr.amount | moneyDue }}</h2>
      <mat-dialog-content>
        @if (qr.demo) { <strong role="alert">{{ t('admin.registrations.demoQr') }}</strong> }
        <img [src]="qr.qrCodeDataUri" alt="VietQR" />
        <b>{{ qr.accountName }}</b>
        <div>{{ qr.accountNumber }} · BIN {{ qr.bankBin }}</div>
        <p>{{ t('admin.registrations.transferNote') }} <b>{{ qr.reference }}</b></p>
        <p>{{ t('admin.registrations.verifyTransfer') }}</p>
      </mat-dialog-content>
      <mat-dialog-actions>
        <button mat-button [mat-dialog-close]="false">{{ t('common.close') }}</button>
        <button mat-flat-button [mat-dialog-close]="true">{{ t('admin.registrations.received') }}</button>
      </mat-dialog-actions>
    </ng-container>
  `,
  styles: [`
    mat-dialog-content { text-align: center; }
    img { display: block; width: min(100%, 280px); margin: auto; }
    strong { color: var(--mat-sys-error); }
  `],
})
export class TicketQrDialog {
  readonly qr = inject<TicketQr>(MAT_DIALOG_DATA);
}

export async function confirmTransfer(dialog: MatDialog, data: TicketQr): Promise<boolean> {
  const ref = dialog.open<TicketQrDialog, TicketQr, boolean>(TicketQrDialog, {
    data, width: '440px', maxWidth: '95vw', autoFocus: 'dialog',
  });
  return (await firstValueFrom(ref.afterClosed())) === true;
}

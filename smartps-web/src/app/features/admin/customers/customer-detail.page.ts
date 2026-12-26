import { confirmTransfer } from '../ticket-qr.dialog';
import { ticketShiftError } from '../ticket-shift';
import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  computed,
  numberAttribute,
  resource,
  signal,
} from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { Router } from '@angular/router';
import { MatButtonModule } from '@angular/material/button';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import {
  addVehicle,
  cancelMonthlyTicket,
  changeMonthlyTicketPlate,
  deleteCustomer,
  deleteVehicle,
  getCustomer,
  viewCustomerIdentityCard,
  getPublicPricing,
  issueMonthlyTicket,
  quoteTicketQr,
  renewMonthlyTicket,
  toggleMonthlyTicketLock,
} from '../../../api/functions';
import { CustomerVehicle, PaymentMethod, TicketListItem } from '../../../api/models';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { SessionStore } from '../../../core/auth/session.store';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { ActionOption, openActionDialog } from '../../../shared/ui/action-dialog';
import {
  CatalogNamePipe,
  localizeCatalogName,
} from '../../../shared/format/catalog-name.pipe';
import {
  DurationPipe,
  MoneyPipe,
  PlatePipe,
  VnDatePipe,
  VnDateTimePipe,
} from '../../../shared/format/format.pipes';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

/** Hồ sơ khách hàng: thông tin liên hệ (CCCD đã che), phương tiện, vé tháng và lượt gửi gần đây. */
@Component({
  selector: 'sps-customer-detail-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    MatTableModule,
    RouterLink,
    TranslocoDirective,
    CatalogNamePipe,
    DurationPipe,
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <a mat-button routerLink="/admin/customers">← {{ t('common.back') }}</a>
      <sps-list-status [loading]="detail.isLoading()" [error]="detail.error()" />

      @if (detail.value(); as d) {
        <header class="sps-page-header">
          <h1>{{ d.customer.fullName }}</h1>
          <span class="sps-chip" [class]="d.customer.isActive ? 'ok' : 'bad'">
            {{ t('enums.CustomerType.' + d.customer.type) }}
          </span>
          <span class="spacer"></span>
          <button
            mat-stroked-button
            type="button"
            class="danger"
            (click)="removeCustomer()"
            [disabled]="busy()"
          >
            {{ t('admin.actions.deleteCustomer') }}
          </button>
        </header>
        <p class="sps-error" role="alert">{{ errorText.message(error()) }}</p>

        <dl class="info">
          <dt>{{ t('common.phone') }}</dt>
          <dd>{{ d.customer.phoneNumber }}</dd>
          <dt>{{ t('common.email') }}</dt>
          <dd>{{ d.customer.email ?? '—' }}</dd>
          <dt>{{ t('common.identityCard') }}</dt>
          <dd class="sps-mono">
            {{ fullIdentity() ?? d.customer.identityCardMasked ?? '—' }}
            @if (d.customer.identityCardMasked && !fullIdentity() && canViewIdentity()) {
              <button mat-button type="button" (click)="viewIdentity()" [disabled]="busy()">
                {{ t('admin.actions.viewIdentity') }}
              </button>
            }
          </dd>
          <dt>{{ t('admin.customers.apartment') }}</dt>
          <dd>{{ d.customer.apartmentCode ?? '—' }}</dd>
          <dt>{{ t('common.createdAt') }}</dt>
          <dd>{{ d.customer.createdAt | vnDate }}</dd>
          <dt>{{ t('common.notes') }}</dt>
          <dd>{{ d.notes ?? '—' }}</dd>
        </dl>

        <div class="section-head">
          <h2 class="sps-section">{{ t('admin.customers.vehicles') }}</h2>
          <button mat-stroked-button type="button" (click)="addVehicle()" [disabled]="busy()">
            {{ t('admin.actions.addVehicle') }}
          </button>
        </div>
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="d.vehicles">
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let v" class="sps-mono">{{ v.licensePlate | plate }}</td>
            </ng-container>
            <ng-container matColumnDef="type">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.vehicleType') }}</th>
              <td mat-cell *matCellDef="let v">{{ v.vehicleTypeName | catalogName }}</td>
            </ng-container>
            <ng-container matColumnDef="brand">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.customers.brand') }}</th>
              <td mat-cell *matCellDef="let v">{{ v.brand ?? '—' }} {{ v.color ?? '' }}</td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let v" class="sps-num">
                @if (v.isActive) {
                  <button mat-button type="button" (click)="removeVehicle(v)" [disabled]="busy()">
                    {{ t('admin.actions.delete') }}
                  </button>
                }
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="['plate', 'type', 'brand', 'actions']"></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: ['plate', 'type', 'brand', 'actions']"
              [class.sps-muted]="!row.isActive"
            ></tr>
          </table>
        </div>

        <div class="section-head">
          <h2 class="sps-section">{{ t('admin.customers.tickets') }}</h2>
          <button
            mat-stroked-button
            type="button"
            (click)="issueTicket(d.vehicles)"
            [disabled]="busy()"
          >
            {{ t('admin.actions.issueTicket') }}
          </button>
        </div>
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="d.tickets">
            <ng-container matColumnDef="code">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.code') }}</th>
              <td mat-cell *matCellDef="let tk" class="sps-mono">{{ tk.ticketCode }}</td>
            </ng-container>
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let tk" class="sps-mono">{{ tk.licensePlate | plate }}</td>
            </ng-container>
            <ng-container matColumnDef="period">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.tickets.period') }}</th>
              <td mat-cell *matCellDef="let tk">
                {{ tk.startDate | vnDate }} – {{ tk.endDate | vnDate }}
              </td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let tk">
                <span class="sps-chip" [class]="tone(tk.status)">{{
                  t('enums.MonthlyTicketStatus.' + tk.status)
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let tk" class="actions">
                @if (tk.status !== 'Cancelled') {
                  <button mat-button type="button" (click)="renew(tk)" [disabled]="busy()">
                    {{ t('admin.actions.renew') }}
                  </button>
                  <button mat-button type="button" (click)="toggleLock(tk)" [disabled]="busy()">
                    {{
                      tk.status === 'Suspended'
                        ? t('admin.actions.unlock')
                        : t('admin.actions.lock')
                    }}
                  </button>
                  <button
                    mat-button
                    type="button"
                    (click)="changePlate(tk, d.vehicles)"
                    [disabled]="busy()"
                  >
                    {{ t('admin.actions.changePlate') }}
                  </button>
                  <button
                    mat-button
                    type="button"
                    class="danger"
                    (click)="cancel(tk)"
                    [disabled]="busy()"
                  >
                    {{ t('admin.actions.cancelTicket') }}
                  </button>
                }
              </td>
            </ng-container>
            <tr
              mat-header-row
              *matHeaderRowDef="['code', 'plate', 'period', 'status', 'actions']"
            ></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: ['code', 'plate', 'period', 'status', 'actions']"
            ></tr>
          </table>
        </div>

        <h2 class="sps-section">{{ t('admin.customers.recentSessions') }}</h2>
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="d.recentSessions">
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let s" class="sps-mono">{{ s.licensePlate | plate }}</td>
            </ng-container>
            <ng-container matColumnDef="checkIn">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.checkIn') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.checkInTime | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="duration">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.sessions.duration') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.checkInTime | duration: s.checkOutTime }}</td>
            </ng-container>
            <ng-container matColumnDef="fee">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.sessions.fee') }}
              </th>
              <td mat-cell *matCellDef="let s" class="sps-num">{{ s.totalFee | money }}</td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="['plate', 'checkIn', 'duration', 'fee']"></tr>
            <tr mat-row *matRowDef="let row; columns: ['plate', 'checkIn', 'duration', 'fee']"></tr>
          </table>
        </div>
      }
    </ng-container>
  `,
  styles: `
    .info {
      display: grid;
      grid-template-columns: max-content minmax(0, 1fr);
      gap: 6px 16px;
    }
    dt {
      opacity: 0.7;
    }
    dd {
      margin: 0;
      min-width: 0;
      overflow-wrap: anywhere;
    }
    .spacer {
      flex: 1;
    }
    .section-head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
    }
    .actions {
      white-space: nowrap;
    }
    .danger {
      color: var(--sps-danger);
    }
  `,
})
export class CustomerDetailPage {
  private readonly api = inject(Api);
  private readonly transloco = inject(TranslocoService);

  /** Từ tham số đường dẫn /admin/customers/:customerId. */
  readonly customerId = input.required({ transform: numberAttribute });

  protected readonly tone = statusTone;
  protected readonly errorText = inject(ErrorText);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  private readonly session = inject(SessionStore);
  protected readonly canViewIdentity = computed(() =>
    this.session.hasPermission(PERMISSIONS.viewIdentityCard),
  );
  /** Số CCCD đầy đủ chỉ giữ trong bộ nhớ của trang, mất khi rời trang. */
  protected readonly fullIdentity = signal<string | null>(null);
  protected readonly error = signal<AppError | null>(null);

  protected readonly detail = resource({
    params: () => ({ customerId: this.customerId() }),
    loader: ({ params }) => this.api.invoke(getCustomer, params),
  });
  private readonly pricing = resource({ loader: () => this.api.invoke(getPublicPricing) });

  private readonly paymentOptions: readonly ActionOption[] = (
    ['Cash', 'VietQR', 'Card'] as PaymentMethod[]
  ).map((m) => ({ value: m, labelKey: 'enums.PaymentMethod.' + m }));
  private readonly monthOptions: readonly ActionOption[] = [1, 3, 6, 12].map((m) => ({
    value: m,
    label: String(m),
  }));

  private vehicleOptions(vehicles: readonly CustomerVehicle[]): ActionOption[] {
    return vehicles
      .filter((v) => v.isActive)
      .map((v) => ({
        value: v.vehicleId,
        label: `${v.licensePlate} · ${localizeCatalogName(v.vehicleTypeName, this.transloco)}`,
      }));
  }

  protected async viewIdentity(): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.viewIdentity',
      messageKey: 'admin.actions.viewIdentityIntro',
      confirmKey: 'admin.actions.viewIdentity',
      fields: [
        {
          key: 'reason',
          labelKey: 'admin.actions.reason',
          kind: 'text',
          required: true,
          maxLength: 200,
        },
      ],
    });
    if (values) {
      await this.run(async () => {
        const result = await this.api.invoke(viewCustomerIdentityCard, {
          customerId: this.customerId(),
          body: { reason: String(values['reason']).trim() },
        });
        this.fullIdentity.set(result.identityCard);
      });
    }
  }

  protected async addVehicle(): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.addVehicle',
      confirmKey: 'admin.actions.save',
      fields: [
        { key: 'plate', labelKey: 'common.plate', kind: 'text', required: true, maxLength: 20 },
        {
          key: 'type',
          labelKey: 'common.vehicleType',
          kind: 'select',
          required: true,
          options: (this.pricing.value() ?? []).map((p) => ({
            value: p.vehicleTypeId,
            label: localizeCatalogName(p.vehicleTypeName, this.transloco),
          })),
        },
      ],
    });
    if (values) {
      await this.run(() =>
        this.api.invoke(addVehicle, {
          customerId: this.customerId(),
          body: {
            licensePlate: String(values['plate']).trim(),
            vehicleTypeId: Number(values['type']),
          },
        }),
      );
    }
  }

  protected async removeVehicle(vehicle: CustomerVehicle): Promise<void> {
    if (await this.confirm('admin.actions.deleteVehicleConfirm', { plate: vehicle.licensePlate })) {
      await this.run(() => this.api.invoke(deleteVehicle, { vehicleId: vehicle.vehicleId }));
    }
  }

  private async checkTicketShift(): Promise<boolean> {
    const error = await ticketShiftError(this.api);
    this.error.set(error);
    return !error;
  }

  private async collectTicketPayment(
    paymentMethod: PaymentMethod,
    durationMonths: number,
    vehicleId: number | null,
    ticketId: number | null,
  ) {
    if (paymentMethod !== 'VietQR') return { paymentMethod };
    const quote = await this.api.invoke(quoteTicketQr, {
      body: { customerId: this.customerId(), durationMonths, vehicleId, ticketId },
    });
    if (!(await confirmTransfer(this.dialog, quote))) return null;
    return { paymentMethod, confirmedAmount: quote.amount };
  }

  protected async issueTicket(vehicles: readonly CustomerVehicle[]): Promise<void> {
    if (!(await this.checkTicketShift())) return;
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.issueTicket',
      confirmKey: 'admin.actions.issueTicket',
      fields: [
        {
          key: 'vehicle',
          labelKey: 'portal.registrations.vehicle',
          kind: 'select',
          required: true,
          options: this.vehicleOptions(vehicles),
        },
        {
          key: 'months',
          labelKey: 'portal.tickets.package',
          kind: 'select',
          required: true,
          value: 1,
          options: this.monthOptions,
        },
        {
          key: 'payment',
          labelKey: 'admin.registrations.payment',
          kind: 'select',
          required: true,
          value: 'Cash',
          options: this.paymentOptions,
        },
      ],
    });
    if (values) {
      await this.run(async () => {
        const paymentMethod = values['payment'] as PaymentMethod;
        const months = Number(values['months']);
        const payment = await this.collectTicketPayment(paymentMethod, months, Number(values['vehicle']), null);
        if (!payment) return;
        await this.api.invoke(issueMonthlyTicket, {
          body: {
            customerId: this.customerId(),
            vehicleId: Number(values['vehicle']),
            durationMonths: months,
            ...payment,
          },
        });
      });
    }
  }

  protected async renew(ticket: TicketListItem): Promise<void> {
    if (!(await this.checkTicketShift())) return;
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.renewTitle',
      titleParams: { code: ticket.ticketCode },
      confirmKey: 'admin.actions.renew',
      fields: [
        {
          key: 'months',
          labelKey: 'portal.tickets.package',
          kind: 'select',
          required: true,
          value: 1,
          options: this.monthOptions,
        },
        {
          key: 'payment',
          labelKey: 'admin.registrations.payment',
          kind: 'select',
          required: true,
          value: 'Cash',
          options: this.paymentOptions,
        },
      ],
    });
    if (values) {
      await this.run(async () => {
        const paymentMethod = values['payment'] as PaymentMethod;
        const months = Number(values['months']);
        const payment = await this.collectTicketPayment(paymentMethod, months, null, ticket.ticketId);
        if (!payment) return;
        await this.api.invoke(renewMonthlyTicket, {
          ticketId: ticket.ticketId,
          body: {
            addedMonths: months,
            ...payment,
          },
        });
      });
    }
  }

  protected async toggleLock(ticket: TicketListItem): Promise<void> {
    if (!(await this.checkTicketShift())) return;
    const reason = await this.askReason(
      ticket.status === 'Suspended' ? 'admin.actions.unlock' : 'admin.actions.lock',
      ticket,
    );
    if (reason) {
      await this.run(() =>
        this.api.invoke(toggleMonthlyTicketLock, { ticketId: ticket.ticketId, body: { reason } }),
      );
    }
  }

  protected async cancel(ticket: TicketListItem): Promise<void> {
    if (!(await this.checkTicketShift())) return;
    const reason = await this.askReason('admin.actions.cancelTicket', ticket, true);
    if (reason) {
      await this.run(() =>
        this.api.invoke(cancelMonthlyTicket, { ticketId: ticket.ticketId, body: { reason } }),
      );
    }
  }

  protected async changePlate(
    ticket: TicketListItem,
    vehicles: readonly CustomerVehicle[],
  ): Promise<void> {
    if (!(await this.checkTicketShift())) return;
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.changePlateTitle',
      titleParams: { code: ticket.ticketCode },
      confirmKey: 'admin.actions.changePlate',
      fields: [
        {
          key: 'vehicle',
          labelKey: 'portal.registrations.vehicle',
          kind: 'select',
          required: true,
          options: this.vehicleOptions(vehicles),
        },
        {
          key: 'reason',
          labelKey: 'admin.actions.reason',
          kind: 'textarea',
          required: true,
          maxLength: 500,
        },
      ],
    });
    if (values) {
      await this.run(() =>
        this.api.invoke(changeMonthlyTicketPlate, {
          ticketId: ticket.ticketId,
          body: {
            newVehicleId: Number(values['vehicle']),
            reason: String(values['reason']).trim(),
          },
        }),
      );
    }
  }

  protected async removeCustomer(): Promise<void> {
    if (await this.confirm('admin.actions.deleteCustomerConfirm', {})) {
      const ok = await this.run(() =>
        this.api.invoke(deleteCustomer, { customerId: this.customerId() }),
      );
      if (ok) {
        await this.router.navigateByUrl('/admin/customers');
      }
    }
  }

  private async askReason(
    titleKey: string,
    ticket: TicketListItem,
    danger = false,
  ): Promise<string | null> {
    const values = await openActionDialog(this.dialog, {
      titleKey,
      confirmKey: titleKey,
      danger,
      messageKey: 'admin.actions.ticketLabel',
      fields: [
        {
          key: 'reason',
          labelKey: 'admin.actions.reason',
          kind: 'textarea',
          required: true,
          maxLength: 500,
          hintKey: undefined,
        },
      ],
      titleParams: { code: ticket.ticketCode },
    });
    return values ? String(values['reason']).trim() || null : null;
  }

  private async confirm(messageKey: string, params: Record<string, unknown>): Promise<boolean> {
    const values = await openActionDialog(this.dialog, {
      titleKey: messageKey,
      titleParams: params,
      confirmKey: 'admin.actions.confirm',
      danger: true,
      fields: [],
    });
    return values !== undefined;
  }

  private async run(action: () => Promise<unknown>): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      return true;
    } catch (error) {
      this.error.set(toAppError(error));
      return false;
    } finally {
      this.busy.set(false);
      this.detail.reload();
    }
  }
}

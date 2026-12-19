import { OpenDatePicker } from '../../../shared/ui/date-picker-open';
import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { ErrorText } from '../../../core/http/error-text';
import { SessionStore } from '../../../core/auth/session.store';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { Api } from '../../../api/api';
import { adjustShift, reviewShift, searchShifts } from '../../../api/functions';
import { ShiftListItem } from '../../../api/models';
import { ShiftStatus } from '../../../api/models';
import { MoneyPipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

const STATUSES: readonly ShiftStatus[] = ['Active', 'Locked', 'Reviewed'];

/** Lịch sử ca trực: tiền đầu ca, dự kiến, thực tế và chênh lệch (chênh lệch khác 0 được tô màu). */
@Component({
  selector: 'sps-shifts-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    OpenDatePicker,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    MoneyPipe,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.shifts.title') }}</h1>
      </header>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.from') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="fromDate() ?? ''"
            (change)="query.update({ fromDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.to') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="toDate() ?? ''"
            (change)="query.update({ toDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.status') }}</mat-label>
          <mat-select [value]="status() ?? ''" (valueChange)="query.update({ status: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (s of statuses; track s) {
              <mat-option [value]="s">{{ t('enums.ShiftStatus.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.value()?.totalCount === 0"
      />

      @if (data.value(); as page) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="code">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.shifts.code') }}</th>
              <td mat-cell *matCellDef="let s" class="sps-mono">{{ s.shiftCode }}</td>
            </ng-container>
            <ng-container matColumnDef="openedBy">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.shifts.openedBy') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.openedBy }}</td>
            </ng-container>
            <ng-container matColumnDef="openedAt">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.shifts.openedAt') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.openedAt | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="closedAt">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.shifts.closedAt') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.closedAt | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="expected">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.shifts.expectedCash') }}
              </th>
              <td mat-cell *matCellDef="let s" class="sps-num">{{ s.expectedCash | money }}</td>
            </ng-container>
            <ng-container matColumnDef="actual">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.shifts.actualCash') }}
              </th>
              <td mat-cell *matCellDef="let s" class="sps-num">{{ s.actualCash | money }}</td>
            </ng-container>
            <ng-container matColumnDef="difference">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.shifts.difference') }}
              </th>
              <td
                mat-cell
                *matCellDef="let s"
                class="sps-num"
                [class.sps-error]="s.difference !== null && s.difference !== 0"
              >
                {{ s.difference | money }}
              </td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let s">
                <span class="sps-chip" [class]="tone(s.status)">{{
                  t('enums.ShiftStatus.' + s.status)
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="reviewedBy">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.shifts.reviewedBy') }}</th>
              <td mat-cell *matCellDef="let s">{{ s.reviewedBy ?? '—' }}</td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let s" class="actions">
                @if (s.status === 'Locked' && can(perm.shiftAdjust)) {
                  <button mat-button type="button" (click)="adjust(s)" [disabled]="actions.busy()">
                    {{ t('admin.shifts.adjust') }}
                  </button>
                }
                @if (s.status === 'Locked' && can(perm.shiftReview)) {
                  <button mat-button type="button" (click)="review(s)" [disabled]="actions.busy()">
                    {{ t('admin.shifts.review') }}
                  </button>
                }
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr mat-row *matRowDef="let row; columns: columns"></tr>
          </table>
        </div>
        <mat-paginator
          [length]="page.totalCount"
          [pageIndex]="page.page - 1"
          [pageSize]="page.pageSize"
          [pageSizeOptions]="[20, 50, 100]"
          (page)="changePage($event)"
        />
      }
    </ng-container>
  `,
})
export class ShiftsPage {
  private readonly api = inject(Api);
  protected readonly query = injectListQuery();

  readonly fromDate = input<string>();
  readonly toDate = input<string>();
  readonly status = input<ShiftStatus>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly statuses = STATUSES;
  protected readonly columns = [
    'code',
    'openedBy',
    'openedAt',
    'closedAt',
    'expected',
    'actual',
    'difference',
    'status',
    'reviewedBy',
    'actions',
  ];
  private readonly dialog = inject(MatDialog);
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  protected readonly perm = PERMISSIONS;
  protected readonly tone = statusTone;

  protected readonly data = resource({
    params: () => ({
      FromDate: this.fromDate() || undefined,
      ToDate: this.toDate() || undefined,
      Status: this.status() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchShifts, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected readonly actions = new ActionRunner(() => this.data.reload());

  protected can(permission: string): boolean {
    return this.session.hasPermission(permission);
  }

  protected async review(shift: ShiftListItem): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.shifts.reviewTitle',
      titleParams: { code: shift.shiftCode },
      messageKey: 'admin.shifts.reviewIntro',
      confirmKey: 'admin.shifts.review',
      fields: [{ key: 'note', labelKey: 'common.notes', kind: 'textarea', maxLength: 500 }],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(reviewShift, {
          shiftId: shift.shiftId,
          body: { note: String(values['note'] ?? '').trim() || null },
        }),
      );
    }
  }

  protected async adjust(shift: ShiftListItem): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.shifts.adjustTitle',
      titleParams: { code: shift.shiftCode },
      confirmKey: 'admin.actions.save',
      fields: [
        {
          key: 'direction',
          labelKey: 'admin.shifts.direction',
          kind: 'select',
          required: true,
          value: 'Increase',
          options: [
            { value: 'Increase', labelKey: 'admin.shifts.increase' },
            { value: 'Decrease', labelKey: 'admin.shifts.decrease' },
          ],
        },
        {
          key: 'method',
          labelKey: 'admin.registrations.payment',
          kind: 'select',
          required: true,
          value: 'Cash',
          options: ['Cash', 'VietQR', 'Card'].map((m) => ({
            value: m,
            labelKey: 'enums.PaymentMethod.' + m,
          })),
        },
        { key: 'amount', labelKey: 'common.amount', kind: 'number', required: true, min: 1 },
        { key: 'reference', labelKey: 'admin.shifts.reference', kind: 'text', maxLength: 50 },
        {
          key: 'note',
          labelKey: 'admin.actions.reason',
          kind: 'textarea',
          required: true,
          maxLength: 500,
        },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(adjustShift, {
          shiftId: shift.shiftId,
          body: {
            direction: values['direction'] as 'Increase' | 'Decrease',
            paymentMethod: values['method'] as 'Cash',
            amount: Number(values['amount']),
            referenceCode: String(values['reference'] ?? '').trim() || null,
            note: String(values['note']).trim(),
          },
        }),
      );
    }
  }
}

import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { MatDialog } from '@angular/material/dialog';
import { ErrorText } from '../../../core/http/error-text';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { MatButtonModule } from '@angular/material/button';
import { Api } from '../../../api/api';
import { addHousehold, deleteHousehold, searchHouseholds } from '../../../api/functions';
import { HouseholdListItem } from '../../../api/models';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';

/** Danh sách hộ dân: số thành viên và số xe đang đăng ký so với giới hạn của hộ. */
@Component({
  selector: 'sps-households-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatTableModule,
    TranslocoDirective,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.households.title') }}</h1>
        <button mat-flat-button type="button" (click)="add()" [disabled]="actions.busy()">
          {{ t('admin.actions.addHousehold') }}
        </button>
      </header>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('admin.households.apartment') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="20"
            [value]="search() ?? ''"
            (change)="query.update({ search: $any($event.target).value.trim() })"
          />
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
            <ng-container matColumnDef="apartment">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.households.apartment') }}</th>
              <td mat-cell *matCellDef="let h" class="sps-mono">{{ h.apartmentCode }}</td>
            </ng-container>
            <ng-container matColumnDef="residents">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.households.residents') }}
              </th>
              <td mat-cell *matCellDef="let h" class="sps-num">{{ h.residentCount }}</td>
            </ng-container>
            <ng-container matColumnDef="vehicles">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.households.vehicles') }}
              </th>
              <td mat-cell *matCellDef="let h" class="sps-num">
                <span [class.sps-error]="h.maxVehicles !== null && h.vehicleCount > h.maxVehicles">
                  {{ h.vehicleCount }} / {{ h.maxVehicles ?? '∞' }}
                </span>
              </td>
            </ng-container>
            <ng-container matColumnDef="notes">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.notes') }}</th>
              <td mat-cell *matCellDef="let h">{{ h.notes ?? '' }}</td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let h" class="sps-num">
                <button mat-button type="button" (click)="remove(h)" [disabled]="actions.busy()">
                  {{ t('admin.actions.delete') }}
                </button>
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: columns"
              [class.sps-muted]="!row.isActive"
            ></tr>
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
export class HouseholdsPage {
  private readonly api = inject(Api);
  protected readonly query = injectListQuery();

  readonly search = input<string>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly columns = ['apartment', 'residents', 'vehicles', 'notes', 'actions'];
  private readonly dialog = inject(MatDialog);
  protected readonly errorText = inject(ErrorText);
  protected readonly data = resource({
    params: () => ({
      Search: this.search() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchHouseholds, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected readonly actions = new ActionRunner(() => this.data.reload());

  protected async add(): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.addHousehold',
      confirmKey: 'admin.actions.save',
      fields: [
        {
          key: 'code',
          labelKey: 'admin.customers.apartment',
          kind: 'text',
          required: true,
          maxLength: 20,
        },
        { key: 'max', labelKey: 'admin.actions.maxVehicles', kind: 'number', min: 0, max: 50 },
        { key: 'notes', labelKey: 'common.notes', kind: 'textarea', maxLength: 500 },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(addHousehold, {
          body: {
            apartmentCode: String(values['code']).trim(),
            maxVehicles:
              values['max'] === null || values['max'] === '' ? null : Number(values['max']),
            notes: String(values['notes'] ?? '').trim() || null,
          },
        }),
      );
    }
  }

  protected async remove(household: HouseholdListItem): Promise<void> {
    const confirmed = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.deleteHouseholdConfirm',
      titleParams: { code: household.apartmentCode },
      confirmKey: 'admin.actions.confirm',
      danger: true,
      fields: [],
    });
    if (confirmed) {
      await this.actions.run(() =>
        this.api.invoke(deleteHousehold, { householdId: household.householdId }),
      );
    }
  }
}

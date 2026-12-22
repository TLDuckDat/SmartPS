import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { Router } from '@angular/router';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { MatDialog } from '@angular/material/dialog';
import { ErrorText } from '../../../core/http/error-text';
import { localizeCatalogName } from '../../../shared/format/catalog-name.pipe';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { Api } from '../../../api/api';
import {
  addCustomer,
  getPublicPricing,
  searchCustomers,
  searchHouseholds,
} from '../../../api/functions';
import { CustomerListItem, CustomerType } from '../../../api/models';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';

const CUSTOMER_TYPES: readonly CustomerType[] = ['Resident', 'External'];

/** Danh sách khách hàng: tìm theo tên, SĐT, email, biển số, căn hộ hoặc số CCCD đầy đủ (CCCD hiển thị đã che). */
@Component({
  selector: 'sps-customers-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.customers.title') }}</h1>
        <button mat-flat-button type="button" (click)="add()" [disabled]="actions.busy()">
          {{ t('admin.actions.addCustomer') }}
        </button>
      </header>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>

      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic" class="search">
          <mat-label>{{ t('common.search') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="100"
            [value]="search() ?? ''"
            [placeholder]="t('admin.customers.searchHint')"
            (change)="query.update({ search: $any($event.target).value.trim() })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('admin.customers.type') }}</mat-label>
          <mat-select [value]="type() ?? ''" (valueChange)="query.update({ type: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (c of customerTypes; track c) {
              <mat-option [value]="c">{{ t('enums.CustomerType.' + c) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-checkbox
          [checked]="activeOnly() === 'true'"
          (change)="query.update({ activeOnly: $event.checked })"
        >
          {{ t('common.activeOnly') }}
        </mat-checkbox>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.value()?.totalCount === 0"
      />

      @if (data.value(); as page) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="name">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.customer') }}</th>
              <td mat-cell *matCellDef="let c">{{ c.fullName }}</td>
            </ng-container>
            <ng-container matColumnDef="phone">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.phone') }}</th>
              <td mat-cell *matCellDef="let c">{{ c.phoneNumber }}</td>
            </ng-container>
            <ng-container matColumnDef="identity">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.identityCard') }}</th>
              <td mat-cell *matCellDef="let c" class="sps-mono">
                {{ c.identityCardMasked ?? '—' }}
              </td>
            </ng-container>
            <ng-container matColumnDef="type">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.customers.type') }}</th>
              <td mat-cell *matCellDef="let c">{{ t('enums.CustomerType.' + c.type) }}</td>
            </ng-container>
            <ng-container matColumnDef="apartment">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.customers.apartment') }}</th>
              <td mat-cell *matCellDef="let c">{{ c.apartmentCode ?? '—' }}</td>
            </ng-container>
            <ng-container matColumnDef="vehicles">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.customers.vehicles') }}
              </th>
              <td mat-cell *matCellDef="let c" class="sps-num">{{ c.vehicleCount }}</td>
            </ng-container>
            <ng-container matColumnDef="tickets">
              <th mat-header-cell *matHeaderCellDef class="sps-num">
                {{ t('admin.customers.activeTickets') }}
              </th>
              <td mat-cell *matCellDef="let c" class="sps-num">{{ c.activeTicketCount }}</td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr
              mat-row
              *matRowDef="let row; columns: columns"
              class="sps-clickable"
              tabindex="0"
              (click)="open(row)"
              (keydown.enter)="open(row)"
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
  styles: `
    .search {
      min-width: min(320px, 100%);
    }
  `,
})
export class CustomersPage {
  private readonly dialog = inject(MatDialog);
  protected readonly errorText = inject(ErrorText);
  private readonly api = inject(Api);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);
  protected readonly query = injectListQuery();

  readonly search = input<string>();
  readonly type = input<CustomerType>();
  readonly activeOnly = input<string>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly customerTypes = CUSTOMER_TYPES;
  protected readonly columns = [
    'name',
    'phone',
    'identity',
    'type',
    'apartment',
    'vehicles',
    'tickets',
  ];

  protected readonly data = resource({
    params: () => ({
      Search: this.search() || undefined,
      Type: this.type() || undefined,
      ActiveOnly: this.activeOnly() === 'true' ? true : undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchCustomers, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected open(customer: CustomerListItem): void {
    void this.router.navigate(['/admin/customers', customer.customerId]);
  }

  protected readonly actions = new ActionRunner(() => this.data.reload());

  protected async add(): Promise<void> {
    const [pricing, households] = await Promise.all([
      this.api.invoke(getPublicPricing),
      this.api.invoke(searchHouseholds, { PageSize: 100 }),
    ]);
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.actions.addCustomer',
      confirmKey: 'admin.actions.save',
      fields: [
        {
          key: 'name',
          labelKey: 'auth.customer.displayName',
          kind: 'text',
          required: true,
          maxLength: 100,
        },
        { key: 'phone', labelKey: 'common.phone', kind: 'text', required: true, maxLength: 20 },
        {
          key: 'identity',
          labelKey: 'portal.account.identityNumber',
          kind: 'text',
          maxLength: 20,
          hintKey: 'portal.account.identityHint',
        },
        {
          key: 'household',
          labelKey: 'admin.customers.apartment',
          kind: 'select',
          options: [
            { value: 0, labelKey: 'admin.actions.noHousehold' },
            ...households.items.map((h) => ({ value: h.householdId, label: h.apartmentCode })),
          ],
          value: 0,
        },
        { key: 'plate', labelKey: 'common.plate', kind: 'text', maxLength: 20 },
        {
          key: 'type',
          labelKey: 'common.vehicleType',
          kind: 'select',
          options: pricing.map((p) => ({
            value: p.vehicleTypeId,
            label: localizeCatalogName(p.vehicleTypeName, this.transloco),
          })),
        },
      ],
    });
    if (values) {
      const plate = String(values['plate'] ?? '').trim();
      await this.actions.run(() =>
        this.api.invoke(addCustomer, {
          body: {
            fullName: String(values['name']).trim(),
            phoneNumber: String(values['phone']).trim(),
            identityCard: String(values['identity'] ?? '').trim() || null,
            householdId: Number(values['household']) || null,
            initialPlate: plate || null,
            initialVehicleTypeId: plate ? Number(values['type']) || null : null,
          },
        }),
      );
    }
  }
}

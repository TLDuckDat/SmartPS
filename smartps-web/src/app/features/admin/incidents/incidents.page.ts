import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  resource,
} from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { ErrorText } from '../../../core/http/error-text';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { openActionDialog } from '../../../shared/ui/action-dialog';
import { Api } from '../../../api/api';
import { getIncidents, reportIncident, resolveIncident } from '../../../api/functions';
import { IncidentInfo, IncidentType } from '../../../api/models';
import { IncidentStatus } from '../../../api/models';
import { PlatePipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { injectListQuery } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

const STATUSES: readonly IncidentStatus[] = ['Open', 'Resolved'];

/** Biên bản sự cố do nhân viên lập ở cổng (số lượng nhỏ – lọc phía trình duyệt). */
@Component({
  selector: 'sps-incidents-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    MatButtonModule,
    MatFormFieldModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.incidents.title') }}</h1>
        <button mat-flat-button type="button" (click)="report()" [disabled]="actions.busy()">
          {{ t('admin.incidents.report') }}
        </button>
      </header>
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.status') }}</mat-label>
          <mat-select [value]="status() ?? ''" (valueChange)="query.update({ status: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (s of statuses; track s) {
              <mat-option [value]="s">{{ t('enums.IncidentStatus.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="rows().length === 0 && !data.isLoading()"
      />

      @if (rows().length) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="rows()">
            <ng-container matColumnDef="code">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.incidents.code') }}</th>
              <td mat-cell *matCellDef="let i" class="sps-mono">{{ i.incidentCode }}</td>
            </ng-container>
            <ng-container matColumnDef="type">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.incidents.type') }}</th>
              <td mat-cell *matCellDef="let i">{{ t('enums.IncidentType.' + i.type) }}</td>
            </ng-container>
            <ng-container matColumnDef="plate">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.plate') }}</th>
              <td mat-cell *matCellDef="let i" class="sps-mono">{{ (i.licensePlate | plate) || '—' }}</td>
            </ng-container>
            <ng-container matColumnDef="description">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.incidents.description') }}</th>
              <td mat-cell *matCellDef="let i">{{ i.description }}</td>
            </ng-container>
            <ng-container matColumnDef="reported">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.incidents.reportedBy') }}</th>
              <td mat-cell *matCellDef="let i">
                {{ i.reportedBy }}<br /><span class="sps-muted">{{
                  i.reportedAt | vnDateTime
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="resolution">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.incidents.resolution') }}</th>
              <td mat-cell *matCellDef="let i">
                @if (i.resolvedBy) {
                  {{ i.resolutionNotes }}<br /><span class="sps-muted"
                    >{{ i.resolvedBy }} · {{ i.resolvedAt | vnDateTime }}</span
                  >
                }
              </td>
            </ng-container>
            <ng-container matColumnDef="status">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.status') }}</th>
              <td mat-cell *matCellDef="let i">
                <span class="sps-chip" [class]="tone(i.status)">{{
                  t('enums.IncidentStatus.' + i.status)
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="actions">
              <th mat-header-cell *matHeaderCellDef></th>
              <td mat-cell *matCellDef="let i">
                @if (i.status === 'Open') {
                  <button mat-button type="button" (click)="resolve(i)" [disabled]="actions.busy()">
                    {{ t('admin.incidents.resolve') }}
                  </button>
                }
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr mat-row *matRowDef="let row; columns: columns"></tr>
          </table>
        </div>
      }
    </ng-container>
  `,
})
export class IncidentsPage {
  private readonly api = inject(Api);
  protected readonly query = injectListQuery();

  readonly status = input<IncidentStatus>();

  protected readonly statuses = STATUSES;
  protected readonly columns = [
    'code',
    'type',
    'plate',
    'description',
    'reported',
    'resolution',
    'status',
    'actions',
  ];
  protected readonly tone = statusTone;
  protected readonly data = resource({ loader: () => this.api.invoke(getIncidents) });
  private readonly dialog = inject(MatDialog);
  protected readonly errorText = inject(ErrorText);
  protected readonly actions = new ActionRunner(() => this.data.reload());
  protected readonly rows = computed(() => {
    const status = this.status();
    const all = this.data.value() ?? [];
    return status ? all.filter((i) => i.status === status) : all;
  });

  protected async report(): Promise<void> {
    const types: IncidentType[] = [
      'LostTicket',
      'UnreadablePlate',
      'Overstay',
      'VehicleDamage',
      'Security',
      'Equipment',
      'Other',
    ];
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.incidents.report',
      confirmKey: 'admin.actions.save',
      fields: [
        {
          key: 'type',
          labelKey: 'admin.incidents.type',
          kind: 'select',
          required: true,
          value: 'Other',
          options: types.map((x) => ({ value: x, labelKey: 'enums.IncidentType.' + x })),
        },
        { key: 'plate', labelKey: 'common.plate', kind: 'text', maxLength: 20 },
        {
          key: 'description',
          labelKey: 'admin.incidents.description',
          kind: 'textarea',
          required: true,
          maxLength: 1000,
        },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(reportIncident, {
          body: {
            type: values['type'] as IncidentType,
            licensePlate: String(values['plate'] ?? '').trim() || null,
            description: String(values['description']).trim(),
          },
        }),
      );
    }
  }

  protected async resolve(incident: IncidentInfo): Promise<void> {
    const values = await openActionDialog(this.dialog, {
      titleKey: 'admin.incidents.resolveTitle',
      titleParams: { code: incident.incidentCode },
      confirmKey: 'admin.incidents.resolve',
      fields: [
        {
          key: 'notes',
          labelKey: 'admin.incidents.resolution',
          kind: 'textarea',
          required: true,
          maxLength: 1000,
        },
      ],
    });
    if (values) {
      await this.actions.run(() =>
        this.api.invoke(resolveIncident, {
          incidentId: incident.incidentId,
          body: { resolutionNotes: String(values['notes']).trim() },
        }),
      );
    }
  }
}

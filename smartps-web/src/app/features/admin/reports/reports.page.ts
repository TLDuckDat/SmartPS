import { OpenDatePicker } from '../../../shared/ui/date-picker-open';
import { DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  resource,
  signal,
} from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  KpiComparison,
  ReportCustomerGroup,
  ReportPeriodPreset,
  ReportQuery,
} from '../../../api/models';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { SessionStore } from '../../../core/auth/session.store';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { MoneyPipe, PlatePipe, VnDatePipe, VnDateTimePipe } from '../../../shared/format/format.pipes';
import { ListStatus } from '../../../shared/ui/list-status';
import { ReportsApi } from './reports.api';

const PRESETS: readonly ReportPeriodPreset[] = [
  'Today',
  'Yesterday',
  'Last7Days',
  'Last30Days',
  'ThisMonth',
  'LastMonth',
  'Custom',
];
const GROUPS: readonly ReportCustomerGroup[] = ['All', 'Resident', 'MonthlyPass', 'Visitor'];

/** Báo cáo doanh thu và lưu lượng (cùng số liệu với desktop); xuất Excel khi có quyền Report.Export. */
@Component({
  selector: 'sps-reports-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    OpenDatePicker,
    DecimalPipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    ListStatus,
  ],
  templateUrl: './reports.page.html',
  styleUrl: './reports.page.scss',
})
export class ReportsPage {
  private readonly reportsApi = inject(ReportsApi);
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);

  protected readonly presets = PRESETS;
  protected readonly groups = GROUPS;
  protected readonly canExport = computed(() =>
    this.session.hasPermission(PERMISSIONS.reportExport),
  );

  protected readonly form = inject(NonNullableFormBuilder).group({
    preset: ['Last7Days' as ReportPeriodPreset],
    from: [''],
    to: [''],
    vehicleTypeId: [0],
    zoneId: [0],
    customerGroup: ['All' as ReportCustomerGroup],
  });

  /** Lần bấm "Xem" gần nhất – báo cáo chỉ chạy lại khi người dùng yêu cầu (truy vấn nặng). */
  private readonly submitted = signal<ReportQuery>(this.toQuery());

  protected readonly options = resource({ loader: () => this.reportsApi.options() });
  protected readonly report = resource({
    params: () => this.submitted(),
    loader: ({ params }) => this.reportsApi.run(params),
  });

  protected readonly monthlyTickets = resource({
    params: () => this.submitted(),
    loader: ({ params }) => this.reportsApi.monthlyTickets(params),
  });

  protected readonly maxDailyRevenue = computed(() =>
    Math.max(1, ...(this.report.value()?.daily ?? []).map((d) => d.netRevenue)),
  );
  protected readonly exporting = signal(false);
  protected readonly exportError = signal<AppError | null>(null);

  protected show(): void {
    this.submitted.set(this.toQuery());
  }

  protected async export(): Promise<void> {
    this.exporting.set(true);
    this.exportError.set(null);
    try {
      await this.reportsApi.download(this.toQuery());
    } catch (error) {
      this.exportError.set(toAppError(error));
    } finally {
      this.exporting.set(false);
    }
  }

  protected change(kpi: KpiComparison | null | undefined): string {
    if (!kpi || kpi.changePercent === null) {
      return '';
    }

    const sign = kpi.changePercent > 0 ? '+' : '';
    return `${sign}${kpi.changePercent}%`;
  }

  protected barWidth(value: number): string {
    return `${Math.round((Math.max(0, value) / this.maxDailyRevenue()) * 100)}%`;
  }

  private toQuery(): ReportQuery {
    const v = this.form.getRawValue();
    const custom = v.preset === 'Custom';
    return {
      preset: v.preset,
      from: custom && v.from ? v.from : null,
      to: custom && v.to ? v.to : null,
      vehicleTypeId: v.vehicleTypeId || null,
      zoneId: v.zoneId || null,
      customerGroup: v.customerGroup,
    };
  }
}

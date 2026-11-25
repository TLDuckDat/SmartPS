import { HttpClient, HttpResponse } from '@angular/common/http';
import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from '../../../api/api';
import { fileNameFrom } from '../../../shared/files/file-download';
import { getMonthlyTicketRevenue, getReportOptions, runReport } from '../../../api/functions';
import { exportReport } from '../../../api/fn/admin/export-report';
import {
  MonthlyTicketRevenue,
  ReportFilterOptions,
  ReportQuery,
  ReportResult,
} from '../../../api/models';

/** Data-access của trang Báo cáo; tải file Excel trực tiếp vì client sinh tự động không giữ nội dung nhị phân. */
@Injectable({ providedIn: 'root' })
export class ReportsApi {
  private readonly api = inject(Api);
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);

  options(): Promise<ReportFilterOptions> {
    return this.api.invoke(getReportOptions);
  }

  run(query: ReportQuery): Promise<ReportResult> {
    return this.api.invoke(runReport, { body: query });
  }

  /** Doanh thu vé tháng theo nguồn (quầy / online) trong cùng kỳ báo cáo. */
  monthlyTickets(query: ReportQuery): Promise<MonthlyTicketRevenue> {
    return this.api.invoke(getMonthlyTicketRevenue, { body: query });
  }

  /** Tải file .xlsx (server ghi nhật ký REPORT_EXPORT) và lưu bằng tên file server đề xuất. */
  async download(query: ReportQuery): Promise<void> {
    const response: HttpResponse<Blob> = await firstValueFrom(
      this.http.post(exportReport.PATH, query, { observe: 'response', responseType: 'blob' }),
    );
    const fileName =
      fileNameFrom(response.headers.get('Content-Disposition')) ?? 'SmartPS-report.xlsx';

    const url = URL.createObjectURL(response.body ?? new Blob());
    try {
      const link = this.document.createElement('a');
      link.href = url;
      link.download = fileName;
      link.click();
    } finally {
      URL.revokeObjectURL(url);
    }
  }
}

export { fileNameFrom } from '../../../shared/files/file-download';

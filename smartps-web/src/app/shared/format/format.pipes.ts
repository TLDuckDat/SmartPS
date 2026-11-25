import { Pipe, PipeTransform, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { formatDate, formatDateTime, formatDuration, formatMoney } from './format';

/** Pipe không thuần (impure) để định dạng lại khi đổi ngôn ngữ; chi phí nhỏ vì chỉ dùng Intl. */
abstract class LocalizedPipe {
  protected readonly transloco = inject(TranslocoService);

  protected get lang(): string {
    return this.transloco.getActiveLang();
  }
}

@Pipe({ name: 'money', pure: false })
export class MoneyPipe extends LocalizedPipe implements PipeTransform {
  transform(value: number | null | undefined): string {
    return formatMoney(value, this.lang);
  }
}

@Pipe({ name: 'vnDateTime', pure: false })
export class VnDateTimePipe extends LocalizedPipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    return formatDateTime(value, this.lang);
  }
}

@Pipe({ name: 'vnDate', pure: false })
export class VnDatePipe extends LocalizedPipe implements PipeTransform {
  /** Nhận cả ngày lịch (yyyy-MM-dd) lẫn thời điểm UTC đầy đủ. */
  transform(value: string | null | undefined): string {
    if (value && value.length === 10) {
      return formatDate(value, this.lang);
    }

    return formatDateTime(value, this.lang, false);
  }
}

@Pipe({ name: 'duration' })
export class DurationPipe implements PipeTransform {
  transform(fromUtc: string, toUtc: string | null): string {
    return formatDuration(fromUtc, toUtc);
  }
}

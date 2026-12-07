import { Pipe, PipeTransform, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import {
  DisplayCurrency,
  defaultCurrencyForLang,
  formatDate,
  formatDateTime,
  formatDuration,
  formatMoney,
} from './format';

/** Pipe không thuần (impure) để định dạng lại khi đổi ngôn ngữ; chi phí nhỏ vì chỉ dùng Intl. */
abstract class LocalizedPipe {
  protected readonly transloco = inject(TranslocoService);

  protected get lang(): string {
    return this.transloco.getActiveLang();
  }
}

@Pipe({ name: 'money', pure: false })
export class MoneyPipe extends LocalizedPipe implements PipeTransform {
  transform(value: number | null | undefined, currency: DisplayCurrency = 'VND'): string {
    return formatMoney(value, this.lang, currency);
  }
}

/** Hiển thị giá quy đổi tham khảo bên cạnh VND khi xem bằng tiếng Anh (USD) hoặc tiếng Nhật (JPY). */
@Pipe({ name: 'convertedHint', pure: false })
export class ConvertedHintPipe extends LocalizedPipe implements PipeTransform {
  transform(value: number | null | undefined): string {
    if (!value || value <= 0) {
      return '';
    }
    const target = defaultCurrencyForLang(this.lang);
    if (target === 'VND') {
      return '';
    }
    const formatted = formatMoney(value, this.lang, target);
    return this.lang === 'ja' ? `（約${formatted}）` : ` (~${formatted})`;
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

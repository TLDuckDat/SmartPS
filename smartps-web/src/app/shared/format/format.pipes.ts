import { Pipe, PipeTransform, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { ExchangeRates } from './exchange-rates';
import {
  DisplayCurrency,
  defaultCurrencyForLang,
  formatDate,
  formatDateTime,
  formatDuration,
  formatMoney,
  formatPlate,
} from './format';

/** Pipe không thuần (impure) để định dạng lại khi đổi ngôn ngữ; chi phí nhỏ vì chỉ dùng Intl. */
abstract class LocalizedPipe {
  protected readonly transloco = inject(TranslocoService);

  protected get lang(): string {
    return this.transloco.getActiveLang();
  }
}

/** Pipe tiền: đọc tỷ giá là signal nên số tiền tự cập nhật khi có tỷ giá mới. */
abstract class MoneyBasePipe extends LocalizedPipe {
  private readonly rates = inject(ExchangeRates);

  protected format(value: number | null | undefined, currency: DisplayCurrency): string {
    return formatMoney(value, this.lang, currency, this.rates.vndPer());
  }

  /** Số quy đổi đặt sau số VND; rỗng khi xem tiếng Việt hoặc chưa có tỷ giá. */
  protected hint(value: number | null | undefined): string {
    const target = defaultCurrencyForLang(this.lang);
    if (!value || value <= 0 || target === 'VND' || !this.rates.vndPer()) {
      return '';
    }
    const formatted = this.format(value, target);
    return this.lang === 'ja' ? `（約${formatted}）` : ` (~${formatted})`;
  }
}

/** Tiền theo ngôn ngữ: VND (Việt), USD (Anh), JPY (Nhật); truyền loại tiền để ép hiển thị loại đó. */
@Pipe({ name: 'money', pure: false })
export class MoneyPipe extends MoneyBasePipe implements PipeTransform {
  transform(value: number | null | undefined, currency?: DisplayCurrency): string {
    return this.format(value, currency ?? defaultCurrencyForLang(this.lang));
  }
}

/** Số tiền khách phải trả: luôn ghi VND vì thu bằng VND, kèm số quy đổi khi xem tiếng Anh hoặc tiếng Nhật. */
@Pipe({ name: 'moneyDue', pure: false })
export class MoneyDuePipe extends MoneyBasePipe implements PipeTransform {
  transform(value: number | null | undefined): string {
    return this.format(value, 'VND') + this.hint(value);
  }
}

/** Chỉ phần số quy đổi, đặt cạnh số VND hoặc ô nhập VND. */
@Pipe({ name: 'convertedHint', pure: false })
export class ConvertedHintPipe extends MoneyBasePipe implements PipeTransform {
  transform(value: number | null | undefined): string {
    return this.hint(value);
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

/** Biển số viết theo một kiểu thống nhất (51K-572.78). */
@Pipe({ name: 'plate' })
export class PlatePipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    return formatPlate(value);
  }
}

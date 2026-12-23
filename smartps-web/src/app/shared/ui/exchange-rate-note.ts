import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { ExchangeRates } from '../format/exchange-rates';
import { DisplayCurrency, defaultCurrencyForLang, formatDateTime, locale } from '../format/format';

/** Ghi chú tỷ giá đang dùng (nguồn, thời điểm); chỉ hiện khi trang đang quy đổi tiền. */
@Component({
  selector: 'sps-exchange-rate-note',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslocoDirective],
  template: `
    <ng-container *transloco="let t">
      @if (shown() !== 'VND') {
        <p class="sps-rate-note">
          @if (params(); as p) {
            {{ t('common.rateNote', p) }}
          } @else {
            {{ t('common.rateUnavailable') }}
          }
        </p>
      }
    </ng-container>
  `,
})
export class ExchangeRateNote {
  private readonly rates = inject(ExchangeRates);
  private readonly transloco = inject(TranslocoService);
  private readonly lang = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  /** Tiền đang hiển thị; bỏ trống = theo ngôn ngữ. */
  readonly currency = input<DisplayCurrency>();

  protected readonly shown = computed(() => this.currency() ?? defaultCurrencyForLang(this.lang()));
  protected readonly params = computed(() => {
    const rate = this.rates.current();
    if (!rate) {
      return null;
    }
    const lang = this.lang();
    const value = this.shown() === 'USD' ? rate.vndPerUsd : rate.vndPerJpy;
    return {
      code: this.shown(),
      rate: value.toLocaleString(locale(lang), { maximumFractionDigits: 2 }),
      source: rate.source,
      time: formatDateTime(rate.publishedAt, lang),
    };
  });
}

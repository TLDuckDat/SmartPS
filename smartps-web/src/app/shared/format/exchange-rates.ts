import { Injectable, computed, inject, signal } from '@angular/core';
import { Api } from '../../api/api';
import { getPublicExchangeRate } from '../../api/functions';
import { PublicExchangeRate } from '../../api/models';
import { VndRates } from './format';

const REFRESH_INTERVAL_MS = 30 * 60 * 1000;

/** Tỷ giá máy chủ lấy từ Vietcombank (dự phòng ExchangeRate-API), đọc lại mỗi 30 phút. */
@Injectable({ providedIn: 'root' })
export class ExchangeRates {
  private readonly api = inject(Api);
  private readonly latest = signal<PublicExchangeRate | null>(null);

  readonly current = this.latest.asReadonly();
  readonly vndPer = computed<VndRates>(() => {
    const rate = this.latest();
    return rate ? { USD: rate.vndPerUsd, JPY: rate.vndPerJpy } : null;
  });

  constructor() {
    void this.refresh();
    setInterval(() => void this.refresh(), REFRESH_INTERVAL_MS);
  }

  private async refresh(): Promise<void> {
    try {
      const rate = await this.api.invoke(getPublicExchangeRate);
      if (rate) {
        this.latest.set(rate);
      }
    } catch {
      // Mất kết nối: giữ tỷ giá đang có, chưa có thì trang hiển thị VND
    }
  }
}

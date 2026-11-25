import { Injectable, computed, inject, resource } from '@angular/core';
import { Api } from '../api/api';
import { getPublicConfig } from '../api/functions';

/** Cấu hình công khai (site key Turnstile, phiên bản chính sách) – tải một lần cho cả ứng dụng. */
@Injectable({ providedIn: 'root' })
export class PublicConfigStore {
  private readonly api = inject(Api);
  private readonly config = resource({ loader: () => this.api.invoke(getPublicConfig) });

  /** Cờ Payments:OnlineEnabled của server – tắt thì chỉ thanh toán tại quầy. */
  readonly onlinePaymentsEnabled = computed(() =>
    this.config.hasValue() ? this.config.value().onlinePaymentsEnabled : false,
  );

  /** null khi captcha tắt (dev) hoặc chưa tải xong. */
  readonly captchaSiteKey = computed(() =>
    this.config.hasValue() ? this.config.value().captchaSiteKey : null,
  );
}

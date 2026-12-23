import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  resource,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getPricing, savePricing } from '../../../api/functions';
import { PricingConfiguration, PricingRuleData } from '../../../api/models';
import { ErrorText } from '../../../core/http/error-text';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { ConvertedHintPipe } from '../../../shared/format/format.pipes';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { ListStatus } from '../../../shared/ui/list-status';

type PriceKey =
  | 'block4hPrice'
  | 'dailyPrice'
  | 'overnightSurcharge'
  | 'overQuotaDailyPrice'
  | 'monthly1Price'
  | 'monthly3Price'
  | 'monthly6Price'
  | 'gracePeriodMinutes';

const COLUMNS: readonly PriceKey[] = [
  'block4hPrice',
  'dailyPrice',
  'overnightSurcharge',
  'overQuotaDailyPrice',
  'monthly1Price',
  'monthly3Price',
  'monthly6Price',
  'gracePeriodMinutes',
];

/**
 * Bảng giá (PLAN 5.8, Pricing.Manage) – dùng PricingService của desktop: mỗi lần lưu có thay đổi tạo phiên bản bảng giá mới
 * và kiểm tra đồng thời (người khác vừa sửa thì báo lỗi). Đơn online đã gửi giữ giá đã chốt.
 */
@Component({
  selector: 'sps-pricing-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule, MatButtonModule, TranslocoDirective, CatalogNamePipe, ConvertedHintPipe, ListStatus],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('nav.pricing') }}</h1>
        <button
          mat-flat-button
          type="button"
          (click)="save()"
          [disabled]="actions.busy() || !draft()"
        >
          {{ t('admin.actions.save') }}
        </button>
      </header>
      <p class="sps-muted">{{ t('admin.pricing.intro') }}</p>
      @if (saved()) {
        <p class="ok" role="status">{{ t('admin.pricing.saved') }}</p>
      }
      <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
      <sps-list-status [loading]="config.isLoading()" [error]="config.error()" />
      @if (draft(); as d) {
        <div class="sps-table-wrap">
          <table class="grid">
            <thead>
              <tr>
                <th>{{ t('common.vehicleType') }}</th>
                @for (c of columns; track c) {
                  <th>{{ t('admin.pricing.' + c) }}</th>
                }
              </tr>
            </thead>
            <tbody>
              @for (rule of d.rules; track rule.vehicleTypeId; let i = $index) {
                <tr>
                  <td>{{ rule.vehicleTypeName | catalogName }}</td>
                  @for (c of columns; track c) {
                    <td>
                      <input
                        type="number"
                        min="0"
                        [step]="c === 'gracePeriodMinutes' ? 1 : 1000"
                        [ngModel]="rule[c]"
                        (ngModelChange)="set(i, c, $event)"
                        [attr.aria-label]="
                          (rule.vehicleTypeName | catalogName) + ' – ' + t('admin.pricing.' + c)
                        "
                      />
                      @if (c !== 'gracePeriodMinutes') {
                        <small class="sps-muted">{{ rule[c] | convertedHint }}</small>
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        </div>
        <label class="max">
          {{ t('admin.pricing.maxVehicles') }}
          <input
            type="number"
            min="1"
            max="20"
            [ngModel]="d.defaultMaxVehiclesPerHousehold"
            (ngModelChange)="setMax($event)"
          />
        </label>
      }
    </ng-container>
  `,
  styles: `
    .grid {
      width: 100%;
      border-collapse: collapse;
      th,
      td {
        padding: 8px 6px;
        border-bottom: 1px solid var(--sps-border);
        text-align: left;
      }
      th {
        white-space: normal;
        line-height: 1.3;
        font-size: 0.74rem;
        color: var(--sps-text-secondary);
        vertical-align: bottom;
      }
      th:first-child,
      td:first-child {
        min-width: 100px;
        font-weight: 600;
      }
      input {
        width: 102px;
        min-height: 40px;
        padding: 6px;
        border: 1px solid var(--sps-border);
        border-radius: 6px;
        font: inherit;
        font-size: 0.88rem;
        text-align: right;
      }
      small {
        display: block;
        min-height: 1.2em;
        font-size: 0.74rem;
        white-space: nowrap;
      }
    }
    .max {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      margin-top: 12px;
      input {
        width: 80px;
        min-height: 40px;
        padding: 6px 8px;
        border: 1px solid var(--sps-border);
        border-radius: 6px;
        font: inherit;
        text-align: right;
      }
    }
    .ok {
      color: var(--sps-success);
    }
  `,
})
export class PricingPage {
  private readonly api = inject(Api);
  protected readonly errorText = inject(ErrorText);
  protected readonly columns = COLUMNS;

  protected readonly config = resource({ loader: () => this.api.invoke(getPricing) });
  protected readonly actions = new ActionRunner(() => this.config.reload());
  protected readonly draft = signal<PricingConfiguration | null>(null);
  protected readonly saved = signal(false);

  constructor() {
    // Bản nháp = dữ liệu vừa tải (kèm loadedStamp để server phát hiện sửa đồng thời)
    effect(() => {
      const value = this.config.value();
      if (value) {
        this.draft.set({ ...value, rules: value.rules.map((r) => ({ ...r })) });
      }
    });
  }

  protected set(index: number, key: PriceKey, value: number | null): void {
    this.draft.update((d) =>
      d
        ? {
            ...d,
            rules: d.rules.map((r, i) =>
              i === index ? ({ ...r, [key]: Number(value ?? 0) } as PricingRuleData) : r,
            ),
          }
        : d,
    );
    this.saved.set(false);
  }

  protected setMax(value: number | null): void {
    this.draft.update((d) =>
      d ? { ...d, defaultMaxVehiclesPerHousehold: Number(value ?? 1) } : d,
    );
    this.saved.set(false);
  }

  protected async save(): Promise<void> {
    const body = this.draft();
    if (body) {
      this.saved.set(await this.actions.run(() => this.api.invoke(savePricing, { body })));
    }
  }
}

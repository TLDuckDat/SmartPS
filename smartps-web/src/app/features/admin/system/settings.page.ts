import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  resource,
  signal,
} from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getSettings, saveSettings } from '../../../api/functions';
import { ErrorText } from '../../../core/http/error-text';
import { ActionRunner } from '../../../shared/ui/action-runner';
import { ListStatus } from '../../../shared/ui/list-status';

/** Cài đặt vận hành (dùng chung desktop) và cổng khách: nhận đơn online, tự duyệt gia hạn (Q7), giờ giữ chỗ (Q8), trả tại quầy (Q9). */
@Component({
  selector: 'sps-settings-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSlideToggleModule,
    TranslocoDirective,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('nav.settings') }}</h1>
      </header>
      <sps-list-status
        [loading]="settings.isLoading() && !settings.hasValue()"
        [error]="settings.error()"
      />
      <form [formGroup]="form" (ngSubmit)="save()" novalidate class="form">
        <section class="sps-card">
          <h2>{{ t('admin.settings.operational') }}</h2>
          <mat-form-field appearance="outline">
            <mat-label>{{ t('admin.settings.overstayHours') }}</mat-label>
            <input
              matInput
              type="number"
              min="1"
              max="720"
              formControlName="overstayThresholdHours"
            />
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>{{ t('admin.pricing.maxVehicles') }}</mat-label>
            <input
              matInput
              type="number"
              min="1"
              max="20"
              formControlName="maxVehiclesPerHousehold"
            />
          </mat-form-field>
          <mat-form-field>
            <mat-label>Web nhận vé QR (HTTPS)</mat-label>
            <input matInput formControlName="ticketPortalUrl" type="url" />
          </mat-form-field>
          <mat-form-field
            ><mat-label>Vé / khách ngoài</mat-label>
            <input matInput type="number" formControlName="externalMaxTickets"
          /></mat-form-field>
          <mat-form-field
            ><mat-label>Giá xe dư (%)</mat-label>
            <input matInput type="number" formControlName="extraPricePercent"
          /></mat-form-field>
          <mat-form-field
            ><mat-label>Giá khách ngoài (%)</mat-label>
            <input matInput type="number" formControlName="externalPricePercent"
          /></mat-form-field>
          @for (q of quotas(); track q.id) {
            <mat-form-field
              ><mat-label>{{ q.name }} · vé tháng (%)</mat-label>
              <input
                matInput
                type="number"
                min="0"
                max="100"
                [value]="q.monthly"
                (input)="q.monthly = $any($event.target).valueAsNumber"
            /></mat-form-field>
            <mat-form-field
              ><mat-label>{{ q.name }} · khách ngoài (%)</mat-label>
              <input
                matInput
                type="number"
                min="0"
                [max]="q.monthly"
                [value]="q.external"
                (input)="q.external = $any($event.target).valueAsNumber"
            /></mat-form-field>
          }
        </section>
        <section class="sps-card">
          <h2>{{ t('admin.settings.portal') }}</h2>
          <mat-slide-toggle formControlName="allowOnlineRegistration">{{
            t('admin.settings.allowOnline')
          }}</mat-slide-toggle>
          <mat-slide-toggle formControlName="autoApproveRenewals">{{
            t('admin.settings.autoApprove')
          }}</mat-slide-toggle>
          <mat-slide-toggle formControlName="allowPayAtCounter">{{
            t('admin.settings.payAtCounter')
          }}</mat-slide-toggle>
          <mat-form-field appearance="outline">
            <mat-label>{{ t('admin.settings.holdHours') }}</mat-label>
            <input matInput type="number" min="1" max="168" formControlName="paymentHoldHours" />
          </mat-form-field>
        </section>
        @if (saved()) {
          <p class="ok" role="status">{{ t('portal.account.saved') }}</p>
        }
        <p class="sps-error" role="alert">{{ errorText.message(actions.error()) }}</p>
        <button mat-flat-button type="submit" [disabled]="actions.busy() || form.invalid">
          {{ t('admin.actions.save') }}
        </button>
      </form>
    </ng-container>
  `,
  styles: `
    .form {
      display: grid;
      gap: 12px;
      max-width: 560px;
    }
    section {
      display: grid;
      gap: 8px;
    }
    mat-slide-toggle + mat-form-field {
      margin-top: 10px;
    }
    h2 {
      font-size: 1.05rem;
      margin: 0 0 4px;
    }
    .ok {
      color: var(--sps-success);
    }
  `,
})
export class SettingsPage {
  private readonly api = inject(Api);
  protected readonly errorText = inject(ErrorText);

  protected readonly settings = resource({ loader: () => this.api.invoke(getSettings) });
  protected readonly actions = new ActionRunner(() => this.settings.reload());
  protected readonly quotas = signal<import('../../../api/models/type-quota').TypeQuota[]>([]);
  protected readonly saved = signal(false);
  protected readonly form = inject(NonNullableFormBuilder).group({
    overstayThresholdHours: [48, [Validators.required, Validators.min(1), Validators.max(720)]],
    maxVehiclesPerHousehold: [2, [Validators.required, Validators.min(1), Validators.max(20)]],
    ticketPortalUrl: [''],
    externalMaxTickets: [1, [Validators.required, Validators.min(1)]],
    extraPricePercent: [150, [Validators.required, Validators.min(100)]],
    externalPricePercent: [200, [Validators.required, Validators.min(100)]],
    allowOnlineRegistration: [true],
    autoApproveRenewals: [true],
    allowPayAtCounter: [true],
    paymentHoldHours: [24, [Validators.required, Validators.min(1), Validators.max(168)]],
  });

  constructor() {
    effect(() => {
      const s = this.settings.value();
      if (s) {
        this.quotas.set(structuredClone(s.operational.quotas ?? []));
        this.form.reset({
          ...s.operational,
          ticketPortalUrl: s.operational.ticketPortalUrl ?? '',
          ...s.portal,
        });
      }
    });
  }

  protected async save(): Promise<void> {
    const v = this.form.getRawValue();
    this.saved.set(
      await this.actions.run(() =>
        this.api.invoke(saveSettings, {
          body: {
            operational: {
              quotas: this.quotas(),
              ticketPortalUrl: v.ticketPortalUrl,
              externalMaxTickets: v.externalMaxTickets,
              extraPricePercent: v.extraPricePercent,
              externalPricePercent: v.externalPricePercent,
              overstayThresholdHours: v.overstayThresholdHours,
              maxVehiclesPerHousehold: v.maxVehiclesPerHousehold,
            },
            portal: {
              allowOnlineRegistration: v.allowOnlineRegistration,
              autoApproveRenewals: v.autoApproveRenewals,
              allowPayAtCounter: v.allowPayAtCounter,
              paymentHoldHours: v.paymentHoldHours,
            },
          },
        }),
      ),
    );
  }
}

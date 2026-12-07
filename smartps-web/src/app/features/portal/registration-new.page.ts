import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  OnInit,
  resource,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Router } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import {
  getMyMonthlyTickets,
  getMyVehicles,
  getPublicPricing,
  submitRegistration,
} from '../../api/functions';
import { PaymentPreference, RegistrationType } from '../../api/models';
import { PublicConfigStore } from '../../core/public-config';
import { SessionStore } from '../../core/auth/session.store';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import { MoneyPipe } from '../../shared/format/format.pipes';

const LINKED_TYPES: readonly RegistrationType[] = ['NewTicket', 'Renew', 'ChangePlate'];
const DURATIONS = [1, 3, 6] as const;

/**
 * Gửi đơn vé tháng. Tài khoản chưa liên kết: đăng ký khách mới (họ tên + CCCD đầy đủ, được mã hoá ở server).
 * Đã liên kết: vé mới cho xe có sẵn/xe mới, gia hạn hoặc đổi biển số. Giá hiển thị là tạm tính – server chốt giá khi nhận đơn.
 */
@Component({
  selector: 'sps-portal-registration-new-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyPipe,
  ],
  templateUrl: './registration-new.page.html',
  styles: `
    :host {
      display: block;
      max-width: 560px;
    }
    form {
      display: grid;
      gap: 8px;
    }
    .price {
      font-size: 1.1rem;
    }
    .error {
      min-height: 1.25rem;
      margin: 0;
      color: var(--sps-danger);
    }
  `,
})
export class PortalRegistrationNewPage implements OnInit {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  protected readonly config = inject(PublicConfigStore);

  /** ?type=Renew&ticket=VT-... từ nút "Gia hạn" trên thẻ vé. */
  readonly type = input<string>();
  readonly ticket = input<string>();

  protected readonly linked = computed(() => this.session.customer()?.isLinked === true);
  protected readonly linkedTypes = LINKED_TYPES;
  protected readonly durations = DURATIONS;

  protected readonly pricing = resource({ loader: () => this.api.invoke(getPublicPricing) });
  protected readonly vehicles = resource({
    params: () => (this.linked() ? {} : undefined),
    loader: () => this.api.invoke(getMyVehicles),
  });
  protected readonly tickets = resource({
    params: () => (this.linked() ? {} : undefined),
    loader: () => this.api.invoke(getMyMonthlyTickets),
  });

  protected readonly form = this.fb.group({
    type: this.fb.control<RegistrationType>('NewTicket'),
    ticketCode: [''],
    vehicleId: this.fb.control<number | null>(null),
    licensePlate: ['', [Validators.maxLength(20)]],
    vehicleTypeId: this.fb.control<number | null>(null),
    durationMonths: this.fb.control<number>(1),
    fullName: ['', [Validators.maxLength(100)]],
    identityCard: ['', [Validators.maxLength(20)]],
    apartmentCode: ['', [Validators.maxLength(20)]],
    note: ['', [Validators.maxLength(500)]],
    paymentPreference: this.fb.control<PaymentPreference>('AtCounter'),
  });
  protected readonly value = toSignal(this.form.valueChanges, {
    initialValue: this.form.getRawValue(),
  });

  /** Loại xe của đơn: theo vé (gia hạn), xe có sẵn, hoặc loại khách chọn cho xe mới. */
  private readonly vehicleTypeName = computed(() => {
    const v = this.value();
    if (v.type === 'Renew') {
      return this.tickets.value()?.find((t) => t.ticketCode === v.ticketCode)?.vehicleTypeName;
    }
    if (v.vehicleId) {
      return this.vehicles.value()?.find((x) => x.vehicleId === v.vehicleId)?.vehicleTypeName;
    }
    return this.pricing.value()?.find((p) => p.vehicleTypeId === v.vehicleTypeId)?.vehicleTypeName;
  });
  protected readonly estimate = computed(() => {
    const v = this.value();
    if (v.type === 'ChangePlate') {
      return 0;
    }
    const price = this.pricing.value()?.find((p) => p.vehicleTypeName === this.vehicleTypeName());
    if (!price) {
      return null;
    }
    return v.durationMonths === 6
      ? price.monthly6Price
      : v.durationMonths === 3
        ? price.monthly3Price
        : price.monthly1Price;
  });
  protected readonly renewableTickets = computed(() =>
    (this.tickets.value() ?? []).filter((t) =>
      this.value().type === 'Renew'
        ? t.status === 'Active' || t.status === 'Expired'
        : t.status === 'Active',
    ),
  );

  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);

  ngOnInit(): void {
    const requested = this.type() as RegistrationType | undefined;
    if (!this.linked()) {
      this.form.controls.type.setValue('NewCustomer');
    } else if (requested && LINKED_TYPES.includes(requested)) {
      this.form.controls.type.setValue(requested);
    }
    if (this.ticket()) {
      this.form.controls.ticketCode.setValue(this.ticket()!);
    }
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    const v = this.form.getRawValue();
    const needsVehicle = v.type !== 'Renew';
    const existingVehicle = needsVehicle && v.type !== 'NewCustomer' ? v.vehicleId : null;
    this.submitting.set(true);
    this.error.set(null);
    try {
      const result = await this.api.invoke(submitRegistration, {
        body: {
          type: v.type,
          durationMonths: v.durationMonths,
          paymentPreference: this.config.onlinePaymentsEnabled()
            ? v.paymentPreference
            : 'AtCounter',
          ticketCode: v.type === 'Renew' || v.type === 'ChangePlate' ? v.ticketCode : null,
          vehicleId: existingVehicle,
          licensePlate: needsVehicle && !existingVehicle ? v.licensePlate.trim() : null,
          vehicleTypeId: needsVehicle && !existingVehicle ? v.vehicleTypeId : null,
          fullName: v.type === 'NewCustomer' ? v.fullName.trim() : null,
          identityCard: v.type === 'NewCustomer' ? v.identityCard.trim() : null,
          apartmentCode: v.type === 'NewCustomer' ? v.apartmentCode.trim() || null : null,
          note: v.note.trim() || null,
        },
      });
      await this.router.navigate(['/portal/registrations', result.requestCode]);
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      // Không giữ số CCCD trên trình duyệt sau khi gửi (ADR-012)
      this.form.controls.identityCard.reset();
      this.submitting.set(false);
    }
  }
}

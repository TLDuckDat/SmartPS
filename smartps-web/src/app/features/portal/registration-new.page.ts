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
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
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
  getPublicConfig,
  submitRegistration,
} from '../../api/functions';
import { PaymentPreference, RegistrationType } from '../../api/models';
import { SessionStore } from '../../core/auth/session.store';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import { MoneyDuePipe, PlatePipe } from '../../shared/format/format.pipes';
import { personNameValidator } from '../../shared/credential-normalize';

const LINKED_TYPES: readonly RegistrationType[] = ['NewTicket', 'Renew', 'ChangePlate'];
const DURATIONS = [1, 3, 6] as const;

/** Biển số: 5–12 chữ/số sau khi bỏ dấu cách, chấm, gạch nối (khớp LicensePlateNormalizer ở server). */
export function normalizePlate(value: string): string {
  return value.replace(/[^A-Za-z0-9]/g, '').toUpperCase();
}

function plateValidator(control: AbstractControl): ValidationErrors | null {
  const raw = typeof control.value === 'string' ? control.value.trim() : '';
  if (!raw) {
    return null;
  }
  const n = normalizePlate(raw);
  return /^[A-Za-z0-9 .-]+$/.test(raw) && n.length >= 5 && n.length <= 12
    ? null
    : { plate: true };
}

function identityValidator(control: AbstractControl): ValidationErrors | null {
  const digits = typeof control.value === 'string' ? control.value.replace(/[\s.-]/g, '') : '';
  return !digits || /^\d{12}$/.test(digits) ? null : { identity: true };
}

/**
 * Gửi đơn vé tháng. Tài khoản chưa liên kết: đăng ký khách mới (họ tên + CCCD đầy đủ, được mã hoá ở server).
 * Đã liên kết: vé mới cho xe có sẵn/xe mới, gia hạn hoặc đổi biển số. Giá hiển thị là tạm tính – server chốt giá khi nhận đơn.
 */
@Component({
  selector: 'sps-portal-registration-new-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    PlatePipe,
    ReactiveFormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    TranslocoDirective,
    CatalogNamePipe,
    MoneyDuePipe,
  ],
  templateUrl: './registration-new.page.html',
  styles: `
    :host {
      display: block;
      max-width: 560px;
    }
    .title {
      font-size: 1.4rem;
      margin: 4px 0 8px;
    }
    form {
      display: grid;
      gap: 8px;
    }
    @media (max-width: 400px) {
      mat-button-toggle {
        font-size: 0.84rem;
      }
    }
    .price {
      font-size: 1.1rem;
    }
    .field-error {
      margin: -2px 0 6px;
      font-size: 0.8rem;
      color: var(--sps-danger);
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
  protected readonly paymentConfig = resource({ loader: () => this.api.invoke(getPublicConfig) });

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
    licensePlate: ['', [Validators.maxLength(20), plateValidator]],
    vehicleTypeId: this.fb.control<number | null>(null),
    durationMonths: this.fb.control<number>(1),
    fullName: ['', [Validators.maxLength(100), personNameValidator]],
    identityCard: ['', [Validators.maxLength(20), identityValidator]],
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

  protected readonly payment = computed<PaymentPreference>(() => {
    const options = this.paymentConfig.hasValue() ? this.paymentConfig.value() : null;
    if (!options?.allowPayAtCounter) return options?.onlinePaymentsEnabled ? 'Online' : 'Deferred';
    return options.onlinePaymentsEnabled && this.value().paymentPreference === 'Online'
      ? 'Online' : 'AtCounter';
  });

  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);
  /** Đã bấm Gửi nhưng còn trường chưa hợp lệ → hiện dòng nhắc trên nút (kèm lỗi ngay dưới từng ô). */
  protected readonly invalidSubmit = signal(false);

  constructor() {
    this.form.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.applyRules());
    // Đổi loại đơn (Vé mới / Gia hạn / Đổi biển số): xoá những gì đã nhập dở ở tab trước
    this.form.controls.type.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.resetEntry());
    // Chọn xe có sẵn thì bỏ biển số/loại xe đã gõ dở (ô này bị ẩn nên khách không thấy nó đang sai)
    this.form.controls.vehicleId.valueChanges.pipe(takeUntilDestroyed()).subscribe((id) => {
      if (id) {
        this.form.patchValue({ licensePlate: '', vehicleTypeId: null });
        this.form.controls.licensePlate.markAsUntouched();
        this.form.controls.vehicleTypeId.markAsUntouched();
      }
    });
  }

  private resetEntry(): void {
    this.form.patchValue({
      ticketCode: '',
      vehicleId: null,
      licensePlate: '',
      vehicleTypeId: null,
      note: '',
    });
    this.form.markAsUntouched();
    this.error.set(null);
    this.invalidSubmit.set(false);
  }

  /** Trường nào bắt buộc phụ thuộc loại đơn và việc đã chọn xe có sẵn hay chưa. */
  private applyRules(): void {
    const c = this.form.controls;
    const v = this.form.getRawValue();
    const needsVehicle = v.type !== 'Renew';
    const newVehicle = needsVehicle && (v.type === 'NewCustomer' || !v.vehicleId);
    const set = (ctrl: AbstractControl, required: boolean) => {
      if (ctrl.hasValidator(Validators.required) === required) {
        return;
      }
      if (required) {
        ctrl.addValidators(Validators.required);
      } else {
        ctrl.removeValidators(Validators.required);
      }
      ctrl.updateValueAndValidity({ emitEvent: false });
    };
    set(c.fullName, v.type === 'NewCustomer');
    set(c.identityCard, v.type === 'NewCustomer');
    set(c.ticketCode, v.type === 'Renew' || v.type === 'ChangePlate');
    set(c.licensePlate, newVehicle);
    set(c.vehicleTypeId, newVehicle);
  }

  /** Đổi biển số: biển số mới (xe có sẵn hoặc nhập mới) không được trùng biển hiện tại của vé. */
  protected readonly samePlate = computed(() => {
    const v = this.value();
    if (v.type !== 'ChangePlate' || !v.ticketCode) {
      return false;
    }
    const current = this.tickets.value()?.find((t) => t.ticketCode === v.ticketCode)?.licensePlate;
    const next = v.vehicleId
      ? this.vehicles.value()?.find((x) => x.vehicleId === v.vehicleId)?.licensePlate
      : v.licensePlate;
    return !!current && !!next && normalizePlate(current) === normalizePlate(next);
  });

  ngOnInit(): void {
    const requested = this.type() as RegistrationType | undefined;
    if (!this.linked()) {
      this.form.controls.type.setValue('NewCustomer');
      // Mặc định lấy đúng họ tên khách đã đăng ký tài khoản, để tên hồ sơ bãi xe không lệch với tên tài khoản
      const name = this.session.customer()?.displayName;
      if (name && !this.form.controls.fullName.value) {
        this.form.controls.fullName.setValue(name);
      }
    } else if (requested && LINKED_TYPES.includes(requested)) {
      this.form.controls.type.setValue(requested);
    }
    if (this.ticket()) {
      this.form.controls.ticketCode.setValue(this.ticket()!);
    }
    this.applyRules();
  }

  protected async submit(): Promise<void> {
    if (this.value().type !== 'ChangePlate' && !this.paymentConfig.hasValue()) return;
    this.applyRules();
    if (this.form.invalid || this.samePlate() || this.submitting()) {
      this.form.markAllAsTouched();
      this.invalidSubmit.set(true);
      return;
    }
    this.invalidSubmit.set(false);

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
          paymentPreference: v.type === 'ChangePlate' ? 'AtCounter' : this.payment(),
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

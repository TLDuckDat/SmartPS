import { ChangeDetectionStrategy, Component, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { lookupMonthlyTicket, lookupSession } from '../../api/functions';
import { MonthlyTicketLookupResult, SessionLookupResult } from '../../api/models';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import {
  ConvertedHintPipe,
  MoneyPipe,
  VnDatePipe,
  VnDateTimePipe,
} from '../../shared/format/format.pipes';
import { Captcha } from '../../shared/ui/captcha';
import { SpsIcon } from '../../shared/ui/icon';
import { statusTone } from '../../shared/ui/status-tone';

type LookupKind = 'session' | 'ticket';

/**
 * Tra cứu công khai bằng mã vé + 4 ký tự cuối biển số (SEC-82): lượt gửi (vé lượt VL-) hoặc vé tháng (VT-).
 * Kết quả không có biển số đầy đủ hay thông tin cá nhân.
 */
@Component({
  selector: 'sps-lookup-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatInputModule,
    TranslocoDirective,
    CatalogNamePipe,
    ConvertedHintPipe,
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    Captcha,
    SpsIcon,
  ],
  template: `
    <main *transloco="let t">
      <section class="sps-hero sub-hero">
        <div class="sps-container hero-wrap">
          <span class="hero-eyebrow">
            <sps-icon name="search" [size]="14" />
            <span>{{ t('public.nav.lookup') }}</span>
          </span>
          <h1>{{ kind() === 'session' ? t('lookup.title') : t('lookup.titleTicket') }}</h1>
          <p class="lead">
            {{ kind() === 'session' ? t('lookup.intro') : t('lookup.introTicket') }}
          </p>
        </div>
      </section>

      <section class="lookup-body">
        <div class="lookup-wrap">
          <div class="toggle-wrap">
            <mat-button-toggle-group
              [value]="kind()"
              (change)="switchKind($event.value)"
              [attr.aria-label]="t('lookup.kind')"
              class="kind"
            >
              <mat-button-toggle value="session">{{ t('lookup.kindSession') }}</mat-button-toggle>
              <mat-button-toggle value="ticket">{{ t('lookup.kindTicket') }}</mat-button-toggle>
            </mat-button-toggle-group>
          </div>

          <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="sps-card lookup-form">
            <mat-form-field appearance="outline">
              <mat-label>{{ t('lookup.ticketCode') }}</mat-label>
              <input
                matInput
                formControlName="ticketCode"
                autocomplete="off"
                maxlength="30"
                class="sps-mono"
                (input)="stripSpaces($event)"
                required
              />
              <mat-hint>{{
                kind() === 'session' ? t('lookup.ticketCodeHint') : t('lookup.ticketCodeHintMonthly')
              }}</mat-hint>
              @if (form.controls.ticketCode.hasError('required')) {
                <mat-error>{{ t('errors.required') }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field appearance="outline">
              <mat-label>{{ t('lookup.plateLast4') }}</mat-label>
              <input
                matInput
                formControlName="plateLast4"
                autocomplete="off"
                maxlength="4"
                class="sps-mono"
                (input)="stripSpaces($event)"
                required
              />
              @if (form.controls.plateLast4.invalid) {
                <mat-error>{{ t('lookup.plateLast4Hint') }}</mat-error>
              }
            </mat-form-field>
            <sps-captcha [(token)]="captchaToken" />
            @if (error()) {
              <p class="sps-error err-box" role="alert" aria-live="assertive">
                {{ errorText.message(error()) }}
              </p>
            } @else {
              <p class="sps-error err-placeholder" role="alert" aria-live="assertive"></p>
            }
            <button mat-flat-button type="submit" class="submit-btn" [disabled]="submitting()">
              {{ submitting() ? t('common.loading') : t('lookup.submit') }}
            </button>
          </form>

          @if (session(); as r) {
            <section class="sps-card result" aria-live="polite">
              <div class="result-head">
                <h2>{{ t('lookup.result') }}</h2>
                <span class="sps-chip" [class]="tone(r.status)">{{
                  t('enums.SessionStatus.' + r.status)
                }}</span>
              </div>
              <dl>
                <dt>{{ t('common.vehicleType') }}</dt>
                <dd>{{ r.vehicleTypeName | catalogName }}</dd>
                <dt>{{ t('lookup.checkIn') }}</dt>
                <dd class="sps-tabular">{{ r.checkInTime | vnDateTime }}</dd>
                @if (r.checkOutTime) {
                  <dt>{{ t('lookup.checkOut') }}</dt>
                  <dd class="sps-tabular">{{ r.checkOutTime | vnDateTime }}</dd>
                }
                <dt>{{ r.isEstimate ? t('lookup.estimatedFee') : t('lookup.fee') }}</dt>
                <dd class="fee-val sps-tabular">
                  @if (r.isMonthlyPass) {
                    {{ t('lookup.monthlyPass') }}
                  } @else {
                    {{ r.fee | money: 'VND' }}
                    <span class="conv-hint">{{ r.fee | convertedHint }}</span>
                  }
                </dd>
              </dl>
              @if (r.isEstimate && !r.isMonthlyPass) {
                <p class="estimate-note">{{ t('lookup.estimateNote') }}</p>
              }
            </section>
          }

          @if (ticket(); as r) {
            <section class="sps-card result" aria-live="polite">
              <div class="result-head">
                <h2>{{ t('lookup.result') }}</h2>
                <span class="sps-chip" [class]="tone(r.status)">{{
                  t('enums.MonthlyTicketStatus.' + r.status)
                }}</span>
              </div>
              <dl>
                <dt>{{ t('common.vehicleType') }}</dt>
                <dd>{{ r.vehicleTypeName | catalogName }}</dd>
                <dt>{{ t('portal.tickets.period') }}</dt>
                <dd class="sps-tabular">{{ r.startDate | vnDate }} – {{ r.endDate | vnDate }}</dd>
                @if (r.status === 'Active') {
                  <dt>{{ t('lookup.daysRemaining') }}</dt>
                  <dd class="fee-val sps-tabular">
                    {{ t('lookup.days', { count: r.daysRemaining }) }}
                  </dd>
                }
              </dl>
            </section>
          }
        </div>
      </section>
    </main>
  `,
  styles: `
    .sub-hero {
      padding: clamp(104px, 11vw, 132px) 0 clamp(44px, 5vw, 68px);
      h1 {
        margin: 12px 0 14px;
        font-size: clamp(1.9rem, 4vw, 3rem);
      }
    }
    .hero-wrap {
      text-align: center;
      display: flex;
      flex-direction: column;
      align-items: center;
    }
    .hero-eyebrow {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      font-size: 0.78rem;
      font-weight: 700;
      letter-spacing: 0.1em;
      text-transform: uppercase;
      color: #ff7a42;
    }
    .lead {
      margin: 0;
      max-width: 560px;
      font-size: 1.04rem;
      line-height: 1.6;
      color: #e5e7eb;
    }
    .lookup-body {
      padding: 36px 16px 88px;
    }
    .lookup-wrap {
      width: 100%;
      max-width: 560px;
      margin: 0 auto;
    }
    .toggle-wrap {
      display: flex;
      justify-content: center;
      margin-bottom: 20px;
    }
    .lookup-form {
      display: grid;
      gap: 10px;
      padding: 26px;
      box-shadow: var(--sps-shadow-sm);
    }
    .err-box {
      margin: 0;
      padding: 10px 12px;
      border-radius: 10px;
      background: var(--sps-danger-bg);
      border: 1px solid var(--sps-danger-border);
    }
    .err-placeholder {
      margin: 0;
      min-height: 0;
    }
    .submit-btn {
      height: 46px;
      font-size: 0.95rem;
    }
    .result {
      margin-top: 20px;
      padding: 22px 24px;
    }
    .result-head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 12px;
      padding-bottom: 14px;
      margin-bottom: 14px;
      border-bottom: 1px solid var(--sps-border);
    }
    h2 {
      font-size: 1.05rem;
      font-weight: 700;
      margin: 0;
    }
    dl {
      display: grid;
      grid-template-columns: auto 1fr;
      gap: 10px 16px;
      margin: 0;
      font-size: 0.94rem;
    }
    dt {
      color: var(--sps-text-secondary);
    }
    dd {
      margin: 0;
      text-align: right;
      font-weight: 600;
      color: var(--sps-ink);
    }
    .fee-val {
      color: var(--sps-brand-strong);
      font-size: 1.05rem;
      font-weight: 700;
    }
    .conv-hint {
      font-size: 0.86rem;
      font-weight: 500;
      color: var(--sps-text-secondary);
    }
    .estimate-note {
      margin: 14px 0 0;
      padding-top: 12px;
      border-top: 1px dashed var(--sps-border);
      font-size: 0.84rem;
      color: var(--sps-text-secondary);
    }
  `,
})
export class LookupPage {
  private readonly api = inject(Api);
  protected readonly errorText = inject(ErrorText);
  private readonly captcha = viewChild.required(Captcha);

  protected readonly form = inject(NonNullableFormBuilder).group({
    ticketCode: ['', [Validators.required, Validators.maxLength(30)]],
    plateLast4: ['', [Validators.required, Validators.pattern(/^[A-Za-z0-9]{4}$/)]],
  });
  protected readonly kind = signal<LookupKind>('session');
  protected readonly captchaToken = signal<string | null>(null);
  protected readonly submitting = signal(false);
  protected readonly error = signal<AppError | null>(null);
  protected readonly session = signal<SessionLookupResult | null>(null);
  protected readonly ticket = signal<MonthlyTicketLookupResult | null>(null);
  protected readonly tone = statusTone;

  protected switchKind(kind: LookupKind): void {
    this.kind.set(kind);
    this.clearResults();
    this.form.reset();
    this.captcha().reset();
  }

  /** Bỏ mọi khoảng trắng ngay khi gõ/dán (mã vé và 4 ký tự cuối biển số không có khoảng trắng). */
  protected stripSpaces(event: Event): void {
    const input = event.target as HTMLInputElement;
    const cleaned = input.value.replace(/\s+/g, '');
    if (cleaned !== input.value) {
      input.value = cleaned;
      input.dispatchEvent(new Event('input'));
    }
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid || this.submitting()) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.clearResults();
    try {
      const { ticketCode, plateLast4 } = this.form.getRawValue();
      const body = {
        ticketCode: ticketCode.trim().toUpperCase(),
        plateLast4: plateLast4.toUpperCase(),
        captchaToken: this.captchaToken(),
      };
      if (this.kind() === 'session') {
        this.session.set(await this.api.invoke(lookupSession, { body }));
      } else {
        this.ticket.set(await this.api.invoke(lookupMonthlyTicket, { body }));
      }
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.captcha().reset();
      this.submitting.set(false);
    }
  }

  private clearResults(): void {
    this.error.set(null);
    this.session.set(null);
    this.ticket.set(null);
  }
}

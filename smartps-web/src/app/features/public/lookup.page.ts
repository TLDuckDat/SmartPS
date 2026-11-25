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
import { MoneyPipe, VnDatePipe, VnDateTimePipe } from '../../shared/format/format.pipes';
import { Captcha } from '../../shared/ui/captcha';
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
    MoneyPipe,
    VnDatePipe,
    VnDateTimePipe,
    Captcha,
  ],
  template: `
    <main *transloco="let t" class="page">
      <h1>{{ t('lookup.title') }}</h1>
      <mat-button-toggle-group
        [value]="kind()"
        (change)="switchKind($event.value)"
        [attr.aria-label]="t('lookup.kind')"
        class="kind"
      >
        <mat-button-toggle value="session">{{ t('lookup.kindSession') }}</mat-button-toggle>
        <mat-button-toggle value="ticket">{{ t('lookup.kindTicket') }}</mat-button-toggle>
      </mat-button-toggle-group>
      <p class="intro">{{ kind() === 'session' ? t('lookup.intro') : t('lookup.introTicket') }}</p>

      <form [formGroup]="form" (ngSubmit)="submit()" novalidate class="sps-card">
        <mat-form-field appearance="outline">
          <mat-label>{{ t('lookup.ticketCode') }}</mat-label>
          <input matInput formControlName="ticketCode" autocomplete="off" maxlength="30" required />
          <mat-hint>{{
            kind() === 'session' ? t('lookup.ticketCodeHint') : t('lookup.ticketCodeHintMonthly')
          }}</mat-hint>
          @if (form.controls.ticketCode.hasError('required')) {
            <mat-error>{{ t('errors.required') }}</mat-error>
          }
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>{{ t('lookup.plateLast4') }}</mat-label>
          <input matInput formControlName="plateLast4" autocomplete="off" maxlength="4" required />
          @if (form.controls.plateLast4.invalid) {
            <mat-error>{{ t('lookup.plateLast4Hint') }}</mat-error>
          }
        </mat-form-field>
        <sps-captcha [(token)]="captchaToken" />
        <p class="sps-error" role="alert" aria-live="assertive">{{ errorText.message(error()) }}</p>
        <button mat-flat-button type="submit" [disabled]="submitting()">
          {{ submitting() ? t('common.loading') : t('lookup.submit') }}
        </button>
      </form>

      @if (session(); as r) {
        <section class="sps-card result" aria-live="polite">
          <h2>{{ t('lookup.result') }}</h2>
          <dl>
            <dt>{{ t('common.status') }}</dt>
            <dd>
              <span class="sps-chip" [class]="tone(r.status)">{{
                t('enums.SessionStatus.' + r.status)
              }}</span>
            </dd>
            <dt>{{ t('common.vehicleType') }}</dt>
            <dd>{{ r.vehicleTypeName }}</dd>
            <dt>{{ t('lookup.checkIn') }}</dt>
            <dd>{{ r.checkInTime | vnDateTime }}</dd>
            @if (r.checkOutTime) {
              <dt>{{ t('lookup.checkOut') }}</dt>
              <dd>{{ r.checkOutTime | vnDateTime }}</dd>
            }
            <dt>{{ r.isEstimate ? t('lookup.estimatedFee') : t('lookup.fee') }}</dt>
            <dd>{{ r.isMonthlyPass ? t('lookup.monthlyPass') : (r.fee | money) }}</dd>
          </dl>
          @if (r.isEstimate && !r.isMonthlyPass) {
            <p class="sps-muted">{{ t('lookup.estimateNote') }}</p>
          }
        </section>
      }

      @if (ticket(); as r) {
        <section class="sps-card result" aria-live="polite">
          <h2>{{ t('lookup.result') }}</h2>
          <dl>
            <dt>{{ t('common.status') }}</dt>
            <dd>
              <span class="sps-chip" [class]="tone(r.status)">{{
                t('enums.MonthlyTicketStatus.' + r.status)
              }}</span>
            </dd>
            <dt>{{ t('common.vehicleType') }}</dt>
            <dd>{{ r.vehicleTypeName }}</dd>
            <dt>{{ t('portal.tickets.period') }}</dt>
            <dd>{{ r.startDate | vnDate }} – {{ r.endDate | vnDate }}</dd>
            @if (r.status === 'Active') {
              <dt>{{ t('lookup.daysRemaining') }}</dt>
              <dd>{{ t('lookup.days', { count: r.daysRemaining }) }}</dd>
            }
          </dl>
        </section>
      }
    </main>
  `,
  styles: `
    .page {
      width: 100%;
      max-width: 560px;
      margin: 0 auto;
      padding: var(--sps-space);
    }
    h1 {
      font-size: 1.5rem;
    }
    .kind {
      margin-bottom: 4px;
    }
    .intro {
      line-height: 1.5;
    }
    form {
      display: grid;
      gap: 8px;
    }
    .result {
      margin-top: 16px;
    }
    h2 {
      font-size: 1.1rem;
      margin: 0 0 8px;
    }
    dl {
      display: grid;
      grid-template-columns: auto 1fr;
      gap: 8px 16px;
      margin: 0;
    }
    dt {
      opacity: 0.75;
    }
    dd {
      margin: 0;
      font-weight: 600;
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

import { OpenDatePicker } from '../../../shared/ui/date-picker-open';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  resource,
  signal,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { searchAudit, verifyAudit } from '../../../api/functions';
import { AuditEntryItem, AuditOutcome, AuditVerificationResult } from '../../../api/models';
import { PERMISSIONS } from '../../../core/auth/permissions';
import { SessionStore } from '../../../core/auth/session.store';
import { AppError, toAppError } from '../../../core/http/app-error';
import { ErrorText } from '../../../core/http/error-text';
import { VnDateTimePipe } from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';
import { statusTone } from '../../../shared/ui/status-tone';

const OUTCOMES: readonly AuditOutcome[] = ['Success', 'Denied', 'Failed'];

/** Nhật ký kiểm toán (chuỗi hash chống sửa); kiểm tra toàn vẹn khi có quyền Audit.Verify. */
@Component({
  selector: 'sps-audit-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    OpenDatePicker,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatPaginatorModule,
    MatSelectModule,
    MatTableModule,
    TranslocoDirective,
    VnDateTimePipe,
    ListStatus,
  ],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.audit.title') }}</h1>
        @if (canVerify()) {
          <button mat-stroked-button type="button" [disabled]="verifying()" (click)="verify()">
            {{ t('admin.audit.verify') }}
          </button>
        }
      </header>

      @if (verification(); as v) {
        <p role="status" [class]="v.isValid ? 'sps-chip ok' : 'sps-chip bad'">
          {{
            v.isValid
              ? t('admin.audit.verifyOk', { count: v.checkedCount })
              : t('admin.audit.verifyFailed', { id: v.firstInvalidAuditLogId })
          }}
        </p>
      }
      @if (verifyError(); as e) {
        <p class="sps-error" role="alert">{{ errorText.message(e) }}</p>
      }

      <form class="sps-filters" (submit)="$event.preventDefault()">
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.from') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="fromDate() ?? ''"
            (change)="query.update({ fromDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.to') }}</mat-label>
          <input
            matInput
            type="date"
            [value]="toDate() ?? ''"
            (change)="query.update({ toDate: $any($event.target).value })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.user') }}</mat-label>
          <input
            matInput
            maxlength="50"
            [value]="username() ?? ''"
            (change)="query.update({ username: $any($event.target).value.trim() })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('admin.audit.action') }}</mat-label>
          <input
            matInput
            maxlength="64"
            [value]="action() ?? ''"
            (change)="query.update({ action: $any($event.target).value.trim().toUpperCase() })"
          />
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('admin.audit.outcome') }}</mat-label>
          <mat-select [value]="outcome() ?? ''" (valueChange)="query.update({ outcome: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (o of outcomes; track o) {
              <mat-option [value]="o">{{ t('enums.AuditOutcome.' + o) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.search') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="100"
            [placeholder]="t('admin.audit.searchHint')"
            [value]="search() ?? ''"
            (change)="query.update({ search: $any($event.target).value.trim() })"
          />
        </mat-form-field>
      </form>

      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.value()?.totalCount === 0"
      />

      @if (data.value(); as page) {
        <div class="sps-table-wrap">
          <table mat-table [dataSource]="page.items">
            <ng-container matColumnDef="time">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.time') }}</th>
              <td mat-cell *matCellDef="let a">{{ a.occurredAtUtc | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="user">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.user') }}</th>
              <td mat-cell *matCellDef="let a">
                {{ a.username }}<br /><span class="sps-muted">{{ a.roleName }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="action">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.audit.action') }}</th>
              <td mat-cell *matCellDef="let a" class="sps-mono">{{ a.action }}</td>
            </ng-container>
            <ng-container matColumnDef="entity">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.audit.entity') }}</th>
              <td mat-cell *matCellDef="let a">{{ a.entityType ?? '' }} {{ a.entityId ?? '' }}</td>
            </ng-container>
            <ng-container matColumnDef="outcome">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.audit.outcome') }}</th>
              <td mat-cell *matCellDef="let a">
                <span class="sps-chip" [class]="tone(a.outcome)">{{
                  t('enums.AuditOutcome.' + a.outcome)
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="details">
              <th mat-header-cell *matHeaderCellDef>{{ t('common.details') }}</th>
              <td mat-cell *matCellDef="let a">
                <button mat-button type="button" (click)="toggle(a)">
                  {{ expanded() === a.auditLogId ? '▲' : '▼' }}
                </button>
                @if (expanded() === a.auditLogId) {
                  <pre class="details">{{ pretty(a.details) }}</pre>
                  <span class="sps-muted">{{ t('admin.audit.machine') }}: {{ a.machineName }}</span>
                }
              </td>
            </ng-container>
            <tr mat-header-row *matHeaderRowDef="columns"></tr>
            <tr mat-row *matRowDef="let row; columns: columns"></tr>
          </table>
        </div>
        <mat-paginator
          [length]="page.totalCount"
          [pageIndex]="page.page - 1"
          [pageSize]="page.pageSize"
          [pageSizeOptions]="[20, 50, 100]"
          (page)="changePage($event)"
        />
      }
    </ng-container>
  `,
  styles: `
    .details {
      max-width: 520px;
      white-space: pre-wrap;
      font-size: 0.78rem;
      background: var(--sps-surface);
      padding: 6px;
      border-radius: 6px;
    }
  `,
})
export class AuditPage {
  private readonly api = inject(Api);
  private readonly session = inject(SessionStore);
  protected readonly errorText = inject(ErrorText);
  protected readonly query = injectListQuery();

  readonly fromDate = input<string>();
  readonly toDate = input<string>();
  readonly username = input<string>();
  readonly action = input<string>();
  readonly outcome = input<AuditOutcome>();
  readonly search = input<string>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly outcomes = OUTCOMES;
  protected readonly columns = ['time', 'user', 'action', 'entity', 'outcome', 'details'];
  protected readonly tone = statusTone;
  protected readonly canVerify = computed(() =>
    this.session.hasPermission(PERMISSIONS.auditVerify),
  );
  protected readonly expanded = signal<number | null>(null);
  protected readonly verifying = signal(false);
  protected readonly verification = signal<AuditVerificationResult | null>(null);
  protected readonly verifyError = signal<AppError | null>(null);

  protected readonly data = resource({
    params: () => ({
      FromDate: this.fromDate() || undefined,
      ToDate: this.toDate() || undefined,
      Username: this.username() || undefined,
      Action: this.action() || undefined,
      Outcome: this.outcome() || undefined,
      Search: this.search() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchAudit, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }

  protected toggle(entry: AuditEntryItem): void {
    this.expanded.update((current) => (current === entry.auditLogId ? null : entry.auditLogId));
  }

  /** Details là JSON do server ghi; hiển thị dạng văn bản (không render HTML). */
  protected pretty(details: string): string {
    try {
      return JSON.stringify(JSON.parse(details), null, 2);
    } catch {
      return details;
    }
  }

  protected async verify(): Promise<void> {
    this.verifying.set(true);
    this.verifyError.set(null);
    try {
      this.verification.set(await this.api.invoke(verifyAudit));
    } catch (error) {
      this.verifyError.set(toAppError(error));
    } finally {
      this.verifying.set(false);
    }
  }
}

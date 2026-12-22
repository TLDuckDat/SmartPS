import { ChangeDetectionStrategy, Component, inject, input, resource } from '@angular/core';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { searchChatbotQuestions } from '../../../api/functions';
import { ChatAnsweredBy, ChatQuestionSource } from '../../../api/models';
import { VnDateTimePipe } from '../../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../../shared/ui/list-query';
import { ListStatus } from '../../../shared/ui/list-status';

const SOURCES: readonly ChatQuestionSource[] = ['Menu', 'Typed'];
const ANSWERED_BY: readonly ChatAnsweredBy[] = ['Script', 'Ai', 'Fallback'];

/** Danh sách câu hỏi khách đã hỏi chatbot (chọn trong menu hoặc tự gõ) để biết khách quan tâm gì và bổ sung kịch bản. */
@Component({
  selector: 'sps-chatbot-questions-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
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
        <h1>{{ t('admin.chatbotQuestions.title') }}</h1>
      </header>
      <p class="sps-muted">{{ t('admin.chatbotQuestions.intro') }}</p>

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
          <mat-label>{{ t('admin.chatbotQuestions.source') }}</mat-label>
          <mat-select [value]="source() ?? ''" (valueChange)="query.update({ source: $event })">
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (s of sources; track s) {
              <mat-option [value]="s">{{ t('admin.chatbotQuestions.sources.' + s) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('admin.chatbotQuestions.answeredBy') }}</mat-label>
          <mat-select
            [value]="answeredBy() ?? ''"
            (valueChange)="query.update({ answeredBy: $event })"
          >
            <mat-option value="">{{ t('common.all') }}</mat-option>
            @for (a of answeredByOptions; track a) {
              <mat-option [value]="a">{{ t('admin.chatbotQuestions.answers.' + a) }}</mat-option>
            }
          </mat-select>
        </mat-form-field>
        <mat-form-field subscriptSizing="dynamic">
          <mat-label>{{ t('common.search') }}</mat-label>
          <input
            matInput
            type="search"
            maxlength="100"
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
              <td mat-cell *matCellDef="let q">{{ q.askedAtUtc | vnDateTime }}</td>
            </ng-container>
            <ng-container matColumnDef="question">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.chatbotQuestions.question') }}</th>
              <td mat-cell *matCellDef="let q" class="question">{{ q.question }}</td>
            </ng-container>
            <ng-container matColumnDef="source">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.chatbotQuestions.source') }}</th>
              <td mat-cell *matCellDef="let q">
                {{ t('admin.chatbotQuestions.sources.' + q.source) }}
              </td>
            </ng-container>
            <ng-container matColumnDef="answeredBy">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.chatbotQuestions.answeredBy') }}</th>
              <td mat-cell *matCellDef="let q">
                <span class="sps-chip" [class]="q.answeredBy === 'Fallback' ? 'bad' : ''">{{
                  t('admin.chatbotQuestions.answers.' + q.answeredBy)
                }}</span>
              </td>
            </ng-container>
            <ng-container matColumnDef="intent">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.chatbotQuestions.intent') }}</th>
              <td mat-cell *matCellDef="let q" class="sps-mono">{{ q.intent }}</td>
            </ng-container>
            <ng-container matColumnDef="language">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.chatbotQuestions.language') }}</th>
              <td mat-cell *matCellDef="let q">{{ q.language.toUpperCase() }}</td>
            </ng-container>
            <ng-container matColumnDef="signedIn">
              <th mat-header-cell *matHeaderCellDef>{{ t('admin.chatbotQuestions.signedIn') }}</th>
              <td mat-cell *matCellDef="let q">
                {{ q.signedIn ? t('common.yes') : t('common.no') }}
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
    .question {
      max-width: 460px;
      overflow-wrap: anywhere;
    }
  `,
})
export class ChatbotQuestionsPage {
  private readonly api = inject(Api);
  protected readonly query = injectListQuery();

  readonly fromDate = input<string>();
  readonly toDate = input<string>();
  readonly source = input<ChatQuestionSource>();
  readonly answeredBy = input<ChatAnsweredBy>();
  readonly search = input<string>();
  readonly page = input<string>();
  readonly pageSize = input<string>();

  protected readonly sources = SOURCES;
  protected readonly answeredByOptions = ANSWERED_BY;
  protected readonly columns = [
    'time',
    'question',
    'source',
    'answeredBy',
    'intent',
    'language',
    'signedIn',
  ];

  protected readonly data = resource({
    params: () => ({
      FromDate: this.fromDate() || undefined,
      ToDate: this.toDate() || undefined,
      Source: this.source() || undefined,
      AnsweredBy: this.answeredBy() || undefined,
      Search: this.search() || undefined,
      Page: toNumber(this.page()),
      PageSize: toNumber(this.pageSize()),
    }),
    loader: ({ params }) => this.api.invoke(searchChatbotQuestions, params),
  });

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1, pageSize: event.pageSize }, false);
  }
}

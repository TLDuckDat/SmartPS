import { HttpClient } from '@angular/common/http';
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
import { TranslocoDirective } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { Api } from '../../api/api';
import {
  deleteMyRegistrationAttachment,
  getMyRegistrationAttachments,
  getRegistrationAttachments,
} from '../../api/functions';
import { AttachmentItem } from '../../api/models';
import { AppError, toAppError } from '../../core/http/app-error';
import { ErrorText } from '../../core/http/error-text';
import { FileDownload } from '../files/file-download';
import { VnDateTimePipe } from '../format/format.pipes';

const MAX_BYTES = 5 * 1024 * 1024;
const MAX_FILES = 3;

/**
 * Giấy đăng ký xe đính kèm đơn (SEC-42..45). Khách (mode="customer") tải lên/xoá khi đơn còn chờ xử lý;
 * nhân viên (mode="staff") chỉ xem và tải về. Server tự kiểm loại file, làm sạch và quét virus.
 */
@Component({
  selector: 'sps-attachment-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, TranslocoDirective, VnDateTimePipe],
  template: `
    <section *transloco="let t" class="sps-card files">
      <h2>{{ t('attachments.title') }}</h2>
      @if (mode() === 'customer' && editable()) {
        <p class="sps-muted">{{ t('attachments.hint') }}</p>
      }
      @if (items.value(); as list) {
        @if (list.length === 0) {
          <p class="sps-muted">{{ t('attachments.none') }}</p>
        }
        <ul>
          @for (a of list; track a.attachmentId) {
            <li>
              <button mat-button type="button" (click)="download(a)">
                {{ t('attachments.file', { n: $index + 1 }) }} · {{ sizeKb(a) }} KB
              </button>
              <span class="sps-muted">{{ a.uploadedAt | vnDateTime }}</span>
              @if (mode() === 'customer' && editable()) {
                <button
                  mat-button
                  type="button"
                  class="remove"
                  (click)="remove(a)"
                  [disabled]="busy()"
                >
                  {{ t('attachments.remove') }}
                </button>
              }
            </li>
          }
        </ul>
        @if (mode() === 'customer' && editable() && list.length < maxFiles) {
          <input
            #picker
            type="file"
            accept="image/jpeg,image/png,application/pdf"
            class="sps-visually-hidden"
            (change)="upload($event)"
          />
          <button mat-stroked-button type="button" (click)="picker.click()" [disabled]="busy()">
            {{ busy() ? t('common.loading') : t('attachments.add') }}
          </button>
        }
      }
      <p class="sps-error" role="alert">{{ errorText.message(error()) }}</p>
    </section>
  `,
  styles: `
    .files {
      margin-top: 12px;
    }
    h2 {
      font-size: 1.05rem;
      margin: 0 0 8px;
    }
    ul {
      list-style: none;
      padding: 0;
      margin: 0 0 8px;
    }
    li {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 4px 8px;
    }
    .remove {
      color: var(--sps-danger);
    }
  `,
})
export class AttachmentList {
  private readonly api = inject(Api);
  private readonly http = inject(HttpClient);
  private readonly files = inject(FileDownload);
  protected readonly errorText = inject(ErrorText);

  readonly requestCode = input.required<string>();
  readonly mode = input<'customer' | 'staff'>('customer');
  /** Khách chỉ sửa được khi đơn còn chờ duyệt/cần bổ sung. */
  readonly editable = input(false);

  protected readonly maxFiles = MAX_FILES;
  protected readonly busy = signal(false);
  protected readonly error = signal<AppError | null>(null);
  private readonly base = computed(
    () =>
      `/api/v1/${this.mode() === 'staff' ? 'admin' : 'portal'}/registrations/${encodeURIComponent(this.requestCode())}/attachments`,
  );

  protected readonly items = resource({
    params: () => ({ requestCode: this.requestCode(), mode: this.mode() }),
    loader: ({ params }) =>
      params.mode === 'staff'
        ? this.api.invoke(getRegistrationAttachments, { requestCode: params.requestCode })
        : this.api.invoke(getMyRegistrationAttachments, { requestCode: params.requestCode }),
  });

  protected sizeKb(item: AttachmentItem): number {
    return Math.max(1, Math.round(item.sizeBytes / 1024));
  }

  protected async upload(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) {
      return;
    }

    this.error.set(null);
    if (file.size > MAX_BYTES) {
      this.error.set({ status: 400, code: 'Attachment.TooLarge', fields: {} });
      return;
    }

    const form = new FormData();
    form.append('file', file);
    await this.run(() => firstValueFrom(this.http.post(this.base(), form)));
  }

  protected remove(item: AttachmentItem): Promise<void> {
    return this.run(() =>
      this.api.invoke(deleteMyRegistrationAttachment, {
        requestCode: this.requestCode(),
        attachmentId: item.attachmentId,
      }),
    );
  }

  protected async download(item: AttachmentItem): Promise<void> {
    try {
      await this.files.get(`${this.base()}/${item.attachmentId}`, `dinh-kem-${item.attachmentId}`);
    } catch (error) {
      this.error.set(toAppError(error));
    }
  }

  private async run(action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (error) {
      this.error.set(toAppError(error));
    } finally {
      this.busy.set(false);
      this.items.reload();
    }
  }
}

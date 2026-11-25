import { ChangeDetectionStrategy, Component, effect, inject, input, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getMyNotifications } from '../../api/functions';
import { NotificationItem } from '../../api/models';
import { VnDateTimePipe } from '../../shared/format/format.pipes';
import { injectListQuery, toNumber } from '../../shared/ui/list-query';
import { ListStatus } from '../../shared/ui/list-status';
import { NotificationsStore } from './notifications.store';

/** Thông báo của khách (liên kết hồ sơ, đổi mật khẩu/email, vé sắp hết hạn…); nội dung dịch theo loại. */
@Component({
  selector: 'sps-portal-notifications-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, MatPaginatorModule, TranslocoDirective, VnDateTimePipe, ListStatus],
  template: `
    <ng-container *transloco="let t">
      <div class="sps-page-header">
        <h1>{{ t('portal.nav.notifications') }}</h1>
        @if (store.unread() > 0) {
          <button mat-stroked-button type="button" (click)="markAll()">
            {{ t('portal.notifications.markAll') }}
          </button>
        }
      </div>
      <sps-list-status
        [loading]="data.isLoading()"
        [error]="data.error()"
        [empty]="data.hasValue() && data.value().page.items.length === 0"
      />
      @if (data.hasValue()) {
        @let result = data.value().page;
        <ul class="list">
          @for (n of result.items; track n.notificationId) {
            <li class="sps-card" [class.unread]="!n.isRead">
              <div class="text">{{ t('portal.notifications.types.' + n.type, n.data ?? {}) }}</div>
              <div class="meta">
                <span class="sps-muted">{{ n.createdAt | vnDateTime }}</span>
                @if (!n.isRead) {
                  <button mat-button type="button" (click)="markRead(n)">
                    {{ t('portal.notifications.markRead') }}
                  </button>
                }
              </div>
            </li>
          }
        </ul>
        <mat-paginator
          [length]="result.totalCount"
          [pageIndex]="result.page - 1"
          [pageSize]="result.pageSize"
          [hidePageSize]="true"
          (page)="changePage($event)"
        />
      }
    </ng-container>
  `,
  styles: `
    .list {
      list-style: none;
      padding: 0;
      display: grid;
      gap: 8px;
    }
    .unread {
      border-left: 4px solid var(--sps-brand);
    }
    .unread .text {
      font-weight: 600;
    }
    .text {
      line-height: 1.5;
    }
    .meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 8px;
      margin-top: 4px;
      font-size: 0.85rem;
    }
  `,
})
export class PortalNotificationsPage {
  private readonly api = inject(Api);
  protected readonly store = inject(NotificationsStore);
  protected readonly query = injectListQuery();

  readonly page = input<string>();

  protected readonly data = resource({
    params: () => ({ Page: toNumber(this.page()), PageSize: 20 }),
    loader: ({ params }) => this.api.invoke(getMyNotifications, params),
  });

  constructor() {
    // Bộ đếm trên thanh điều hướng luôn khớp với danh sách vừa tải
    effect(() => {
      if (this.data.hasValue()) {
        this.store.unread.set(this.data.value().unreadCount);
      }
    });
  }

  protected changePage(event: PageEvent): void {
    this.query.update({ page: event.pageIndex + 1 }, false);
  }

  protected async markRead(notification: NotificationItem): Promise<void> {
    await this.store.markRead(notification.notificationId);
    this.data.reload();
  }

  protected async markAll(): Promise<void> {
    await this.store.markAllRead();
    this.data.reload();
  }
}

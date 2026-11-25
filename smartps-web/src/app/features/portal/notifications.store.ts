import { Injectable, inject, signal } from '@angular/core';
import { Api } from '../../api/api';
import {
  getMyNotifications,
  markAllNotificationsRead,
  markNotificationRead,
} from '../../api/functions';

/** Số thông báo chưa đọc cho thanh điều hướng cổng khách; trang Thông báo cập nhật sau mỗi thao tác. */
@Injectable({ providedIn: 'root' })
export class NotificationsStore {
  private readonly api = inject(Api);

  readonly unread = signal(0);

  async refresh(): Promise<void> {
    try {
      const result = await this.api.invoke(getMyNotifications, { PageSize: 1 });
      this.unread.set(result.unreadCount);
    } catch {
      // Bộ đếm chỉ để hiển thị; lỗi mạng không chặn trang
    }
  }

  async markRead(notificationId: number): Promise<void> {
    await this.api.invoke(markNotificationRead, { notificationId });
    await this.refresh();
  }

  async markAllRead(): Promise<void> {
    await this.api.invoke(markAllNotificationsRead);
    this.unread.set(0);
  }
}

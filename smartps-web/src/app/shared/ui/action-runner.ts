import { signal } from '@angular/core';
import { AppError, toAppError } from '../../core/http/app-error';

/** Trạng thái chung khi chạy một thao tác ghi trên trang quản trị: đang chạy, lỗi; luôn tải lại dữ liệu sau đó. */
export class ActionRunner {
  readonly busy = signal(false);
  readonly error = signal<AppError | null>(null);

  constructor(private readonly reload: () => void) {}

  async run(action: () => Promise<unknown>): Promise<boolean> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
      return true;
    } catch (error) {
      this.error.set(toAppError(error));
      return false;
    } finally {
      this.busy.set(false);
      this.reload();
    }
  }
}

import { Injectable, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';
import { AppError, errorKey } from './app-error';

const VALIDATION = 'Validation';

/** Chuỗi hiển thị cho mã lỗi; mã chưa có bản dịch dùng thông báo chung (không lộ mã kỹ thuật cho người dùng). */
@Injectable({ providedIn: 'root' })
export class ErrorText {
  private readonly transloco = inject(TranslocoService);

  /** Lỗi kiểm tra dữ liệu: ưu tiên lỗi cụ thể của trường đầu tiên (vd Password.Breached) nếu có bản dịch. */
  message(error: AppError | null): string | null {
    if (!error) {
      return null;
    }

    // Lỗi quy tắc nghiệp vụ từ service lõi: server đã gửi câu giải thích cụ thể (giống desktop)
    if (error.code.startsWith('Operation.') && error.detail) {
      return error.detail;
    }

    // Lý do hết suất vé tháng do server gửi bằng tiếng Việt; ngôn ngữ khác dùng câu dịch chung
    if (
      error.code === 'Registration.Quota' &&
      error.detail &&
      this.transloco.getActiveLang() === 'vi'
    ) {
      return error.detail;
    }

    if (error.code === VALIDATION) {
      const firstField = Object.values(error.fields).flat()[0];
      return firstField ? this.forCode(firstField, VALIDATION) : this.forCode(VALIDATION);
    }

    return this.forCode(error.code);
  }

  forCode(code: string, fallback = 'Server.Unexpected'): string {
    const key = errorKey(code);
    const text = this.transloco.translate(key);
    return text === key ? this.transloco.translate(errorKey(fallback)) : text;
  }
}

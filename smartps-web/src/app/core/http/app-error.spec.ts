import { HttpErrorResponse } from '@angular/common/http';
import { errorKey, fieldErrorCode, toAppError } from './app-error';

describe('toAppError', () => {
  it('đọc mã lỗi và lỗi theo trường từ ProblemDetails', () => {
    const error = toAppError(
      new HttpErrorResponse({
        status: 400,
        error: { code: 'Password.TooShort', errors: { newPassword: ['Password.TooShort'] } },
      }),
    );

    expect(error.code).toBe('Password.TooShort');
    expect(fieldErrorCode(error, 'newPassword')).toBe('Password.TooShort');
    expect(fieldErrorCode(error, 'currentPassword')).toBeNull();
  });

  it('mất kết nối được báo là lỗi mạng', () => {
    expect(toAppError(new HttpErrorResponse({ status: 0 })).code).toBe('network');
  });

  it('không có mã thì suy ra từ mã HTTP', () => {
    expect(toAppError(new HttpErrorResponse({ status: 429 })).code).toBe('Security.RateLimited');
    expect(toAppError(new HttpErrorResponse({ status: 500, error: 'boom' })).code).toBe(
      'Server.Unexpected',
    );
  });

  it('bỏ qua trường lỗi sai định dạng', () => {
    const error = toAppError(
      new HttpErrorResponse({ status: 400, error: { code: 'Validation', errors: 'nope' } }),
    );

    expect(error.fields).toEqual({});
  });

  it('khoá i18n theo mã lỗi', () => {
    expect(errorKey('Auth.InvalidCredentials')).toBe('errors.Auth.InvalidCredentials');
  });
});

import { HttpErrorResponse } from '@angular/common/http';

/** Lỗi đã chuẩn hoá từ ProblemDetails của API (CONVENTIONS.md §3.3). */
export interface AppError {
  readonly status: number;
  /** Mã ổn định do backend trả, vd "Auth.InvalidCredentials"; "network" khi không kết nối được. */
  readonly code: string;
  /** Lỗi theo trường: tên trường (camelCase) → danh sách mã lỗi. */
  readonly fields: Readonly<Record<string, readonly string[]>>;
  /** Thông điệp nghiệp vụ đã bản địa hoá từ server (lỗi Operation.*) – hiển thị nguyên văn. */
  readonly detail?: string;
}

const UNEXPECTED = 'Server.Unexpected';

export function toAppError(error: unknown): AppError {
  if (!(error instanceof HttpErrorResponse)) {
    return { status: 0, code: UNEXPECTED, fields: {} };
  }

  if (error.status === 0) {
    return { status: 0, code: 'network', fields: {} };
  }

  const body = parseErrorBody(error.error);
  const problem =
    typeof body === 'object' && body !== null ? (body as Record<string, unknown>) : {};
  const code = typeof problem['code'] === 'string' ? problem['code'] : statusCode(error.status);
  const fields = isFieldMap(problem['errors']) ? problem['errors'] : {};

  const detail = typeof problem['detail'] === 'string' ? problem['detail'] : undefined;
  return { status: error.status, code, fields, detail };
}

/**
 * Các endpoint trả về 200/202/204 không có thân được ng-openapi-gen sinh với responseType: 'text'.
 * Khi backend trả ProblemDetails JSON (400/409/...), Angular giữ error.error dưới dạng chuỗi JSON thô;
 * cần JSON.parse an toàn để đọc đúng mã lỗi (vd Password.Breached) và lỗi theo trường.
 */
function parseErrorBody(raw: unknown): unknown {
  if (typeof raw !== 'string') {
    return raw;
  }
  const trimmed = raw.trim();
  if (!trimmed.startsWith('{') && !trimmed.startsWith('[')) {
    return raw;
  }
  try {
    return JSON.parse(trimmed) as unknown;
  } catch {
    return raw;
  }
}

/** Khoá i18n của mã lỗi, vd "errors.Auth.InvalidCredentials". */
export function errorKey(code: string): string {
  return `errors.${code}`;
}

/** Mã lỗi đầu tiên của một trường, nếu có. */
export function fieldErrorCode(error: AppError | null, field: string): string | null {
  return error?.fields[field]?.[0] ?? null;
}

function statusCode(status: number): string {
  switch (status) {
    case 401:
      return 'Auth.SessionExpired';
    case 403:
      return 'Security.Forbidden';
    case 429:
      return 'Security.RateLimited';
    default:
      return UNEXPECTED;
  }
}

function isFieldMap(value: unknown): value is Record<string, string[]> {
  return (
    typeof value === 'object' &&
    value !== null &&
    Object.values(value).every(
      (v) => Array.isArray(v) && v.every((item) => typeof item === 'string'),
    )
  );
}

import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

/**
 * Chuẩn hoá tên đăng nhập: loại bỏ mọi khoảng trắng thừa và đưa về chữ thường.
 */
export function normalizeUsernameInput(value: string): string {
  return value.trim().split(/\s+/).join('').toLowerCase();
}

/**
 * Chuẩn hoá email: loại bỏ mọi khoảng trắng thừa và đưa về chữ thường.
 */
export function normalizeEmailInput(value: string): string {
  return value.trim().split(/\s+/).join('').toLowerCase();
}

/**
 * Cắt khoảng trắng đầu/cuối và gộp nhiều khoảng trắng liên tiếp thành 1 dấu cách,
 * giữ nguyên hoa/thường để gửi lên server xác thực (server vẫn đối chiếu bản chữ thường trước,
 * đồng thời giữ được fallback nâng cấp tự động cho tài khoản cũ từng băm có chữ hoa).
 */
export function collapsePasswordSpaces(value: string): string {
  return value.trim().split(/\s+/).filter(Boolean).join(' ');
}

/**
 * Chuẩn hoá mật khẩu: cắt khoảng trắng đầu/cuối, gộp nhiều khoảng trắng liên tiếp
 * thành 1 dấu cách và đưa về chữ thường (khớp CredentialNormalizer của backend).
 */
export function normalizePasswordInput(value: string): string {
  return collapsePasswordSpaces(value).toLowerCase();
}

export function normalizedRequiredValidator(
  normalize: (value: string) => string,
): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const raw = typeof control.value === 'string' ? control.value : '';
    return normalize(raw).length > 0 ? null : { required: true };
  };
}

export function normalizedEmailValidator(control: AbstractControl): ValidationErrors | null {
  const raw = typeof control.value === 'string' ? control.value : '';
  const normalized = normalizeEmailInput(raw);
  if (!normalized) {
    return null;
  }
  // Bắt buộc có đuôi miền (vd: .com) – Validators.email của Angular chấp nhận "a@b".
  return STRICT_EMAIL.test(normalized) ? null : { email: true };
}

const STRICT_EMAIL = /^[a-z0-9._%+-]+@[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,}$/;

/** Họ tên: chỉ chữ cái (có dấu), dấu cách, chấm, nháy đơn, gạch nối; tối thiểu 2 ký tự sau khi cắt khoảng trắng. */
export const PERSON_NAME_PATTERN = /^[\p{L}\p{M}][\p{L}\p{M} .'’-]*$/u;

export function personNameValidator(control: AbstractControl): ValidationErrors | null {
  const raw = typeof control.value === 'string' ? control.value : '';
  const trimmed = raw.trim().replace(/\s+/g, ' ');
  if (!trimmed) {
    return null; // để required báo
  }
  return trimmed.length >= 2 && PERSON_NAME_PATTERN.test(trimmed) ? null : { personName: true };
}

export function normalizedPasswordMinLengthValidator(minLength: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const raw = typeof control.value === 'string' ? control.value : '';
    const normalized = normalizePasswordInput(raw);
    if (!normalized) {
      return null;
    }
    return normalized.length >= minLength
      ? null
      : { minlength: { requiredLength: minLength, actualLength: normalized.length } };
  };
}

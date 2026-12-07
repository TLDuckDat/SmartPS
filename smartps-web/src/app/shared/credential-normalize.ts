import { AbstractControl, ValidationErrors, ValidatorFn, Validators } from '@angular/forms';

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
  return Validators.email({ value: normalized } as AbstractControl);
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

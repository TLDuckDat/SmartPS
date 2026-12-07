import { FormControl } from '@angular/forms';
import {
  collapsePasswordSpaces,
  normalizedEmailValidator,
  normalizedPasswordMinLengthValidator,
  normalizedRequiredValidator,
  normalizeEmailInput,
  normalizePasswordInput,
  normalizeUsernameInput,
} from './credential-normalize';

describe('credential-normalize', () => {
  it('xoá mọi khoảng trắng thừa và chuyển về chữ thường cho tài khoản và email', () => {
    expect(normalizeUsernameInput('  Admin . Demo \t')).toBe('admin.demo');
    expect(normalizeEmailInput('  CuDan.Demo @SmartPS.VN  ')).toBe('cudan.demo@smartps.vn');
  });

  it('cắt đầu/cuối, gộp khoảng trắng thừa và chuyển chữ thường cho mật khẩu', () => {
    expect(collapsePasswordSpaces('  Mat   Khau\t 123  ')).toBe('Mat Khau 123');
    expect(normalizePasswordInput('  Mat   Khau\t 123  ')).toBe('mat khau 123');
    expect(normalizePasswordInput('  AbC@12  ')).toBe('abc@12');
    expect(normalizePasswordInput('   ')).toBe('');
  });

  it('validator kiểm tra trên giá trị đã chuẩn hoá', () => {
    const email = new FormControl('  Test.User@Example.COM  ', [
      normalizedRequiredValidator(normalizeEmailInput),
      normalizedEmailValidator,
    ]);
    expect(email.valid).toBe(true);

    const shortPwd = new FormControl('   ab12!   ', [
      normalizedRequiredValidator(normalizePasswordInput),
      normalizedPasswordMinLengthValidator(6),
    ]);
    expect(shortPwd.hasError('minlength')).toBe(true);

    const okPwd = new FormControl('  Ab12!9  ', [
      normalizedRequiredValidator(normalizePasswordInput),
      normalizedPasswordMinLengthValidator(6),
    ]);
    expect(okPwd.valid).toBe(true);
  });
});

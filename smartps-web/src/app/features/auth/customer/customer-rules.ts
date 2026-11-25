/** Quy tắc nhập liệu phía trình duyệt – chỉ để báo lỗi sớm, server kiểm lại (ContactRules, PasswordPolicy). */
export const CUSTOMER_PASSWORD_MIN = 10;

/** Mã xác minh gửi qua email: đúng 6 chữ số. */
export const OTP_PATTERN = /^[0-9]{6}$/;

/** Số di động Việt Nam: 0xxxxxxxxx hoặc +84xxxxxxxxx (cho phép dấu cách, dấu chấm, gạch ngang). */
export const VN_MOBILE_PATTERN = /^(?:\+?84|0)[\s.-]?[35789](?:[\s.-]?\d){8}$/;

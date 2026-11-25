/** Màu của nhãn trạng thái (class .sps-chip.ok|warn|bad trong styles.scss). */
export type Tone = 'ok' | 'warn' | 'bad' | '';

const TONES: Record<string, Tone> = {
  // Vé tháng, lượt gửi, ca trực, sự cố, kết quả nhật ký, thanh toán
  Active: 'ok',
  Completed: '',
  Expired: 'warn',
  Suspended: 'bad',
  Cancelled: 'bad',
  Locked: 'warn',
  Reviewed: 'ok',
  Open: 'warn',
  Resolved: 'ok',
  Success: 'ok',
  Denied: 'bad',
  Failed: 'bad',
  Paid: 'ok',
  Pending: 'warn',
  Refunded: 'warn',
  // Đơn đăng ký online
  Submitted: 'warn',
  UnderReview: 'warn',
  NeedsMoreInfo: 'warn',
  AwaitingPayment: 'warn',
  Rejected: 'bad',
};

export function statusTone(status: string | null | undefined): Tone {
  return (status && TONES[status]) || '';
}

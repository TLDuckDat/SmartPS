import { Directive, ElementRef, inject } from '@angular/core';

/** Bấm vào bất kỳ chỗ nào của ô ngày cũng mở lịch (trình duyệt mặc định chỉ mở khi bấm đúng biểu tượng). */
@Directive({
  // Cố ý áp cho mọi ô ngày nên không dùng tiền tố sps
  // eslint-disable-next-line @angular-eslint/directive-selector
  selector: 'input[type="date"]',
  host: { '(click)': 'open()' },
})
export class OpenDatePicker {
  private readonly el = inject<ElementRef<HTMLInputElement>>(ElementRef);

  open(): void {
    try {
      this.el.nativeElement.showPicker();
    } catch {
      // Trình duyệt không hỗ trợ showPicker: vẫn nhập tay được
    }
  }
}

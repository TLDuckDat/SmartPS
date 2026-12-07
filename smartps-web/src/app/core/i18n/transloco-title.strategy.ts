import { Injectable, inject } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { Subscription } from 'rxjs';

/**
 * Tự động dịch tiêu đề tab trình duyệt (document.title) theo khoá Transloco trong route `title`
 * và cập nhật ngay lập tức khi người dùng đổi ngôn ngữ (vi/en/ja).
 */
@Injectable({ providedIn: 'root' })
export class TranslocoTitleStrategy extends TitleStrategy {
  private readonly title = inject(Title);
  private readonly transloco = inject(TranslocoService);
  private langSub: Subscription | undefined;

  override updateTitle(snapshot: RouterStateSnapshot): void {
    const key = this.buildTitle(snapshot);
    this.langSub?.unsubscribe();

    if (!key) {
      this.title.setTitle('CBC SmartPS');
      return;
    }

    // selectTranslate đợi nạp xong file ngôn ngữ rồi mới phát giá trị (tránh cảnh báo Missing translation lúc mới tải trang)
    this.langSub = this.transloco
      .selectTranslate(key)
      .subscribe((translated) => this.apply(key, translated));
  }

  private apply(key: string, translated: string): void {
    if (!translated || translated === key) {
      this.title.setTitle('CBC SmartPS');
      return;
    }

    this.title.setTitle(
      key === 'home.title' || key === 'app.name' ? translated : `${translated} – CBC SmartPS`,
    );
  }
}

import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { LANGUAGES } from '../i18n/languages';

/** Chọn ngôn ngữ giao diện (vi/en/ja); cập nhật thuộc tính lang của trang cho trình đọc màn hình. */
@Component({
  selector: 'sps-language-switcher',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatFormFieldModule, MatSelectModule, TranslocoDirective],
  template: `
    <mat-form-field *transloco="let t" subscriptSizing="dynamic" class="field">
      <mat-label>{{ t('common.language') }}</mat-label>
      <mat-select [value]="active()" (valueChange)="change($event)">
        @for (language of languages; track language.code) {
          <mat-option [value]="language.code">{{ language.label }}</mat-option>
        }
      </mat-select>
    </mat-form-field>
  `,
  styles: `
    .field {
      width: 140px;
    }
  `,
})
export class LanguageSwitcher {
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  protected readonly languages = LANGUAGES;
  protected readonly active = toSignal(this.transloco.langChanges$, {
    initialValue: this.transloco.getActiveLang(),
  });

  protected change(code: string): void {
    this.transloco.setActiveLang(code);
    this.document.documentElement.lang = code;
  }
}

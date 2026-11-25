import { DestroyRef, Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatPaginatorIntl } from '@angular/material/paginator';
import { TranslocoService } from '@jsverse/transloco';

/** Chữ của bộ phân trang Angular Material theo ngôn ngữ đang chọn (mặc định của Material chỉ có tiếng Anh). */
@Injectable()
export class TranslocoPaginatorIntl extends MatPaginatorIntl {
  private readonly transloco = inject(TranslocoService);

  constructor() {
    super();
    this.transloco
      .selectTranslation()
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => {
        this.itemsPerPageLabel = this.transloco.translate('paginator.itemsPerPage');
        this.nextPageLabel = this.transloco.translate('paginator.next');
        this.previousPageLabel = this.transloco.translate('paginator.previous');
        this.firstPageLabel = this.transloco.translate('paginator.first');
        this.lastPageLabel = this.transloco.translate('paginator.last');
        this.changes.next();
      });
  }

  override getRangeLabel = (page: number, pageSize: number, length: number): string => {
    if (length === 0) {
      return this.transloco.translate('paginator.range', { start: 0, end: 0, total: 0 });
    }

    const start = page * pageSize + 1;
    const end = Math.min(length, (page + 1) * pageSize);
    return this.transloco.translate('paginator.range', { start, end, total: length });
  };
}

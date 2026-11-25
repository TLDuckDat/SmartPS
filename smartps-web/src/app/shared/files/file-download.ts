import { HttpClient, HttpResponse } from '@angular/common/http';
import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** Tải file nhị phân từ API (cookie phiên cùng origin) và lưu bằng tên file server đề xuất. */
@Injectable({ providedIn: 'root' })
export class FileDownload {
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);

  async get(url: string, fallbackName: string): Promise<void> {
    const response: HttpResponse<Blob> = await firstValueFrom(
      this.http.get(url, { observe: 'response', responseType: 'blob' }),
    );
    const objectUrl = URL.createObjectURL(response.body ?? new Blob());
    try {
      const link = this.document.createElement('a');
      link.href = objectUrl;
      link.download = fileNameFrom(response.headers.get('Content-Disposition')) ?? fallbackName;
      link.click();
    } finally {
      URL.revokeObjectURL(objectUrl);
    }
  }
}

/** Lấy tên file từ Content-Disposition (ưu tiên filename* UTF-8). */
export function fileNameFrom(header: string | null): string | null {
  if (!header) {
    return null;
  }

  const utf8 = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (utf8?.[1]) {
    return decodeURIComponent(utf8[1]);
  }

  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain?.[1] ?? null;
}

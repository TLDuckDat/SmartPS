import { Pipe, PipeTransform, inject } from '@angular/core';
import { TranslocoService } from '@jsverse/transloco';

/**
 * Ánh xạ tên danh mục mặc định từ SQL Server (seed_data.sql) sang khoá i18n.
 * Nếu quản trị viên tạo thêm khu vực hoặc loại xe mới chưa có trong bảng ánh xạ,
 * hệ thống giữ nguyên tên gốc từ cơ sở dữ liệu.
 */
const CATALOG_KEY_MAP: Readonly<Record<string, string>> = {
  'xe máy': 'catalog.vehicleTypes.motorbike',
  'xe ô tô': 'catalog.vehicleTypes.car',
  'xe đạp / xe điện': 'catalog.vehicleTypes.bicycle',
  'khu a - xe máy (tầng b1)': 'catalog.zones.zoneA',
  'khu b - ô tô (tầng b2)': 'catalog.zones.zoneB',
  'khu cư dân (b2)': 'catalog.zones.zoneR',
  'khu c - xe máy khách (tầng b1)': 'catalog.zones.zoneC',
  'khu d - ô tô (tầng b3)': 'catalog.zones.zoneD',
  'khu e - xe đạp, xe điện (sân sau)': 'catalog.zones.zoneE',
};

export function catalogKeyFor(value: string | null | undefined): string | null {
  if (!value) {
    return null;
  }

  return CATALOG_KEY_MAP[value.trim().toLowerCase()] ?? null;
}

export function localizeCatalogName(
  value: string | null | undefined,
  transloco: TranslocoService,
): string {
  if (!value) {
    return '';
  }

  const key = catalogKeyFor(value);
  if (!key) {
    return value;
  }

  const translated = transloco.translate(key);
  return translated === key ? value : translated;
}

/** Pipe không thuần để tự động dịch lại tên khu vực / loại xe ngay khi người dùng đổi ngôn ngữ (vi/en/ja). */
@Pipe({ name: 'catalogName', pure: false })
export class CatalogNamePipe implements PipeTransform {
  private readonly transloco = inject(TranslocoService);

  transform(value: string | null | undefined): string {
    return localizeCatalogName(value, this.transloco);
  }
}

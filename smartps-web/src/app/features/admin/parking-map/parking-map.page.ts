import { ChangeDetectionStrategy, Component, effect, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getParkingMap } from '../../../api/functions';
import { RealtimeService } from '../../../core/realtime/realtime.service';
import { CatalogNamePipe } from '../../../shared/format/catalog-name.pipe';
import { SpsIcon } from '../../../shared/ui/icon';
import { ListStatus } from '../../../shared/ui/list-status';
import { PlatePipe } from '../../../shared/format/format.pipes';

/** Sơ đồ bãi chỉ đọc: mỗi khu một lưới ô đỗ, màu theo trạng thái (trống / có xe / bảo trì). */
@Component({
  selector: 'sps-parking-map-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PlatePipe, MatButtonModule, TranslocoDirective, CatalogNamePipe, ListStatus, SpsIcon],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.map.title') }}</h1>
        <button
          mat-stroked-button
          type="button"
          class="refresh-btn"
          (click)="map.reload()"
          [attr.aria-label]="t('common.apply')"
        >
          <sps-icon name="refresh" [size]="16" />
        </button>
      </header>

      <sps-list-status
        [loading]="map.isLoading()"
        [error]="map.error()"
        [empty]="map.value()?.length === 0"
      />

      @for (zone of map.value() ?? []; track zone.zoneId) {
        <section class="sps-card zone" [attr.aria-label]="zone.zoneName | catalogName">
          <div class="zone-header">
            <h2 class="zone-title">
              {{ zone.zoneName | catalogName }}
              <span class="zone-audience">· {{ t('enums.ZoneAudience.' + zone.audience) }}</span>
            </h2>
            <div class="zone-badges sps-tabular">
              <span class="sps-chip ok">{{ zone.available }} {{ t('admin.map.free') }}</span>
              <span class="sps-chip bad">{{ zone.occupied }} {{ t('admin.map.occupied') }}</span>
              @if (zone.maintenance > 0) {
                <span class="sps-chip">{{ zone.maintenance }} {{ t('admin.map.maintenance') }}</span>
              }
            </div>
          </div>
          <ul class="slots">
            @for (slot of zone.slots; track slot.slotId) {
              <li
                class="slot"
                [class]="slot.status"
                [title]="
                  t('enums.SlotStatus.' + slot.status) +
                  (slot.currentLicensePlate ? ' · ' + slot.currentLicensePlate : '')
                "
              >
                <span class="code sps-tabular">{{ slot.slotCode }}</span>
                @if (slot.currentLicensePlate) {
                  <span class="plate">{{ slot.currentLicensePlate | plate }}</span>
                }
              </li>
            }
          </ul>
        </section>
      }
    </ng-container>
  `,
  styles: `
    .refresh-btn {
      min-width: 40px;
      height: 38px;
      padding: 0 10px;
    }
    .zone {
      margin-bottom: 18px;
    }
    .zone-header {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: 10px;
      margin-bottom: 14px;
    }
    .zone-title {
      margin: 0;
      font-size: 1.05rem;
      font-weight: 700;
    }
    .zone-audience {
      font-weight: 500;
      color: var(--sps-text-secondary);
      font-size: 0.88rem;
    }
    .zone-badges {
      display: flex;
      flex-wrap: wrap;
      gap: 6px;
    }
    .slots {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(100px, 1fr));
      gap: 10px;
      padding: 0;
      margin: 0;
      list-style: none;
    }
    .slot {
      border-radius: 10px;
      padding: 10px;
      font-size: 0.8rem;
      border: 1px solid var(--sps-border);
      background: var(--sps-surface-elevated);
      display: grid;
      gap: 3px;
    }
    .slot.Available {
      background: var(--sps-success-bg);
      border-color: var(--sps-success-border);
      color: var(--sps-success-text);
    }
    .slot.Occupied {
      background: var(--sps-danger-bg);
      border-color: var(--sps-danger-border);
      color: var(--sps-danger-text);
    }
    .slot.Maintenance {
      background: var(--sps-surface-muted);
      border-color: var(--sps-border);
      color: var(--sps-text-secondary);
    }
    .code {
      font-weight: 700;
    }
    .plate {
      font-family: ui-monospace, 'Cascadia Mono', Consolas, monospace;
      font-size: 0.76rem;
      color: var(--sps-ink);
    }
  `,
})
export class ParkingMapPage {
  private readonly api = inject(Api);
  private readonly realtime = inject(RealtimeService);

  protected readonly map = resource({ loader: () => this.api.invoke(getParkingMap) });

  constructor() {
    effect(() => {
      if (this.realtime.parkingVersion() > 0) {
        this.map.reload();
      }
    });
  }
}

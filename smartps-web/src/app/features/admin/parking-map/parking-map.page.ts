import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../../api/api';
import { getParkingMap } from '../../../api/functions';
import { ListStatus } from '../../../shared/ui/list-status';

/** Sơ đồ bãi chỉ đọc: mỗi khu một lưới ô đỗ, màu theo trạng thái (trống / có xe / bảo trì). */
@Component({
  selector: 'sps-parking-map-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButtonModule, TranslocoDirective, ListStatus],
  template: `
    <ng-container *transloco="let t">
      <header class="sps-page-header">
        <h1>{{ t('admin.map.title') }}</h1>
        <button mat-stroked-button type="button" (click)="map.reload()">↻</button>
      </header>

      <sps-list-status
        [loading]="map.isLoading()"
        [error]="map.error()"
        [empty]="map.value()?.length === 0"
      />

      @for (zone of map.value() ?? []; track zone.zoneId) {
        <section class="zone" [attr.aria-label]="zone.zoneName">
          <h2 class="sps-section">
            {{ zone.zoneName }}
            <span class="sps-muted">
              · {{ t('enums.ZoneAudience.' + zone.audience) }} · {{ zone.available }}
              {{ t('admin.map.free') }} · {{ zone.occupied }} {{ t('admin.map.occupied') }} ·
              {{ zone.maintenance }} {{ t('admin.map.maintenance') }}
            </span>
          </h2>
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
                <span class="code">{{ slot.slotCode }}</span>
                @if (slot.currentLicensePlate) {
                  <span class="plate">{{ slot.currentLicensePlate }}</span>
                }
              </li>
            }
          </ul>
        </section>
      }
    </ng-container>
  `,
  styles: `
    .slots {
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(92px, 1fr));
      gap: 8px;
      padding: 0;
      list-style: none;
    }
    .slot {
      border-radius: 8px;
      padding: 8px;
      font-size: 0.8rem;
      border: 1px solid var(--sps-border);
      background: #fff;
      display: grid;
      gap: 2px;
    }
    .slot.Available {
      background: #e3f4e5;
    }
    .slot.Occupied {
      background: #fde4e1;
    }
    .slot.Maintenance {
      background: #eee;
      opacity: 0.7;
    }
    .code {
      font-weight: 600;
    }
    .plate {
      font-family: ui-monospace, monospace;
    }
  `,
})
export class ParkingMapPage {
  private readonly api = inject(Api);

  protected readonly map = resource({ loader: () => this.api.invoke(getParkingMap) });
}

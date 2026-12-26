import { ChangeDetectionStrategy, Component, inject, resource } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Api } from '../../api/api';
import { getMyVehicles } from '../../api/functions';
import { PortalVehicle } from '../../api/models';
import { CatalogNamePipe } from '../../shared/format/catalog-name.pipe';
import { ListStatus } from '../../shared/ui/list-status';
import { PlatePipe } from '../../shared/format/format.pipes';

/** Xe đã đăng ký trong hồ sơ của khách (thêm/sửa xe làm tại quầy). */
@Component({
  selector: 'sps-portal-vehicles-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PlatePipe, TranslocoDirective, CatalogNamePipe, ListStatus],
  template: `
    <ng-container *transloco="let t">
      <h1 class="title">{{ t('portal.nav.vehicles') }}</h1>
      <p class="sps-muted">{{ t('portal.vehicles.counterNote') }}</p>
      <sps-list-status
        [loading]="vehicles.isLoading()"
        [error]="vehicles.error()"
        [empty]="vehicles.hasValue() && vehicles.value().length === 0"
      />
      @if (vehicles.hasValue()) {
        <ul class="list">
          @for (v of vehicles.value(); track v.vehicleId) {
            <li class="sps-card">
              <strong class="plate">{{ v.licensePlate | plate }}</strong>
              <span>{{ v.vehicleTypeName | catalogName }}</span>
              @if (v.brand || v.color) {
                <span class="sps-muted">{{ details(v) }}</span>
              }
            </li>
          }
        </ul>
      }
    </ng-container>
  `,
  styles: `
    .title {
      font-size: 1.4rem;
      margin: 4px 0 8px;
    }
    .list {
      list-style: none;
      padding: 0;
      display: grid;
      grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
      gap: 12px;
      li {
        display: grid;
        gap: 4px;
      }
    }
    .plate {
      font-size: 1.15rem;
    }
  `,
})
export class PortalVehiclesPage {
  private readonly api = inject(Api);
  protected readonly vehicles = resource({ loader: () => this.api.invoke(getMyVehicles) });

  protected details(vehicle: PortalVehicle): string {
    return [vehicle.brand, vehicle.color].filter((part) => !!part).join(' · ');
  }
}

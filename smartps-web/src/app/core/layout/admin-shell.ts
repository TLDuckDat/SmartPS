import { BreakpointObserver } from '@angular/cdk/layout';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, resource } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatListModule } from '@angular/material/list';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { filter, map } from 'rxjs';
import { Api } from '../../api/api';
import { countPendingRegistrations } from '../../api/functions';
import { ExchangeRateNote } from '../../shared/ui/exchange-rate-note';
import { SpsIcon, SpsIconName } from '../../shared/ui/icon';
import { ADMIN_AREAS, PERMISSIONS } from '../auth/permissions';
import { SessionStore } from '../auth/session.store';
import { RealtimeService } from '../realtime/realtime.service';
import { LanguageSwitcher } from './language-switcher';

const NAV_ICONS: Readonly<Record<string, SpsIconName>> = {
  dashboard: 'dashboard',
  'parking-map': 'map',
  sessions: 'car',
  registrations: 'list',
  customers: 'users',
  households: 'building',
  tickets: 'ticket',
  blacklist: 'shield-ban',
  shifts: 'clock',
  incidents: 'alert',
  reports: 'chart',
  audit: 'audit',
  'customer-accounts': 'user-check',
  users: 'users',
  roles: 'key',
  pricing: 'tag',
  settings: 'settings',
  account: 'user',
};

/** Khung khu quản trị: thanh trên kính mờ, menu bên có icon đồng bộ và huy hiệu đơn chờ duyệt. */
@Component({
  selector: 'sps-admin-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButtonModule,
    MatListModule,
    MatSidenavModule,
    MatToolbarModule,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    TranslocoDirective,
    LanguageSwitcher,
    SpsIcon,
    ExchangeRateNote,
  ],
  templateUrl: './admin-shell.html',
  styleUrl: './admin-shell.scss',
})
export class AdminShell {
  private readonly session = inject(SessionStore);
  private readonly router = inject(Router);
  private readonly realtime = inject(RealtimeService);
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    void this.realtime.connect();
    this.destroyRef.onDestroy(() => {
      void this.realtime.disconnect();
    });
  }

  protected readonly staff = this.session.staff;
  protected readonly isWide = toSignal(
    inject(BreakpointObserver)
      .observe('(min-width: 960px)')
      .pipe(map((state) => state.matches)),
    { initialValue: true },
  );
  /** Chỉ hiện khu người dùng có quyền xem (menu và guard dùng chung ADMIN_AREAS). */
  protected readonly navItems = computed(() =>
    ADMIN_AREAS.filter((area) => this.session.hasPermission(area.permission)),
  );

  /** Số đơn đăng ký online chờ duyệt (huy hiệu trên menu) – tải lại sau mỗi lần chuyển trang. */
  private readonly navigated = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map((e) => e.id),
    ),
    { initialValue: 0 },
  );
  private readonly api = inject(Api);
  protected readonly pendingRegistrations = resource({
    params: () =>
      this.session.hasPermission(PERMISSIONS.registrationView)
        ? { tick: this.navigated(), rt: this.realtime.registrationVersion() }
        : undefined,
    loader: () => this.api.invoke(countPendingRegistrations),
  });

  protected iconFor(path: string): SpsIconName {
    return NAV_ICONS[path] ?? 'dashboard';
  }

  protected async signOut(): Promise<void> {
    await this.realtime.disconnect();
    await this.session.logout();
    await this.router.navigateByUrl('/admin/login');
  }
}

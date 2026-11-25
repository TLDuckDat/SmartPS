import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';

/** Khung thẻ ở giữa màn hình cho các trang đăng nhập (mobile-first, rộng tối đa 420px). */
@Component({
  selector: 'sps-auth-card',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <main class="page">
      <section class="card" aria-labelledby="auth-card-heading">
        <a routerLink="/" class="brand">
          <img src="logo.svg" alt="" width="40" height="40" />
          <span>SmartPS</span>
        </a>
        <h1 id="auth-card-heading">{{ heading() }}</h1>
        <ng-content />
      </section>
    </main>
  `,
  styles: `
    .page {
      min-height: 100dvh;
      display: grid;
      place-items: center;
      padding: var(--sps-space);
    }
    .card {
      width: 100%;
      max-width: 420px;
      background: #fff;
      border: 1px solid var(--sps-border);
      border-radius: var(--sps-radius);
      padding: calc(var(--sps-space) * 1.5);
      box-shadow: 0 8px 24px rgb(58 42 60 / 8%);
    }
    .brand {
      display: inline-flex;
      align-items: center;
      gap: 8px;
      color: var(--sps-brand-strong);
      font-weight: 600;
      text-decoration: none;
    }
    h1 {
      font-size: 1.375rem;
      margin: var(--sps-space) 0;
    }
  `,
})
export class AuthCard {
  readonly heading = input.required<string>();
}

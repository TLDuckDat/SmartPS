import { provideHttpClient, withInterceptors, withXsrfConfiguration } from '@angular/common/http';
import {
  ApplicationConfig,
  inject,
  isDevMode,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { DOCUMENT } from '@angular/common';
import {
  TitleStrategy,
  provideRouter,
  withComponentInputBinding,
  withInMemoryScrolling,
} from '@angular/router';
import { provideTransloco } from '@jsverse/transloco';
import { routes } from './app.routes';
import { SessionStore } from './core/auth/session.store';
import { sessionExpiredInterceptor } from './core/http/session-expired.interceptor';
import { TranslocoHttpLoader } from './core/i18n/transloco-http-loader';
import { TranslocoTitleStrategy } from './core/i18n/transloco-title.strategy';
import { DEFAULT_LANGUAGE, LANGUAGES, storedLanguage } from './core/i18n/languages';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    provideRouter(
      routes,
      withComponentInputBinding(),
      withInMemoryScrolling({ scrollPositionRestoration: 'top', anchorScrolling: 'enabled' }),
    ),
    { provide: TitleStrategy, useClass: TranslocoTitleStrategy },
    provideHttpClient(
      withInterceptors([sessionExpiredInterceptor]),
      // Chống CSRF (SEC-30): Angular đọc cookie XSRF do API cấp và gửi lại trong header cho mọi lệnh ghi cùng origin
      withXsrfConfiguration({ cookieName: '__Host-XSRF-TOKEN', headerName: 'X-XSRF-TOKEN' }),
    ),
    provideTransloco({
      config: {
        availableLangs: LANGUAGES.map((l) => l.code),
        defaultLang: storedLanguage(),
        fallbackLang: DEFAULT_LANGUAGE,
        reRenderOnLangChange: true,
        prodMode: !isDevMode(),
        missingHandler: { useFallbackTranslation: true },
      },
      loader: TranslocoHttpLoader,
    }),
    provideAppInitializer(() => {
      inject(DOCUMENT).documentElement.lang = storedLanguage();
    }),
    // Nạp phiên hiện tại (và token XSRF) trước khi điều hướng để guard có thông tin đúng
    provideAppInitializer(() =>
      inject(SessionStore)
        .load()
        .catch(() => undefined),
    ),
  ],
};

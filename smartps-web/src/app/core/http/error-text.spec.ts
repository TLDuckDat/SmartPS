import { TestBed } from '@angular/core/testing';
import { TranslocoService } from '@jsverse/transloco';
import { AppError } from './app-error';
import { ErrorText } from './error-text';

describe('ErrorText', () => {
  const quota: AppError = {
    status: 400,
    code: 'Registration.Quota',
    fields: {},
    detail: 'Hết suất vé tháng cho khách ngoài',
  };

  function create(lang: string): ErrorText {
    TestBed.configureTestingModule({
      providers: [
        {
          provide: TranslocoService,
          useValue: { getActiveLang: () => lang, translate: (key: string) => `[${key}]` },
        },
      ],
    });
    return TestBed.inject(ErrorText);
  }

  it('shows the server reason in Vietnamese', () => {
    expect(create('vi').message(quota)).toBe('Hết suất vé tháng cho khách ngoài');
  });

  it('uses the translated text in other languages', () => {
    expect(create('en').message(quota)).toBe('[errors.Registration.Quota]');
  });
});

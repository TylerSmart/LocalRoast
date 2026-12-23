import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { APP_LEGAL, APP_NAME } from '../../../app.branding';
import { AuthService } from '../../../core/services/auth/auth.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { LegalPageComponent, LegalPageKind } from './legal-page.component';

describe('LegalPageComponent', () => {
  let fixture: ComponentFixture<LegalPageComponent>;
  let routeDataSubject: BehaviorSubject<{ page: LegalPageKind }>;
  let isAuthenticatedSignal: ReturnType<typeof signal<boolean>>;

  beforeEach(async () => {
    routeDataSubject = new BehaviorSubject<{ page: LegalPageKind }>({ page: 'about' });
    isAuthenticatedSignal = signal(false);

    await TestBed.configureTestingModule({
      imports: [LegalPageComponent],
      providers: [
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            data: routeDataSubject.asObservable(),
            snapshot: { data: { page: 'about' } },
          },
        },
        {
          provide: AuthService,
          useValue: {
            isAuthenticated: isAuthenticatedSignal.asReadonly(),
          },
        },
        ThemeService,
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(LegalPageComponent);
    fixture.detectChanges();
  });

  it('renders the public about overview with summary and features', () => {
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent?.trim()).toBe(APP_NAME);
    expect(el.textContent).toContain(APP_LEGAL.appSummary);
    for (const feature of APP_LEGAL.features) {
      expect(el.textContent).toContain(feature);
    }
    const headerCta = el.querySelector('.header-cta') as HTMLAnchorElement | null;
    expect(headerCta?.textContent?.trim()).toBe('Sign In');
    expect(headerCta?.getAttribute('href')).toBe('/login');
  });

  it('renders the privacy policy including Google API Services Limited Use disclosure', () => {
    routeDataSubject.next({ page: 'privacy' });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('Privacy Policy');
    expect(el.textContent).toContain('Google API Services User Data Policy');
    expect(el.textContent).toContain('Limited Use requirements');
    for (const scopeItem of APP_LEGAL.googleApiScopes ?? []) {
      expect(el.textContent).toContain(scopeItem.scope);
    }
  });

  it('renders the terms of service with application name and last-updated date', () => {
    routeDataSubject.next({ page: 'terms' });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent?.trim()).toBe('Terms of Service');
    expect(el.textContent).toContain(APP_NAME);
    expect(el.textContent).toContain(APP_LEGAL.lastUpdated);
  });

  it('updates header CTA when the user is already authenticated', () => {
    isAuthenticatedSignal.set(true);
    fixture.detectChanges();

    const headerCta = fixture.nativeElement.querySelector(
      '.header-cta',
    ) as HTMLAnchorElement | null;
    expect(headerCta?.textContent?.trim()).toBe(`Open ${APP_NAME}`);
    expect(headerCta?.getAttribute('href')).toBe('/');
  });
});

import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { McpOAuthConsentContextDto } from '../../../core/models/mcp-oauth.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { McpOAuthService } from '../../../core/services/mcp-oauth/mcp-oauth.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { OAuthConsentComponent } from './oauth-consent.component';

describe('OAuthConsentComponent', () => {
  let component: OAuthConsentComponent;
  let fixture: ComponentFixture<OAuthConsentComponent>;
  let mockOAuthService: {
    getConsentContext: ReturnType<typeof vi.fn>;
    submitConsentDecision: ReturnType<typeof vi.fn>;
  };
  let mockAuthService: {
    clearSession: ReturnType<typeof vi.fn>;
  };

  const sampleContext: McpOAuthConsentContextDto = {
    clientId: 'mcpc_gemini12345',
    clientName: 'Google Gemini Web',
    isDynamicClient: false,
    redirectUri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
    redirectHost: 'vertexaisearch.cloud.google.com',
    requestedScopes: ['mcp:tools'],
    username: 'Tyler',
    email: 'tyler@example.com',
  };

  async function createWithQueryParams(queryParams: Record<string, string>): Promise<void> {
    mockOAuthService = {
      getConsentContext: vi.fn().mockReturnValue(of(sampleContext)),
      submitConsentDecision: vi.fn().mockReturnValue(
        of({
          redirectUrl:
            'https://vertexaisearch.cloud.google.com/oauth-redirect?code=mcpoc_xyz&state=s1',
        }),
      ),
    };
    mockAuthService = {
      clearSession: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [OAuthConsentComponent],
      providers: [
        provideAnimationsAsync(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { queryParams },
          },
        },
        { provide: McpOAuthService, useValue: mockOAuthService },
        { provide: AuthService, useValue: mockAuthService },
        {
          provide: ThemeService,
          useValue: {
            mode: signal('system'),
            setMode: vi.fn(),
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(OAuthConsentComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  }

  it('loads and displays client name, redirect host, and requested scopes', async () => {
    await createWithQueryParams({
      client_id: 'mcpc_gemini12345',
      redirect_uri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
      response_type: 'code',
      scope: 'mcp:tools',
      state: 's1',
      code_challenge: 'challenge123',
      code_challenge_method: 'S256',
    });

    expect(mockOAuthService.getConsentContext).toHaveBeenCalled();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="oauth-client-name"]')?.textContent).toContain(
      'Google Gemini Web',
    );
    expect(compiled.querySelector('[data-testid="oauth-redirect-host"]')?.textContent).toContain(
      'vertexaisearch.cloud.google.com',
    );
    expect(compiled.querySelector('.scope-chip')?.textContent).toContain('mcp:tools');
  });

  it('shows error banner when client_id or redirect_uri query params are missing', async () => {
    await createWithQueryParams({});

    expect(mockOAuthService.getConsentContext).not.toHaveBeenCalled();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="oauth-error-banner"]')?.textContent).toContain(
      'Missing required OAuth authorization parameters',
    );
  });

  it('submits approval decision and redirects to validated callback URL', async () => {
    await createWithQueryParams({
      client_id: 'mcpc_gemini12345',
      redirect_uri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
      response_type: 'code',
      state: 's1',
    });

    const redirectSpy = vi
      .spyOn(
        component as unknown as { navigateToRedirectUrl: (url: string) => void },
        'navigateToRedirectUrl',
      )
      .mockImplementation(() => undefined);

    component.submitDecision(true);
    fixture.detectChanges();

    expect(mockOAuthService.submitConsentDecision).toHaveBeenCalledWith(
      expect.objectContaining({
        clientId: 'mcpc_gemini12345',
        approve: true,
      }),
    );
    expect(redirectSpy).toHaveBeenCalledWith(
      'https://vertexaisearch.cloud.google.com/oauth-redirect?code=mcpoc_xyz&state=s1',
    );
  });

  it('clears session and navigates to /login when switching accounts', async () => {
    await createWithQueryParams({
      client_id: 'mcpc_gemini12345',
      redirect_uri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
      response_type: 'code',
    });

    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component.switchAccount();

    expect(mockAuthService.clearSession).toHaveBeenCalled();
    expect(navSpy).toHaveBeenCalledWith(['/login'], {
      queryParams: { returnUrl: expect.any(String) },
    });
  });

  it('renders backend validation errors cleanly without redirecting', async () => {
    await createWithQueryParams({
      client_id: 'mcpc_gemini12345',
      redirect_uri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
      response_type: 'code',
    });

    mockOAuthService.getConsentContext.mockReturnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 400,
            error: { detail: 'OAuth client has been revoked.' },
          }),
      ),
    );
    component.retryLoad();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="oauth-error-banner"]')?.textContent).toContain(
      'OAuth client has been revoked.',
    );
  });
});

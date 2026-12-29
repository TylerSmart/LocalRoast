import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  APP_BRAND_ICON,
  APP_BRAND_MARK_SRC,
  APP_MCP_CAPABILITIES,
  APP_NAME,
} from '../../../app.branding';
import {
  McpOAuthAuthorizeQuery,
  McpOAuthConsentContextDto,
} from '../../../core/models/mcp-oauth.models';
import { AuthService } from '../../../core/services/auth/auth.service';
import { McpOAuthService } from '../../../core/services/mcp-oauth/mcp-oauth.service';
import { ThemeMode, ThemeService } from '../../../core/services/theme/theme.service';

const THEME_ICONS: Record<ThemeMode, string> = {
  light: 'light_mode',
  dark: 'dark_mode',
  system: 'brightness_auto',
};

const THEME_LABELS: Record<ThemeMode, string> = {
  light: 'Light',
  dark: 'Dark',
  system: 'System',
};

@Component({
  selector: 'app-oauth-consent',
  imports: [
    RouterLink,
    MatCardModule,
    MatChipsModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatDividerModule,
    MatToolbarModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './oauth-consent.component.html',
  styleUrl: './oauth-consent.component.scss',
})
export class OAuthConsentComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly authService = inject(AuthService);
  private readonly oauthService = inject(McpOAuthService);
  protected readonly themeService = inject(ThemeService);

  protected readonly appName = APP_NAME;
  protected readonly brandIcon = APP_BRAND_ICON;
  protected readonly brandMarkSrc = APP_BRAND_MARK_SRC;
  protected readonly mcpCapabilities = APP_MCP_CAPABILITIES;

  protected readonly themeIcon = computed(() => THEME_ICONS[this.themeService.mode()]);
  protected readonly themeLabel = computed(() => THEME_LABELS[this.themeService.mode()]);

  protected readonly isLoading = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly isSubmitting = signal<boolean>(false);
  protected readonly submitError = signal<string | null>(null);
  protected readonly consentContext = signal<McpOAuthConsentContextDto | null>(null);

  private currentQuery: McpOAuthAuthorizeQuery | null = null;

  ngOnInit(): void {
    const params = this.route.snapshot.queryParams;
    const clientId = this.readParam(params['client_id']);
    const redirectUri = this.readParam(params['redirect_uri']);
    const responseType = this.readParam(params['response_type']) || 'code';

    if (!clientId || !redirectUri) {
      this.isLoading.set(false);
      this.loadError.set(
        'Missing required OAuth authorization parameters (client_id and redirect_uri).',
      );
      return;
    }

    const query: McpOAuthAuthorizeQuery = {
      clientId,
      redirectUri,
      responseType,
      scope: this.readParam(params['scope']) || undefined,
      state: this.readParam(params['state']) || undefined,
      codeChallenge: this.readParam(params['code_challenge']) || undefined,
      codeChallengeMethod: this.readParam(params['code_challenge_method']) || undefined,
      resource: this.readParam(params['resource']) || undefined,
    };

    this.currentQuery = query;
    this.loadConsentContext(query);
  }

  retryLoad(): void {
    if (!this.currentQuery) {
      return;
    }
    this.loadConsentContext(this.currentQuery);
  }

  submitDecision(approve: boolean): void {
    const query = this.currentQuery;
    if (!query || this.isSubmitting()) {
      return;
    }

    this.submitError.set(null);
    this.isSubmitting.set(true);

    this.oauthService
      .submitConsentDecision({
        clientId: query.clientId,
        redirectUri: query.redirectUri,
        responseType: query.responseType,
        scope: query.scope ?? null,
        state: query.state ?? null,
        codeChallenge: query.codeChallenge ?? null,
        codeChallengeMethod: query.codeChallengeMethod ?? null,
        resource: query.resource ?? null,
        approve,
      })
      .subscribe({
        next: (response) => {
          this.isSubmitting.set(false);
          this.navigateToRedirectUrl(response.redirectUrl);
        },
        error: (err: unknown) => {
          this.isSubmitting.set(false);
          this.submitError.set(
            this.extractErrorMessage(err, 'Failed to process authorization decision.'),
          );
        },
      });
  }

  switchAccount(): void {
    const returnUrl = this.router.url || '/dashboard';
    this.authService.clearSession();
    void this.router.navigate(['/login'], {
      queryParams: { returnUrl },
    });
  }

  protected navigateToRedirectUrl(url: string): void {
    window.location.assign(url);
  }

  private loadConsentContext(query: McpOAuthAuthorizeQuery): void {
    this.isLoading.set(true);
    this.loadError.set(null);

    this.oauthService.getConsentContext(query).subscribe({
      next: (context) => {
        this.consentContext.set(context);
        this.isLoading.set(false);
      },
      error: (err: unknown) => {
        this.isLoading.set(false);
        this.loadError.set(
          this.extractErrorMessage(
            err,
            'Could not verify this OAuth authorization request. Check the client ID and redirect URI.',
          ),
        );
      },
    });
  }

  private readParam(value: unknown): string {
    return typeof value === 'string' ? value.trim() : '';
  }

  private extractErrorMessage(err: unknown, fallback: string): string {
    if (err instanceof HttpErrorResponse) {
      if (err.error?.detail) {
        return err.error.detail;
      }
      if (err.error?.title) {
        return err.error.title;
      }
      if (typeof err.error === 'string') {
        return err.error;
      }
    }
    return fallback;
  }
}

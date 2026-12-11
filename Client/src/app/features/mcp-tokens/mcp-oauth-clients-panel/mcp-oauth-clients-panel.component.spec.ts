import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { of, throwError } from 'rxjs';
import { CreatedMcpOAuthClientDto, McpOAuthClientDto } from '../../../core/models/mcp-oauth.models';
import { McpOAuthService } from '../../../core/services/mcp-oauth/mcp-oauth.service';
import { McpOAuthClientsPanelComponent } from './mcp-oauth-clients-panel.component';

describe('McpOAuthClientsPanelComponent', () => {
  let component: McpOAuthClientsPanelComponent;
  let fixture: ComponentFixture<McpOAuthClientsPanelComponent>;
  let mockOAuthService: {
    getClients: ReturnType<typeof vi.fn>;
    createClient: ReturnType<typeof vi.fn>;
    revokeClient: ReturnType<typeof vi.fn>;
    deleteClient: ReturnType<typeof vi.fn>;
  };
  let mockSnackBar: {
    open: ReturnType<typeof vi.fn>;
  };

  const sampleClient: McpOAuthClientDto = {
    id: 'cli-123',
    name: 'Google Gemini Web',
    clientId: 'mcpc_testClientId12345',
    clientSecretPrefix: 'mcps_testSecret',
    redirectUris: [],
    createdAt: '2026-12-11T00:00:00Z',
    lastUsedAt: null,
    revokedAt: null,
    isActive: true,
    activeSessionCount: 0,
    isRevoked: false,
  };

  beforeEach(async () => {
    mockOAuthService = {
      getClients: vi.fn().mockReturnValue(of([sampleClient])),
      createClient: vi.fn(),
      revokeClient: vi.fn(),
      deleteClient: vi.fn(),
    };
    mockSnackBar = {
      open: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [McpOAuthClientsPanelComponent],
      providers: [
        provideAnimationsAsync(),
        { provide: McpOAuthService, useValue: mockOAuthService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(McpOAuthClientsPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('creates component and loads initial OAuth clients', () => {
    expect(component).toBeTruthy();
    expect(mockOAuthService.getClients).toHaveBeenCalled();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.client-name')?.textContent).toContain('Google Gemini Web');
    expect(compiled.querySelector('.endpoint-url')?.textContent).toContain('/api/mcp');
  });

  it('creates an OAuth client and displays one-time Client ID & Client Secret', () => {
    const created: CreatedMcpOAuthClientDto = {
      client: {
        ...sampleClient,
        id: 'cli-456',
        name: 'Claude Web',
        clientId: 'mcpc_claude1234567890',
      },
      clientSecret: 'mcps_secret1234567890abcdef',
    };
    mockOAuthService.createClient.mockReturnValue(of(created));

    component.clientForm.controls.name.setValue('Claude Web');
    component.clientForm.controls.redirectUrisText.setValue(
      'https://claude.ai/api/mcp/auth_callback',
    );
    component.createClient();
    fixture.detectChanges();

    expect(mockOAuthService.createClient).toHaveBeenCalledWith({
      name: 'Claude Web',
      redirectUris: ['https://claude.ai/api/mcp/auth_callback'],
    });
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.oauth-client-id-value')?.textContent).toContain(
      'mcpc_claude1234567890',
    );
    expect(compiled.querySelector('.oauth-client-secret-value')?.textContent).toContain(
      'mcps_secret1234567890abcdef',
    );
  });

  it('revokes an OAuth client and updates status badge', () => {
    const revoked: McpOAuthClientDto = {
      ...sampleClient,
      isActive: false,
      isRevoked: true,
      revokedAt: '2026-12-11T01:00:00Z',
    };
    mockOAuthService.revokeClient.mockReturnValue(of(revoked));

    component.revokeClient(sampleClient);
    fixture.detectChanges();

    expect(mockOAuthService.revokeClient).toHaveBeenCalledWith(sampleClient.id);
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.badge-revoked')?.textContent).toContain('Revoked');
  });

  it('deletes an OAuth client and shows empty state', () => {
    mockOAuthService.deleteClient.mockReturnValue(of(undefined));

    component.deleteClient(sampleClient);
    fixture.detectChanges();

    expect(mockOAuthService.deleteClient).toHaveBeenCalledWith(sampleClient.id);
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.empty-clients-state')).toBeTruthy();
  });

  it('handles load errors gracefully', () => {
    mockOAuthService.getClients.mockReturnValue(
      throwError(() => ({ error: { detail: 'OAuth clients unavailable' } })),
    );

    component.loadClients();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.alert-error')?.textContent).toContain(
      'OAuth clients unavailable',
    );
  });
});

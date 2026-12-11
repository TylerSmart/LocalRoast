import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import {
  CreateMcpOAuthClientRequest,
  CreatedMcpOAuthClientDto,
  McpOAuthAuthorizeDecisionRequest,
  McpOAuthAuthorizeDecisionResponse,
  McpOAuthClientDto,
  McpOAuthConsentContextDto,
} from '../../models/mcp-oauth.models';
import { McpOAuthService } from './mcp-oauth.service';

describe('McpOAuthService', () => {
  let service: McpOAuthService;
  let httpMock: HttpTestingController;

  const sampleClient: McpOAuthClientDto = {
    id: 'oauth-1',
    name: 'Google Gemini Web',
    clientId: 'mcpc_1234567890abcdef',
    clientSecretPrefix: 'mcps_1234567890',
    redirectUris: ['https://vertexaisearch.cloud.google.com/oauth-redirect'],
    createdAt: '2026-12-11T00:00:00Z',
    lastUsedAt: null,
    revokedAt: null,
    isActive: true,
    activeSessionCount: 0,
    isRevoked: false,
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), McpOAuthService],
    });

    service = TestBed.inject(McpOAuthService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('fetches OAuth clients via GET /api/account/oauth-clients', async () => {
    const promise = firstValueFrom(service.getClients());
    const req = httpMock.expectOne('/api/account/oauth-clients');
    expect(req.request.method).toBe('GET');
    req.flush([sampleClient]);

    await expect(promise).resolves.toEqual([sampleClient]);
  });

  it('creates an OAuth client via POST /api/account/oauth-clients', async () => {
    const request: CreateMcpOAuthClientRequest = {
      name: 'Google Gemini Web',
      redirectUris: ['https://vertexaisearch.cloud.google.com/oauth-redirect'],
    };
    const created: CreatedMcpOAuthClientDto = {
      client: sampleClient,
      clientSecret: 'mcps_secret1234567890abcdef',
    };

    const promise = firstValueFrom(service.createClient(request));
    const req = httpMock.expectOne('/api/account/oauth-clients');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    req.flush(created);

    await expect(promise).resolves.toEqual(created);
  });

  it('revokes an OAuth client via POST /api/account/oauth-clients/:id/revoke', async () => {
    const revoked = { ...sampleClient, isActive: false, isRevoked: true };
    const promise = firstValueFrom(service.revokeClient('oauth-1'));
    const req = httpMock.expectOne('/api/account/oauth-clients/oauth-1/revoke');
    expect(req.request.method).toBe('POST');
    req.flush(revoked);

    await expect(promise).resolves.toEqual(revoked);
  });

  it('deletes an OAuth client via DELETE /api/account/oauth-clients/:id', async () => {
    const promise = firstValueFrom(service.deleteClient('oauth-1'));
    const req = httpMock.expectOne('/api/account/oauth-clients/oauth-1');
    expect(req.request.method).toBe('DELETE');
    req.flush(null);

    await expect(promise).resolves.toBeNull();
  });

  it('fetches consent context via GET /api/oauth/authorize/context', async () => {
    const context: McpOAuthConsentContextDto = {
      clientId: 'mcpc_1234567890abcdef',
      clientName: 'Google Gemini Web',
      isDynamicClient: false,
      redirectUri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
      redirectHost: 'vertexaisearch.cloud.google.com',
      requestedScopes: ['mcp:tools'],
      username: 'Tyler',
      email: 'tyler@example.com',
    };

    const promise = firstValueFrom(
      service.getConsentContext({
        clientId: 'mcpc_1234567890abcdef',
        redirectUri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
        responseType: 'code',
        scope: 'mcp:tools',
        state: 'st1',
        codeChallenge: 'challenge123',
        codeChallengeMethod: 'S256',
      }),
    );

    const req = httpMock.expectOne((r) => r.url === '/api/oauth/authorize/context');
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('client_id')).toBe('mcpc_1234567890abcdef');
    expect(req.request.params.get('code_challenge_method')).toBe('S256');
    req.flush(context);

    await expect(promise).resolves.toEqual(context);
  });

  it('submits consent decision via POST /api/oauth/authorize/decision', async () => {
    const decisionRequest: McpOAuthAuthorizeDecisionRequest = {
      clientId: 'mcpc_1234567890abcdef',
      redirectUri: 'https://vertexaisearch.cloud.google.com/oauth-redirect',
      responseType: 'code',
      scope: 'mcp:tools',
      state: 'st1',
      codeChallenge: 'challenge123',
      codeChallengeMethod: 'S256',
      approve: true,
    };
    const response: McpOAuthAuthorizeDecisionResponse = {
      redirectUrl:
        'https://vertexaisearch.cloud.google.com/oauth-redirect?code=mcpoc_abc&state=st1',
    };

    const promise = firstValueFrom(service.submitConsentDecision(decisionRequest));
    const req = httpMock.expectOne('/api/oauth/authorize/decision');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(decisionRequest);
    req.flush(response);

    await expect(promise).resolves.toEqual(response);
  });
});

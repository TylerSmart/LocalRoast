import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import {
  CreateMcpOAuthClientRequest,
  CreatedMcpOAuthClientDto,
  McpOAuthAuthorizeDecisionRequest,
  McpOAuthAuthorizeDecisionResponse,
  McpOAuthAuthorizeQuery,
  McpOAuthClientDto,
  McpOAuthConsentContextDto,
} from '../../models/mcp-oauth.models';

@Service()
export class McpOAuthService {
  private readonly http = inject(HttpClient);

  getClients(): Observable<McpOAuthClientDto[]> {
    return this.http.get<McpOAuthClientDto[]>(apiUrl('/account/oauth-clients'));
  }

  createClient(request: CreateMcpOAuthClientRequest): Observable<CreatedMcpOAuthClientDto> {
    return this.http.post<CreatedMcpOAuthClientDto>(apiUrl('/account/oauth-clients'), request);
  }

  revokeClient(id: string): Observable<McpOAuthClientDto> {
    return this.http.post<McpOAuthClientDto>(apiUrl(`/account/oauth-clients/${id}/revoke`), {});
  }

  deleteClient(id: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/account/oauth-clients/${id}`));
  }

  getConsentContext(query: McpOAuthAuthorizeQuery): Observable<McpOAuthConsentContextDto> {
    let params = new HttpParams()
      .set('client_id', query.clientId)
      .set('redirect_uri', query.redirectUri)
      .set('response_type', query.responseType);

    if (query.scope) {
      params = params.set('scope', query.scope);
    }
    if (query.state) {
      params = params.set('state', query.state);
    }
    if (query.codeChallenge) {
      params = params.set('code_challenge', query.codeChallenge);
    }
    if (query.codeChallengeMethod) {
      params = params.set('code_challenge_method', query.codeChallengeMethod);
    }
    if (query.resource) {
      params = params.set('resource', query.resource);
    }

    return this.http.get<McpOAuthConsentContextDto>(apiUrl('/oauth/authorize/context'), {
      params,
    });
  }

  submitConsentDecision(
    request: McpOAuthAuthorizeDecisionRequest,
  ): Observable<McpOAuthAuthorizeDecisionResponse> {
    return this.http.post<McpOAuthAuthorizeDecisionResponse>(
      apiUrl('/oauth/authorize/decision'),
      request,
    );
  }
}

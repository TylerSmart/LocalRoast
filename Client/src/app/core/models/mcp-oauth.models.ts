export interface McpOAuthClientDto {
  id: string;
  name: string;
  clientId: string;
  clientSecretPrefix: string | null;
  redirectUris: string[];
  createdAt: string;
  lastUsedAt: string | null;
  revokedAt: string | null;
  isActive: boolean;
  activeSessionCount: number;
  isRevoked: boolean;
}

export interface CreateMcpOAuthClientRequest {
  name: string;
  redirectUris?: string[] | null;
}

export interface CreatedMcpOAuthClientDto {
  client: McpOAuthClientDto;
  clientSecret: string;
}

export interface McpOAuthConsentContextDto {
  clientId: string;
  clientName: string;
  isDynamicClient: boolean;
  redirectUri: string;
  redirectHost: string;
  requestedScopes: string[];
  username: string;
  email: string;
}

export interface McpOAuthAuthorizeQuery {
  clientId: string;
  redirectUri: string;
  responseType: string;
  scope?: string;
  state?: string;
  codeChallenge?: string;
  codeChallengeMethod?: string;
  resource?: string;
}

export interface McpOAuthAuthorizeDecisionRequest {
  clientId: string;
  redirectUri: string;
  responseType: string;
  scope?: string | null;
  state?: string | null;
  codeChallenge?: string | null;
  codeChallengeMethod?: string | null;
  resource?: string | null;
  approve: boolean;
}

export interface McpOAuthAuthorizeDecisionResponse {
  redirectUrl: string;
}

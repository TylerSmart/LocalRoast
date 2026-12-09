export interface LoginRequest {
  email: string;
  password: string;
}

export interface RegisterRequest {
  email: string;
  username: string;
  password: string;
  inviteToken?: string | null;
}

export interface AuthResponse {
  token: string;
  id: string;
  email: string;
  username: string;
  expiresAt: string | null;
  themeSettings?: string | null;
  isAdmin?: boolean;
  role?: string;
}

export interface CurrentUserDto {
  id: string;
  email: string;
  username: string;
  themeSettings?: string | null;
  isAdmin?: boolean;
  role?: string;
}

export type RegistrationMode = 'Open' | 'FirstUserOnly' | 'InviteOnly' | 'Disabled';

export interface RegistrationStatusDto {
  mode: RegistrationMode | string;
  isRegistrationAllowed: boolean;
  isPublicRegistrationOpen: boolean;
  requiresInvite: boolean;
  lockedEmail?: string | null;
  inviteError?: string | null;
}

export interface OidcConfigurationDto {
  enabled: boolean;
  providerName: string;
  authority?: string;
  clientId?: string;
  scope?: string;
  authorizationEndpoint?: string;
}

export interface AuthProviderDto {
  id: string;
  name: string;
  isExternal: boolean;
  oidcConfig?: OidcConfigurationDto;
  authorizationUrl?: string;
}

export interface ExternalAuthRequest {
  code?: string | null;
  idToken?: string | null;
  accessToken?: string | null;
  redirectUri?: string | null;
  inviteToken?: string | null;
}

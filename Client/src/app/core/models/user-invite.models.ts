export interface UserInviteDto {
  id: string;
  label: string;
  email: string | null;
  tokenPrefix: string;
  createdAt: string;
  expiresAt: string;
  redeemedAt: string | null;
  redeemedByUsername: string | null;
  revokedAt: string | null;
  isActive: boolean;
  isRevoked: boolean;
  isRedeemed: boolean;
  isExpired: boolean;
  role?: string;
}

export interface CreatedUserInviteDto {
  invite: UserInviteDto;
  plaintextToken: string;
}

export interface CreateUserInviteRequest {
  label: string;
  email?: string | null;
  expirationDays?: number;
  role?: string;
}

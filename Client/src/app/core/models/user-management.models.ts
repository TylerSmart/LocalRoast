export interface AppRoleDefinition {
  name: string;
  displayName: string;
  description: string;
  isAdmin: boolean;
}

export interface ManagedUserDto {
  id: string;
  username: string;
  email: string;
  role: string;
  isAdmin: boolean;
  hasPassword: boolean;
  externalProvider: string | null;
  createdAt: string;
  activeTokenCount: number;
}

export interface UserManagementOverviewDto {
  users: ManagedUserDto[];
  availableRoles: AppRoleDefinition[];
}

export interface UpdateUserRoleRequest {
  role: string;
}

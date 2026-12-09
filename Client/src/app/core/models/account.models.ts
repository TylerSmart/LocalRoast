import { ThemeConfig } from '../services/theme/theme.models';

export interface AccountDto {
  id: string;
  email: string;
  username: string;
  hasPassword: boolean;
  externalProvider: string | null;
  themeSettings?: string | null;
  isAdmin?: boolean;
  role?: string;
}

export interface UpdateProfileRequest {
  username: string;
  email: string;
  currentPassword?: string | null;
}

export interface ChangePasswordRequest {
  currentPassword?: string | null;
  newPassword: string;
}

export interface UpdateThemeSettingsRequest {
  settings: ThemeConfig;
}

export interface ResetAppDataRequest {
  keepIngestionJobs?: boolean;
}

export interface ResetAppDataResultDto {
  deletedRecipesCount: number;
  deletedMealPlansCount: number;
  deletedShoppingListsCount: number;
  deletedIngestionJobsCount: number;
  deletedFoodItemsCount: number;
  deletedTagsCount: number;
  deletedCollectionsCount: number;
  resetAt: string;
  restoredDefaultTagsCount?: number;
  resetIngestionJobsCount?: number;
}

export interface ImportAppDataBackupResultDto {
  importedRecipesCount: number;
  importedFoodItemsCount: number;
  importedTagsCount: number;
  importedCollectionsCount: number;
  importedMealPlansCount: number;
  importedShoppingListsCount: number;
  importedIngestionJobsCount: number;
  importedCookLogsCount: number;
  importedMediaFilesCount: number;
  importedAt: string;
}

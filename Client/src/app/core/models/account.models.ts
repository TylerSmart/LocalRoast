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

export interface BackfillRecipeTimesResultDto {
  scannedCount: number;
  updatedCount: number;
  skippedAlreadyTimedCount: number;
  skippedNoTimersCount: number;
}

export interface BackupArchivePreviewDto {
  formatVersion: string;
  appName: string;
  exportedAtUtc: string;
  includeMedia: boolean;
  recipesCount: number;
  foodItemsCount: number;
  tagsCount: number;
  collectionsCount: number;
  mealPlanEntriesCount: number;
  shoppingListsCount: number;
  ingestionJobsCount: number;
  cookLogsCount: number;
  mediaFilesCount: number;
  totalArchiveBytes: number;
  currentRecipesCount: number;
  currentCookLogsCount: number;
  currentMealPlanEntriesCount: number;
  warnings: string[];
}

export interface ScheduledBackupFileDto {
  fileName: string;
  sizeBytes: number;
  createdAtUtc: string;
}

export interface ScheduledBackupStatusDto {
  enabled: boolean;
  intervalHours: number;
  retentionCount: number;
  includeMedia: boolean;
  directoryPath: string;
  backups: ScheduledBackupFileDto[];
}

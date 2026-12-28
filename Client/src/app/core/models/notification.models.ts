export type NotificationType = 0 | 1 | 2 | 3 | 4 | 5;

export const NotificationTypes = {
  General: 0 as NotificationType,
  RecipeImported: 1 as NotificationType,
  RecipeReviewNeeded: 2 as NotificationType,
  RecipeImportFailed: 3 as NotificationType,
  System: 4 as NotificationType,
  PrepReminder: 5 as NotificationType,
} as const;

export interface UserNotificationDto {
  readonly id: string;
  readonly type: NotificationType;
  readonly title: string;
  readonly body: string;
  readonly actionUrl: string | null;
  readonly isRead: boolean;
  readonly readAt: string | null;
  readonly createdAt: string;
}

export interface NotificationFeedDto {
  readonly unreadCount: number;
  readonly items: readonly UserNotificationDto[];
}

export interface UnreadCountDto {
  readonly unreadCount: number;
}

export interface UserNotificationPreferenceDto {
  readonly notifyOnGeneral: boolean;
  readonly notifyOnRecipeImported: boolean;
  readonly notifyOnRecipeReviewNeeded: boolean;
  readonly notifyOnRecipeImportFailed: boolean;
  readonly notifyOnSystem: boolean;
  readonly enableWebPush: boolean;
  readonly quietHoursStartUtc: number | null;
  readonly quietHoursEndUtc: number | null;
  readonly timeZoneId?: string | null;
  readonly notifyOnPrepReminder?: boolean;
  readonly prepReminderLocalHour?: number | null;
}

export type UpdateNotificationPreferencesRequest = UserNotificationPreferenceDto;

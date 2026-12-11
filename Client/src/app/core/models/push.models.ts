export interface PushConfigDto {
  readonly enabled: boolean;
  readonly publicKey: string;
}

export interface PushSubscriptionDto {
  readonly id: string;
  readonly deviceName: string;
  readonly endpointHost: string;
  readonly endpointHash: string;
  readonly isEnabled: boolean;
  readonly lastDeliveredAt: string | null;
  readonly lastDeliveryStatus: string | null;
  readonly createdAt: string;
  readonly modifiedAt: string;
}

export interface RegisterPushSubscriptionRequest {
  readonly endpoint: string;
  readonly p256dh: string;
  readonly auth: string;
  readonly deviceName?: string | null;
  readonly userAgent?: string | null;
}

export interface UpdatePushSubscriptionRequest {
  readonly deviceName: string;
  readonly isEnabled: boolean;
}

export interface PushDeliveryAttemptDto {
  readonly subscriptionId: string;
  readonly deviceName: string;
  readonly success: boolean;
  readonly subscriptionExpired: boolean;
  readonly responseSummary: string;
}

export interface PushDispatchResultDto {
  readonly subscriptionsTargeted: number;
  readonly successCount: number;
  readonly failureCount: number;
  readonly expiredRemovedCount: number;
  readonly attempts: readonly PushDeliveryAttemptDto[];
}

export interface KitchenTimerDto {
  id: string;
  recipeId?: string | null;
  recipeTitle: string;
  stepNumber?: number | null;
  label: string;
  totalDurationSeconds: number;
  endsAtUtc?: string | null;
  pausedRemainingSeconds?: number | null;
  isPaused: boolean;
  completedAtUtc?: string | null;
  createdAt: string;
  modifiedAt: string;
}

export interface UpsertKitchenTimerRequest {
  id?: string | null;
  recipeId?: string | null;
  recipeTitle: string;
  stepNumber?: number | null;
  label: string;
  totalDurationSeconds: number;
  endsAtUtc?: string | null;
  pausedRemainingSeconds?: number | null;
  isPaused: boolean;
  completedAtUtc?: string | null;
}

export interface KitchenTimersChangedEventDto {
  timers: KitchenTimerDto[];
  occurredAt: string;
}

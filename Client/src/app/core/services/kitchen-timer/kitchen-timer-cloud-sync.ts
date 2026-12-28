import { HttpClient } from '@angular/common/http';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { firstValueFrom } from 'rxjs';
import { apiUrl } from '../../api/api-url';
import { KitchenTimerDto, KitchenTimersChangedEventDto } from '../../models/kitchen-timer.models';
import type { ActiveKitchenTimer } from './kitchen-timer.service';

function isValidGuid(id: string | null | undefined): boolean {
  return !!id && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id);
}

export function mapTimerFromServerDto(dto: KitchenTimerDto, now: number): ActiveKitchenTimer {
  const endsAtMs = dto.endsAtUtc ? Date.parse(dto.endsAtUtc) : null;
  const completedAtMs = dto.completedAtUtc ? Date.parse(dto.completedAtUtc) : null;

  if (dto.isPaused) {
    return {
      id: dto.id,
      recipeId: dto.recipeId ?? '',
      recipeTitle: dto.recipeTitle,
      stepNumber: dto.stepNumber ?? null,
      label: dto.label,
      totalDurationSeconds: dto.totalDurationSeconds,
      remainingSeconds: Math.max(0, dto.pausedRemainingSeconds ?? dto.totalDurationSeconds),
      endsAtMs: null,
      completedAtMs: null,
      overtimeSeconds: 0,
      state: 'paused',
    };
  }

  if (completedAtMs !== null || (endsAtMs !== null && endsAtMs <= now)) {
    const doneAt = completedAtMs ?? endsAtMs ?? now;
    return {
      id: dto.id,
      recipeId: dto.recipeId ?? '',
      recipeTitle: dto.recipeTitle,
      stepNumber: dto.stepNumber ?? null,
      label: dto.label,
      totalDurationSeconds: dto.totalDurationSeconds,
      remainingSeconds: 0,
      endsAtMs: null,
      completedAtMs: doneAt,
      overtimeSeconds: Math.max(0, Math.floor((now - doneAt) / 1000)),
      state: 'completed',
    };
  }

  const remaining = endsAtMs !== null ? Math.max(0, Math.ceil((endsAtMs - now) / 1000)) : 0;
  return {
    id: dto.id,
    recipeId: dto.recipeId ?? '',
    recipeTitle: dto.recipeTitle,
    stepNumber: dto.stepNumber ?? null,
    label: dto.label,
    totalDurationSeconds: dto.totalDurationSeconds,
    remainingSeconds: remaining,
    endsAtMs,
    completedAtMs: null,
    overtimeSeconds: 0,
    state: 'running',
  };
}

export class KitchenTimerCloudSync {
  private hubConnection: HubConnection | null = null;
  private hubConnecting = false;

  async syncFromServer(
    http: HttpClient,
    getLocalTimers: () => ActiveKitchenTimer[],
    applyMerged: (timers: ActiveKitchenTimer[]) => void,
    hasToken: () => boolean,
  ): Promise<void> {
    if (!hasToken()) return;
    try {
      const serverDtos = await firstValueFrom(
        http.get<KitchenTimerDto[]>(apiUrl('/kitchen-timers')),
      );
      const now = Date.now();
      const mapped = (serverDtos ?? []).map((d) => mapTimerFromServerDto(d, now));
      const mergedById = new Map<string, ActiveKitchenTimer>();
      for (const s of mapped) {
        mergedById.set(s.id, s);
      }
      const localOnly: ActiveKitchenTimer[] = [];
      for (const local of getLocalTimers()) {
        if (!mergedById.has(local.id)) {
          mergedById.set(local.id, local);
          localOnly.push(local);
        }
      }
      applyMerged(Array.from(mergedById.values()));
      for (const local of localOnly) {
        void this.upsertTimer(http, local, hasToken);
      }
    } catch {
      // Offline or unauthenticated
    }
  }

  async connectRealtime(
    http: HttpClient,
    getToken: () => string | null,
    getLocalTimers: () => ActiveKitchenTimer[],
    applyTimers: (timers: ActiveKitchenTimer[]) => void,
  ): Promise<void> {
    const token = getToken();
    if (!token || this.hubConnecting) {
      return;
    }

    if (
      this.hubConnection &&
      (this.hubConnection.state === HubConnectionState.Connected ||
        this.hubConnection.state === HubConnectionState.Connecting ||
        this.hubConnection.state === HubConnectionState.Reconnecting)
    ) {
      return;
    }

    this.hubConnecting = true;
    try {
      const hub = new HubConnectionBuilder()
        .withUrl(apiUrl('/hubs/kitchen-timers'), {
          accessTokenFactory: () => getToken() ?? '',
          headers: { 'ngsw-bypass': 'true' },
        })
        .withAutomaticReconnect([1000, 3000, 8000, 15000])
        .configureLogging(LogLevel.None)
        .build();

      this.hubConnection = hub;

      hub.on('KitchenTimersChanged', (event: KitchenTimersChangedEventDto) => {
        if (Array.isArray(event?.timers)) {
          const now = Date.now();
          applyTimers(event.timers.map((d) => mapTimerFromServerDto(d, now)));
        }
      });

      hub.onreconnected(() => {
        void this.syncFromServer(http, getLocalTimers, applyTimers, () => Boolean(getToken()));
      });

      await hub.start();
    } catch {
      this.hubConnection = null;
    } finally {
      this.hubConnecting = false;
    }
  }

  async disconnectRealtime(): Promise<void> {
    if (!this.hubConnection) return;
    const conn = this.hubConnection;
    this.hubConnection = null;
    try {
      await conn.stop();
    } catch {
      // Ignore stop errors
    }
  }

  async upsertTimer(
    http: HttpClient,
    timer: ActiveKitchenTimer,
    hasToken: () => boolean,
  ): Promise<void> {
    if (!hasToken() || !isValidGuid(timer.id)) return;
    try {
      await firstValueFrom(
        http.put<KitchenTimerDto>(apiUrl('/kitchen-timers'), {
          id: timer.id,
          recipeId: isValidGuid(timer.recipeId) ? timer.recipeId : null,
          recipeTitle: timer.recipeTitle || 'Kitchen Timer',
          stepNumber: timer.stepNumber,
          label: timer.label,
          totalDurationSeconds: timer.totalDurationSeconds,
          endsAtUtc: timer.endsAtMs ? new Date(timer.endsAtMs).toISOString() : null,
          pausedRemainingSeconds: timer.state === 'paused' ? timer.remainingSeconds : null,
          isPaused: timer.state === 'paused',
          completedAtUtc: timer.completedAtMs ? new Date(timer.completedAtMs).toISOString() : null,
        }),
      );
    } catch {
      // Offline tolerant
    }
  }

  async deleteTimer(http: HttpClient, id: string, hasToken: () => boolean): Promise<void> {
    if (!hasToken() || !isValidGuid(id)) return;
    try {
      await firstValueFrom(http.delete<void>(apiUrl(`/kitchen-timers/${id}`)));
    } catch {
      // Offline tolerant
    }
  }
}

import { HttpClient } from '@angular/common/http';
import { DestroyRef, Service, computed, inject, signal } from '@angular/core';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import { AuthService } from '../auth/auth.service';
import type { KitchenTimerCloudSync } from './kitchen-timer-cloud-sync';

export type KitchenTimerState = 'running' | 'paused' | 'completed';

export interface ActiveKitchenTimer {
  id: string;
  recipeId: string;
  recipeTitle: string;
  stepNumber: number | null;
  label: string;
  totalDurationSeconds: number;
  remainingSeconds: number;
  endsAtMs: number | null;
  completedAtMs?: number | null;
  overtimeSeconds?: number;
  state: KitchenTimerState;
}

let sharedAudioCtx: AudioContext | null = null;

function configureAudioSession(): void {
  try {
    if (typeof navigator !== 'undefined' && 'audioSession' in navigator) {
      const session = (navigator as Navigator & { audioSession?: { type: string } }).audioSession;
      if (session && session.type !== 'playback') {
        session.type = 'playback';
      }
    }
  } catch {
    // Unsupported audioSession API or restricted context
  }
}

function getOrCreateAudioContext(): AudioContext | null {
  try {
    if (typeof window === 'undefined') {
      return null;
    }
    const AudioCtx =
      window.AudioContext ||
      (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!AudioCtx) {
      return null;
    }
    if (!sharedAudioCtx || sharedAudioCtx.state === 'closed') {
      sharedAudioCtx = new AudioCtx();
    }
    return sharedAudioCtx;
  } catch {
    return null;
  }
}

function scheduleChimeNotes(ctx: AudioContext): void {
  const notes = [523.25, 659.25, 783.99, 1046.5]; // C5, E5, G5, C6
  notes.forEach((freq, index) => {
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.type = 'sine';
    osc.frequency.setValueAtTime(freq, ctx.currentTime + index * 0.14);
    gain.gain.setValueAtTime(0.18, ctx.currentTime + index * 0.14);
    gain.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + index * 0.14 + 0.35);
    osc.connect(gain);
    gain.connect(ctx.destination);
    osc.start(ctx.currentTime + index * 0.14);
    osc.stop(ctx.currentTime + index * 0.14 + 0.4);
  });
}

function unlockAudioContext(): void {
  try {
    configureAudioSession();
    const ctx = getOrCreateAudioContext();
    if (!ctx) {
      return;
    }

    if ((ctx.state as string) !== 'running') {
      void ctx.resume().catch(() => undefined);
    }

    // Play a silent 1-frame buffer synchronously inside the user gesture so WebKit (iPadOS)
    // permanently unlocks the audio hardware pipeline for subsequent timer completions.
    if (typeof ctx.createBuffer === 'function' && typeof ctx.createBufferSource === 'function') {
      const buffer = ctx.createBuffer(1, 1, 22050);
      const source = ctx.createBufferSource();
      source.buffer = buffer;
      source.connect(ctx.destination);
      source.start(0);
    }
  } catch {
    // AudioContext blocked or unsupported in headless environments
  }
}

function playChime(): void {
  try {
    configureAudioSession();
    const ctx = getOrCreateAudioContext();
    if (!ctx) {
      return;
    }

    if ((ctx.state as string) === 'running') {
      scheduleChimeNotes(ctx);
      return;
    }

    void ctx
      .resume()
      .then(() => {
        if ((ctx.state as string) === 'running') {
          scheduleChimeNotes(ctx);
        }
      })
      .catch(() => undefined);
  } catch {
    // AudioContext blocked or unsupported in headless environments
  }
}

function showNotification(timer: ActiveKitchenTimer): void {
  try {
    if (typeof Notification === 'undefined' || Notification.permission !== 'granted') {
      return;
    }

    const title = `Timer Finished: ${timer.label}`;
    const options: NotificationOptions = {
      body: `${timer.recipeTitle} — your timer has completed!`,
      icon: '/icons/icon-192.png',
      badge: '/icons/icon-monochrome-192.png',
      tag: timer.id,
    };

    if (
      typeof navigator !== 'undefined' &&
      'serviceWorker' in navigator &&
      typeof navigator.serviceWorker?.getRegistration === 'function'
    ) {
      void navigator.serviceWorker
        .getRegistration()
        .then((registration) => {
          if (registration && typeof registration.showNotification === 'function') {
            return registration.showNotification(title, options);
          }
          new Notification(title, options);
          return undefined;
        })
        .catch(() => {
          try {
            new Notification(title, options);
          } catch {
            // Non-blocking fallback when Notification constructor is disallowed
          }
        });
      return;
    }

    new Notification(title, options);
  } catch {
    // Non-blocking
  }
}

const TIMERS_STORAGE_KEY = `${APP_STORAGE_PREFIX}:kitchen-timers`;

function generateUuid(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (c) => {
    const r = (Math.random() * 16) | 0;
    const v = c === 'x' ? r : (r & 0x3) | 0x8;
    return v.toString(16);
  });
}

@Service()
export class KitchenTimerService {
  private readonly http = inject(HttpClient, { optional: true });
  private readonly authService = inject(AuthService, { optional: true });
  private readonly destroyRef = inject(DestroyRef, { optional: true });

  private tickerId: ReturnType<typeof setInterval> | null = null;
  private alarmLoopId: ReturnType<typeof setInterval> | null = null;
  private gestureRecoveryBound = false;
  private cloudSync: KitchenTimerCloudSync | null = null;
  private cloudSyncPromise: Promise<KitchenTimerCloudSync> | null = null;
  private readonly _timers = signal<ActiveKitchenTimer[]>(this.loadInitialTimersFromStorage());
  readonly timers = this._timers.asReadonly();
  readonly notificationPermission = signal<NotificationPermission | 'unsupported'>(
    typeof Notification === 'undefined' ? 'unsupported' : Notification.permission,
  );

  readonly hasCompletedAlert = computed(() => this.timers().some((t) => t.state === 'completed'));

  private readonly onStorageChanged = (event: StorageEvent): void => {
    if (event.key === TIMERS_STORAGE_KEY) {
      const restored = this.loadInitialTimersFromStorage();
      this._timers.set(restored);
      this.syncActiveLoopsAfterHydration();
    }
  };

  constructor() {
    this.syncActiveLoopsAfterHydration();

    if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
      window.addEventListener('storage', this.onStorageChanged);
    }

    this.destroyRef?.onDestroy(() => {
      this.stopTicker();
      this.stopAlarmLoop();
      this.removeGestureRecoveryListeners();
      if (typeof window !== 'undefined' && typeof window.removeEventListener === 'function') {
        window.removeEventListener('storage', this.onStorageChanged);
      }
      void this.disconnectRealtime();
    });
  }

  syncNotificationPermission(): void {
    this.notificationPermission.set(
      typeof Notification === 'undefined' ? 'unsupported' : Notification.permission,
    );
  }

  async requestNotificationPermission(): Promise<NotificationPermission | 'unsupported'> {
    if (
      typeof Notification === 'undefined' ||
      typeof Notification.requestPermission !== 'function'
    ) {
      this.notificationPermission.set('unsupported');
      return 'unsupported';
    }

    try {
      const result = await Notification.requestPermission();
      this.notificationPermission.set(result);
      return result;
    } catch {
      this.syncNotificationPermission();
      return this.notificationPermission();
    }
  }

  startTimer(
    recipeId: string,
    recipeTitle: string,
    label: string,
    durationSeconds: number,
    stepNumber: number | null = null,
  ): string {
    unlockAudioContext();
    const id = generateUuid();
    const safeDuration = Math.max(1, durationSeconds);
    const endsAtMs = Date.now() + safeDuration * 1000;

    const timer: ActiveKitchenTimer = {
      id,
      recipeId,
      recipeTitle,
      stepNumber,
      label,
      totalDurationSeconds: safeDuration,
      remainingSeconds: safeDuration,
      endsAtMs,
      completedAtMs: null,
      overtimeSeconds: 0,
      state: 'running',
    };

    this._timers.update((current) => [...current, timer]);
    this.saveToStorage();
    void this.syncUpsertToServer(timer);
    this.ensureTicker();
    this.syncGestureRecovery();
    return id;
  }

  pauseTimer(id: string): void {
    const now = Date.now();
    let updated: ActiveKitchenTimer | null = null;
    this._timers.update((timers) =>
      timers.map((t) => {
        if (t.id !== id || t.state !== 'running' || !t.endsAtMs) return t;
        const remaining = Math.max(0, Math.ceil((t.endsAtMs - now) / 1000));
        updated = {
          ...t,
          remainingSeconds: remaining,
          endsAtMs: null,
          state: 'paused',
        };
        return updated;
      }),
    );
    if (updated) {
      this.saveToStorage();
      void this.syncUpsertToServer(updated);
    }
    this.syncGestureRecovery();
  }

  resumeTimer(id: string): void {
    unlockAudioContext();
    let updated: ActiveKitchenTimer | null = null;
    this._timers.update((timers) =>
      timers.map((t) => {
        if (t.id !== id || t.state !== 'paused') return t;
        const endsAtMs = Date.now() + t.remainingSeconds * 1000;
        updated = {
          ...t,
          endsAtMs,
          completedAtMs: null,
          overtimeSeconds: 0,
          state: 'running',
        };
        return updated;
      }),
    );
    if (updated) {
      this.saveToStorage();
      void this.syncUpsertToServer(updated);
    }
    this.ensureTicker();
    this.syncGestureRecovery();
  }

  addSeconds(id: string, deltaSeconds = 60): void {
    unlockAudioContext();
    let updated: ActiveKitchenTimer | null = null;
    this._timers.update((timers) =>
      timers.map((t) => {
        if (t.id !== id) return t;
        const newRemaining = Math.max(0, t.remainingSeconds + deltaSeconds);
        const endsAtMs = Date.now() + newRemaining * 1000;
        updated = {
          ...t,
          remainingSeconds: newRemaining,
          endsAtMs,
          completedAtMs: null,
          overtimeSeconds: 0,
          state: 'running',
        };
        return updated;
      }),
    );
    if (updated) {
      this.saveToStorage();
      void this.syncUpsertToServer(updated);
    }
    this.syncAlarmLoop();
    this.ensureTicker();
    this.syncGestureRecovery();
  }

  resetTimer(id: string): void {
    let updated: ActiveKitchenTimer | null = null;
    this._timers.update((timers) =>
      timers.map((t) => {
        if (t.id !== id) return t;
        updated = {
          ...t,
          remainingSeconds: t.totalDurationSeconds,
          endsAtMs: null,
          completedAtMs: null,
          overtimeSeconds: 0,
          state: 'paused',
        };
        return updated;
      }),
    );
    if (updated) {
      this.saveToStorage();
      void this.syncUpsertToServer(updated);
    }
    this.syncAlarmLoop();
    this.syncGestureRecovery();
  }

  restartTimer(id: string): void {
    unlockAudioContext();
    const now = Date.now();
    let updated: ActiveKitchenTimer | null = null;
    this._timers.update((timers) =>
      timers.map((t) => {
        if (t.id !== id) return t;
        const endsAtMs = now + t.totalDurationSeconds * 1000;
        updated = {
          ...t,
          remainingSeconds: t.totalDurationSeconds,
          endsAtMs,
          completedAtMs: null,
          overtimeSeconds: 0,
          state: 'running',
        };
        return updated;
      }),
    );
    if (updated) {
      this.saveToStorage();
      void this.syncUpsertToServer(updated);
    }
    this.syncAlarmLoop();
    this.ensureTicker();
    this.syncGestureRecovery();
  }

  cancelTimer(id: string): void {
    this.dismissTimer(id);
  }

  dismissTimer(id: string): void {
    this._timers.update((timers) => timers.filter((t) => t.id !== id));
    this.saveToStorage();
    void this.syncDeleteOnServer(id);
    this.syncAlarmLoop();
    this.syncGestureRecovery();
  }

  clearAll(): void {
    this._timers.set([]);
    this.saveToStorage();
    this.stopTicker();
    this.stopAlarmLoop();
    this.removeGestureRecoveryListeners();
  }

  async syncFromServer(): Promise<void> {
    if (!this.http || !this.authService?.token()) {
      return;
    }
    const sync = await this.getCloudSync();
    await sync.syncFromServer(
      this.http,
      () => this._timers(),
      (timers) => this.applyExternalTimers(timers),
      () => Boolean(this.authService?.token()),
    );
  }

  async connectRealtime(): Promise<void> {
    if (!this.http || !this.authService?.token()) {
      return;
    }
    const sync = await this.getCloudSync();
    await sync.connectRealtime(
      this.http,
      () => this.authService?.token() ?? null,
      () => this._timers(),
      (timers) => this.applyExternalTimers(timers),
    );
  }

  async disconnectRealtime(): Promise<void> {
    if (this.cloudSync) {
      await this.cloudSync.disconnectRealtime();
    }
  }

  private applyExternalTimers(timers: ActiveKitchenTimer[]): void {
    this._timers.set(timers);
    this.saveToStorage();
    this.syncActiveLoopsAfterHydration();
  }

  private async getCloudSync(): Promise<KitchenTimerCloudSync> {
    if (this.cloudSync) {
      return this.cloudSync;
    }
    if (!this.cloudSyncPromise) {
      this.cloudSyncPromise = import('./kitchen-timer-cloud-sync').then((m) => {
        this.cloudSync = new m.KitchenTimerCloudSync();
        return this.cloudSync;
      });
    }
    return this.cloudSyncPromise;
  }

  private syncUpsertToServer(timer: ActiveKitchenTimer): void {
    if (!this.http || !this.authService?.token()) {
      return;
    }
    void this.getCloudSync().then((sync) =>
      sync.upsertTimer(this.http!, timer, () => Boolean(this.authService?.token())),
    );
  }

  private syncDeleteOnServer(id: string): void {
    if (!this.http || !this.authService?.token()) {
      return;
    }
    void this.getCloudSync().then((sync) =>
      sync.deleteTimer(this.http!, id, () => Boolean(this.authService?.token())),
    );
  }

  private loadInitialTimersFromStorage(): ActiveKitchenTimer[] {
    if (typeof localStorage === 'undefined') {
      return [];
    }

    try {
      const raw = localStorage.getItem(TIMERS_STORAGE_KEY);
      if (!raw) return [];
      const parsed = JSON.parse(raw);
      if (!Array.isArray(parsed)) return [];
      const now = Date.now();
      return (parsed as ActiveKitchenTimer[]).map((timer) =>
        this.reconcileHydratedTimer(timer, now),
      );
    } catch {
      return [];
    }
  }

  private reconcileHydratedTimer(timer: ActiveKitchenTimer, now: number): ActiveKitchenTimer {
    if (timer.state === 'running' && timer.endsAtMs !== null) {
      const remainingMs = timer.endsAtMs - now;
      if (remainingMs <= 0) {
        const doneAt = timer.endsAtMs;
        return {
          ...timer,
          remainingSeconds: 0,
          endsAtMs: null,
          completedAtMs: doneAt,
          overtimeSeconds: Math.max(0, Math.floor((now - doneAt) / 1000)),
          state: 'completed',
        };
      }
      return {
        ...timer,
        remainingSeconds: Math.ceil(remainingMs / 1000),
      };
    }

    if (timer.state === 'completed') {
      const doneAt = timer.completedAtMs ?? now;
      return {
        ...timer,
        completedAtMs: doneAt,
        overtimeSeconds: Math.max(0, Math.floor((now - doneAt) / 1000)),
      };
    }

    return timer;
  }

  private saveToStorage(): void {
    if (typeof localStorage === 'undefined') {
      return;
    }

    try {
      const current = this._timers();
      if (current.length === 0) {
        localStorage.removeItem(TIMERS_STORAGE_KEY);
      } else {
        localStorage.setItem(TIMERS_STORAGE_KEY, JSON.stringify(current));
      }
    } catch {
      // Ignore storage quota errors
    }
  }

  private syncActiveLoopsAfterHydration(): void {
    const timers = this._timers();
    const needsTicker = timers.some((t) => t.state === 'running' || t.state === 'completed');
    if (needsTicker) {
      this.ensureTicker();
    } else {
      this.stopTicker();
    }
    this.syncAlarmLoop();
    this.syncGestureRecovery();
  }

  private ensureTicker(): void {
    if (this.tickerId !== null) return;
    this.tickerId = setInterval(this.tick, 250);
  }

  private stopTicker(): void {
    if (this.tickerId !== null) {
      clearInterval(this.tickerId);
      this.tickerId = null;
    }
  }

  private syncAlarmLoop(): void {
    const anyCompleted = this._timers().some((t) => t.state === 'completed');
    if (anyCompleted) {
      if (this.alarmLoopId === null) {
        this.alarmLoopId = setInterval(() => {
          if (this._timers().some((t) => t.state === 'completed')) {
            playChime();
          } else {
            this.stopAlarmLoop();
          }
        }, 1800);
      }
    } else {
      this.stopAlarmLoop();
    }
  }

  private stopAlarmLoop(): void {
    if (this.alarmLoopId !== null) {
      clearInterval(this.alarmLoopId);
      this.alarmLoopId = null;
    }
  }

  private readonly onUserGestureRecovery = (): void => {
    if (!sharedAudioCtx || (sharedAudioCtx.state as string) !== 'running') {
      unlockAudioContext();
    }
  };

  private syncGestureRecovery(): void {
    const hasActiveOrCompleted = this._timers().some(
      (t) => t.state === 'running' || t.state === 'completed',
    );
    if (hasActiveOrCompleted) {
      this.addGestureRecoveryListeners();
    } else {
      this.removeGestureRecoveryListeners();
    }
  }

  private addGestureRecoveryListeners(): void {
    if (this.gestureRecoveryBound || typeof window === 'undefined') {
      return;
    }
    this.gestureRecoveryBound = true;
    window.addEventListener('pointerdown', this.onUserGestureRecovery, { passive: true });
    window.addEventListener('touchend', this.onUserGestureRecovery, { passive: true });
    window.addEventListener('keydown', this.onUserGestureRecovery, { passive: true });
  }

  private removeGestureRecoveryListeners(): void {
    if (!this.gestureRecoveryBound || typeof window === 'undefined') {
      return;
    }
    this.gestureRecoveryBound = false;
    window.removeEventListener('pointerdown', this.onUserGestureRecovery);
    window.removeEventListener('touchend', this.onUserGestureRecovery);
    window.removeEventListener('keydown', this.onUserGestureRecovery);
  }

  private readonly tick = (): void => {
    const now = Date.now();
    let hasActiveTick = false;
    let newlyCompleted = false;

    this._timers.update((timers) => {
      let changed = false;
      const next = timers.map((timer) => {
        if (timer.state === 'running' && timer.endsAtMs !== null) {
          const remainingMs = timer.endsAtMs - now;
          if (remainingMs <= 0) {
            newlyCompleted = true;
            hasActiveTick = true;
            changed = true;
            playChime();
            showNotification(timer);
            const completedAtMs = timer.endsAtMs;
            return {
              ...timer,
              remainingSeconds: 0,
              endsAtMs: null,
              completedAtMs,
              overtimeSeconds: Math.max(0, Math.floor((now - completedAtMs) / 1000)),
              state: 'completed' as const,
            };
          }

          hasActiveTick = true;
          const nextRemaining = Math.ceil(remainingMs / 1000);
          if (nextRemaining === timer.remainingSeconds) {
            return timer;
          }
          changed = true;
          return {
            ...timer,
            remainingSeconds: nextRemaining,
          };
        }

        if (timer.state === 'completed') {
          hasActiveTick = true;
          const completedAtMs = timer.completedAtMs ?? now;
          const nextOvertime = Math.max(0, Math.floor((now - completedAtMs) / 1000));
          if (nextOvertime === (timer.overtimeSeconds ?? 0) && timer.completedAtMs != null) {
            return timer;
          }
          changed = true;
          return {
            ...timer,
            completedAtMs,
            overtimeSeconds: nextOvertime,
          };
        }

        return timer;
      });

      return changed ? next : timers;
    });

    if (newlyCompleted) {
      this.saveToStorage();
      this.syncAlarmLoop();
    }

    if (!hasActiveTick) {
      this.stopTicker();
    }
  };
}

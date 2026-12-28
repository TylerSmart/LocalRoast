import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import { KitchenTimerService } from './kitchen-timer.service';

const TIMERS_STORAGE_KEY = `${APP_STORAGE_PREFIX}:kitchen-timers`;

describe('KitchenTimerService', () => {
  let service: KitchenTimerService;

  beforeEach(() => {
    localStorage.removeItem(TIMERS_STORAGE_KEY);
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [KitchenTimerService],
    });
    service = TestBed.inject(KitchenTimerService);
  });

  afterEach(() => {
    service.clearAll();
    localStorage.removeItem(TIMERS_STORAGE_KEY);
    vi.useRealTimers();
  });

  it('starts a timer and ticks countdown', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 120, 2);
    expect(service.timers().length).toBe(1);
    expect(service.timers()[0].id).toBe(id);
    expect(service.timers()[0].remainingSeconds).toBe(120);
    expect(service.timers()[0].state).toBe('running');

    // Advance 30 seconds
    vi.advanceTimersByTime(30000);
    expect(service.timers()[0].remainingSeconds).toBe(90);
  });

  it('pauses and resumes timer', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 100);
    vi.advanceTimersByTime(20000);
    expect(service.timers()[0].remainingSeconds).toBe(80);

    service.pauseTimer(id);
    expect(service.timers()[0].state).toBe('paused');

    // Advancing timers while paused should not reduce remaining seconds
    vi.advanceTimersByTime(20000);
    expect(service.timers()[0].remainingSeconds).toBe(80);

    service.resumeTimer(id);
    expect(service.timers()[0].state).toBe('running');

    vi.advanceTimersByTime(10000);
    expect(service.timers()[0].remainingSeconds).toBe(70);
  });

  it('adds seconds and revives completed timer to running', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 10);
    vi.advanceTimersByTime(11000);

    expect(service.timers()[0].state).toBe('completed');
    expect(service.timers()[0].remainingSeconds).toBe(0);
    expect(service.hasCompletedAlert()).toBe(true);

    service.addSeconds(id, 60);
    expect(service.timers()[0].state).toBe('running');
    expect(service.timers()[0].remainingSeconds).toBe(60);
    expect(service.timers()[0].overtimeSeconds).toBe(0);
    expect(service.hasCompletedAlert()).toBe(false);
  });

  it('counts up overtimeSeconds after completion and resets overtime on restart or reset', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 5);
    vi.advanceTimersByTime(5000);
    expect(service.timers()[0].state).toBe('completed');
    expect(service.timers()[0].remainingSeconds).toBe(0);
    expect(service.timers()[0].overtimeSeconds).toBe(0);

    vi.advanceTimersByTime(1000);
    expect(service.timers()[0].overtimeSeconds).toBe(1);

    vi.advanceTimersByTime(64000);
    expect(service.timers()[0].overtimeSeconds).toBe(65);

    service.restartTimer(id);
    expect(service.timers()[0].state).toBe('running');
    expect(service.timers()[0].overtimeSeconds).toBe(0);
    expect(service.timers()[0].remainingSeconds).toBe(5);

    vi.advanceTimersByTime(6000);
    expect(service.timers()[0].state).toBe('completed');
    expect(service.timers()[0].overtimeSeconds).toBe(1);

    service.resetTimer(id);
    expect(service.timers()[0].state).toBe('paused');
    expect(service.timers()[0].overtimeSeconds).toBe(0);
  });

  it('pre-unlocks WebKit AudioContext on user gesture and awaits resume before playing chime', async () => {
    const originalAudioContext = window.AudioContext;
    const originalAudioSession = (navigator as Navigator & { audioSession?: { type: string } })
      .audioSession;

    const bufferStartSpy = vi.fn();
    const oscStartSpy = vi.fn();
    const audioSessionMock = { type: 'auto' };

    const mockAudioCtx = {
      state: 'interrupted' as string,
      currentTime: 0,
      destination: {},
      resume: vi.fn().mockImplementation(async () => {
        mockAudioCtx.state = 'running';
      }),
      createBuffer: vi.fn().mockReturnValue({}),
      createBufferSource: vi.fn().mockReturnValue({
        buffer: null,
        connect: vi.fn(),
        start: bufferStartSpy,
      }),
      createOscillator: vi.fn().mockReturnValue({
        type: 'sine',
        frequency: { setValueAtTime: vi.fn() },
        connect: vi.fn(),
        start: oscStartSpy,
        stop: vi.fn(),
      }),
      createGain: vi.fn().mockReturnValue({
        gain: { setValueAtTime: vi.fn(), exponentialRampToValueAtTime: vi.fn() },
        connect: vi.fn(),
      }),
    };

    Object.defineProperty(window, 'AudioContext', {
      value: function MockAudioContext() {
        return mockAudioCtx;
      },
      configurable: true,
    });
    Object.defineProperty(navigator, 'audioSession', {
      value: audioSessionMock,
      configurable: true,
    });

    try {
      service.startTimer('rec-1', 'Chili', 'Simmer', 2);

      // Synchronously during user gesture: audioSession configured, resume called, silent 1-frame buffer started
      expect(audioSessionMock.type).toBe('playback');
      expect(mockAudioCtx.resume).toHaveBeenCalled();
      expect(bufferStartSpy).toHaveBeenCalledWith(0);

      // Simulate WebKit moving back to suspended while timer runs, then resuming when chime fires
      await Promise.resolve();
      mockAudioCtx.state = 'suspended';
      vi.advanceTimersByTime(2200);
      expect(oscStartSpy).not.toHaveBeenCalled();

      await Promise.resolve();
      expect(mockAudioCtx.state).toBe('running');
      expect(oscStartSpy).toHaveBeenCalledTimes(4);
    } finally {
      Object.defineProperty(window, 'AudioContext', {
        value: originalAudioContext,
        configurable: true,
      });
      if (originalAudioSession === undefined) {
        delete (navigator as { audioSession?: unknown }).audioSession;
      } else {
        Object.defineProperty(navigator, 'audioSession', {
          value: originalAudioSession,
          configurable: true,
        });
      }
    }
  });

  it('resets and dismisses timer', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 60);
    vi.advanceTimersByTime(25000);

    service.resetTimer(id);
    expect(service.timers()[0].remainingSeconds).toBe(60);
    expect(service.timers()[0].state).toBe('paused');

    service.dismissTimer(id);
    expect(service.timers().length).toBe(0);
  });

  it('restarts a timer immediately into running state from total duration', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 60);
    vi.advanceTimersByTime(35000);
    expect(service.timers()[0].remainingSeconds).toBe(25);

    service.restartTimer(id);
    expect(service.timers()[0].remainingSeconds).toBe(60);
    expect(service.timers()[0].state).toBe('running');

    vi.advanceTimersByTime(10000);
    expect(service.timers()[0].remainingSeconds).toBe(50);
  });

  it('cancels timer via cancelTimer alias', () => {
    const id = service.startTimer('rec-1', 'Chili', 'Simmer', 60);
    expect(service.timers().length).toBe(1);

    service.cancelTimer(id);
    expect(service.timers().length).toBe(0);
  });

  it('uses ServiceWorkerRegistration.showNotification when a service worker is registered', async () => {
    const showNotificationSpy = vi.fn().mockResolvedValue(undefined);
    const originalNotification = globalThis.Notification;
    const originalSw = navigator.serviceWorker;

    Object.defineProperty(globalThis, 'Notification', {
      value: { permission: 'granted' },
      configurable: true,
    });
    Object.defineProperty(navigator, 'serviceWorker', {
      value: {
        getRegistration: vi.fn().mockResolvedValue({
          showNotification: showNotificationSpy,
        }),
      },
      configurable: true,
    });

    try {
      const id = service.startTimer('rec-1', 'Chili', 'Simmer', 5);
      vi.advanceTimersByTime(6000);
      await Promise.resolve();

      expect(showNotificationSpy).toHaveBeenCalledWith(
        'Timer Finished: Simmer',
        expect.objectContaining({
          body: 'Chili — your timer has completed!',
          icon: '/icons/icon-192.png',
          badge: '/icons/icon-monochrome-192.png',
          tag: id,
        }),
      );
    } finally {
      Object.defineProperty(globalThis, 'Notification', {
        value: originalNotification,
        configurable: true,
      });
      Object.defineProperty(navigator, 'serviceWorker', {
        value: originalSw,
        configurable: true,
      });
    }
  });

  it('exposes notificationPermission signal and updates it on requestNotificationPermission', async () => {
    const originalNotification = globalThis.Notification;
    const requestPermission = vi.fn().mockResolvedValue('granted');
    Object.defineProperty(globalThis, 'Notification', {
      value: { permission: 'default', requestPermission },
      configurable: true,
    });

    try {
      service.syncNotificationPermission();
      expect(service.notificationPermission()).toBe('default');

      const result = await service.requestNotificationPermission();
      expect(requestPermission).toHaveBeenCalled();
      expect(result).toBe('granted');
      expect(service.notificationPermission()).toBe('granted');
    } finally {
      Object.defineProperty(globalThis, 'Notification', {
        value: originalNotification,
        configurable: true,
      });
    }
  });

  it('persists timers to localStorage and reconciles wall-clock elapsed and overtime on reload', () => {
    vi.setSystemTime(new Date('2026-12-01T18:00:00.000Z'));
    const runId = service.startTimer('rec-1', 'Soup', 'Simmer', 300, 1);
    const doneId = service.startTimer('rec-1', 'Soup', 'Bread', 60, 2);

    const raw = localStorage.getItem(TIMERS_STORAGE_KEY);
    expect(raw).toBeTruthy();

    // Simulate closing tab and reopening 90 seconds later in a fresh service instance
    vi.setSystemTime(new Date('2026-12-01T18:01:30.000Z'));
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [KitchenTimerService] });
    const reloaded = TestBed.inject(KitchenTimerService);

    const restoredSimmer = reloaded.timers().find((t) => t.id === runId);
    const restoredBread = reloaded.timers().find((t) => t.id === doneId);

    expect(restoredSimmer?.state).toBe('running');
    expect(restoredSimmer?.remainingSeconds).toBe(210);
    expect(restoredBread?.state).toBe('completed');
    expect(restoredBread?.overtimeSeconds).toBe(30);
    reloaded.clearAll();
  });

  it('syncs timer updates from another browser tab via storage event', () => {
    const externalTimers = [
      {
        id: 'timer-ext-1',
        recipeId: 'rec-9',
        recipeTitle: 'Pizza',
        stepNumber: 3,
        label: 'Bake Pizza',
        totalDurationSeconds: 480,
        remainingSeconds: 480,
        endsAtMs: Date.now() + 480000,
        completedAtMs: null,
        overtimeSeconds: 0,
        state: 'running',
      },
    ];
    localStorage.setItem(TIMERS_STORAGE_KEY, JSON.stringify(externalTimers));
    window.dispatchEvent(new StorageEvent('storage', { key: TIMERS_STORAGE_KEY }));

    expect(service.timers().length).toBe(1);
    expect(service.timers()[0].label).toBe('Bake Pizza');
  });
});

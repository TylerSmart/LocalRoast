import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { NavigationEnd, Router } from '@angular/router';
import { SwUpdate, UnrecoverableStateEvent, VersionEvent } from '@angular/service-worker';
import { Subject } from 'rxjs';
import { APP_NAME, APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS } from '../../../app.branding';
import {
  BeforeInstallPromptEvent,
  PwaService,
  clearPwaRuntimeDataCaches,
  detectIosSafari,
} from './pwa.service';

describe('PwaService', () => {
  let service: PwaService;
  let versionUpdates$: Subject<VersionEvent>;
  let unrecoverable$: Subject<UnrecoverableStateEvent>;
  let routerEvents$: Subject<unknown>;
  let mockRouter: { url: string; events: Subject<unknown> };
  let mockSwUpdate: {
    isEnabled: boolean;
    versionUpdates: Subject<VersionEvent>;
    unrecoverable: Subject<UnrecoverableStateEvent>;
    checkForUpdate: ReturnType<typeof vi.fn>;
    activateUpdate: ReturnType<typeof vi.fn>;
  };
  let snackBarAction$: Subject<void>;
  let mockSnackBar: { open: ReturnType<typeof vi.fn> };
  let mockDialog: { open: ReturnType<typeof vi.fn> };

  beforeEach(() => {
    versionUpdates$ = new Subject<VersionEvent>();
    unrecoverable$ = new Subject<UnrecoverableStateEvent>();
    routerEvents$ = new Subject<unknown>();
    snackBarAction$ = new Subject<void>();

    mockRouter = {
      url: '/recipes',
      events: routerEvents$,
    };

    mockSwUpdate = {
      isEnabled: true,
      versionUpdates: versionUpdates$,
      unrecoverable: unrecoverable$,
      checkForUpdate: vi.fn().mockResolvedValue(false),
      activateUpdate: vi.fn().mockResolvedValue(true),
    };

    mockSnackBar = {
      open: vi.fn().mockReturnValue({
        onAction: () => snackBarAction$.asObservable(),
      }),
    };

    mockDialog = {
      open: vi.fn(),
    };

    TestBed.configureTestingModule({
      providers: [
        PwaService,
        { provide: SwUpdate, useValue: mockSwUpdate },
        { provide: Router, useValue: mockRouter },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: MatDialog, useValue: mockDialog },
      ],
    });

    service = TestBed.inject(PwaService);
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it('captures beforeinstallprompt and resolves accepted install outcome', async () => {
    expect(service.canPromptInstall()).toBe(false);

    const promptSpy = vi.fn().mockResolvedValue(undefined);
    const event = new Event('beforeinstallprompt', {
      cancelable: true,
    }) as BeforeInstallPromptEvent;
    Object.defineProperty(event, 'prompt', { value: promptSpy });
    Object.defineProperty(event, 'userChoice', {
      value: Promise.resolve({ outcome: 'accepted', platform: 'web' }),
    });

    window.dispatchEvent(event);

    expect(event.defaultPrevented).toBe(true);
    expect(service.canPromptInstall()).toBe(true);
    expect(service.canShowInstallOption()).toBe(true);

    const outcome = await service.promptInstall();
    expect(promptSpy).toHaveBeenCalledTimes(1);
    expect(outcome).toBe('accepted');
    expect(service.canPromptInstall()).toBe(false);
  });

  it('marks app standalone when appinstalled fires', () => {
    const event = new Event('beforeinstallprompt', {
      cancelable: true,
    }) as BeforeInstallPromptEvent;
    Object.defineProperty(event, 'prompt', { value: vi.fn() });
    Object.defineProperty(event, 'userChoice', {
      value: Promise.resolve({ outcome: 'dismissed', platform: 'web' }),
    });

    window.dispatchEvent(event);
    expect(service.canPromptInstall()).toBe(true);

    window.dispatchEvent(new Event('appinstalled'));
    expect(service.isStandalone()).toBe(true);
    expect(service.canPromptInstall()).toBe(false);
    expect(service.canShowInstallOption()).toBe(false);
  });

  it('shows update snackbar when VERSION_READY fires outside Cook Mode', () => {
    versionUpdates$.next({
      type: 'VERSION_READY',
      currentVersion: { hash: 'v1' },
      latestVersion: { hash: 'v2' },
    });

    expect(service.updateAvailable()).toBe(true);
    expect(mockSnackBar.open).toHaveBeenCalledWith(
      expect.stringContaining('new version'),
      'Update',
      expect.any(Object),
    );
  });

  it('defers update snackbar during Cook Mode and displays it after leaving Cook Mode', () => {
    mockRouter.url = '/recipes/123/cook';

    versionUpdates$.next({
      type: 'VERSION_READY',
      currentVersion: { hash: 'v1' },
      latestVersion: { hash: 'v2' },
    });

    expect(service.updateAvailable()).toBe(true);
    expect(mockSnackBar.open).not.toHaveBeenCalled();

    mockRouter.url = '/recipes/123';
    routerEvents$.next(new NavigationEnd(1, '/recipes/123', '/recipes/123'));

    expect(mockSnackBar.open).toHaveBeenCalledTimes(1);
  });

  it('activates update and reloads when applyUpdate() is called', async () => {
    const reloadSpy = vi
      .spyOn(service as unknown as { reloadPage: () => void }, 'reloadPage')
      .mockImplementation(() => undefined);

    await service.applyUpdate();

    expect(mockSwUpdate.activateUpdate).toHaveBeenCalledTimes(1);
    expect(reloadSpy).toHaveBeenCalledTimes(1);
  });

  it('throttles visibility update checks to 2 minutes and allows forced checks', async () => {
    const nowSpy = vi.spyOn(Date, 'now').mockReturnValue(1_000_000);

    await service.checkForUpdate();
    await service.checkForUpdate();
    expect(mockSwUpdate.checkForUpdate).toHaveBeenCalledTimes(1);

    nowSpy.mockReturnValue(1_000_000 + 60 * 1000);
    await service.checkForUpdate();
    expect(mockSwUpdate.checkForUpdate).toHaveBeenCalledTimes(1);

    nowSpy.mockReturnValue(1_000_000 + 2 * 60 * 1000);
    await service.checkForUpdate();
    expect(mockSwUpdate.checkForUpdate).toHaveBeenCalledTimes(2);

    await service.checkForUpdate(true);
    expect(mockSwUpdate.checkForUpdate).toHaveBeenCalledTimes(3);
  });

  it('exposes canCheckForUpdate only when standalone, enabled, and no update is ready', async () => {
    expect(service.canCheckForUpdate()).toBe(false);

    window.dispatchEvent(new Event('appinstalled'));
    expect(service.canCheckForUpdate()).toBe(true);

    versionUpdates$.next({
      type: 'VERSION_READY',
      currentVersion: { hash: 'v1' },
      latestVersion: { hash: 'v2' },
    });
    expect(service.canCheckForUpdate()).toBe(false);

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [
        PwaService,
        { provide: SwUpdate, useValue: { ...mockSwUpdate, isEnabled: false } },
        { provide: Router, useValue: mockRouter },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: MatDialog, useValue: mockDialog },
      ],
    });
    const disabledService = TestBed.inject(PwaService);
    window.dispatchEvent(new Event('appinstalled'));
    expect(disabledService.canCheckForUpdate()).toBe(false);
    expect(await disabledService.checkForUpdateManually()).toBe('unavailable');
  });

  it('checks SW registration and SwUpdate manually, deduplicates concurrent calls, and reports up-to-date', async () => {
    let resolveCheck!: (value: boolean) => void;
    mockSwUpdate.checkForUpdate.mockImplementation(
      () =>
        new Promise<boolean>((resolve) => {
          resolveCheck = resolve;
        }),
    );

    const registrationUpdateSpy = vi.fn().mockResolvedValue(undefined);
    const originalServiceWorkerDescriptor = Object.getOwnPropertyDescriptor(
      navigator,
      'serviceWorker',
    );
    Object.defineProperty(navigator, 'serviceWorker', {
      value: {
        getRegistration: vi.fn().mockResolvedValue({ update: registrationUpdateSpy }),
      },
      configurable: true,
    });

    try {
      const firstCall = service.checkForUpdateManually();
      const secondCall = service.checkForUpdateManually();

      expect(service.isCheckingForUpdate()).toBe(true);
      await vi.waitFor(() => {
        expect(registrationUpdateSpy).toHaveBeenCalledTimes(1);
        expect(mockSwUpdate.checkForUpdate).toHaveBeenCalledTimes(1);
      });

      resolveCheck(false);
      const [firstOutcome, secondOutcome] = await Promise.all([firstCall, secondCall]);

      expect(firstOutcome).toBe('up-to-date');
      expect(secondOutcome).toBe('up-to-date');
      expect(service.isCheckingForUpdate()).toBe(false);
      expect(mockSnackBar.open).toHaveBeenCalledWith(
        `${APP_NAME} is up to date.`,
        'Close',
        expect.objectContaining({ duration: 3500 }),
      );
    } finally {
      if (originalServiceWorkerDescriptor) {
        Object.defineProperty(navigator, 'serviceWorker', originalServiceWorkerDescriptor);
      } else {
        delete (navigator as unknown as Record<string, unknown>)['serviceWorker'];
      }
    }
  });

  it('shows download and ready snackbars without duplicating when manual check finds an update', async () => {
    mockSwUpdate.checkForUpdate.mockImplementation(async () => {
      versionUpdates$.next({
        type: 'VERSION_DETECTED',
        version: { hash: 'v2' },
      });
      versionUpdates$.next({
        type: 'VERSION_READY',
        currentVersion: { hash: 'v1' },
        latestVersion: { hash: 'v2' },
      });
      return true;
    });

    const outcome = await service.checkForUpdateManually();

    expect(outcome).toBe('update-available');
    expect(service.updateAvailable()).toBe(true);
    expect(service.isCheckingForUpdate()).toBe(false);
    expect(mockSnackBar.open).toHaveBeenCalledWith(
      `Update found for ${APP_NAME} — downloading...`,
      undefined,
      expect.objectContaining({ duration: 5000 }),
    );
    const readyCalls = mockSnackBar.open.mock.calls.filter(
      ([message]) => typeof message === 'string' && message.includes('new version'),
    );
    expect(readyCalls).toHaveLength(1);
  });

  it('shows ready snackbar on suppressed routes when update is found via manual check', async () => {
    const suppressedSegment = APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS[0];
    if (suppressedSegment) {
      mockRouter.url = `${suppressedSegment}123`;
    }

    mockSwUpdate.checkForUpdate.mockImplementation(async () => {
      versionUpdates$.next({
        type: 'VERSION_READY',
        currentVersion: { hash: 'v1' },
        latestVersion: { hash: 'v2' },
      });
      return true;
    });

    const outcome = await service.checkForUpdateManually();

    expect(outcome).toBe('update-available');
    expect(mockSnackBar.open).toHaveBeenCalledWith(
      `A new version of ${APP_NAME} is ready.`,
      'Update',
      expect.any(Object),
    );
  });

  it('handles offline, installation failure, and rejected manual update checks safely', async () => {
    const originalOnLineDescriptor = Object.getOwnPropertyDescriptor(navigator, 'onLine');
    Object.defineProperty(navigator, 'onLine', {
      value: false,
      configurable: true,
    });

    try {
      const offlineOutcome = await service.checkForUpdateManually();
      expect(offlineOutcome).toBe('error');
      expect(mockSwUpdate.checkForUpdate).not.toHaveBeenCalled();
      expect(mockSnackBar.open).toHaveBeenCalledWith(
        "You're offline. Connect to check for updates.",
        'Close',
        expect.any(Object),
      );
    } finally {
      if (originalOnLineDescriptor) {
        Object.defineProperty(navigator, 'onLine', originalOnLineDescriptor);
      } else {
        Object.defineProperty(navigator, 'onLine', { value: true, configurable: true });
      }
    }

    mockSnackBar.open.mockClear();
    mockSwUpdate.checkForUpdate.mockImplementation(async () => {
      versionUpdates$.next({
        type: 'VERSION_INSTALLATION_FAILED',
        version: { hash: 'v2' },
        error: 'Hash mismatch',
      });
      return false;
    });

    const failedInstallOutcome = await service.checkForUpdateManually();
    expect(failedInstallOutcome).toBe('error');
    expect(service.isCheckingForUpdate()).toBe(false);
    expect(mockSnackBar.open).toHaveBeenCalledWith(
      `Couldn't download the ${APP_NAME} update. Please try again.`,
      'Close',
      expect.any(Object),
    );

    mockSnackBar.open.mockClear();
    mockSwUpdate.checkForUpdate.mockRejectedValue(new Error('Network error'));

    const rejectedOutcome = await service.checkForUpdateManually();
    expect(rejectedOutcome).toBe('error');
    expect(service.isCheckingForUpdate()).toBe(false);
    expect(mockSnackBar.open).toHaveBeenCalledWith(
      "Couldn't check for updates right now.",
      'Close',
      expect.any(Object),
    );
  });

  it('detects iOS Safari correctly while excluding Chrome/Firefox on iOS', () => {
    expect(
      detectIosSafari(
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1',
        'iPhone',
        5,
      ),
    ).toBe(true);
    expect(
      detectIosSafari(
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/130.0.0.0 Mobile/15E148 Safari/604.1',
        'iPhone',
        5,
      ),
    ).toBe(false);
    expect(
      detectIosSafari(
        'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15',
        'MacIntel',
        5,
      ),
    ).toBe(true);
    expect(
      detectIosSafari(
        'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36',
        'Win32',
        0,
      ),
    ).toBe(false);
  });

  it('deletes only ngsw data caches in clearPwaRuntimeDataCaches()', async () => {
    const deleteSpy = vi.fn().mockResolvedValue(true);
    const mockCaches = {
      keys: vi
        .fn()
        .mockResolvedValue([
          'ngsw:/:1:assets:app:cache',
          'ngsw:/:1:data:household-read-models:cache',
          'ngsw:/:db:1:data:household-read-models:lru',
          'other-cache',
        ]),
      delete: deleteSpy,
    };

    const originalCaches = globalThis.caches;
    Object.defineProperty(globalThis, 'caches', {
      value: mockCaches,
      configurable: true,
    });

    try {
      await clearPwaRuntimeDataCaches();
      expect(deleteSpy).toHaveBeenCalledTimes(2);
      expect(deleteSpy).toHaveBeenCalledWith('ngsw:/:1:data:household-read-models:cache');
      expect(deleteSpy).toHaveBeenCalledWith('ngsw:/:db:1:data:household-read-models:lru');
    } finally {
      Object.defineProperty(globalThis, 'caches', {
        value: originalCaches,
        configurable: true,
      });
    }
  });

  it('sets and clears navigator app badge safely', async () => {
    const setBadgeSpy = vi.fn().mockResolvedValue(undefined);
    const clearBadgeSpy = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'setAppBadge', {
      value: setBadgeSpy,
      configurable: true,
    });
    Object.defineProperty(navigator, 'clearAppBadge', {
      value: clearBadgeSpy,
      configurable: true,
    });

    await service.setAppBadge(4);
    expect(setBadgeSpy).toHaveBeenCalledWith(4);

    await service.setAppBadge(0);
    expect(clearBadgeSpy).toHaveBeenCalledTimes(1);

    await service.clearAppBadge();
    expect(clearBadgeSpy).toHaveBeenCalledTimes(2);
  });
});

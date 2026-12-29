import { TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { NavigationEnd, NavigationStart, Router } from '@angular/router';
import { SwUpdate, UnrecoverableStateEvent, VersionEvent } from '@angular/service-worker';
import { Subject } from 'rxjs';
import { APP_NAME, APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS } from '../../../app.branding';
import {
  BeforeInstallPromptEvent,
  PwaService,
  clearPwaRuntimeDataCaches,
  computeMobileViewportOffsets,
  detectIosDevice,
  detectIosSafari,
  isDocumentOverscrolling,
  isMobileTouchDevice,
  isVirtualKeyboardTarget,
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

  it('detects iOS devices including non-Safari iOS browsers and iPad desktop UA', () => {
    expect(
      detectIosDevice(
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Safari/604.1',
        'iPhone',
        5,
      ),
    ).toBe(true);
    expect(
      detectIosDevice(
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 CriOS/130.0.0.0 Mobile/15E148 Safari/604.1',
        'iPhone',
        5,
      ),
    ).toBe(true);
    expect(
      detectIosDevice(
        'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15',
        'MacIntel',
        5,
      ),
    ).toBe(true);
    expect(
      detectIosDevice(
        'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36',
        'Win32',
        0,
      ),
    ).toBe(false);
  });

  it('classifies virtual keyboard input targets accurately', () => {
    const textInput = document.createElement('input');
    textInput.type = 'text';
    expect(isVirtualKeyboardTarget(textInput)).toBe(true);

    const searchInput = document.createElement('input');
    searchInput.type = 'search';
    expect(isVirtualKeyboardTarget(searchInput)).toBe(true);

    const emailInput = document.createElement('input');
    emailInput.type = 'email';
    expect(isVirtualKeyboardTarget(emailInput)).toBe(true);

    const textarea = document.createElement('textarea');
    expect(isVirtualKeyboardTarget(textarea)).toBe(true);

    const readonlyInput = document.createElement('input');
    readonlyInput.readOnly = true;
    expect(isVirtualKeyboardTarget(readonlyInput)).toBe(false);

    const disabledInput = document.createElement('input');
    disabledInput.disabled = true;
    expect(isVirtualKeyboardTarget(disabledInput)).toBe(false);

    const noneModeInput = document.createElement('input');
    noneModeInput.inputMode = 'none';
    expect(isVirtualKeyboardTarget(noneModeInput)).toBe(false);

    const checkbox = document.createElement('input');
    checkbox.type = 'checkbox';
    expect(isVirtualKeyboardTarget(checkbox)).toBe(false);

    const button = document.createElement('input');
    button.type = 'button';
    expect(isVirtualKeyboardTarget(button)).toBe(false);

    const editable = document.createElement('div');
    Object.defineProperty(editable, 'isContentEditable', { value: true });
    expect(isVirtualKeyboardTarget(editable)).toBe(true);

    expect(isVirtualKeyboardTarget(document.createElement('div'))).toBe(false);
    expect(isVirtualKeyboardTarget(null)).toBe(false);
  });

  it('detects mobile touch devices while leaving desktop trackpads and mice unaffected', () => {
    expect(
      isMobileTouchDevice(
        'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Safari/604.1',
        'iPhone',
        5,
        true,
      ),
    ).toBe(true);
    expect(
      isMobileTouchDevice(
        'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15',
        'MacIntel',
        5,
        true,
      ),
    ).toBe(true);
    expect(
      isMobileTouchDevice(
        'Mozilla/5.0 (Linux; Android 15; Pixel 9) AppleWebKit/537.36 Chrome/130.0.0.0 Mobile Safari/537.36',
        'Linux armv8l',
        5,
        true,
      ),
    ).toBe(true);
    expect(
      isMobileTouchDevice(
        'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15',
        'MacIntel',
        0,
        false,
      ),
    ).toBe(false);
    expect(
      isMobileTouchDevice(
        'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36',
        'Win32',
        0,
        false,
      ),
    ).toBe(false);
  });

  it('detects root document rubber-band overscroll accurately without misclassifying non-scrollable pages', () => {
    // Top rubber-band overscroll
    expect(
      isDocumentOverscrolling({
        scrollY: -24,
        layoutHeight: 844,
        scrollHeight: 1800,
        visualOffsetTop: 0,
        visualHeight: 844,
      }),
    ).toBe(true);

    // Bottom overscroll past maxScrollY
    expect(
      isDocumentOverscrolling({
        scrollY: 1000,
        layoutHeight: 844,
        scrollHeight: 1800,
        visualOffsetTop: 44,
        visualHeight: 844,
      }),
    ).toBe(true);

    // Bottom rubber-band on iOS standalone PWA: scrollY parked at maxScrollY with positive visualViewport.offsetTop
    expect(
      isDocumentOverscrolling({
        scrollY: 956,
        layoutHeight: 844,
        scrollHeight: 1800,
        visualOffsetTop: 84,
        visualHeight: 844,
      }),
    ).toBe(true);

    // Normal mid-page scroll is not overscrolling
    expect(
      isDocumentOverscrolling({
        scrollY: 300,
        layoutHeight: 844,
        scrollHeight: 1800,
        visualOffsetTop: 0,
        visualHeight: 844,
      }),
    ).toBe(false);

    // Non-scrollable page should not treat stuck keyboard offsetTop as overscroll
    expect(
      isDocumentOverscrolling({
        scrollY: 0,
        layoutHeight: 844,
        scrollHeight: 844,
        visualOffsetTop: 280,
        visualHeight: 844,
      }),
    ).toBe(false);
  });

  it('computes mobile viewport offsets across keyboard, stuck offset, overscroll, pinch zoom, and desktop states', () => {
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 844,
        visualOffsetTop: 0,
        visualScale: 1,
        restingHeight: 844,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: false,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 });

    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 520,
        visualOffsetTop: 0,
        visualScale: 1,
        restingHeight: 844,
        hasFocusedKeyboardTarget: true,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: true,
      }),
    ).toEqual({ isKeyboardOpen: true, bottomOffsetPx: 0, topOffsetPx: 0 });

    // Stuck positive visualViewport.offsetTop after keyboard dismiss
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 844,
        visualOffsetTop: 354,
        visualScale: 1,
        restingHeight: 844,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: true,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 354, topOffsetPx: 354 });

    // Bottom rubber-band overscroll without an active keyboard recovery must not shift navbars
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 844,
        visualOffsetTop: 120,
        visualScale: 1,
        restingHeight: 844,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: false,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 });

    // Active overscroll during keyboard recovery must not shift navbars either
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 844,
        visualOffsetTop: 120,
        visualScale: 1,
        restingHeight: 844,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: true,
        isOverscrolling: true,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 });

    // Stuck shrunken standalone iPhone layoutHeight (598 vs 952 resting)
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 440,
        layoutHeight: 598,
        visualHeight: 598,
        visualOffsetTop: 0,
        visualScale: 1,
        restingHeight: 952,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: false,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 354, topOffsetPx: 0 });

    // Never pull bottom nav upward when visualHeight is still recovering
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 520,
        visualOffsetTop: 0,
        visualScale: 1,
        restingHeight: 844,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: false,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 });

    // Pinch-zoomed viewport should not trigger keyboard hiding or offsets
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 390,
        layoutHeight: 844,
        visualHeight: 400,
        visualOffsetTop: 150,
        visualScale: 1.5,
        restingHeight: 844,
        hasFocusedKeyboardTarget: false,
        isPhoneStandalone: true,
        hasPendingKeyboardRecovery: false,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 });

    // Desktop viewports are always unaffected
    expect(
      computeMobileViewportOffsets({
        viewportWidth: 1280,
        layoutHeight: 800,
        visualHeight: 500,
        visualOffsetTop: 200,
        visualScale: 1,
        restingHeight: 800,
        hasFocusedKeyboardTarget: true,
        isPhoneStandalone: false,
        hasPendingKeyboardRecovery: false,
      }),
    ).toEqual({ isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 });
  });

  it('stabilizes virtual keyboard classes, residual visualViewport offsets, dialog close blur, and navigation blur', () => {
    vi.useFakeTimers();

    const originalInnerWidth = Object.getOwnPropertyDescriptor(window, 'innerWidth');
    const originalInnerHeight = Object.getOwnPropertyDescriptor(window, 'innerHeight');
    const originalVisualViewport = Object.getOwnPropertyDescriptor(window, 'visualViewport');
    const originalUserAgent = Object.getOwnPropertyDescriptor(navigator, 'userAgent');
    const originalPlatform = Object.getOwnPropertyDescriptor(navigator, 'platform');
    const originalMaxTouchPoints = Object.getOwnPropertyDescriptor(navigator, 'maxTouchPoints');

    const vvListeners = new Map<string, Set<EventListener>>();
    const mockVv = {
      width: 390,
      height: 844,
      offsetTop: 0,
      offsetLeft: 0,
      pageTop: 0,
      pageLeft: 0,
      scale: 1,
      addEventListener: (type: string, cb: EventListener) => {
        if (!vvListeners.has(type)) {
          vvListeners.set(type, new Set());
        }
        vvListeners.get(type)?.add(cb);
      },
      removeEventListener: (type: string, cb: EventListener) => {
        vvListeners.get(type)?.delete(cb);
      },
      dispatch: (type: string) => {
        for (const cb of vvListeners.get(type) ?? []) {
          cb(new Event(type));
        }
      },
    };

    const afterOpened$ = new Subject<{ beforeClosed: () => Subject<unknown> }>();
    const afterAllClosed$ = new Subject<void>();
    const scrollToSpy = vi.spyOn(window, 'scrollTo').mockImplementation(() => undefined);

    const input1 = document.createElement('input');
    const input2 = document.createElement('input');
    document.body.appendChild(input1);
    document.body.appendChild(input2);

    try {
      Object.defineProperty(window, 'innerWidth', { value: 390, configurable: true });
      Object.defineProperty(window, 'innerHeight', { value: 844, configurable: true });
      Object.defineProperty(window, 'visualViewport', { value: mockVv, configurable: true });
      Object.defineProperty(navigator, 'userAgent', {
        value:
          'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Safari/604.1',
        configurable: true,
      });
      Object.defineProperty(navigator, 'platform', { value: 'iPhone', configurable: true });
      Object.defineProperty(navigator, 'maxTouchPoints', { value: 5, configurable: true });

      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [
          PwaService,
          { provide: SwUpdate, useValue: mockSwUpdate },
          { provide: Router, useValue: mockRouter },
          { provide: MatSnackBar, useValue: mockSnackBar },
          {
            provide: MatDialog,
            useValue: {
              open: vi.fn(),
              afterOpened: afterOpened$.asObservable(),
              afterAllClosed: afterAllClosed$.asObservable(),
            },
          },
        ],
      });
      TestBed.inject(PwaService);

      const html = document.documentElement;

      // 0. Overscroll before any keyboard focus does not trigger navbar offsets
      mockVv.offsetTop = 120;
      mockVv.dispatch('scroll');
      expect(html.hasAttribute('data-vv-offset')).toBe(false);
      expect(html.style.getPropertyValue('--app-vv-bottom-offset')).toBe('');
      expect(html.style.getPropertyValue('--app-vv-top-offset')).toBe('');
      mockVv.offsetTop = 0;
      mockVv.dispatch('scroll');

      // 1. Focusing input + shrinking visualViewport hides bottom nav via class
      input1.focus();
      mockVv.height = 500;
      mockVv.dispatch('resize');
      expect(html.classList.contains('app-virtual-keyboard-open')).toBe(true);

      // 2. Moving focus directly to another input skips post-blur scroll stabilization
      scrollToSpy.mockClear();
      input1.dispatchEvent(new FocusEvent('focusout', { bubbles: true, relatedTarget: input2 }));
      input2.focus();
      vi.advanceTimersByTime(500);
      expect(scrollToSpy).not.toHaveBeenCalled();

      // 3. Blurring input clears keyboard class and triggers scrollTo stabilization passes
      input2.blur();
      mockVv.height = 844;
      mockVv.offsetTop = 320;
      mockVv.dispatch('scroll');
      expect(html.classList.contains('app-virtual-keyboard-open')).toBe(false);
      expect(html.getAttribute('data-vv-offset')).toBe('true');
      expect(html.style.getPropertyValue('--app-vv-bottom-offset')).toBe('320px');
      expect(html.style.getPropertyValue('--app-vv-top-offset')).toBe('320px');

      vi.advanceTimersByTime(500);
      expect(scrollToSpy).toHaveBeenCalled();

      // Clearing offsetTop restores normal CSS anchoring
      mockVv.offsetTop = 0;
      mockVv.dispatch('scroll');
      expect(html.hasAttribute('data-vv-offset')).toBe(false);
      expect(html.style.getPropertyValue('--app-vv-bottom-offset')).toBe('');
      expect(html.style.getPropertyValue('--app-vv-top-offset')).toBe('');

      // Subsequent bottom overscroll after keyboard recovery settled does not re-enable data-vv-offset
      mockVv.offsetTop = 120;
      mockVv.dispatch('scroll');
      expect(html.hasAttribute('data-vv-offset')).toBe(false);
      mockVv.offsetTop = 0;
      mockVv.dispatch('scroll');

      // Mobile gesture zoom events are prevented on iPhone
      for (const gestureType of ['gesturestart', 'gesturechange', 'gestureend'] as const) {
        const gestureEvent = new Event(gestureType, { cancelable: true });
        document.dispatchEvent(gestureEvent);
        expect(gestureEvent.defaultPrevented).toBe(true);
      }

      // Desktop macOS gesturestart is not blocked
      Object.defineProperty(navigator, 'userAgent', {
        value:
          'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 Safari/605.1.15',
        configurable: true,
      });
      Object.defineProperty(navigator, 'platform', { value: 'MacIntel', configurable: true });
      Object.defineProperty(navigator, 'maxTouchPoints', { value: 0, configurable: true });
      const desktopGestureEvent = new Event('gesturestart', { cancelable: true });
      document.dispatchEvent(desktopGestureEvent);
      expect(desktopGestureEvent.defaultPrevented).toBe(false);

      // Restore iPhone navigator properties for remaining assertions
      Object.defineProperty(navigator, 'userAgent', {
        value:
          'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Safari/604.1',
        configurable: true,
      });
      Object.defineProperty(navigator, 'platform', { value: 'iPhone', configurable: true });
      Object.defineProperty(navigator, 'maxTouchPoints', { value: 5, configurable: true });

      // 4. Dialog beforeClosed blurs focused keyboard target before CDK un-fixes <html>
      const beforeClosed$ = new Subject<unknown>();
      afterOpened$.next({ beforeClosed: () => beforeClosed$ });
      input1.focus();
      expect(document.activeElement).toBe(input1);
      beforeClosed$.next(undefined);
      expect(document.activeElement).not.toBe(input1);

      scrollToSpy.mockClear();
      afterAllClosed$.next();
      vi.advanceTimersByTime(500);
      expect(scrollToSpy).toHaveBeenCalled();

      // 5. Router NavigationStart blurs focused keyboard target
      input2.focus();
      expect(document.activeElement).toBe(input2);
      routerEvents$.next(new NavigationStart(2, '/schedule'));
      expect(document.activeElement).not.toBe(input2);
    } finally {
      input1.remove();
      input2.remove();
      TestBed.resetTestingModule();
      vi.useRealTimers();
      if (originalInnerWidth) {
        Object.defineProperty(window, 'innerWidth', originalInnerWidth);
      }
      if (originalInnerHeight) {
        Object.defineProperty(window, 'innerHeight', originalInnerHeight);
      }
      if (originalVisualViewport) {
        Object.defineProperty(window, 'visualViewport', originalVisualViewport);
      } else {
        delete (window as unknown as Record<string, unknown>)['visualViewport'];
      }
      if (originalUserAgent) {
        Object.defineProperty(navigator, 'userAgent', originalUserAgent);
      }
      if (originalPlatform) {
        Object.defineProperty(navigator, 'platform', originalPlatform);
      }
      if (originalMaxTouchPoints) {
        Object.defineProperty(navigator, 'maxTouchPoints', originalMaxTouchPoints);
      }
    }
  });
});

import { ApplicationRef, DestroyRef, Service, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { NavigationEnd, NavigationStart, Router } from '@angular/router';
import { SwUpdate } from '@angular/service-worker';
import { filter, first } from 'rxjs';
import { APP_NAME, APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS } from '../../../app.branding';

export interface BeforeInstallPromptEvent extends Event {
  readonly platforms?: string[];
  readonly userChoice: Promise<{ outcome: 'accepted' | 'dismissed'; platform: string }>;
  prompt(): Promise<void>;
}

export type PwaInstallOutcome = 'accepted' | 'dismissed' | 'instructions' | 'unavailable';

export type PwaUpdateCheckOutcome = 'update-available' | 'up-to-date' | 'unavailable' | 'error';

export interface VisualViewportOffsets {
  readonly isKeyboardOpen: boolean;
  readonly bottomOffsetPx: number;
  readonly topOffsetPx: number;
}

const UPDATE_CHECK_MIN_INTERVAL_MS = 2 * 60 * 1000;
const PERIODIC_UPDATE_CHECK_MS = 6 * 60 * 60 * 1000;
const MANUAL_UPDATE_CHECK_TIMEOUT_MS = 15 * 1000;
const MOBILE_BREAKPOINT_PX = 768;
const KEYBOARD_OPEN_HEIGHT_DELTA_PX = 110;
const STUCK_LAYOUT_HEIGHT_DELTA_PX = 100;
const VIEWPORT_OFFSET_DEADZONE_PX = 2;
const VIEWPORT_SCALE_THRESHOLD = 1.05;
const VIEWPORT_STABILIZE_DELAYS_MS = [80, 260, 420] as const;
const VIRTUAL_KEYBOARD_CLASS = 'app-virtual-keyboard-open';
const VV_OFFSET_ATTR = 'data-vv-offset';
const VV_BOTTOM_OFFSET_VAR = '--app-vv-bottom-offset';
const VV_TOP_OFFSET_VAR = '--app-vv-top-offset';
const NON_KEYBOARD_INPUT_TYPES = new Set([
  'button',
  'checkbox',
  'color',
  'file',
  'hidden',
  'image',
  'radio',
  'range',
  'reset',
  'submit',
]);

export async function clearPwaRuntimeDataCaches(): Promise<void> {
  if (typeof caches === 'undefined') {
    return;
  }

  try {
    const names = await caches.keys();
    const dataCaches = names.filter((name) => name.startsWith('ngsw:') && name.includes(':data:'));
    await Promise.all(dataCaches.map((name) => caches.delete(name)));
  } catch {
    // CacheStorage may be unavailable in restricted contexts
  }
}

export function detectIosDevice(
  userAgent: string,
  platform: string,
  maxTouchPoints: number,
): boolean {
  return /iPad|iPhone|iPod/i.test(userAgent) || (platform === 'MacIntel' && maxTouchPoints > 1);
}

export function detectIosSafari(
  userAgent: string,
  platform: string,
  maxTouchPoints: number,
): boolean {
  if (!detectIosDevice(userAgent, platform, maxTouchPoints)) {
    return false;
  }

  const isNonSafariIosBrowser = /CriOS|FxiOS|EdgiOS|OPiOS|DuckDuckGo/i.test(userAgent);
  return !isNonSafariIosBrowser;
}

export function isMobileTouchDevice(
  userAgent: string,
  platform: string,
  maxTouchPoints: number,
  hasCoarsePointer: boolean,
): boolean {
  return (
    detectIosDevice(userAgent, platform, maxTouchPoints) ||
    (hasCoarsePointer && maxTouchPoints > 0) ||
    (maxTouchPoints > 0 && /Android|Mobile|Tablet/i.test(userAgent))
  );
}

export function isDocumentOverscrolling(params: {
  scrollY: number;
  layoutHeight: number;
  scrollHeight: number;
  visualOffsetTop: number;
  visualHeight: number;
}): boolean {
  const { scrollY, layoutHeight, scrollHeight, visualOffsetTop, visualHeight } = params;
  if (scrollY < -1) {
    return true;
  }

  const maxScrollY = Math.max(0, scrollHeight - layoutHeight);
  if (maxScrollY <= 0) {
    return false;
  }

  if (scrollY > maxScrollY + 1) {
    return true;
  }

  return (
    scrollY >= maxScrollY - VIEWPORT_OFFSET_DEADZONE_PX &&
    visualOffsetTop > VIEWPORT_OFFSET_DEADZONE_PX &&
    visualHeight >= layoutHeight - VIEWPORT_OFFSET_DEADZONE_PX
  );
}

export function isVirtualKeyboardTarget(target: EventTarget | null): target is HTMLElement {
  if (typeof HTMLElement === 'undefined' || !(target instanceof HTMLElement)) {
    return false;
  }

  if (typeof HTMLTextAreaElement !== 'undefined' && target instanceof HTMLTextAreaElement) {
    return !target.disabled && !target.readOnly && target.inputMode !== 'none';
  }

  if (typeof HTMLInputElement !== 'undefined' && target instanceof HTMLInputElement) {
    if (target.disabled || target.readOnly || target.inputMode === 'none') {
      return false;
    }
    return !NON_KEYBOARD_INPUT_TYPES.has((target.type || 'text').toLowerCase());
  }

  return target.isContentEditable === true;
}

export function computeMobileViewportOffsets(params: {
  viewportWidth: number;
  layoutHeight: number;
  visualHeight: number;
  visualOffsetTop: number;
  visualScale: number;
  restingHeight: number;
  hasFocusedKeyboardTarget: boolean;
  isPhoneStandalone: boolean;
  hasPendingKeyboardRecovery: boolean;
  isOverscrolling?: boolean;
}): VisualViewportOffsets {
  const {
    viewportWidth,
    layoutHeight,
    visualHeight,
    visualOffsetTop,
    visualScale,
    restingHeight,
    hasFocusedKeyboardTarget,
    isPhoneStandalone,
    hasPendingKeyboardRecovery,
    isOverscrolling = false,
  } = params;

  if (viewportWidth > MOBILE_BREAKPOINT_PX || visualScale > VIEWPORT_SCALE_THRESHOLD) {
    return { isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 };
  }

  const referenceHeight = Math.max(restingHeight, layoutHeight);
  const isKeyboardOpen =
    hasFocusedKeyboardTarget && referenceHeight - visualHeight > KEYBOARD_OPEN_HEIGHT_DELTA_PX;

  if (isKeyboardOpen) {
    return { isKeyboardOpen: true, bottomOffsetPx: 0, topOffsetPx: 0 };
  }

  if (!hasFocusedKeyboardTarget) {
    const hasStuckStandaloneLayoutHeight =
      isPhoneStandalone && restingHeight - layoutHeight > STUCK_LAYOUT_HEIGHT_DELTA_PX;
    const effectiveVisualOffsetTop =
      hasPendingKeyboardRecovery && !isOverscrolling ? visualOffsetTop : 0;
    const effectiveVisualBottom = Math.max(
      effectiveVisualOffsetTop > VIEWPORT_OFFSET_DEADZONE_PX
        ? effectiveVisualOffsetTop + visualHeight
        : 0,
      hasStuckStandaloneLayoutHeight ? restingHeight : 0,
    );
    const rawBottom =
      effectiveVisualBottom > 0 ? Math.round(effectiveVisualBottom - layoutHeight) : 0;
    const rawTop = Math.round(effectiveVisualOffsetTop);
    const bottomOffsetPx = rawBottom > VIEWPORT_OFFSET_DEADZONE_PX ? rawBottom : 0;
    const topOffsetPx = rawTop > VIEWPORT_OFFSET_DEADZONE_PX ? rawTop : 0;
    return { isKeyboardOpen: false, bottomOffsetPx, topOffsetPx };
  }

  return { isKeyboardOpen: false, bottomOffsetPx: 0, topOffsetPx: 0 };
}

@Service()
export class PwaService {
  private readonly swUpdate = inject(SwUpdate, { optional: true });
  private readonly appRef = inject(ApplicationRef, { optional: true });
  private readonly dialog = inject(MatDialog, { optional: true });
  private readonly snackBar = inject(MatSnackBar, { optional: true });
  private readonly router = inject(Router, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  private readonly standaloneMediaQuery: MediaQueryList | null =
    typeof window !== 'undefined' && typeof window.matchMedia === 'function'
      ? window.matchMedia('(display-mode: standalone)')
      : null;

  private readonly deferredPromptState = signal<BeforeInstallPromptEvent | null>(null);
  private readonly isStandaloneState = signal<boolean>(this.readStandaloneMode());
  private readonly isIosDeviceState = signal<boolean>(this.readIosDevice());
  private readonly isIosSafariState = signal<boolean>(this.readIosSafari());
  private readonly updateAvailableState = signal<boolean>(false);
  private readonly isApplyingUpdateState = signal<boolean>(false);
  private readonly isCheckingForUpdateState = signal<boolean>(false);

  private lastUpdateCheckAt = 0;
  private updateSnackBarShown = false;
  private periodicCheckTimerId: ReturnType<typeof setInterval> | null = null;
  private activeManualCheckPromise: Promise<PwaUpdateCheckOutcome> | null = null;
  private lastOrientationPortrait =
    typeof window !== 'undefined' ? window.innerHeight >= window.innerWidth : true;
  private restingViewportHeight =
    typeof window !== 'undefined'
      ? Math.max(window.innerHeight, window.visualViewport?.height ?? 0)
      : 0;
  private hadKeyboardSession = false;
  private pendingStabilizationTimers: ReturnType<typeof setTimeout>[] = [];
  private attachedVisualViewport: VisualViewport | null = null;

  readonly isStandalone = this.isStandaloneState.asReadonly();
  readonly canPromptInstall = computed(
    () => this.deferredPromptState() !== null && !this.isStandaloneState(),
  );
  readonly isIosInstallable = computed(() => this.isIosSafariState() && !this.isStandaloneState());
  readonly canShowInstallOption = computed(
    () => !this.isStandaloneState() && (this.canPromptInstall() || this.isIosInstallable()),
  );
  readonly updateAvailable = this.updateAvailableState.asReadonly();
  readonly isApplyingUpdate = this.isApplyingUpdateState.asReadonly();
  readonly isCheckingForUpdate = this.isCheckingForUpdateState.asReadonly();
  readonly canCheckForUpdate = computed(
    () =>
      this.isStandaloneState() && Boolean(this.swUpdate?.isEnabled) && !this.updateAvailableState(),
  );

  private readonly handleBeforeInstallPrompt = (event: Event): void => {
    const promptEvent = event as BeforeInstallPromptEvent;
    if (typeof promptEvent.prompt !== 'function') {
      return;
    }
    promptEvent.preventDefault();
    this.deferredPromptState.set(promptEvent);
  };

  private readonly handleAppInstalled = (): void => {
    this.deferredPromptState.set(null);
    this.isStandaloneState.set(true);
  };

  private readonly handleDisplayModeChange = (): void => {
    this.isStandaloneState.set(this.readStandaloneMode());
  };

  private readonly handleVisibilityChange = (): void => {
    if (typeof document !== 'undefined' && document.visibilityState === 'visible') {
      void this.checkForUpdate();
      this.syncVisualViewportState();
    }
  };

  private readonly handleFocusIn = (event: FocusEvent): void => {
    if (!isVirtualKeyboardTarget(event.target)) {
      return;
    }

    this.hadKeyboardSession = true;
    this.clearPendingStabilizationTimers();
    this.syncVisualViewportState(true);
  };

  private readonly handleFocusOut = (event: FocusEvent): void => {
    const movingToKeyboardTarget = isVirtualKeyboardTarget(event.relatedTarget);
    if (!movingToKeyboardTarget) {
      this.scheduleViewportStabilization();
    }
    this.syncVisualViewportState(movingToKeyboardTarget);
  };

  private readonly handleGestureZoom = (event: Event): void => {
    if (!this.shouldBlockMobileZoom()) {
      return;
    }

    if (event.cancelable) {
      event.preventDefault();
    }
  };

  private readonly handleViewportEvent = (): void => {
    this.syncVisualViewportState();
  };

  private readonly handleOrientationChange = (): void => {
    if (typeof window === 'undefined') {
      return;
    }

    this.lastOrientationPortrait = window.innerHeight >= window.innerWidth;
    this.restingViewportHeight = Math.max(window.innerHeight, window.visualViewport?.height ?? 0);
    this.syncVisualViewportState();
  };

  private readonly handlePageShow = (): void => {
    this.syncVisualViewportState();
    if (this.hadKeyboardSession || this.isIosDeviceState()) {
      this.scheduleViewportStabilization();
    }
  };

  constructor() {
    if (typeof window !== 'undefined') {
      window.addEventListener('beforeinstallprompt', this.handleBeforeInstallPrompt);
      window.addEventListener('appinstalled', this.handleAppInstalled);
      window.addEventListener('resize', this.handleViewportEvent);
      window.addEventListener('orientationchange', this.handleOrientationChange);
      window.addEventListener('pageshow', this.handlePageShow);

      if (window.visualViewport) {
        this.attachedVisualViewport = window.visualViewport;
        this.attachedVisualViewport.addEventListener('resize', this.handleViewportEvent);
        this.attachedVisualViewport.addEventListener('scroll', this.handleViewportEvent);
      }
    }

    if (this.standaloneMediaQuery) {
      this.standaloneMediaQuery.addEventListener('change', this.handleDisplayModeChange);
    }

    if (typeof document !== 'undefined') {
      document.addEventListener('visibilitychange', this.handleVisibilityChange);
      document.addEventListener('focusin', this.handleFocusIn);
      document.addEventListener('focusout', this.handleFocusOut);
      document.addEventListener('gesturestart', this.handleGestureZoom, { passive: false });
      document.addEventListener('gesturechange', this.handleGestureZoom, { passive: false });
      document.addEventListener('gestureend', this.handleGestureZoom, { passive: false });
    }

    this.initViewportStabilizationHooks();
    this.initServiceWorkerUpdates();

    this.destroyRef.onDestroy(() => {
      if (this.periodicCheckTimerId !== null) {
        clearInterval(this.periodicCheckTimerId);
        this.periodicCheckTimerId = null;
      }
      this.clearPendingStabilizationTimers();
      if (typeof window !== 'undefined') {
        window.removeEventListener('beforeinstallprompt', this.handleBeforeInstallPrompt);
        window.removeEventListener('appinstalled', this.handleAppInstalled);
        window.removeEventListener('resize', this.handleViewportEvent);
        window.removeEventListener('orientationchange', this.handleOrientationChange);
        window.removeEventListener('pageshow', this.handlePageShow);
      }
      if (this.attachedVisualViewport) {
        this.attachedVisualViewport.removeEventListener('resize', this.handleViewportEvent);
        this.attachedVisualViewport.removeEventListener('scroll', this.handleViewportEvent);
        this.attachedVisualViewport = null;
      }
      if (this.standaloneMediaQuery) {
        this.standaloneMediaQuery.removeEventListener('change', this.handleDisplayModeChange);
      }
      if (typeof document !== 'undefined') {
        document.removeEventListener('visibilitychange', this.handleVisibilityChange);
        document.removeEventListener('focusin', this.handleFocusIn);
        document.removeEventListener('focusout', this.handleFocusOut);
        document.removeEventListener('gesturestart', this.handleGestureZoom);
        document.removeEventListener('gesturechange', this.handleGestureZoom);
        document.removeEventListener('gestureend', this.handleGestureZoom);
        this.clearViewportDomState();
      }
    });
  }

  async promptInstall(): Promise<PwaInstallOutcome> {
    const promptEvent = this.deferredPromptState();
    if (promptEvent) {
      this.deferredPromptState.set(null);
      try {
        await promptEvent.prompt();
        const choice = await promptEvent.userChoice;
        if (choice.outcome === 'accepted') {
          return 'accepted';
        }
        return 'dismissed';
      } catch {
        return 'dismissed';
      }
    }

    if (this.isIosInstallable() && this.dialog) {
      const { PwaInstallDialogComponent } =
        await import('../../../features/shell/pwa-install-dialog/pwa-install-dialog.component');
      this.dialog.open(PwaInstallDialogComponent, {
        width: '440px',
        maxWidth: '95vw',
        autoFocus: false,
      });
      return 'instructions';
    }

    return 'unavailable';
  }

  async checkForUpdate(force = false): Promise<boolean> {
    if (!this.swUpdate?.isEnabled) {
      return false;
    }

    const now = Date.now();
    if (!force && now - this.lastUpdateCheckAt < UPDATE_CHECK_MIN_INTERVAL_MS) {
      return false;
    }

    this.lastUpdateCheckAt = now;
    try {
      return await this.swUpdate.checkForUpdate();
    } catch {
      return false;
    }
  }

  checkForUpdateManually(): Promise<PwaUpdateCheckOutcome> {
    if (!this.swUpdate?.isEnabled) {
      return Promise.resolve('unavailable');
    }

    if (this.updateAvailableState()) {
      this.notifyUpdateReadyIfSafe(true);
      return Promise.resolve('update-available');
    }

    if (this.activeManualCheckPromise) {
      return this.activeManualCheckPromise;
    }

    if (typeof navigator !== 'undefined' && navigator.onLine === false) {
      this.snackBar?.open("You're offline. Connect to check for updates.", 'Close', {
        duration: 4000,
      });
      return Promise.resolve('error');
    }

    this.activeManualCheckPromise = this.runManualUpdateCheck().finally(() => {
      this.activeManualCheckPromise = null;
    });
    return this.activeManualCheckPromise;
  }

  async applyUpdate(): Promise<void> {
    if (this.isApplyingUpdateState()) {
      return;
    }

    this.isApplyingUpdateState.set(true);
    try {
      if (this.swUpdate?.isEnabled) {
        await this.swUpdate.activateUpdate();
      }
    } catch {
      // Reload anyway to pick up the newest deployed bundle
    } finally {
      this.reloadPage();
    }
  }

  clearRuntimeDataCaches(): Promise<void> {
    return clearPwaRuntimeDataCaches();
  }

  async setAppBadge(count: number): Promise<void> {
    if (typeof navigator === 'undefined') {
      return;
    }

    const nav = navigator as Navigator & {
      setAppBadge?: (contents?: number) => Promise<void>;
      clearAppBadge?: () => Promise<void>;
    };

    try {
      const normalized = Number.isFinite(count) ? Math.max(0, Math.floor(count)) : 0;
      if (normalized <= 0) {
        await this.clearAppBadge();
        return;
      }

      if (typeof nav.setAppBadge === 'function') {
        await nav.setAppBadge(normalized);
      }
    } catch {
      // Badging API may be unavailable or denied in this context
    }
  }

  async clearAppBadge(): Promise<void> {
    if (typeof navigator === 'undefined') {
      return;
    }

    const nav = navigator as Navigator & {
      clearAppBadge?: () => Promise<void>;
    };

    try {
      if (typeof nav.clearAppBadge === 'function') {
        await nav.clearAppBadge();
      }
    } catch {
      // Badging API may be unavailable or denied in this context
    }
  }

  protected reloadPage(): void {
    if (typeof window !== 'undefined') {
      window.location.reload();
    }
  }

  private initServiceWorkerUpdates(): void {
    if (!this.swUpdate?.isEnabled) {
      return;
    }

    this.swUpdate.versionUpdates.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((event) => {
      if (event.type === 'VERSION_READY') {
        this.updateAvailableState.set(true);
        this.notifyUpdateReadyIfSafe();
      }
    });

    this.swUpdate.unrecoverable.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      this.updateAvailableState.set(true);
      const ref = this.snackBar?.open(
        `${APP_NAME} needs a quick reload to finish updating.`,
        'Reload',
        { duration: 0 },
      );
      ref
        ?.onAction()
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe(() => {
          this.reloadPage();
        });
    });

    this.router?.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => {
        if (this.updateAvailableState() && !this.updateSnackBarShown) {
          this.notifyUpdateReadyIfSafe();
        }
      });

    this.appRef?.isStable
      .pipe(
        first((isStable) => isStable),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => {
        this.periodicCheckTimerId = setInterval(() => {
          void this.checkForUpdate(true);
        }, PERIODIC_UPDATE_CHECK_MS);
      });
  }

  private notifyUpdateReadyIfSafe(force = false): void {
    if ((!force && this.updateSnackBarShown) || !this.snackBar) {
      return;
    }

    if (!force) {
      // Never interrupt active full-screen focus modes (e.g. Cook Mode, Board Canvas) with an update snackbar
      const currentUrl = this.router?.url ?? '';
      if (APP_PWA_SUPPRESS_UPDATE_URL_SEGMENTS.some((segment) => currentUrl.includes(segment))) {
        return;
      }
    }

    this.updateSnackBarShown = true;
    const ref = this.snackBar.open(`A new version of ${APP_NAME} is ready.`, 'Update', {
      duration: 15000,
    });
    ref
      .onAction()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        void this.applyUpdate();
      });
  }

  private async runManualUpdateCheck(): Promise<PwaUpdateCheckOutcome> {
    const swUpdate = this.swUpdate;
    if (!swUpdate?.isEnabled) {
      return 'unavailable';
    }

    this.isCheckingForUpdateState.set(true);
    let installationFailed = false;
    let timeoutId: ReturnType<typeof setTimeout> | null = null;

    const versionEventsSub = swUpdate.versionUpdates
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((event) => {
        if (event.type === 'VERSION_DETECTED') {
          this.snackBar?.open(`Update found for ${APP_NAME} — downloading...`, undefined, {
            duration: 5000,
          });
        } else if (event.type === 'VERSION_INSTALLATION_FAILED') {
          installationFailed = true;
        }
      });

    try {
      const checkPromise = (async () => {
        await this.updateServiceWorkerRegistration();
        this.lastUpdateCheckAt = Date.now();
        return swUpdate.checkForUpdate();
      })();
      checkPromise.catch(() => undefined);

      const timeoutPromise = new Promise<never>((_, reject) => {
        timeoutId = setTimeout(() => {
          reject(new Error('Update check timed out'));
        }, MANUAL_UPDATE_CHECK_TIMEOUT_MS);
      });

      const foundUpdate = await Promise.race([checkPromise, timeoutPromise]);

      if (installationFailed) {
        this.snackBar?.open(
          `Couldn't download the ${APP_NAME} update. Please try again.`,
          'Close',
          { duration: 4000 },
        );
        return 'error';
      }

      if (foundUpdate || this.updateAvailableState()) {
        this.updateAvailableState.set(true);
        if (!this.updateSnackBarShown) {
          this.notifyUpdateReadyIfSafe(true);
        }
        return 'update-available';
      }

      this.snackBar?.open(`${APP_NAME} is up to date.`, 'Close', {
        duration: 3500,
      });
      return 'up-to-date';
    } catch {
      this.snackBar?.open("Couldn't check for updates right now.", 'Close', {
        duration: 4000,
      });
      return 'error';
    } finally {
      if (timeoutId !== null) {
        clearTimeout(timeoutId);
      }
      versionEventsSub.unsubscribe();
      this.isCheckingForUpdateState.set(false);
    }
  }

  private async updateServiceWorkerRegistration(): Promise<void> {
    if (
      typeof navigator === 'undefined' ||
      !('serviceWorker' in navigator) ||
      typeof navigator.serviceWorker?.getRegistration !== 'function'
    ) {
      return;
    }

    try {
      const registration = await navigator.serviceWorker.getRegistration();
      await registration?.update();
    } catch {
      // Best-effort SW registration refresh; ngsw checkForUpdate() still runs
    }
  }

  private initViewportStabilizationHooks(): void {
    this.dialog?.afterOpened?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((dialogRef) => {
      if (typeof dialogRef?.beforeClosed !== 'function') {
        return;
      }

      dialogRef
        .beforeClosed()
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe(() => {
          this.blurActiveKeyboardTarget();
        });
    });

    this.dialog?.afterAllClosed?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => {
      if (this.hadKeyboardSession || this.isIosDeviceState()) {
        this.scheduleViewportStabilization();
      }
    });

    this.router?.events
      ?.pipe(
        filter((event) => event instanceof NavigationStart),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => {
        if (this.blurActiveKeyboardTarget()) {
          this.scheduleViewportStabilization();
        }
      });
  }

  private blurActiveKeyboardTarget(): boolean {
    if (typeof document === 'undefined') {
      return false;
    }

    const activeElement = document.activeElement;
    if (!isVirtualKeyboardTarget(activeElement)) {
      return false;
    }

    this.hadKeyboardSession = true;
    activeElement.blur();
    return true;
  }

  private scheduleViewportStabilization(): void {
    this.clearPendingStabilizationTimers();
    const lastIndex = VIEWPORT_STABILIZE_DELAYS_MS.length - 1;
    for (let i = 0; i < VIEWPORT_STABILIZE_DELAYS_MS.length; i += 1) {
      const delayMs = VIEWPORT_STABILIZE_DELAYS_MS[i];
      const isFinalPass = i === lastIndex;
      const timerId = setTimeout(() => {
        this.pendingStabilizationTimers = this.pendingStabilizationTimers.filter(
          (id) => id !== timerId,
        );
        this.runViewportStabilizationPass(isFinalPass);
      }, delayMs);
      this.pendingStabilizationTimers.push(timerId);
    }
  }

  private clearPendingStabilizationTimers(): void {
    for (const timerId of this.pendingStabilizationTimers) {
      clearTimeout(timerId);
    }
    this.pendingStabilizationTimers = [];
  }

  private runViewportStabilizationPass(isFinalPass: boolean): void {
    if (typeof window === 'undefined' || typeof document === 'undefined') {
      return;
    }

    if (isVirtualKeyboardTarget(document.activeElement)) {
      return;
    }

    const html = document.documentElement;
    if (html.classList.contains('cdk-global-scrollblock')) {
      return;
    }

    const vv = window.visualViewport;
    const visualScale = vv?.scale ?? 1;
    const layoutHeight = window.innerHeight;
    const scrollHeight = html.scrollHeight;
    const visualHeight = vv?.height ?? layoutHeight;
    const visualOffsetTop = vv?.offsetTop ?? 0;
    const isOverscrolling = isDocumentOverscrolling({
      scrollY: window.scrollY,
      layoutHeight,
      scrollHeight,
      visualOffsetTop,
      visualHeight,
    });
    const needsFlush =
      (this.isIosDeviceState() && this.hadKeyboardSession) ||
      (this.hadKeyboardSession && !isOverscrolling && Math.abs(visualOffsetTop) > 1) ||
      (this.isStandaloneState() &&
        this.restingViewportHeight - layoutHeight > STUCK_LAYOUT_HEIGHT_DELTA_PX);

    if (needsFlush && !isOverscrolling && visualScale <= VIEWPORT_SCALE_THRESHOLD) {
      const scrollX = window.scrollX;
      const maxScrollY = Math.max(0, scrollHeight - layoutHeight);
      const scrollY = maxScrollY > 0 ? Math.min(Math.max(0, window.scrollY), maxScrollY) : 0;
      const previousMinHeight = html.style.minHeight;
      html.style.minHeight = '100.1%';
      void html.offsetHeight;
      html.style.minHeight = previousMinHeight;
      if (typeof window.scrollTo === 'function') {
        window.scrollTo(scrollX, scrollY);
      }
    }

    this.syncVisualViewportState();

    if (isFinalPass && !isVirtualKeyboardTarget(document.activeElement)) {
      const currentVv = window.visualViewport;
      const currentLayoutHeight = window.innerHeight;
      const currentVisualOffsetTop = currentVv?.offsetTop ?? 0;
      const currentIsOverscrolling = isDocumentOverscrolling({
        scrollY: window.scrollY,
        layoutHeight: currentLayoutHeight,
        scrollHeight: html.scrollHeight,
        visualOffsetTop: currentVisualOffsetTop,
        visualHeight: currentVv?.height ?? currentLayoutHeight,
      });
      const isStillOffset =
        (!currentIsOverscrolling && Math.abs(currentVisualOffsetTop) > 1) ||
        (this.isPhoneStandalone() &&
          this.restingViewportHeight - currentLayoutHeight > STUCK_LAYOUT_HEIGHT_DELTA_PX);
      if (!isStillOffset) {
        this.hadKeyboardSession = false;
      }
    }
  }

  private syncVisualViewportState(focusedOverride?: boolean): void {
    if (typeof window === 'undefined' || typeof document === 'undefined') {
      return;
    }

    const html = document.documentElement;
    const vv = window.visualViewport;
    const layoutHeight = window.innerHeight;
    const viewportWidth = window.innerWidth;
    const visualHeight = vv?.height ?? layoutHeight;
    const visualOffsetTop = vv?.offsetTop ?? 0;
    const visualScale = vv?.scale ?? 1;
    const hasFocusedKeyboardTarget =
      focusedOverride ?? isVirtualKeyboardTarget(document.activeElement);

    if (hasFocusedKeyboardTarget) {
      this.hadKeyboardSession = true;
    }

    const isPortrait = layoutHeight >= viewportWidth;
    if (isPortrait !== this.lastOrientationPortrait) {
      this.lastOrientationPortrait = isPortrait;
      this.restingViewportHeight = Math.max(layoutHeight, visualHeight);
    } else if (
      !hasFocusedKeyboardTarget &&
      !html.classList.contains('cdk-global-scrollblock') &&
      visualScale <= VIEWPORT_SCALE_THRESHOLD
    ) {
      if (this.restingViewportHeight <= 0 || layoutHeight > this.restingViewportHeight) {
        this.restingViewportHeight = Math.max(layoutHeight, visualHeight);
      } else if (!this.hadKeyboardSession && Math.abs(visualHeight - layoutHeight) <= 2) {
        this.restingViewportHeight = Math.max(layoutHeight, visualHeight);
      }
    }

    const isOverscrolling = isDocumentOverscrolling({
      scrollY: window.scrollY,
      layoutHeight,
      scrollHeight: html.scrollHeight,
      visualOffsetTop,
      visualHeight,
    });

    const offsets = computeMobileViewportOffsets({
      viewportWidth,
      layoutHeight,
      visualHeight,
      visualOffsetTop,
      visualScale,
      restingHeight: this.restingViewportHeight,
      hasFocusedKeyboardTarget,
      isPhoneStandalone: this.isPhoneStandalone(),
      hasPendingKeyboardRecovery: this.hadKeyboardSession,
      isOverscrolling,
    });

    if (
      this.hadKeyboardSession &&
      !hasFocusedKeyboardTarget &&
      this.pendingStabilizationTimers.length === 0 &&
      !offsets.isKeyboardOpen &&
      offsets.bottomOffsetPx === 0 &&
      offsets.topOffsetPx === 0 &&
      Math.max(this.restingViewportHeight, layoutHeight) - visualHeight <=
        KEYBOARD_OPEN_HEIGHT_DELTA_PX
    ) {
      this.hadKeyboardSession = false;
    }

    html.classList.toggle(VIRTUAL_KEYBOARD_CLASS, offsets.isKeyboardOpen);

    if (offsets.bottomOffsetPx > 0 || offsets.topOffsetPx > 0) {
      html.setAttribute(VV_OFFSET_ATTR, 'true');
      html.style.setProperty(VV_BOTTOM_OFFSET_VAR, `${offsets.bottomOffsetPx}px`);
      html.style.setProperty(VV_TOP_OFFSET_VAR, `${offsets.topOffsetPx}px`);
    } else {
      html.removeAttribute(VV_OFFSET_ATTR);
      html.style.removeProperty(VV_BOTTOM_OFFSET_VAR);
      html.style.removeProperty(VV_TOP_OFFSET_VAR);
    }
  }

  private clearViewportDomState(): void {
    const html = document.documentElement;
    html.classList.remove(VIRTUAL_KEYBOARD_CLASS);
    html.removeAttribute(VV_OFFSET_ATTR);
    html.style.removeProperty(VV_BOTTOM_OFFSET_VAR);
    html.style.removeProperty(VV_TOP_OFFSET_VAR);
  }

  private shouldBlockMobileZoom(): boolean {
    if (typeof navigator === 'undefined') {
      return false;
    }

    const hasCoarsePointer =
      typeof window !== 'undefined' && typeof window.matchMedia === 'function'
        ? window.matchMedia('(pointer: coarse)').matches
        : false;

    return isMobileTouchDevice(
      navigator.userAgent || '',
      navigator.platform || '',
      navigator.maxTouchPoints || 0,
      hasCoarsePointer,
    );
  }

  private isPhoneStandalone(): boolean {
    if (!this.isStandaloneState() || typeof navigator === 'undefined') {
      return false;
    }

    return /iPhone|iPod/i.test(navigator.userAgent || '');
  }

  private readIosDevice(): boolean {
    if (typeof navigator === 'undefined') {
      return false;
    }

    return detectIosDevice(
      navigator.userAgent || '',
      navigator.platform || '',
      navigator.maxTouchPoints || 0,
    );
  }

  private readStandaloneMode(): boolean {
    if (typeof window === 'undefined') {
      return false;
    }

    const navStandalone = (navigator as Navigator & { standalone?: boolean }).standalone === true;
    return Boolean(this.standaloneMediaQuery?.matches || navStandalone);
  }

  private readIosSafari(): boolean {
    if (typeof navigator === 'undefined') {
      return false;
    }

    return detectIosSafari(
      navigator.userAgent || '',
      navigator.platform || '',
      navigator.maxTouchPoints || 0,
    );
  }
}

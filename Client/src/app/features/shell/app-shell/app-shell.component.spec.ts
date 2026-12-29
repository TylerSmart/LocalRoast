import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { APP_BRAND_MARK_SRC, APP_NAME } from '../../../app.branding';
import { AccountService } from '../../../core/services/account/account.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IngestionService } from '../../../core/services/ingestion/ingestion.service';
import { KitchenReferenceService } from '../../../core/services/kitchen-reference/kitchen-reference.service';
import {
  ActiveKitchenTimer,
  KitchenTimerService,
} from '../../../core/services/kitchen-timer/kitchen-timer.service';
import { LlmSettingsService } from '../../../core/services/llm-settings/llm-settings.service';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { PwaService } from '../../../core/services/pwa/pwa.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { GlobalSearchDialogComponent } from '../global-search-dialog/global-search-dialog.component';
import { AppShellComponent } from './app-shell.component';

describe('AppShellComponent', () => {
  let component: AppShellComponent;
  let fixture: ComponentFixture<AppShellComponent>;
  let mockDialog: { open: ReturnType<typeof vi.fn>; openDialogs: unknown[] };

  const mockIsBackendUnreachable = signal<boolean>(false);
  const mockIsRetryingConnection = signal<boolean>(false);
  const mockBackendRecovered$ = new Subject<boolean>();
  const mockAuthService = {
    currentUser: () => ({ id: '1', username: 'chef', email: 'chef@example.com' }),
    isAuthenticated: () => true,
    isBackendUnreachable: mockIsBackendUnreachable.asReadonly(),
    isRetryingConnection: mockIsRetryingConnection.asReadonly(),
    backendRecovered$: mockBackendRecovered$,
    retryConnectionNow: vi.fn(),
    logout: vi.fn(),
  };

  const mockAccountService = {
    openAccountSettingsDialog: vi.fn(),
  };

  const mockThemeService = {
    mode: () => 'light',
    setMode: vi.fn(),
    openThemeSettingsDialog: vi.fn(),
  };

  const mockReviewInboxCount = signal<number>(2);
  const mockIngestionService = {
    reviewInboxCount: mockReviewInboxCount,
    refreshSummary: vi.fn(),
  };

  const mockLlmSettingsService = {
    openLlmSettingsDialog: vi.fn(),
  };

  const mockCanShowInstallOption = signal<boolean>(false);
  const mockUpdateAvailable = signal<boolean>(false);
  const mockIsApplyingUpdate = signal<boolean>(false);
  const mockCanCheckForUpdate = signal<boolean>(false);
  const mockIsCheckingForUpdate = signal<boolean>(false);
  const mockPwaService = {
    canShowInstallOption: mockCanShowInstallOption.asReadonly(),
    updateAvailable: mockUpdateAvailable.asReadonly(),
    isApplyingUpdate: mockIsApplyingUpdate.asReadonly(),
    canCheckForUpdate: mockCanCheckForUpdate.asReadonly(),
    isCheckingForUpdate: mockIsCheckingForUpdate.asReadonly(),
    promptInstall: vi.fn(),
    applyUpdate: vi.fn(),
    checkForUpdateManually: vi.fn(),
  };

  const mockTimers = signal<ActiveKitchenTimer[]>([]);
  const mockKitchenTimerService = {
    timers: mockTimers,
  };

  const mockUnreadCount = signal<number>(0);
  const mockNotificationService = {
    unreadCount: mockUnreadCount.asReadonly(),
    refreshUnreadCountSafe: vi.fn(),
    syncBrowserTimeZoneSafe: vi.fn(),
    getFeed: vi.fn(() => of({ unreadCount: mockUnreadCount(), items: [] })),
    markAllRead: vi.fn(() => of(undefined)),
    markRead: vi.fn(() => of(undefined)),
  };

  const mockKitchenReferenceService = {
    openDialog: vi.fn(),
  };

  beforeEach(async () => {
    mockTimers.set([]);
    mockIsBackendUnreachable.set(false);
    mockIsRetryingConnection.set(false);
    mockCanShowInstallOption.set(false);
    mockUpdateAvailable.set(false);
    mockIsApplyingUpdate.set(false);
    mockCanCheckForUpdate.set(false);
    mockIsCheckingForUpdate.set(false);
    mockAuthService.retryConnectionNow.mockClear();
    mockIngestionService.refreshSummary.mockClear();
    mockPwaService.promptInstall.mockClear();
    mockPwaService.applyUpdate.mockClear();
    mockPwaService.checkForUpdateManually.mockClear();
    mockKitchenReferenceService.openDialog.mockClear();
    mockDialog = {
      open: vi.fn(),
      openDialogs: [],
    };

    await TestBed.configureTestingModule({
      imports: [AppShellComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: mockAuthService },
        { provide: AccountService, useValue: mockAccountService },
        { provide: NotificationService, useValue: mockNotificationService },
        { provide: ThemeService, useValue: mockThemeService },
        { provide: IngestionService, useValue: mockIngestionService },
        { provide: LlmSettingsService, useValue: mockLlmSettingsService },
        { provide: PwaService, useValue: mockPwaService },
        { provide: KitchenTimerService, useValue: mockKitchenTimerService },
        { provide: KitchenReferenceService, useValue: mockKitchenReferenceService },
        { provide: MatDialog, useValue: mockDialog },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(AppShellComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('renders branding and navigation links including Ingest', () => {
    expect(component).toBeTruthy();
    expect(mockIngestionService.refreshSummary).toHaveBeenCalled();

    const text = fixture.nativeElement.textContent;
    expect(text).toContain(APP_NAME);
    const brandSvg = fixture.nativeElement.querySelector(
      '.brand-badge svg.brand-mark-svg',
    ) as SVGElement | null;
    expect(brandSvg).toBeTruthy();
    expect(APP_BRAND_MARK_SRC).toBeTruthy();
    expect(text).toContain('Cookbook');
    expect(text).toContain('Meal Plan');
    expect(text).toContain('Shop');
    expect(text).toContain('Ingest');
    expect(text).toContain('Matcher');
    expect(text).toContain('Food Catalog');

    const mobileTabs = Array.from(
      fixture.nativeElement.querySelectorAll('nav.mobile-bottom-nav .mobile-tab'),
    ) as HTMLElement[];
    expect(mobileTabs.length).toBe(4);
    expect(mobileTabs.map((t) => t.getAttribute('aria-label'))).toEqual([
      'Cookbook',
      'Meal Plan',
      'Shop',
      'Ingest',
    ]);
  });

  it('renders review inbox count badge when count > 0', () => {
    const desktopBadgeHost = fixture.nativeElement.querySelector(
      'nav.desktop-nav .inbox-badge-icon',
    ) as HTMLElement | null;
    expect(desktopBadgeHost).toBeTruthy();
    expect(desktopBadgeHost?.classList.contains('mat-badge-hidden')).toBe(false);
    const desktopBadge = desktopBadgeHost?.querySelector('.mat-badge-content');
    expect(desktopBadge).toBeTruthy();
    expect(desktopBadge?.textContent?.trim()).toBe('2');

    const mobileBadgeHost = fixture.nativeElement.querySelector(
      'nav.mobile-bottom-nav mat-icon.mat-badge',
    ) as HTMLElement | null;
    expect(mobileBadgeHost).toBeTruthy();
    expect(mobileBadgeHost?.classList.contains('mat-badge-hidden')).toBe(false);
    const mobileBadge = mobileBadgeHost?.querySelector('.mat-badge-content');
    expect(mobileBadge).toBeTruthy();
    expect(mobileBadge?.textContent?.trim()).toBe('2');
  });

  it('opens and toggles search dialog on openGlobalSearch() with single circular button', () => {
    const searchBtns = fixture.nativeElement.querySelectorAll('[data-testid="global-search-btn"]');
    expect(searchBtns.length).toBe(1);
    expect((searchBtns[0] as HTMLElement).hasAttribute('mat-icon-button')).toBe(true);

    const mockClose = vi.fn();
    mockDialog.open.mockReturnValue({ close: mockClose });

    component.openGlobalSearch();
    expect(mockDialog.open).toHaveBeenCalledTimes(1);
    const config = mockDialog.open.mock.calls[0]?.[1];
    expect(config?.width).toBe('620px');
    expect(config?.autoFocus).toBe(false);

    mockDialog.openDialogs.push({
      componentInstance: Object.create(GlobalSearchDialogComponent.prototype),
      close: mockClose,
    });

    component.openGlobalSearch();
    expect(mockDialog.open).toHaveBeenCalledTimes(1);
    expect(mockClose).toHaveBeenCalledTimes(1);
  });

  it('handles Ctrl+K shortcut to open search', () => {
    const event = new KeyboardEvent('keydown', { key: 'k', ctrlKey: true });
    vi.spyOn(event, 'preventDefault');

    component.onGlobalKeydown(event);
    expect(event.preventDefault).toHaveBeenCalled();
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('calls authService.logout on onLogout', () => {
    component.onLogout();
    expect(mockAuthService.logout).toHaveBeenCalled();
  });

  it('renders active timer nav pill when timers exist and hides when empty', () => {
    // When no timers
    let pill = fixture.nativeElement.querySelector('.active-timer-nav-pill');
    expect(pill).toBeNull();

    // When timer is active
    mockTimers.set([
      {
        id: 'timer-1',
        recipeId: 'rec-123',
        recipeTitle: 'Carnitas',
        stepNumber: 2,
        label: 'Sear Pork',
        totalDurationSeconds: 300,
        remainingSeconds: 125,
        state: 'running',
        endsAtMs: Date.now() + 125000,
      },
    ]);
    fixture.detectChanges();

    pill = fixture.nativeElement.querySelector('.active-timer-nav-pill');
    expect(pill).toBeTruthy();
    expect(pill.textContent).toContain('02:05');
    expect(pill.textContent).toContain('Sear Pork');
    expect(pill.getAttribute('href')).toBe('/recipes/rec-123/cook');
  });

  it('shows reconnection banner when backend is unreachable and retries on button click', () => {
    expect(fixture.nativeElement.querySelector('[data-testid="connection-banner"]')).toBeNull();

    mockIsBackendUnreachable.set(true);
    fixture.detectChanges();

    const banner = fixture.nativeElement.querySelector('[data-testid="connection-banner"]');
    expect(banner).toBeTruthy();
    expect(banner.textContent).toContain("you're still signed in");

    const retryBtn = banner.querySelector('button') as HTMLButtonElement;
    retryBtn.click();
    expect(mockAuthService.retryConnectionNow).toHaveBeenCalledTimes(1);
  });

  it('renders account menu trigger as a mat-icon-button matching the theme switcher', () => {
    const accountBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement | null;
    expect(accountBtn).toBeTruthy();
    expect(accountBtn?.hasAttribute('mat-icon-button')).toBe(true);
    expect(accountBtn?.querySelector('mat-icon')?.textContent?.trim()).toBe('account_circle');
    expect(accountBtn?.querySelector('.user-name')?.textContent?.trim()).toBe('chef');
  });

  it('refreshes ingestion summary when backend recovers', () => {
    mockIngestionService.refreshSummary.mockClear();

    mockBackendRecovered$.next(false);

    expect(mockIngestionService.refreshSummary).toHaveBeenCalledTimes(1);
  });

  it('shows Install and Update actions in user menu when PWA service exposes them', () => {
    mockCanShowInstallOption.set(true);
    mockUpdateAvailable.set(true);
    fixture.detectChanges();

    const userMenuBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement;
    userMenuBtn.click();
    fixture.detectChanges();

    const installBtn = document.querySelector(
      '[data-testid="pwa-install-menu-item"]',
    ) as HTMLButtonElement | null;
    const updateBtn = document.querySelector(
      '[data-testid="pwa-update-menu-item"]',
    ) as HTMLButtonElement | null;

    expect(installBtn?.textContent).toContain(`Install ${APP_NAME}`);
    expect(updateBtn?.textContent).toContain('Update App');

    installBtn?.click();
    expect(mockPwaService.promptInstall).toHaveBeenCalledTimes(1);

    userMenuBtn.click();
    fixture.detectChanges();
    const updateBtnAgain = document.querySelector(
      '[data-testid="pwa-update-menu-item"]',
    ) as HTMLButtonElement | null;
    updateBtnAgain?.click();
    expect(mockPwaService.applyUpdate).toHaveBeenCalledTimes(1);
  });

  it('shows Check for Updates in user menu when installed without an update and swaps to Update App when ready', () => {
    mockCanCheckForUpdate.set(true);
    mockUpdateAvailable.set(false);
    fixture.detectChanges();

    const userMenuBtn = fixture.nativeElement.querySelector(
      'button.user-profile-btn',
    ) as HTMLButtonElement;
    userMenuBtn.click();
    fixture.detectChanges();

    const checkBtn = document.querySelector(
      '[data-testid="pwa-check-update-menu-item"]',
    ) as HTMLButtonElement | null;
    expect(checkBtn).toBeTruthy();
    expect(checkBtn?.disabled).toBe(false);
    expect(checkBtn?.textContent).toContain('Check for Updates');
    expect(document.querySelector('[data-testid="pwa-update-menu-item"]')).toBeNull();

    checkBtn?.click();
    expect(mockPwaService.checkForUpdateManually).toHaveBeenCalledTimes(1);

    mockIsCheckingForUpdate.set(true);
    fixture.detectChanges();
    userMenuBtn.click();
    fixture.detectChanges();

    const checkingBtn = document.querySelector(
      '[data-testid="pwa-check-update-menu-item"]',
    ) as HTMLButtonElement | null;
    expect(checkingBtn?.disabled).toBe(true);
    expect(checkingBtn?.textContent).toContain('Checking for Updates...');

    (document.querySelector('.cdk-overlay-backdrop') as HTMLElement | null)?.click();
    fixture.detectChanges();

    mockUpdateAvailable.set(true);
    fixture.detectChanges();
    userMenuBtn.click();
    fixture.detectChanges();

    expect(document.querySelector('[data-testid="pwa-check-update-menu-item"]')).toBeNull();
    expect(document.querySelector('[data-testid="pwa-update-menu-item"]')).toBeTruthy();
  });

  it('opens Kitchen Reference from top bar button and opens Ratios tab for standalone utility timers', () => {
    const refBtn = fixture.nativeElement.querySelector(
      '[data-testid="kitchen-reference-btn"]',
    ) as HTMLButtonElement;
    expect(refBtn).toBeTruthy();
    refBtn.click();
    expect(mockKitchenReferenceService.openDialog).toHaveBeenCalledTimes(1);

    mockTimers.set([
      {
        id: 'timer-util',
        recipeId: '',
        recipeTitle: 'Kitchen Utility',
        stepNumber: null,
        label: 'Soft Boiled Egg',
        totalDurationSeconds: 360,
        remainingSeconds: 300,
        state: 'running',
        endsAtMs: Date.now() + 300000,
      },
    ]);
    fixture.detectChanges();

    const pillBtn = fixture.nativeElement.querySelector(
      'button.active-timer-nav-pill',
    ) as HTMLButtonElement;
    expect(pillBtn).toBeTruthy();
    expect(pillBtn.textContent).toContain('05:00');
    pillBtn.click();
    expect(mockKitchenReferenceService.openDialog).toHaveBeenCalledWith({ tab: 'ratios' });
  });

  it('prioritizes completed timers in top-bar pill and displays +MM:SS overtime count-up', () => {
    mockTimers.set([
      {
        id: 'timer-running',
        recipeId: 'rec-1',
        recipeTitle: 'Pasta',
        stepNumber: 1,
        label: 'Boil Water',
        totalDurationSeconds: 600,
        remainingSeconds: 420,
        state: 'running',
        endsAtMs: Date.now() + 420000,
      },
      {
        id: 'timer-done',
        recipeId: '',
        recipeTitle: 'Kitchen Utility',
        stepNumber: null,
        label: 'Jammy Egg',
        totalDurationSeconds: 420,
        remainingSeconds: 0,
        overtimeSeconds: 14,
        completedAtMs: Date.now() - 14000,
        state: 'completed',
        endsAtMs: null,
      },
    ]);
    fixture.detectChanges();

    const pillBtn = fixture.nativeElement.querySelector(
      '.active-timer-nav-pill.is-completed',
    ) as HTMLElement;
    expect(pillBtn).toBeTruthy();
    expect(pillBtn.textContent).toContain('+00:14');
    expect(pillBtn.textContent).toContain('Jammy Egg');
  });
});

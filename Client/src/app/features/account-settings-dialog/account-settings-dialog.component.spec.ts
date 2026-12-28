import { HttpHeaders, HttpResponse } from '@angular/common/http';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { AccountDto, BackfillRecipeTimesResultDto } from '../../core/models/account.models';
import { AuthResponse } from '../../core/models/auth.models';
import { AccountService } from '../../core/services/account/account.service';
import { AuthService } from '../../core/services/auth/auth.service';
import { NotificationService } from '../../core/services/notification/notification.service';
import { PersonalAccessTokenService } from '../../core/services/personal-access-token/personal-access-token.service';
import { PushNotificationService } from '../../core/services/push-notification/push-notification.service';
import { PwaService } from '../../core/services/pwa/pwa.service';
import { UserInviteService } from '../../core/services/user-invite/user-invite.service';
import { UserManagementService } from '../../core/services/user-management/user-management.service';
import {
  AccountSettingsDialogComponent,
  AccountSettingsDialogData,
} from './account-settings-dialog.component';

describe('AccountSettingsDialogComponent', () => {
  let component: AccountSettingsDialogComponent;
  let fixture: ComponentFixture<AccountSettingsDialogComponent>;

  let mockAccountService: {
    getAccount: ReturnType<typeof vi.fn>;
    updateProfile: ReturnType<typeof vi.fn>;
    changePassword: ReturnType<typeof vi.fn>;
    exportBackup: ReturnType<typeof vi.fn>;
    importBackup: ReturnType<typeof vi.fn>;
    backfillRecipeTimes: ReturnType<typeof vi.fn>;
    getScheduledBackups: ReturnType<typeof vi.fn>;
    runScheduledBackupNow: ReturnType<typeof vi.fn>;
  };

  let mockAuthService: {
    currentUser: ReturnType<typeof vi.fn>;
    setSession: ReturnType<typeof vi.fn>;
  };

  let mockTokenService: {
    getTokens: ReturnType<typeof vi.fn>;
    createToken: ReturnType<typeof vi.fn>;
    revokeToken: ReturnType<typeof vi.fn>;
    deleteToken: ReturnType<typeof vi.fn>;
  };

  let mockInviteService: {
    getInvites: ReturnType<typeof vi.fn>;
    createInvite: ReturnType<typeof vi.fn>;
    revokeInvite: ReturnType<typeof vi.fn>;
    deleteInvite: ReturnType<typeof vi.fn>;
  };

  let mockUserManagementService: {
    getOverview: ReturnType<typeof vi.fn>;
    updateUserRole: ReturnType<typeof vi.fn>;
    deleteUser: ReturnType<typeof vi.fn>;
  };

  let mockSnackBar: {
    open: ReturnType<typeof vi.fn>;
  };

  let mockDialogRef: {
    close: ReturnType<typeof vi.fn>;
  };

  let mockDialog: {
    open: ReturnType<typeof vi.fn>;
  };

  let mockRouter: {
    navigate: ReturnType<typeof vi.fn>;
  };

  let dialogData: AccountSettingsDialogData | null = null;

  const defaultAccount: AccountDto = {
    id: 'u-1',
    email: 'alice@example.com',
    username: 'alice',
    hasPassword: true,
    externalProvider: null,
  };

  beforeEach(async () => {
    dialogData = null;
    mockAccountService = {
      getAccount: vi.fn().mockReturnValue(of(defaultAccount)),
      updateProfile: vi.fn(),
      changePassword: vi.fn(),
      exportBackup: vi.fn(),
      importBackup: vi.fn(),
      backfillRecipeTimes: vi.fn(),
      getScheduledBackups: vi.fn().mockReturnValue(
        of({
          enabled: true,
          intervalHours: 24,
          retentionCount: 7,
          includeMedia: false,
          directoryPath: '/data/backups',
          backups: [],
        }),
      ),
      runScheduledBackupNow: vi.fn(),
    };

    mockAuthService = {
      currentUser: vi.fn().mockReturnValue({
        id: 'u-1',
        email: 'alice@example.com',
        username: 'alice',
      }),
      setSession: vi.fn(),
    };

    mockTokenService = {
      getTokens: vi.fn().mockReturnValue(of([])),
      createToken: vi.fn(),
      revokeToken: vi.fn(),
      deleteToken: vi.fn(),
    };

    mockInviteService = {
      getInvites: vi.fn().mockReturnValue(of([])),
      createInvite: vi.fn(),
      revokeInvite: vi.fn(),
      deleteInvite: vi.fn(),
    };

    mockUserManagementService = {
      getOverview: vi.fn().mockReturnValue(
        of({
          users: [],
          availableRoles: [
            { name: 'User', displayName: 'User', description: 'Standard access', isAdmin: false },
            { name: 'Admin', displayName: 'Admin', description: 'Admin access', isAdmin: true },
          ],
        }),
      ),
      updateUserRole: vi.fn(),
      deleteUser: vi.fn(),
    };

    mockSnackBar = {
      open: vi.fn(),
    };

    mockDialogRef = {
      close: vi.fn(),
    };

    mockDialog = {
      open: vi.fn().mockReturnValue({
        afterClosed: () => of({ success: false }),
      }),
    };

    mockRouter = {
      navigate: vi.fn().mockReturnValue(Promise.resolve(true)),
    };

    await TestBed.configureTestingModule({
      imports: [AccountSettingsDialogComponent],
      providers: [
        provideAnimationsAsync(),
        { provide: AccountService, useValue: mockAccountService },
        { provide: AuthService, useValue: mockAuthService },
        { provide: PersonalAccessTokenService, useValue: mockTokenService },
        {
          provide: PushNotificationService,
          useValue: {
            isSupported: () => true,
            isServiceWorkerEnabled: () => false,
            permission: () => 'default',
            isServerEnabled: () => true,
            vapidPublicKey: () => '',
            subscriptions: () => [],
            currentEndpointHash: () => null,
            currentDeviceSubscription: () => null,
            isCurrentDeviceSubscribed: () => false,
            isLoading: () => false,
            isBusy: () => false,
            errorMessage: () => null,
            loadState: vi.fn().mockResolvedValue(undefined),
          },
        },
        {
          provide: NotificationService,
          useValue: {
            unreadCount: () => 0,
            refreshUnreadCountSafe: vi.fn(),
            getPreferences: vi.fn(() =>
              of({
                notifyOnGeneral: true,
                notifyOnRecipeImported: true,
                notifyOnRecipeReviewNeeded: true,
                notifyOnRecipeImportFailed: true,
                notifyOnSystem: true,
                notifyOnPrepReminder: false,
                prepReminderLocalHour: 18,
                enableWebPush: true,
                quietHoursStartUtc: null,
                quietHoursEndUtc: null,
                timeZoneId: 'America/Denver',
              }),
            ),
            updatePreferences: vi.fn((req) => of(req)),
          },
        },
        {
          provide: PwaService,
          useValue: {
            isIosInstallable: () => false,
            promptInstall: vi.fn(),
          },
        },
        { provide: UserInviteService, useValue: mockInviteService },
        { provide: UserManagementService, useValue: mockUserManagementService },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MatDialog, useValue: mockDialog },
        { provide: Router, useValue: mockRouter },
        { provide: MAT_DIALOG_DATA, useFactory: () => dialogData },
      ],
    }).compileComponents();
  });

  function createComponent(): void {
    fixture = TestBed.createComponent(AccountSettingsDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  }

  it('loads account details and populates profile form with default profile tab selected', () => {
    createComponent();

    expect(mockAccountService.getAccount).toHaveBeenCalledTimes(1);
    expect(component.profileForm.getRawValue().username).toBe('alice');
    expect(component.profileForm.getRawValue().email).toBe('alice@example.com');
    expect(component['requiresPasswordForEmail']()).toBe(false);
    expect(component['selectedTabIndex']()).toBe(0);
  });

  it('initializes on tokens tab when MAT_DIALOG_DATA specifies tokens', () => {
    dialogData = { initialTab: 'tokens' };
    createComponent();

    expect(component['selectedTabIndex']()).toBe(2);
  });

  it('initializes on password tab when MAT_DIALOG_DATA specifies password', () => {
    dialogData = { initialTab: 'password' };
    createComponent();

    expect(component['selectedTabIndex']()).toBe(1);
  });

  it('initializes on data tab when MAT_DIALOG_DATA specifies data', () => {
    dialogData = { initialTab: 'data' };
    createComponent();

    expect(component['selectedTabIndex']()).toBe(4);
  });

  it('opens reset app data dialog when requested', () => {
    mockDialog.open.mockReturnValue({
      afterClosed: () => of({ success: false }),
    });

    createComponent();
    component.openResetAppDataDialog();

    expect(mockDialog.open).toHaveBeenCalledTimes(1);
  });

  it('updates username without requiring current password and refreshes session', () => {
    const authRes: AuthResponse = {
      token: 'jwt-updated',
      id: 'u-1',
      email: 'alice@example.com',
      username: 'alice_new',
      expiresAt: '2026-10-27T00:00:00Z',
    };
    mockAccountService.updateProfile.mockReturnValue(of(authRes));

    createComponent();
    component.profileForm.controls.username.setValue('alice_new');
    component.saveProfile();

    expect(mockAccountService.updateProfile).toHaveBeenCalledWith({
      username: 'alice_new',
      email: 'alice@example.com',
      currentPassword: null,
    });
    expect(mockAuthService.setSession).toHaveBeenCalledWith(authRes);
    expect(mockSnackBar.open).toHaveBeenCalled();
  });

  it('requires current password when changing email for password-backed account', () => {
    createComponent();
    component.profileForm.controls.email.setValue('new@example.com');
    expect(component['requiresPasswordForEmail']()).toBe(true);

    component.saveProfile();
    expect(mockAccountService.updateProfile).not.toHaveBeenCalled();
    expect(component['profileError']()).toContain('current password');
  });

  it('disables email field and allows setting initial password for external-only account', () => {
    mockAccountService.getAccount.mockReturnValue(
      of({
        id: 'u-2',
        email: 'sso@example.com',
        username: 'ssouser',
        hasPassword: false,
        externalProvider: 'oidc',
      } satisfies AccountDto),
    );
    const authRes: AuthResponse = {
      token: 'jwt-sso-pw',
      id: 'u-2',
      email: 'sso@example.com',
      username: 'ssouser',
      expiresAt: '2026-10-27T00:00:00Z',
    };
    mockAccountService.changePassword.mockReturnValue(of(authRes));

    createComponent();

    expect(component['hasPassword']()).toBe(false);
    expect(component.profileForm.controls.email.disabled).toBe(true);

    component.passwordForm.patchValue({
      newPassword: 'InitialPassword123!',
      confirmPassword: 'InitialPassword123!',
    });
    component.savePassword();

    expect(mockAccountService.changePassword).toHaveBeenCalledWith({
      currentPassword: null,
      newPassword: 'InitialPassword123!',
    });
    expect(mockAuthService.setSession).toHaveBeenCalledWith(authRes);
    expect(component['hasPassword']()).toBe(true);
    expect(component.profileForm.controls.email.enabled).toBe(true);
  });

  it('displays server ProblemDetails error message when password update fails', () => {
    mockAccountService.changePassword.mockReturnValue(
      throwError(() => ({
        error: { detail: 'The current password you entered is incorrect.' },
      })),
    );

    createComponent();
    component.passwordForm.patchValue({
      currentPassword: 'Wrong!',
      newPassword: 'NewPassword123!',
      confirmPassword: 'NewPassword123!',
    });
    component.savePassword();

    expect(component['passwordError']()).toBe('The current password you entered is incorrect.');
  });

  it('marks confirm password field invalid via custom error state matcher when passwords mismatch', () => {
    createComponent();
    component.passwordForm.patchValue({
      newPassword: 'NewPassword123!',
      confirmPassword: 'DifferentPassword456!',
    });
    const confirmControl = component.passwordForm.controls.confirmPassword;
    confirmControl.markAsTouched();

    expect(component['confirmPasswordErrorMatcher'].isErrorState(confirmControl, null)).toBe(true);

    confirmControl.setValue('NewPassword123!');
    expect(component['confirmPasswordErrorMatcher'].isErrorState(confirmControl, null)).toBe(false);
  });

  it('downloads backup zip archive when exportBackup is invoked', () => {
    const mockResponse = new HttpResponse({
      body: new Blob(['zip'], { type: 'application/zip' }),
      headers: new HttpHeaders({
        'Content-Disposition': 'attachment; filename="localroast-backup-2026.zip"',
      }),
    });
    mockAccountService.exportBackup.mockReturnValue(of(mockResponse));

    createComponent();
    const downloadSpy = vi
      .spyOn(component as unknown as { triggerBlobDownload: () => void }, 'triggerBlobDownload')
      .mockImplementation(() => undefined);

    component.exportBackup();

    expect(mockAccountService.exportBackup).toHaveBeenCalledWith(true);
    expect(downloadSpy).toHaveBeenCalledWith(expect.any(Blob), 'localroast-backup-2026.zip');
    expect(mockSnackBar.open).toHaveBeenCalledWith('Backup archive downloaded.', 'Close', {
      duration: 4000,
    });
  });

  it('opens ImportAppDataDialogComponent and reloads on successful restore', async () => {
    mockDialog.open.mockReturnValue({
      afterClosed: () =>
        of({
          success: true,
          result: {
            importedRecipesCount: 10,
            importedFoodItemsCount: 25,
            importedTagsCount: 15,
            importedCollectionsCount: 2,
            importedMealPlansCount: 1,
            importedShoppingListsCount: 1,
            importedIngestionJobsCount: 3,
            importedCookLogsCount: 2,
            importedMediaFilesCount: 6,
            importedAt: '2026-11-22T20:00:00Z',
          },
        }),
    });
    mockRouter.navigate.mockResolvedValue(true);

    createComponent();
    const reloadSpy = vi
      .spyOn(component as unknown as { reloadWindow: () => void }, 'reloadWindow')
      .mockImplementation(() => undefined);

    component.openImportAppDataDialog();

    expect(mockDialog.open).toHaveBeenCalledWith(
      expect.anything(),
      expect.objectContaining({
        width: '560px',
        disableClose: true,
      }),
    );
    expect(mockDialogRef.close).toHaveBeenCalled();
    expect(mockRouter.navigate).toHaveBeenCalledWith(['/recipes']);
    await vi.waitFor(() => {
      expect(reloadSpy).toHaveBeenCalled();
    });
  });

  it('initializes on notifications tab when MAT_DIALOG_DATA specifies notifications', () => {
    dialogData = { initialTab: 'notifications' };
    createComponent();

    expect(component['selectedTabIndex']()).toBe(3);
  });

  it('hides Users and Data Management tabs when user is not admin', () => {
    createComponent();
    expect(component['isAdmin']()).toBe(false);
    expect(fixture.nativeElement.querySelector('app-users-management-panel')).toBeNull();
  });

  it('shows Users tab and selects it when user isAdmin and initialTab is users', () => {
    mockAccountService.getAccount.mockReturnValue(
      of({ ...defaultAccount, isAdmin: true, role: 'Admin' } satisfies AccountDto),
    );
    dialogData = { initialTab: 'users' };
    createComponent();

    expect(component['isAdmin']()).toBe(true);
    expect(component['selectedTabIndex']()).toBe(5);
    expect(fixture.nativeElement.querySelector('app-users-management-panel')).toBeTruthy();
  });

  it('runs backfillRecipeTimes in Data Management tab and displays summary banner', () => {
    mockAccountService.getAccount.mockReturnValue(
      of({ ...defaultAccount, isAdmin: true, role: 'Admin' } satisfies AccountDto),
    );
    const backfillResult: BackfillRecipeTimesResultDto = {
      scannedCount: 25,
      updatedCount: 12,
      skippedAlreadyTimedCount: 8,
      skippedNoTimersCount: 5,
    };
    mockAccountService.backfillRecipeTimes.mockReturnValue(of(backfillResult));
    dialogData = { initialTab: 'data' };
    createComponent();

    const el = fixture.nativeElement as HTMLElement;
    const btn = el.querySelector('[data-testid="backfill-recipe-times-btn"]') as HTMLButtonElement;
    expect(btn).toBeTruthy();
    btn.click();
    fixture.detectChanges();

    expect(mockAccountService.backfillRecipeTimes).toHaveBeenCalledTimes(1);
    const summary = el.querySelector('[data-testid="backfill-times-summary"]') as HTMLElement;
    expect(summary?.textContent).toContain('Updated 12 of 25 recipes');
    expect(mockSnackBar.open).toHaveBeenCalledWith('Backfilled times for 12 recipe(s).', 'Close', {
      duration: 4000,
    });
  });

  it('creates an on-demand scheduled backup snapshot and refreshes the list', () => {
    const snapshot = {
      fileName: 'localroast-auto-20261228.zip',
      sizeBytes: 4096,
      createdAtUtc: '2026-12-28T05:00:00Z',
    };
    mockAccountService.getAccount.mockReturnValue(
      of({ ...defaultAccount, isAdmin: true, role: 'Admin' } satisfies AccountDto),
    );
    mockAccountService.runScheduledBackupNow.mockReturnValue(of(snapshot));
    mockAccountService.getScheduledBackups
      .mockReturnValueOnce(
        of({
          enabled: true,
          intervalHours: 24,
          retentionCount: 7,
          includeMedia: false,
          directoryPath: '/data/backups',
          backups: [],
        }),
      )
      .mockReturnValueOnce(
        of({
          enabled: true,
          intervalHours: 24,
          retentionCount: 7,
          includeMedia: false,
          directoryPath: '/data/backups',
          backups: [snapshot],
        }),
      );
    dialogData = { initialTab: 'data' };
    createComponent();

    const btn = (fixture.nativeElement as HTMLElement).querySelector(
      '[data-testid="run-scheduled-backup-btn"]',
    ) as HTMLButtonElement;
    expect(btn).toBeTruthy();
    btn.click();
    fixture.detectChanges();

    expect(mockAccountService.runScheduledBackupNow).toHaveBeenCalledTimes(1);
    expect(mockAccountService.getScheduledBackups).toHaveBeenCalledTimes(2);
    expect(
      (fixture.nativeElement as HTMLElement).querySelector(
        '[data-testid="scheduled-backups-panel"]',
      )?.textContent,
    ).toContain(snapshot.fileName);
  });
});

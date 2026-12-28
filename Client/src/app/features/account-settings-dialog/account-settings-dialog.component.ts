import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormBuilder,
  FormControl,
  FormGroupDirective,
  NgForm,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { ErrorStateMatcher } from '@angular/material/core';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { Router } from '@angular/router';
import { AccountDto, ScheduledBackupStatusDto } from '../../core/models/account.models';
import { AccountService, AccountSettingsTab } from '../../core/services/account/account.service';
import { AuthService } from '../../core/services/auth/auth.service';
import { PersonalAccessTokensPanelComponent } from '../mcp-tokens/personal-access-tokens-panel/personal-access-tokens-panel.component';
import {
  ImportAppDataDialogComponent,
  ImportAppDataDialogResult,
} from './import-app-data-dialog/import-app-data-dialog.component';
import { NotificationPreferencesPanelComponent } from '../notifications/notification-preferences-panel/notification-preferences-panel.component';
import { PushNotificationsPanelComponent } from '../push-notifications/push-notifications-panel/push-notifications-panel.component';
import {
  ResetAppDataDialogComponent,
  ResetAppDataDialogResult,
} from './reset-app-data-dialog/reset-app-data-dialog.component';
import { UsersManagementPanelComponent } from '../users-management/users-management-panel/users-management-panel.component';

export interface AccountSettingsDialogData {
  initialTab?: AccountSettingsTab;
}

function passwordsMatchValidator(group: AbstractControl): ValidationErrors | null {
  const newPassword = group.get('newPassword')?.value as string | undefined;
  const confirmPassword = group.get('confirmPassword')?.value as string | undefined;
  if (newPassword && confirmPassword && newPassword !== confirmPassword) {
    return { passwordMismatch: true };
  }
  return null;
}

class ConfirmPasswordErrorStateMatcher implements ErrorStateMatcher {
  isErrorState(control: FormControl | null, form: FormGroupDirective | NgForm | null): boolean {
    if (!control) {
      return false;
    }
    const isInteracted = Boolean(control.touched || control.dirty || form?.submitted);
    const hasMismatch = Boolean(control.parent?.hasError('passwordMismatch'));
    return isInteracted && (control.invalid || hasMismatch);
  }
}

@Component({
  selector: 'app-account-settings-dialog',
  imports: [
    DatePipe,
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatTabsModule,
    MatProgressSpinnerModule,
    PersonalAccessTokensPanelComponent,
    NotificationPreferencesPanelComponent,
    PushNotificationsPanelComponent,
    UsersManagementPanelComponent,
  ],
  templateUrl: './account-settings-dialog.component.html',
  styleUrl: './account-settings-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccountSettingsDialogComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly accountService = inject(AccountService);
  private readonly authService = inject(AuthService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<AccountSettingsDialogComponent>);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly dialogData = inject<AccountSettingsDialogData | null>(MAT_DIALOG_DATA, {
    optional: true,
  });

  protected readonly confirmPasswordErrorMatcher = new ConfirmPasswordErrorStateMatcher();
  private readonly passwordFormDir = viewChild<FormGroupDirective>('passwordFormDir');

  protected readonly selectedTabIndex = signal<number>(
    this.getInitialTabIndex(this.dialogData?.initialTab),
  );

  protected readonly account = signal<AccountDto | null>(null);
  protected readonly isLoadingAccount = signal<boolean>(true);
  protected readonly loadError = signal<string | null>(null);

  protected readonly isSavingProfile = signal<boolean>(false);
  protected readonly profileError = signal<string | null>(null);

  protected readonly isSavingPassword = signal<boolean>(false);
  protected readonly passwordError = signal<string | null>(null);

  protected readonly includeMediaInBackup = signal<boolean>(true);
  protected readonly isExportingBackup = signal<boolean>(false);
  protected readonly backupError = signal<string | null>(null);
  protected readonly scheduledBackups = signal<ScheduledBackupStatusDto | null>(null);
  protected readonly isLoadingScheduledBackups = signal<boolean>(false);
  protected readonly isRunningScheduledBackup = signal<boolean>(false);
  protected readonly scheduledBackupMessage = signal<string | null>(null);
  protected readonly isBackfillingTimes = signal<boolean>(false);
  protected readonly backfillSummary = signal<string | null>(null);

  protected readonly hideProfilePassword = signal<boolean>(true);
  protected readonly hideCurrentPassword = signal<boolean>(true);
  protected readonly hideNewPassword = signal<boolean>(true);
  protected readonly hideConfirmPassword = signal<boolean>(true);

  private readonly enteredUsername = signal<string>('');
  private readonly enteredEmail = signal<string>('');

  protected readonly hasPassword = computed<boolean>(() => this.account()?.hasPassword ?? true);

  protected readonly isAdmin = computed<boolean>(() =>
    Boolean(this.account()?.isAdmin ?? this.authService.currentUser()?.isAdmin),
  );

  protected readonly externalProvider = computed<string | null>(
    () => this.account()?.externalProvider ?? null,
  );

  protected readonly requiresPasswordForEmail = computed<boolean>(() => {
    if (!this.hasPassword()) {
      return false;
    }
    const baselineEmail = (this.account()?.email ?? this.authService.currentUser()?.email ?? '')
      .trim()
      .toLowerCase();
    const candidateEmail = this.enteredEmail().trim().toLowerCase();
    return candidateEmail.length > 0 && candidateEmail !== baselineEmail;
  });

  protected readonly hasProfileChanges = computed<boolean>(() => {
    const baselineUsername = (
      this.account()?.username ??
      this.authService.currentUser()?.username ??
      ''
    ).trim();
    const baselineEmail = (this.account()?.email ?? this.authService.currentUser()?.email ?? '')
      .trim()
      .toLowerCase();

    const nextUsername = this.enteredUsername().trim();
    const nextEmail = this.enteredEmail().trim().toLowerCase();

    return nextUsername !== baselineUsername || (this.hasPassword() && nextEmail !== baselineEmail);
  });

  readonly profileForm = this.fb.nonNullable.group({
    username: ['', [Validators.required, Validators.minLength(3), Validators.maxLength(100)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    currentPassword: ['', [Validators.maxLength(100)]],
  });

  readonly passwordForm = this.fb.nonNullable.group(
    {
      currentPassword: ['', [Validators.maxLength(100)]],
      newPassword: ['', [Validators.required, Validators.minLength(6), Validators.maxLength(100)]],
      confirmPassword: ['', [Validators.required]],
    },
    { validators: passwordsMatchValidator },
  );

  constructor() {
    this.profileForm.controls.username.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.enteredUsername.set(value));

    this.profileForm.controls.email.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => this.enteredEmail.set(value));
  }

  ngOnInit(): void {
    const currentUser = this.authService.currentUser();
    if (currentUser) {
      this.applyProfileValues(currentUser.username, currentUser.email);
    }
    this.loadAccount();
  }

  loadAccount(): void {
    this.isLoadingAccount.set(true);
    this.loadError.set(null);

    this.accountService.getAccount().subscribe({
      next: (dto) => {
        this.account.set(dto);
        this.applyProfileValues(dto.username, dto.email);
        this.syncEmailControlDisabledState(dto.hasPassword);
        this.isLoadingAccount.set(false);
        if (dto.isAdmin ?? this.authService.currentUser()?.isAdmin) {
          this.loadScheduledBackups();
        }
      },
      error: (err) => {
        this.isLoadingAccount.set(false);
        this.loadError.set(
          err?.error?.detail || err?.error?.title || 'Failed to load account settings.',
        );
      },
    });
  }

  saveProfile(): void {
    this.profileError.set(null);

    if (this.profileForm.invalid) {
      this.profileForm.markAllAsTouched();
      return;
    }

    const raw = this.profileForm.getRawValue();
    const username = raw.username.trim();
    const email = this.hasPassword()
      ? raw.email.trim()
      : (this.account()?.email ?? raw.email.trim());

    if (this.requiresPasswordForEmail() && !raw.currentPassword) {
      this.profileError.set('Enter your current password to confirm changing your email address.');
      return;
    }

    this.isSavingProfile.set(true);

    this.accountService
      .updateProfile({
        username,
        email,
        currentPassword: this.requiresPasswordForEmail() ? raw.currentPassword : null,
      })
      .subscribe({
        next: (response) => {
          this.isSavingProfile.set(false);
          this.authService.setSession(response);
          this.account.update((prev) =>
            prev
              ? { ...prev, username: response.username, email: response.email }
              : {
                  id: response.id,
                  username: response.username,
                  email: response.email,
                  hasPassword: true,
                  externalProvider: null,
                },
          );
          this.applyProfileValues(response.username, response.email);
          this.profileForm.controls.currentPassword.reset('');
          this.snackBar.open('Profile updated successfully', 'Close', { duration: 3000 });
        },
        error: (err) => {
          this.isSavingProfile.set(false);
          this.profileError.set(
            err?.error?.detail || err?.error?.title || 'Failed to update profile.',
          );
        },
      });
  }

  savePassword(): void {
    this.passwordError.set(null);

    if (this.passwordForm.invalid) {
      this.passwordForm.markAllAsTouched();
      return;
    }

    const raw = this.passwordForm.getRawValue();
    const hadPassword = this.hasPassword();

    if (hadPassword && !raw.currentPassword) {
      this.passwordError.set('Your current password is required.');
      return;
    }

    this.isSavingPassword.set(true);

    this.accountService
      .changePassword({
        currentPassword: hadPassword ? raw.currentPassword : null,
        newPassword: raw.newPassword,
      })
      .subscribe({
        next: (response) => {
          this.isSavingPassword.set(false);
          this.authService.setSession(response);
          this.account.update((prev) => (prev ? { ...prev, hasPassword: true } : prev));
          this.syncEmailControlDisabledState(true);
          const resetValues = {
            currentPassword: '',
            newPassword: '',
            confirmPassword: '',
          };
          const formDir = this.passwordFormDir();
          if (formDir) {
            formDir.resetForm(resetValues);
          } else {
            this.passwordForm.reset(resetValues);
          }
          this.snackBar.open(
            hadPassword ? 'Password updated successfully' : 'Password set successfully',
            'Close',
            { duration: 3000 },
          );
        },
        error: (err) => {
          this.isSavingPassword.set(false);
          this.passwordError.set(
            err?.error?.detail || err?.error?.title || 'Failed to update password.',
          );
        },
      });
  }

  exportBackup(): void {
    if (this.isExportingBackup()) {
      return;
    }

    this.isExportingBackup.set(true);
    this.backupError.set(null);

    this.accountService.exportBackup(this.includeMediaInBackup()).subscribe({
      next: (response) => {
        this.isExportingBackup.set(false);
        const blob = response.body ?? new Blob();
        const filename =
          this.extractFileNameFromDisposition(response.headers.get('Content-Disposition')) ??
          'localroast-backup.zip';
        this.triggerBlobDownload(blob, filename);
        this.snackBar.open('Backup archive downloaded.', 'Close', { duration: 4000 });
      },
      error: async (err: { error?: unknown }) => {
        this.isExportingBackup.set(false);
        this.backupError.set(await this.extractBlobErrorMessage(err?.error));
      },
    });
  }

  loadScheduledBackups(): void {
    if (this.isLoadingScheduledBackups()) return;
    this.isLoadingScheduledBackups.set(true);
    this.accountService.getScheduledBackups().subscribe({
      next: (status) => {
        this.scheduledBackups.set(status);
        this.isLoadingScheduledBackups.set(false);
      },
      error: () => {
        this.isLoadingScheduledBackups.set(false);
      },
    });
  }

  runScheduledBackupNow(): void {
    if (this.isRunningScheduledBackup()) return;
    this.isRunningScheduledBackup.set(true);
    this.scheduledBackupMessage.set(null);
    this.accountService.runScheduledBackupNow().subscribe({
      next: (file) => {
        this.isRunningScheduledBackup.set(false);
        this.scheduledBackupMessage.set(`Created snapshot ${file.fileName}.`);
        this.snackBar.open(`Snapshot ${file.fileName} created.`, 'Close', { duration: 3500 });
        this.loadScheduledBackups();
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isRunningScheduledBackup.set(false);
        this.scheduledBackupMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to create scheduled backup snapshot.',
        );
      },
    });
  }

  backfillRecipeTimes(): void {
    if (this.isBackfillingTimes()) {
      return;
    }

    this.isBackfillingTimes.set(true);
    this.backfillSummary.set(null);

    this.accountService.backfillRecipeTimes().subscribe({
      next: (result) => {
        this.isBackfillingTimes.set(false);
        const msg = `Updated ${result.updatedCount} of ${result.scannedCount} recipes (${result.skippedAlreadyTimedCount} already timed, ${result.skippedNoTimersCount} without timers).`;
        this.backfillSummary.set(msg);
        this.snackBar.open(`Backfilled times for ${result.updatedCount} recipe(s).`, 'Close', {
          duration: 4000,
        });
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isBackfillingTimes.set(false);
        const msg = err?.error?.detail || err?.error?.title || 'Failed to backfill recipe times.';
        this.backfillSummary.set(msg);
        this.snackBar.open(msg, 'Close', { duration: 4000 });
      },
    });
  }

  openImportAppDataDialog(): void {
    const importRef = this.dialog.open<
      ImportAppDataDialogComponent,
      void,
      ImportAppDataDialogResult
    >(ImportAppDataDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      disableClose: true,
    });

    importRef.afterClosed().subscribe((res) => {
      if (res?.success && res.result) {
        const message = `Backup restored successfully (${res.result.importedRecipesCount} recipes, ${res.result.importedMediaFilesCount} media files).`;
        this.completeDataMutationReload(message);
      }
    });
  }

  openResetAppDataDialog(): void {
    const resetRef = this.dialog.open<ResetAppDataDialogComponent, void, ResetAppDataDialogResult>(
      ResetAppDataDialogComponent,
      {
        width: '540px',
        maxWidth: '95vw',
        disableClose: true,
      },
    );

    resetRef.afterClosed().subscribe((res) => {
      if (res?.success && res.result) {
        const resetJobsCount = res.result.resetIngestionJobsCount ?? 0;
        const message =
          resetJobsCount > 0
            ? `Application data reset successfully. ${res.result.deletedRecipesCount} recipes deleted and ${resetJobsCount} ingestion jobs re-queued.`
            : `Application data reset successfully. ${res.result.deletedRecipesCount} recipes deleted.`;
        this.completeDataMutationReload(message);
      }
    });
  }

  close(): void {
    this.dialogRef.close();
  }

  protected triggerBlobDownload(blob: Blob, filename: string): void {
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = filename;
    anchor.style.display = 'none';
    document.body.appendChild(anchor);
    try {
      anchor.click();
    } finally {
      document.body.removeChild(anchor);
      URL.revokeObjectURL(url);
    }
  }

  protected reloadWindow(): void {
    window.location.reload();
  }

  private completeDataMutationReload(message: string): void {
    this.snackBar.open(message, 'Close', { duration: 5000 });
    this.dialogRef.close();
    this.router.navigate(['/recipes']).then(() => {
      this.reloadWindow();
    });
  }

  private extractFileNameFromDisposition(header: string | null): string | null {
    if (!header) {
      return null;
    }
    const utf8Match = /filename\*=UTF-8''([^;\n]+)/i.exec(header);
    if (utf8Match?.[1]) {
      try {
        return decodeURIComponent(utf8Match[1].trim());
      } catch {
        return utf8Match[1].trim();
      }
    }
    const quotedMatch = /filename="?([^";\n]+)"?/i.exec(header);
    return quotedMatch?.[1]?.trim() || null;
  }

  private async extractBlobErrorMessage(errorBody: unknown): Promise<string> {
    if (errorBody instanceof Blob) {
      try {
        const text = await errorBody.text();
        const parsed = JSON.parse(text) as { detail?: string; title?: string };
        if (parsed?.detail || parsed?.title) {
          return parsed.detail || parsed.title || 'Failed to export backup archive.';
        }
      } catch {
        // Ignore non-JSON error blob
      }
    } else if (errorBody && typeof errorBody === 'object') {
      const errObj = errorBody as { detail?: string; title?: string };
      if (errObj.detail || errObj.title) {
        return errObj.detail || errObj.title || 'Failed to export backup archive.';
      }
    }
    return 'Failed to export backup archive. Please try again.';
  }

  private applyProfileValues(username: string, email: string): void {
    this.profileForm.patchValue({ username, email }, { emitEvent: true });
    this.enteredUsername.set(username);
    this.enteredEmail.set(email);
  }

  private syncEmailControlDisabledState(hasPassword: boolean): void {
    const emailCtrl = this.profileForm.controls.email;
    if (hasPassword) {
      emailCtrl.enable({ emitEvent: false });
    } else {
      emailCtrl.disable({ emitEvent: false });
    }
  }

  private getInitialTabIndex(tab?: AccountSettingsTab): number {
    switch (tab) {
      case 'users':
      case 'invites':
        return 5;
      case 'data':
        return 4;
      case 'notifications':
        return 3;
      case 'tokens':
        return 2;
      case 'password':
        return 1;
      case 'profile':
      default:
        return 0;
    }
  }
}

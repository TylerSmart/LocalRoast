import { HttpClient, HttpResponse } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { Observable, tap } from 'rxjs';
import type { AccountSettingsDialogComponent } from '../../../features/account-settings-dialog/account-settings-dialog.component';
import { apiUrl } from '../../api/api-url';
import {
  AccountDto,
  BackfillRecipeTimesResultDto,
  BackupArchivePreviewDto,
  ChangePasswordRequest,
  ImportAppDataBackupResultDto,
  ResetAppDataRequest,
  ResetAppDataResultDto,
  ScheduledBackupFileDto,
  ScheduledBackupStatusDto,
  UpdateProfileRequest,
} from '../../models/account.models';
import { AuthResponse } from '../../models/auth.models';
import { clearPwaRuntimeDataCaches } from '../pwa/pwa.service';

export type AccountSettingsTab =
  'profile' | 'password' | 'tokens' | 'notifications' | 'data' | 'users' | 'invites';

@Service()
export class AccountService {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialog, { optional: true });

  getAccount(): Observable<AccountDto> {
    return this.http.get<AccountDto>(apiUrl('/account'));
  }

  updateProfile(request: UpdateProfileRequest): Observable<AuthResponse> {
    return this.http.put<AuthResponse>(apiUrl('/account/profile'), request);
  }

  changePassword(request: ChangePasswordRequest): Observable<AuthResponse> {
    return this.http.put<AuthResponse>(apiUrl('/account/password'), request);
  }

  resetAppData(request: ResetAppDataRequest = {}): Observable<ResetAppDataResultDto> {
    return this.http
      .post<ResetAppDataResultDto>(apiUrl('/account/reset-data'), request)
      .pipe(tap(() => void clearPwaRuntimeDataCaches()));
  }

  exportBackup(includeMedia = true): Observable<HttpResponse<Blob>> {
    return this.http.get(apiUrl(`/account/backup/export?includeMedia=${includeMedia}`), {
      observe: 'response',
      responseType: 'blob',
    });
  }

  importBackup(file: File): Observable<ImportAppDataBackupResultDto> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    return this.http
      .post<ImportAppDataBackupResultDto>(apiUrl('/account/backup/import'), formData)
      .pipe(tap(() => void clearPwaRuntimeDataCaches()));
  }

  backfillRecipeTimes(): Observable<BackfillRecipeTimesResultDto> {
    return this.http
      .post<BackfillRecipeTimesResultDto>(apiUrl('/account/backfill-recipe-times'), {})
      .pipe(tap(() => void clearPwaRuntimeDataCaches()));
  }

  previewBackup(file: File): Observable<BackupArchivePreviewDto> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    return this.http.post<BackupArchivePreviewDto>(apiUrl('/account/backup/preview'), formData);
  }

  getScheduledBackups(): Observable<ScheduledBackupStatusDto> {
    return this.http.get<ScheduledBackupStatusDto>(apiUrl('/account/backup/scheduled'));
  }

  runScheduledBackupNow(): Observable<ScheduledBackupFileDto> {
    return this.http.post<ScheduledBackupFileDto>(apiUrl('/account/backup/scheduled/run'), {});
  }

  async openAccountSettingsDialog(
    initialTab: AccountSettingsTab = 'profile',
  ): Promise<MatDialogRef<AccountSettingsDialogComponent> | undefined> {
    if (!this.dialog) {
      return undefined;
    }
    const { AccountSettingsDialogComponent } =
      await import('../../../features/account-settings-dialog/account-settings-dialog.component');
    return this.dialog.open(AccountSettingsDialogComponent, {
      data: { initialTab },
      width: '720px',
      maxWidth: '95vw',
      panelClass: 'account-settings-dialog-panel',
      autoFocus: false,
    });
  }
}

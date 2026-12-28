import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { APP_NAME } from '../../../app.branding';
import { apiErrorMessage } from '../../../core/api/api-error';
import { UserNotificationPreferenceDto } from '../../../core/models/notification.models';
import { NotificationService } from '../../../core/services/notification/notification.service';

@Component({
  selector: 'app-notification-preferences-panel',
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatSlideToggleModule,
  ],
  templateUrl: './notification-preferences-panel.component.html',
  styleUrl: './notification-preferences-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotificationPreferencesPanelComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly notificationService = inject(NotificationService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly appName = APP_NAME;
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly utcHours = Array.from({ length: 24 }, (_, idx) => idx);
  protected readonly prepHours = [
    { value: 16, label: '4:00 PM' },
    { value: 17, label: '5:00 PM' },
    { value: 18, label: '6:00 PM' },
    { value: 19, label: '7:00 PM' },
    { value: 20, label: '8:00 PM' },
    { value: 21, label: '9:00 PM' },
  ];
  private readonly detectedTimeZone =
    typeof Intl !== 'undefined' && Intl.DateTimeFormat().resolvedOptions().timeZone
      ? Intl.DateTimeFormat().resolvedOptions().timeZone
      : 'UTC';
  protected readonly timeZoneOptions = signal<string[]>(
    Array.from(
      new Set([
        this.detectedTimeZone,
        'UTC',
        'America/New_York',
        'America/Chicago',
        'America/Denver',
        'America/Los_Angeles',
        'America/Phoenix',
        'Europe/London',
        'Europe/Berlin',
        'Asia/Tokyo',
        'Australia/Sydney',
      ]),
    ),
  );

  readonly form = this.fb.nonNullable.group({
    notifyOnGeneral: [true],
    notifyOnRecipeImported: [true],
    notifyOnRecipeReviewNeeded: [true],
    notifyOnRecipeImportFailed: [true],
    notifyOnSystem: [true],
    enableWebPush: [true],
    notifyOnPrepReminder: [false],
    prepReminderLocalHour: [18 as number | null],
    quietHoursStartUtc: [null as number | null],
    quietHoursEndUtc: [null as number | null],
    timeZoneId: [this.detectedTimeZone as string | null],
  });

  ngOnInit(): void {
    this.notificationService
      .getPreferences()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (prefs) => {
          this.applyLoadedPreferences(prefs);
          this.loading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(apiErrorMessage(err, 'Unable to load notification preferences.'));
          this.loading.set(false);
        },
      });
  }

  protected save(): void {
    if (this.saving()) {
      return;
    }

    const raw = this.form.getRawValue();
    if ((raw.quietHoursStartUtc === null) !== (raw.quietHoursEndUtc === null)) {
      this.errorMessage.set('Select both Quiet Hours start and end UTC hours, or set both to Off.');
      return;
    }

    this.saving.set(true);
    this.errorMessage.set(null);

    this.notificationService
      .updatePreferences(raw)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          this.applyLoadedPreferences(updated);
          this.saving.set(false);
          this.snackBar.open('Notification preferences saved.', 'Close', { duration: 2500 });
        },
        error: (err) => {
          this.errorMessage.set(apiErrorMessage(err, 'Unable to save notification preferences.'));
          this.saving.set(false);
        },
      });
  }

  private applyLoadedPreferences(prefs: UserNotificationPreferenceDto): void {
    const tz = prefs.timeZoneId || this.detectedTimeZone;
    if (!this.timeZoneOptions().includes(tz)) {
      this.timeZoneOptions.update((list) => [tz, ...list]);
    }
    this.form.patchValue({
      ...prefs,
      notifyOnPrepReminder: prefs.notifyOnPrepReminder ?? false,
      prepReminderLocalHour: prefs.prepReminderLocalHour ?? 18,
      timeZoneId: tz,
    });
  }
}

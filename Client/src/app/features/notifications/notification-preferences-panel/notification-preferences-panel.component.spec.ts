import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { Observable, of } from 'rxjs';
import { UserNotificationPreferenceDto } from '../../../core/models/notification.models';
import { NotificationService } from '../../../core/services/notification/notification.service';
import { NotificationPreferencesPanelComponent } from './notification-preferences-panel.component';

describe('NotificationPreferencesPanelComponent', () => {
  let fixture: ComponentFixture<NotificationPreferencesPanelComponent>;
  let component: NotificationPreferencesPanelComponent;
  const mockNotificationService = {
    getPreferences: vi.fn<() => Observable<UserNotificationPreferenceDto>>(() =>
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
  };
  const mockSnackBar = { open: vi.fn() };

  beforeEach(async () => {
    mockNotificationService.getPreferences.mockClear();
    mockNotificationService.updatePreferences.mockClear();

    await TestBed.configureTestingModule({
      imports: [NotificationPreferencesPanelComponent],
      providers: [
        { provide: NotificationService, useValue: mockNotificationService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(NotificationPreferencesPanelComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads and saves notification preferences', () => {
    expect(mockNotificationService.getPreferences).toHaveBeenCalledTimes(1);

    component.form.controls.notifyOnRecipeImported.setValue(false);
    component.form.controls.quietHoursStartUtc.setValue(22);
    component.form.controls.quietHoursEndUtc.setValue(6);
    component['save']();

    expect(mockNotificationService.updatePreferences).toHaveBeenCalledWith(
      expect.objectContaining({
        notifyOnRecipeImported: false,
        quietHoursStartUtc: 22,
        quietHoursEndUtc: 6,
      }),
    );
  });
});

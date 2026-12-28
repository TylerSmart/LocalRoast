import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import { MealPlanEntryDto } from '../../../core/models/meal-plan.models';
import { MealPlanService } from '../../../core/services/meal-plan/meal-plan.service';
import {
  QuickScheduleDialogComponent,
  QuickScheduleDialogData,
} from './quick-schedule-dialog.component';

describe('QuickScheduleDialogComponent', () => {
  let fixture: ComponentFixture<QuickScheduleDialogComponent>;

  const entry: MealPlanEntryDto = {
    id: 'e-1',
    weekStartDate: '2026-12-27',
    isOnDeck: true,
    scheduledDate: null,
    slot: null,
    sortOrder: 0,
    entryType: 'Recipe',
    isLeftovers: false,
    targetServings: 4,
    displayTitle: 'Spicy Ramen',
    customTitle: null,
    notes: null,
    sourceMealPlanEntryId: null,
    recipe: null,
    createdAt: '2026-12-27T00:00:00Z',
    createdBy: 'chef',
    modifiedAt: '2026-12-27T00:00:00Z',
    modifiedBy: 'chef',
  };

  const mockDialogRef = { close: vi.fn() };
  const mockSnackBar = { open: vi.fn() };
  const mockMealPlanService = { moveEntry: vi.fn() };

  beforeEach(async () => {
    vi.clearAllMocks();
    const data: QuickScheduleDialogData = {
      entry,
      dayIsos: ['2026-12-27', '2026-12-28', '2026-12-29'],
    };

    await TestBed.configureTestingModule({
      imports: [QuickScheduleDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: data },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: MealPlanService, useValue: mockMealPlanService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(QuickScheduleDialogComponent);
    fixture.detectChanges();
  });

  it('schedules meal in two taps (day + slot) and closes with moved entry', () => {
    const moved = {
      ...entry,
      isOnDeck: false,
      scheduledDate: '2026-12-28',
      slot: 'Dinner' as const,
    };
    mockMealPlanService.moveEntry.mockReturnValue(of(moved));

    const el = fixture.nativeElement as HTMLElement;
    const dayBtns = el.querySelectorAll('[data-testid="quick-schedule-day-btn"]');
    expect(dayBtns).toHaveLength(3);

    (dayBtns[1] as HTMLButtonElement).click();
    fixture.detectChanges();

    const slotBtns = el.querySelectorAll('[data-testid="quick-schedule-slot-btn"]');
    (slotBtns[2] as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(mockMealPlanService.moveEntry).toHaveBeenCalledWith('e-1', {
      isOnDeck: false,
      scheduledDate: '2026-12-28',
      slot: 'Dinner',
    });
    expect(mockDialogRef.close).toHaveBeenCalledWith(moved);
  });
});

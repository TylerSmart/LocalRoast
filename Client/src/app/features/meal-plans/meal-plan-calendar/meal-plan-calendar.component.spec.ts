import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { CdkDrag } from '@angular/cdk/drag-drop';
import { signal } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { Router, provideRouter } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { MealPlanEntryDto, MealPlanWeekDto } from '../../../core/models/meal-plan.models';
import { MealPlanService } from '../../../core/services/meal-plan/meal-plan.service';
import { AiKitchenHelperService } from '../../../core/services/ai-helpers/ai-kitchen-helper.service';
import {
  addDaysIso,
  getTodayIsoLocal,
  normalizeToSundayIso,
} from '../../../core/utils/meal-plan-date';
import { DraftMealPlanDialogComponent } from '../draft-meal-plan-dialog/draft-meal-plan-dialog.component';
import { RecipeRandomizerDialogComponent } from '../recipe-randomizer-dialog/recipe-randomizer-dialog.component';
import { MealPlanCalendarComponent } from './meal-plan-calendar.component';

describe('MealPlanCalendarComponent', () => {
  let component: MealPlanCalendarComponent;
  let fixture: ComponentFixture<MealPlanCalendarComponent>;

  const mockDialog = {
    open: vi.fn(),
  };

  const mockWeek: MealPlanWeekDto = {
    weekStartDate: '2026-11-01',
    weekEndDate: '2026-11-07',
    days: [
      {
        date: '2026-11-01',
        dayOffset: 0,
        entries: [
          {
            id: 'e-1',
            weekStartDate: '2026-11-01',
            isOnDeck: false,
            scheduledDate: '2026-11-01',
            slot: 'Dinner',
            sortOrder: 0,
            entryType: 'Recipe',
            isLeftovers: false,
            targetServings: 4,
            displayTitle: 'Sunday Chili',
            customTitle: null,
            notes: null,
            sourceMealPlanEntryId: null,
            completedAt: null,
            cookLogId: null,
            recipe: {
              id: 'r-1',
              title: 'Sunday Chili',
              slug: 'sunday-chili',
              baseServings: 4,
              totalTimeMinutes: 45,
              difficulty: 'Easy',
              thumbnailImagePath: null,
            },
            createdAt: '2026-11-01T00:00:00Z',
            createdBy: 'chef',
            modifiedAt: '2026-11-01T00:00:00Z',
            modifiedBy: 'chef',
          },
        ],
      },
    ],
    onDeckEntries: [
      {
        id: 'e-2',
        weekStartDate: '2026-11-01',
        isOnDeck: true,
        scheduledDate: null,
        slot: null,
        sortOrder: 0,
        entryType: 'Recipe',
        isLeftovers: false,
        targetServings: 4,
        displayTitle: 'Cornbread',
        customTitle: null,
        notes: null,
        sourceMealPlanEntryId: null,
        completedAt: null,
        cookLogId: null,
        recipe: null,
        createdAt: '2026-11-01T00:00:00Z',
        createdBy: 'chef',
        modifiedAt: '2026-11-01T00:00:00Z',
        modifiedBy: 'chef',
      },
    ],
  };

  const mockMealPlanService = {
    getWeek: vi.fn().mockReturnValue(of(mockWeek)),
    getRange: vi
      .fn()
      .mockReturnValue(of({ startDate: '', endDate: '', scheduledEntries: [], onDeckEntries: [] })),
    createEntry: vi.fn().mockReturnValue(of({ ...mockWeek.days[0].entries[0], id: 'e-copy' })),
    cookTonight: vi.fn().mockReturnValue(of({} as MealPlanEntryDto)),
    moveEntry: vi.fn().mockReturnValue(of({} as MealPlanEntryDto)),
    deleteEntry: vi.fn().mockReturnValue(of(undefined)),
    clearWeek: vi.fn().mockReturnValue(of(undefined)),
    rolloverOnDeck: vi.fn().mockReturnValue(of({ movedCount: 1 })),
    setEntryCompletion: vi.fn().mockImplementation((id: string, req: { isCompleted: boolean }) =>
      of({
        ...mockWeek.days[0].entries[0],
        id,
        completedAt: req.isCompleted ? '2026-11-01T18:00:00Z' : null,
      }),
    ),
    getPrepCues: vi.fn().mockReturnValue(of({ targetDate: '2026-11-02', items: [] })),
  };

  const mockAiHelperService = {
    checkStatus: vi
      .fn()
      .mockReturnValue(of({ isAvailable: true, provider: 'Ollama', latencyMs: 25 })),
    status: signal({ isAvailable: true, provider: 'Ollama', latencyMs: 25 }),
    isAvailable: signal(true),
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    mockMealPlanService.getRange.mockImplementation((start: string, end: string) =>
      of({
        startDate: start,
        endDate: end,
        scheduledEntries: [{ ...mockWeek.days[0].entries[0], scheduledDate: start }],
        onDeckEntries: mockWeek.onDeckEntries,
      }),
    );
    await TestBed.configureTestingModule({
      imports: [MealPlanCalendarComponent],
      providers: [
        provideRouter([]),
        { provide: MealPlanService, useValue: mockMealPlanService },
        { provide: MatDialog, useValue: mockDialog },
        { provide: AiKitchenHelperService, useValue: mockAiHelperService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(MealPlanCalendarComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('defaults to a rolling seven-day board starting today', () => {
    expect(component).toBeTruthy();
    const today = getTodayIsoLocal();
    expect(component['viewMode']()).toBe('next7');
    expect(mockMealPlanService.getRange).toHaveBeenCalledWith(today, addDaysIso(today, 6), true);
    expect(mockMealPlanService.getWeek).not.toHaveBeenCalled();
    expect(component['weekData']()!.days).toHaveLength(7);
    expect(component['weekData']()!.days[0].date).toBe(today);
    expect(component['weekData']()!.days[6].date).toBe(addDaysIso(today, 6));

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Meal Plan');
    expect(el.textContent).toContain('Sunday Chili');
    expect(el.textContent).toContain('Cornbread');
  });

  it('preserves canonical Sunday-based week navigation', () => {
    component['setViewMode']('week');
    const currentSunday = normalizeToSundayIso(getTodayIsoLocal());
    const nextSunday = addDaysIso(currentSunday, 7);

    component['navigatePeriod'](1);
    expect(component['activeWeekStart']()).toBe(nextSunday);
    expect(mockMealPlanService.getWeek).toHaveBeenCalledWith(nextSunday);

    component['navigatePeriod'](-1);
    expect(component['activeWeekStart']()).toBe(currentSunday);
  });

  it('navigates rolling periods and resets to today without normalizing to Sunday', () => {
    const today = getTodayIsoLocal();
    component['navigatePeriod'](1);
    expect(component['activeRollingStart']()).toBe(addDaysIso(today, 7));
    component['navigatePeriod'](-1);
    expect(component['activeRollingStart']()).toBe(today);
    component['navigatePeriod'](-1);
    component['goToToday']();
    expect(component['activeRollingStart']()).toBe(today);
    expect(component['weekData']()!.weekStartDate).toBe(today);
  });

  it('cancels stale rolling loads when switching back to a canonical week', () => {
    const pending = new Subject<{
      startDate: string;
      endDate: string;
      scheduledEntries: MealPlanEntryDto[];
      onDeckEntries: MealPlanEntryDto[];
    }>();
    mockMealPlanService.getRange.mockReturnValue(pending);
    component.loadCurrentView();
    component['setViewMode']('week');
    pending.next({ startDate: '', endDate: '', scheduledEntries: [], onDeckEntries: [] });
    expect(component['weekData']()).toEqual(mockWeek);
  });

  it('clears stale rolling data and reports loading errors', () => {
    const snack = vi.spyOn(component['snackBar'], 'open');
    mockMealPlanService.getRange.mockReturnValue(
      throwError(() => ({ error: { detail: 'Unavailable' } })),
    );
    component.loadCurrentView();
    expect(component['weekData']()).toBeNull();
    expect(component['isLoading']()).toBe(false);
    expect(snack).toHaveBeenCalledWith('Unavailable', 'Close', { duration: 4000 });
  });

  it('opens generate shopping list dialog on openGenerateShoppingListDialog', () => {
    const currentSunday = getTodayIsoLocal();
    const currentSaturday = addDaysIso(currentSunday, 6);

    mockDialog.open.mockReturnValue({
      afterClosed: () => of(undefined),
    });

    component['openGenerateShoppingListDialog']();
    expect(mockDialog.open).toHaveBeenCalledWith(
      expect.anything(),
      expect.objectContaining({
        data: {
          startDate: currentSunday,
          endDate: currentSaturday,
        },
      }),
    );
  });

  it('switches between week and month views', () => {
    component['setViewMode']('month');
    expect(component['viewMode']()).toBe('month');
    expect(mockMealPlanService.getRange).toHaveBeenCalled();

    component['setViewMode']('week');
    expect(component['viewMode']()).toBe('week');
  });

  it('provides full date labels and empty states for the mobile month agenda', () => {
    component['setViewMode']('month');
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const dates = el.querySelectorAll('.month-agenda-date');
    expect(dates.length).toBeGreaterThanOrEqual(28);
    expect(dates[0].textContent).toMatch(/[A-Za-z]{3}, [A-Za-z]{3} \d{1,2}/);
    expect(el.querySelector('.month-empty-label')?.textContent).toContain('No meals planned');
  });

  it('calls cookTonight on entry', () => {
    const entry = mockWeek.onDeckEntries[0];
    component['cookTonight'](entry);
    expect(mockMealPlanService.cookTonight).toHaveBeenCalledWith('e-2', {
      targetDate: component['todayIso'],
      slot: 'Dinner',
    });
  });

  it('navigates to cook mode on startCooking(entry)', () => {
    const navSpy = vi.spyOn(component['router'], 'navigate').mockResolvedValue(true);
    const entry = mockWeek.days[0].entries[0];
    component['startCooking'](entry);

    expect(navSpy).toHaveBeenCalledWith(['/recipes', 'r-1', 'cook'], {
      queryParams: {
        servings: 4,
        from: 'meal-plan',
        mealPlanEntryId: 'e-1',
      },
    });
  });

  it('opens cook log dialog on logCook(entry)', () => {
    const entry = mockWeek.days[0].entries[0];
    component['logCook'](entry);
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('renders Draft with AI as a top-level button outside the overflow menu and opens dialog with week data', () => {
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.calendar-actions-menu-btn')).toBeTruthy();

    const draftBtn = el.querySelector(
      '.calendar-top-actions .draft-week-ai-btn',
    ) as HTMLButtonElement;
    expect(draftBtn).toBeTruthy();

    mockDialog.open.mockReturnValue({
      afterClosed: () => of({ weekStartDate: '2026-11-01' }),
    });

    draftBtn.click();

    expect(mockDialog.open).toHaveBeenCalledWith(
      DraftMealPlanDialogComponent,
      expect.objectContaining({
        data: {
          weekStartDate: component['activePeriodStart'](),
          existingWeekData: component['weekData'](),
        },
      }),
    );

    component['setViewMode']('week');
    fixture.detectChanges();
    expect(el.querySelector('.calendar-actions-menu-btn')).toBeTruthy();
  });

  it('duplicates a meal card via Alt+Drag without moving the original entry', () => {
    const entry = mockWeek.days[0].entries[0];
    const targetDate = addDaysIso(getTodayIsoLocal(), 2);

    component['onWindowKeyEvent'](new KeyboardEvent('keydown', { key: 'Alt', altKey: true }));
    component['onDragStarted']({
      source: {} as CdkDrag,
      event: new MouseEvent('mousedown', { altKey: true }),
    });
    expect(document.body.classList.contains('meal-drag-copy-mode')).toBe(true);

    component['onDrop']({
      item: { data: entry } as unknown as CdkDrag,
      container: { data: { isOnDeck: false, date: targetDate, slot: 'Lunch' } },
      previousContainer: { data: {} },
      previousIndex: 0,
      currentIndex: 0,
      isPointerOverContainer: true,
      distance: { x: 0, y: 0 },
      dropPoint: { x: 0, y: 0 },
      event: new MouseEvent('mouseup', { altKey: true }),
    } as never);

    expect(mockMealPlanService.createEntry).toHaveBeenCalledWith(
      expect.objectContaining({
        entryType: 'Recipe',
        isOnDeck: false,
        scheduledDate: targetDate,
        slot: 'Lunch',
        recipeId: 'r-1',
        targetServings: 4,
      }),
    );
    expect(mockMealPlanService.moveEntry).not.toHaveBeenCalled();
    expect(document.body.classList.contains('meal-drag-copy-mode')).toBe(false);

    component['onWindowKeyEvent'](new KeyboardEvent('keyup', { key: 'Alt', altKey: false }));
    expect(component['isAltPressed']()).toBe(false);
  });

  it('configures cdkDragStartDelay with touch delay and zero mouse delay for mobile scroll mitigation', () => {
    expect(component['dragStartDelay']).toEqual({ touch: 250, mouse: 0 });

    const dragDirectives = fixture.debugElement.queryAll(By.directive(CdkDrag));
    expect(dragDirectives.length).toBeGreaterThan(0);
    for (const dragDebugEl of dragDirectives) {
      const cdkDrag = dragDebugEl.injector.get(CdkDrag);
      expect(cdkDrag.dragStartDelay).toEqual({ touch: 250, mouse: 0 });
    }
  });

  it('syncs view mode and period date/month to route query params', () => {
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component['setViewMode']('month');
    expect(navSpy).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ view: 'month', date: null }),
        replaceUrl: true,
      }),
    );

    component['selectMonthDay']('2026-12-16');
    expect(navSpy).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({
          view: 'week',
          date: normalizeToSundayIso('2026-12-16'),
          month: null,
        }),
        replaceUrl: true,
      }),
    );
  });

  it('opens RecipeRandomizerDialogComponent when clicking Randomize and reloads when meals are added', () => {
    const el = fixture.nativeElement as HTMLElement;
    const randomizeBtn = el.querySelector(
      '.calendar-top-actions .randomize-recipes-btn',
    ) as HTMLButtonElement;
    expect(randomizeBtn).toBeTruthy();

    mockDialog.open.mockReturnValue({
      afterClosed: () => of(false),
    });
    mockMealPlanService.getRange.mockClear();

    randomizeBtn.click();

    expect(mockDialog.open).toHaveBeenCalledWith(
      RecipeRandomizerDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({
          initialSlot: 'Dinner',
          onMealAdded: expect.any(Function),
        }),
      }),
    );

    const dialogConfig = mockDialog.open.mock.calls.at(-1)?.[1] as {
      data: { onMealAdded: () => void };
    };
    dialogConfig.data.onMealAdded();
    expect(mockMealPlanService.getRange).toHaveBeenCalled();
  });

  it('shows Cook All button when slot has multiple non-leftover recipes and navigates with dishes params', () => {
    const navSpy = vi.spyOn(component['router'], 'navigate').mockResolvedValue(true);
    const todayEntry1 = mockWeek.days[0].entries[0];
    const todayEntry2 = {
      ...todayEntry1,
      id: 'e-extra',
      displayTitle: 'Garlic Bread',
      targetServings: 2,
      recipe: { ...todayEntry1.recipe!, id: 'r-2', title: 'Garlic Bread' },
    };
    const updatedWeek = {
      ...mockWeek,
      days: mockWeek.days.map((d, idx) =>
        idx === 0 ? { ...d, entries: [todayEntry1, todayEntry2] } : d,
      ),
    };
    component['weekData'].set(updatedWeek);
    fixture.detectChanges();

    const cookAllBtn = fixture.nativeElement.querySelector(
      '[data-testid="cook-all-slot-btn"]',
    ) as HTMLButtonElement | null;
    expect(cookAllBtn).toBeTruthy();
    expect(cookAllBtn?.textContent).toContain('Cook All (2)');

    cookAllBtn?.click();
    expect(navSpy).toHaveBeenCalledWith(['/recipes', 'r-1', 'cook'], {
      queryParams: {
        servings: 4,
        from: 'meal-plan',
        dishes: 'r-1,r-2',
        servingsMap: 'r-1:4,r-2:2',
      },
    });
  });

  it('shows prep tonight banner with cues and lets user dismiss it for that target date', () => {
    localStorage.removeItem('localroast-dismissed-prep-date');
    component['dismissedPrepDate'].set(null);
    component['prepCuesData'].set({
      targetDate: '2026-11-02',
      items: [
        {
          mealPlanEntryId: 'e-1',
          recipeId: 'r-1',
          recipeTitle: 'Slow Overnight Ribs',
          scheduledDate: '2026-11-02',
          slot: 'Dinner',
          cues: ['Marinate overnight in refrigerator'],
        },
      ],
    });
    fixture.detectChanges();

    const banner = fixture.nativeElement.querySelector('[data-testid="prep-tonight-banner"]');
    expect(banner?.textContent).toContain('Marinate overnight');

    const dismissBtn = fixture.nativeElement.querySelector(
      '[data-testid="dismiss-prep-banner-btn"]',
    ) as HTMLButtonElement;
    dismissBtn.click();
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[data-testid="prep-tonight-banner"]')).toBeNull();
  });

  it('renders carryover on-deck banner and calls rolloverOnDeck', () => {
    component['weekData'].set({
      ...mockWeek,
      carryoverOnDeckEntries: [mockWeek.onDeckEntries[0]],
    });
    fixture.detectChanges();

    const banner = fixture.nativeElement.querySelector('[data-testid="ondeck-carryover-banner"]');
    expect(banner?.textContent).toContain('1 On-Deck meal(s)');

    const rollBtn = fixture.nativeElement.querySelector(
      '[data-testid="rollover-ondeck-btn"]',
    ) as HTMLButtonElement;
    rollBtn.click();
    expect(mockMealPlanService.rolloverOnDeck).toHaveBeenCalled();
  });

  it('quick-schedules leftovers for the next day Lunch and toggles completion', () => {
    const entry = mockWeek.days[0].entries[0];
    component['quickScheduleLeftoversNextDay'](entry);
    expect(mockMealPlanService.createEntry).toHaveBeenCalledWith(
      expect.objectContaining({
        entryType: 'Leftovers',
        scheduledDate: '2026-11-02',
        slot: 'Lunch',
        sourceMealPlanEntryId: 'e-1',
      }),
    );

    component['toggleEntryCompleted'](entry);
    expect(mockMealPlanService.setEntryCompletion).toHaveBeenCalledWith('e-1', {
      isCompleted: true,
    });
  });
});

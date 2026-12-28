import {
  CDK_DRAG_CONFIG,
  CdkDrag,
  CdkDragDrop,
  CdkDragStart,
  CdkDropList,
  CdkDropListGroup,
  DragDropConfig,
  DragStartDelay,
} from '@angular/cdk/drag-drop';
import { DatePipe, DOCUMENT } from '@angular/common';
import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, ParamMap, Router, RouterLink } from '@angular/router';
import {
  MEAL_SLOTS,
  MealPlanDayDto,
  MealPlanEntryDto,
  MealPlanRangeResponseDto,
  MealPlanWeekDto,
  MealSlot,
  UpcomingPrepCuesDto,
} from '../../../core/models/meal-plan.models';
import { MealPlanService } from '../../../core/services/meal-plan/meal-plan.service';
import {
  DAY_NAMES_SHORT,
  MonthGridDay,
  addDaysIso,
  formatDayHeader,
  formatMonthYearLabel,
  formatWeekRangeLabel,
  getMonthGrid,
  getTodayIsoLocal,
  normalizeToSundayIso,
} from '../../../core/utils/meal-plan-date';
import {
  formatYearMonthParam,
  parseEnumParam,
  parseIsoDateParam,
  parseYearMonthParam,
  queryParamsMatch,
} from '../../../core/utils/query-param-state';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { ShoppingListGenerationResultDto } from '../../../core/models/shopping.models';
import { GenerateShoppingListDialogComponent } from '../../shopping/generate-shopping-list-dialog/generate-shopping-list-dialog.component';
import {
  MealPlanEntryDialogComponent,
  MealPlanEntryDialogData,
} from '../meal-plan-entry-dialog/meal-plan-entry-dialog.component';
import {
  MealPlanTemplatesDialogComponent,
  MealPlanTemplatesDialogData,
} from '../meal-plan-templates-dialog/meal-plan-templates-dialog.component';
import { CookLogDialogComponent } from '../../recipes/cook-log-dialog/cook-log-dialog.component';
import { AiKitchenHelperService } from '../../../core/services/ai-helpers/ai-kitchen-helper.service';
import {
  DraftMealPlanDialogComponent,
  DraftMealPlanDialogData,
} from '../draft-meal-plan-dialog/draft-meal-plan-dialog.component';
import {
  RecipeRandomizerDialogComponent,
  RecipeRandomizerDialogData,
} from '../recipe-randomizer-dialog/recipe-randomizer-dialog.component';

export interface DropZoneData {
  isOnDeck: boolean;
  date?: string;
  slot?: MealSlot;
  weekStartDate?: string;
}

export const MEAL_PLAN_DRAG_CONFIG: DragDropConfig = {
  dragStartDelay: {
    touch: 250,
    mouse: 0,
  },
};

@Component({
  imports: [
    DatePipe,
    RouterLink,
    CdkDropListGroup,
    CdkDropList,
    CdkDrag,
    MatCardModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatIconModule,
    MatChipsModule,
    MatDividerModule,
    MatMenuModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
    MatExpansionModule,
  ],
  providers: [
    {
      provide: CDK_DRAG_CONFIG,
      useValue: MEAL_PLAN_DRAG_CONFIG,
    },
  ],
  selector: 'app-meal-plan-calendar',
  templateUrl: './meal-plan-calendar.component.html',
  styleUrl: './meal-plan-calendar.component.scss',
  host: {
    '(window:keydown)': 'onWindowKeyEvent($event)',
    '(window:keyup)': 'onWindowKeyEvent($event)',
    '(window:blur)': 'onWindowBlur()',
  },
})
export class MealPlanCalendarComponent implements OnInit {
  private readonly mealPlanService = inject(MealPlanService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly doc = inject(DOCUMENT);
  private initializedFromRoute = false;
  private viewLoadSubscription?: Subscription;
  protected readonly aiHelper = inject(AiKitchenHelperService);
  protected readonly isAltPressed = signal<boolean>(false);
  protected readonly isDragging = signal<boolean>(false);

  protected readonly dragStartDelay: DragStartDelay = { touch: 250, mouse: 0 };
  protected readonly mealSlots = MEAL_SLOTS;
  protected readonly dayNamesShort = DAY_NAMES_SHORT;
  protected readonly todayIso = getTodayIsoLocal();

  protected readonly viewMode = signal<'next7' | 'week' | 'month'>('next7');
  protected readonly activeRollingStart = signal<string>(getTodayIsoLocal());
  protected readonly activeWeekStart = signal<string>(normalizeToSundayIso(getTodayIsoLocal()));
  protected readonly activePeriodStart = computed(() =>
    this.viewMode() === 'next7' ? this.activeRollingStart() : this.activeWeekStart(),
  );
  protected readonly activeMonth = signal<{ year: number; monthIndex0: number }>({
    year: new Date().getFullYear(),
    monthIndex0: new Date().getMonth(),
  });

  protected readonly isLoading = signal<boolean>(true);
  protected readonly weekData = signal<MealPlanWeekDto | null>(null);
  protected readonly monthRangeData = signal<MealPlanRangeResponseDto | null>(null);
  protected readonly mobileOnDeckOpen = signal<boolean>(false);
  protected readonly prepCuesData = signal<UpcomingPrepCuesDto | null>(null);
  protected readonly dismissedPrepDate = signal<string | null>(this.readDismissedPrepDate());

  protected readonly carryoverOnDeckEntries = computed<MealPlanEntryDto[]>(
    () => this.weekData()?.carryoverOnDeckEntries ?? [],
  );

  protected readonly allScheduledEntries = computed<MealPlanEntryDto[]>(() => {
    const w = this.weekData();
    return w ? w.days.flatMap((d) => d.entries) : [];
  });

  protected readonly showPrepTonightBanner = computed<boolean>(() => {
    const data = this.prepCuesData();
    if (!data || data.items.length === 0) return false;
    return this.dismissedPrepDate() !== data.targetDate;
  });

  protected readonly periodTitle = computed(() => {
    if (this.viewMode() !== 'month') {
      return formatWeekRangeLabel(this.activePeriodStart());
    }
    const { year, monthIndex0 } = this.activeMonth();
    return formatMonthYearLabel(year, monthIndex0);
  });

  protected readonly monthGridDays = computed<MonthGridDay[]>(() => {
    const { year, monthIndex0 } = this.activeMonth();
    return getMonthGrid(year, monthIndex0);
  });

  protected readonly monthEntriesMap = computed(() => {
    const range = this.monthRangeData();
    const map = new Map<string, MealPlanEntryDto[]>();
    if (!range) return map;

    for (const entry of range.scheduledEntries) {
      if (!entry.scheduledDate) continue;
      if (!map.has(entry.scheduledDate)) {
        map.set(entry.scheduledDate, []);
      }
      map.get(entry.scheduledDate)!.push(entry);
    }
    return map;
  });

  protected readonly totalWeekMealsCount = computed(() => {
    const w = this.weekData();
    if (!w) return 0;
    const scheduled = w.days.reduce((acc, d) => acc + d.entries.length, 0);
    return scheduled + w.onDeckEntries.length;
  });

  ngOnInit(): void {
    this.destroyRef.onDestroy(() => {
      this.doc.body?.classList.remove('meal-drag-copy-mode');
    });
    this.aiHelper.checkStatus().subscribe();
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const changed = this.applyQueryParams(params);
      if (!this.initializedFromRoute || changed) {
        this.initializedFromRoute = true;
        this.loadCurrentView();
      }
    });
  }

  private applyQueryParams(params: ParamMap): boolean {
    const today = getTodayIsoLocal();
    const currentSunday = normalizeToSundayIso(today);
    const now = new Date();
    const defaultMonth = { year: now.getFullYear(), monthIndex0: now.getMonth() };

    const nextView = parseEnumParam<'next7' | 'week' | 'month'>(
      params.get('view'),
      ['next7', 'week', 'month'] as const,
      'next7',
    );
    const parsedDate = parseIsoDateParam(params.get('date'));
    const parsedMonth = parseYearMonthParam(params.get('month'));

    const nextRollingStart = nextView === 'next7' && parsedDate ? parsedDate : today;
    const nextWeekStart =
      nextView === 'week' && parsedDate ? normalizeToSundayIso(parsedDate) : currentSunday;
    const nextMonth =
      nextView === 'month' && parsedMonth
        ? parsedMonth
        : nextView === 'month' && parsedDate
          ? {
              year: Number.parseInt(parsedDate.slice(0, 4), 10),
              monthIndex0: Number.parseInt(parsedDate.slice(5, 7), 10) - 1,
            }
          : defaultMonth;

    const currentMonth = this.activeMonth();
    const changed =
      this.viewMode() !== nextView ||
      (nextView === 'next7' && this.activeRollingStart() !== nextRollingStart) ||
      (nextView === 'week' && this.activeWeekStart() !== nextWeekStart) ||
      (nextView === 'month' &&
        (currentMonth.year !== nextMonth.year ||
          currentMonth.monthIndex0 !== nextMonth.monthIndex0));

    if (!this.initializedFromRoute || changed) {
      this.viewMode.set(nextView);
      if (nextView === 'next7') {
        this.activeRollingStart.set(nextRollingStart);
      } else if (nextView === 'week') {
        this.activeWeekStart.set(nextWeekStart);
      } else {
        this.activeMonth.set(nextMonth);
      }
    }

    return changed;
  }

  private syncQueryParams(): void {
    const mode = this.viewMode();
    const today = getTodayIsoLocal();
    const currentSunday = normalizeToSundayIso(today);
    const now = new Date();
    const currentMonthStr = formatYearMonthParam(now.getFullYear(), now.getMonth());

    let dateParam: string | null = null;
    let monthParam: string | null = null;

    if (mode === 'next7') {
      const start = this.activeRollingStart();
      dateParam = start !== today ? start : null;
    } else if (mode === 'week') {
      const start = this.activeWeekStart();
      dateParam = start !== currentSunday ? start : null;
    } else {
      const { year, monthIndex0 } = this.activeMonth();
      const ym = formatYearMonthParam(year, monthIndex0);
      monthParam = ym !== currentMonthStr ? ym : null;
    }

    const queryParams: Record<string, string | null> = {
      view: mode !== 'next7' ? mode : null,
      date: dateParam,
      month: monthParam,
    };

    const current = this.route.snapshot?.queryParamMap;
    if (current && queryParamsMatch(current, queryParams)) {
      return;
    }

    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams,
      queryParamsHandling: 'merge',
      replaceUrl: true,
      scroll: 'manual',
    });
  }

  loadCurrentView(): void {
    this.loadPrepCuesForTomorrow();
    if (this.viewMode() === 'next7') {
      this.loadRolling();
    } else if (this.viewMode() === 'week') {
      this.loadWeek(this.activeWeekStart());
    } else {
      this.loadMonth();
    }
  }

  private readDismissedPrepDate(): string | null {
    try {
      return typeof localStorage !== 'undefined'
        ? localStorage.getItem('localroast-dismissed-prep-date')
        : null;
    } catch {
      return null;
    }
  }

  protected dismissPrepBanner(): void {
    const target = this.prepCuesData()?.targetDate;
    if (!target) return;
    this.dismissedPrepDate.set(target);
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.setItem('localroast-dismissed-prep-date', target);
      }
    } catch {
      // Ignore storage errors
    }
  }

  private loadPrepCuesForTomorrow(): void {
    const tomorrowIso = addDaysIso(this.todayIso, 1);
    this.mealPlanService
      .getPrepCues?.(tomorrowIso)
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (cues) => this.prepCuesData.set(cues),
        error: () => this.prepCuesData.set(null),
      });
  }

  private loadRolling(): void {
    this.viewLoadSubscription?.unsubscribe();
    const start = this.activeRollingStart();
    const end = addDaysIso(start, 6);
    this.isLoading.set(true);
    this.viewLoadSubscription = this.mealPlanService
      .getRange(start, end, true)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.weekData.set({
            weekStartDate: start,
            weekEndDate: end,
            days: Array.from({ length: 7 }, (_, offset) => {
              const date = addDaysIso(start, offset);
              return {
                date,
                dayOffset: offset,
                entries: data.scheduledEntries.filter((entry) => entry.scheduledDate === date),
              };
            }),
            onDeckEntries: data.onDeckEntries,
            carryoverOnDeckEntries: data.carryoverOnDeckEntries ?? [],
          });
          this.isLoading.set(false);
        },
        error: (err) => {
          this.weekData.set(null);
          this.isLoading.set(false);
          this.snackBar.open(
            err?.error?.detail || 'Failed to load the seven-day meal plan.',
            'Close',
            {
              duration: 4000,
            },
          );
        },
      });
  }

  private loadWeek(weekMondayIso: string): void {
    this.viewLoadSubscription?.unsubscribe();
    this.isLoading.set(true);
    this.viewLoadSubscription = this.mealPlanService
      .getWeek(weekMondayIso)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.weekData.set(data);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.weekData.set(null);
          this.isLoading.set(false);
          this.snackBar.open(
            err?.error?.detail || 'Failed to load the weekly meal plan.',
            'Close',
            {
              duration: 4000,
            },
          );
        },
      });
  }

  private loadMonth(): void {
    this.viewLoadSubscription?.unsubscribe();
    const grid = this.monthGridDays();
    if (grid.length === 0) return;

    this.isLoading.set(true);
    const start = grid[0].iso;
    const end = grid[grid.length - 1].iso;

    this.viewLoadSubscription = this.mealPlanService
      .getRange(start, end, true)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          this.monthRangeData.set(data);
          this.isLoading.set(false);
        },
        error: (err) => {
          this.monthRangeData.set(null);
          this.isLoading.set(false);
          this.snackBar.open(
            err?.error?.detail || 'Failed to load the monthly meal plan.',
            'Close',
            {
              duration: 4000,
            },
          );
        },
      });
  }

  protected setViewMode(mode: 'next7' | 'week' | 'month'): void {
    this.viewMode.set(mode);
    this.syncQueryParams();
    this.loadCurrentView();
  }

  protected navigatePeriod(delta: number): void {
    if (this.viewMode() === 'next7') {
      this.activeRollingStart.update((start) => addDaysIso(start, delta * 7));
      this.syncQueryParams();
      this.loadRolling();
    } else if (this.viewMode() === 'week') {
      const nextMonday = addDaysIso(this.activeWeekStart(), delta * 7);
      this.activeWeekStart.set(nextMonday);
      this.syncQueryParams();
      this.loadWeek(nextMonday);
    } else {
      let { year, monthIndex0 } = this.activeMonth();
      monthIndex0 += delta;
      if (monthIndex0 > 11) {
        monthIndex0 = 0;
        year++;
      } else if (monthIndex0 < 0) {
        monthIndex0 = 11;
        year--;
      }
      this.activeMonth.set({ year, monthIndex0 });
      this.syncQueryParams();
      this.loadMonth();
    }
  }

  protected goToToday(): void {
    const today = getTodayIsoLocal();
    this.activeRollingStart.set(today);
    this.activeWeekStart.set(normalizeToSundayIso(today));
    const now = new Date();
    this.activeMonth.set({ year: now.getFullYear(), monthIndex0: now.getMonth() });
    this.syncQueryParams();
    this.loadCurrentView();
  }

  protected selectMonthDay(isoDate: string): void {
    this.activeWeekStart.set(normalizeToSundayIso(isoDate));
    this.viewMode.set('week');
    this.syncQueryParams();
    this.loadCurrentView();
  }

  protected openAddEntryDialog(prefill?: {
    date?: string;
    slot?: MealSlot;
    isOnDeck?: boolean;
    entryType?: 'Recipe' | 'Leftovers' | 'FreeformNote';
    sourceMealPlanEntryId?: string | null;
  }): void {
    const week = this.weekData();
    const allWeekScheduled: MealPlanEntryDto[] = week ? week.days.flatMap((d) => d.entries) : [];

    const weekStart = this.activePeriodStart();
    const defaultDate =
      this.todayIso >= weekStart && this.todayIso <= addDaysIso(weekStart, 6)
        ? this.todayIso
        : weekStart;

    const dialogRef = this.dialog.open<
      MealPlanEntryDialogComponent,
      MealPlanEntryDialogData,
      MealPlanEntryDto
    >(MealPlanEntryDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        initialDate: prefill?.date ?? defaultDate,
        initialSlot: prefill?.slot ?? 'Dinner',
        initialIsOnDeck: prefill?.isOnDeck ?? false,
        initialWeekStartDate: weekStart,
        initialEntryType: prefill?.entryType ?? 'Recipe',
        initialSourceMealPlanEntryId: prefill?.sourceMealPlanEntryId ?? null,
        weekScheduledEntries: allWeekScheduled,
      },
    });

    dialogRef.afterClosed().subscribe((created) => {
      if (created) {
        this.snackBar.open(`Planned: ${created.displayTitle}`, 'Close', { duration: 3000 });
        this.loadCurrentView();
      }
    });
  }

  protected async openQuickScheduleDialog(entry: MealPlanEntryDto): Promise<void> {
    const dayIsos =
      this.weekData()?.days.map((d) => d.date) ??
      Array.from({ length: 7 }, (_, i) => addDaysIso(this.activePeriodStart(), i));
    const { QuickScheduleDialogComponent } =
      await import('../quick-schedule-dialog/quick-schedule-dialog.component');
    const ref = this.dialog.open(QuickScheduleDialogComponent, {
      width: '460px',
      maxWidth: '95vw',
      data: { entry, dayIsos },
    });
    ref.afterClosed().subscribe((moved?: MealPlanEntryDto) => {
      if (moved) {
        this.loadCurrentView();
      }
    });
  }

  protected rolloverCarryoverOnDeck(): void {
    const targetWeekStartDate = normalizeToSundayIso(this.activePeriodStart());
    this.mealPlanService.rolloverOnDeck({ targetWeekStartDate }).subscribe({
      next: (res) => {
        this.snackBar.open(
          res.movedCount > 0
            ? `Rolled over ${res.movedCount} On-Deck meal(s) to this week.`
            : 'No carryover On-Deck meals left to move.',
          'Close',
          { duration: 3000 },
        );
        this.loadCurrentView();
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Failed to roll over On-Deck meals.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  protected toggleEntryCompleted(entry: MealPlanEntryDto): void {
    const nextCompleted = !entry.completedAt;
    this.mealPlanService.setEntryCompletion(entry.id, { isCompleted: nextCompleted }).subscribe({
      next: (updated) => {
        this.snackBar.open(
          updated.completedAt
            ? `Marked "${updated.displayTitle}" complete.`
            : `Reopened "${updated.displayTitle}".`,
          'Close',
          { duration: 2500 },
        );
        this.loadCurrentView();
      },
      error: (err) => {
        this.snackBar.open(err?.error?.detail || 'Failed to update meal status.', 'Close', {
          duration: 4000,
        });
      },
    });
  }

  protected quickScheduleLeftoversNextDay(source: MealPlanEntryDto): void {
    const nextDay = source.scheduledDate
      ? addDaysIso(source.scheduledDate, 1)
      : addDaysIso(this.todayIso, 1);
    const title = source.displayTitle.startsWith('Leftovers:')
      ? source.displayTitle
      : `Leftovers: ${source.displayTitle}`;

    this.mealPlanService
      .createEntry({
        entryType: 'Leftovers',
        isOnDeck: false,
        scheduledDate: nextDay,
        slot: 'Lunch',
        recipeId: source.recipe?.id ?? null,
        targetServings: source.targetServings,
        sourceMealPlanEntryId: source.id,
        customTitle: title.slice(0, 200),
      })
      .subscribe({
        next: (created) => {
          this.snackBar.open(
            `Scheduled "${created.displayTitle}" for ${nextDay} (Lunch).`,
            'Close',
            { duration: 3000 },
          );
          this.loadCurrentView();
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to schedule leftovers.', 'Close', {
            duration: 4000,
          });
        },
      });
  }

  protected getLeftoverPortionsLabel(entry: MealPlanEntryDto): string | null {
    if (entry.isLeftovers || entry.entryType !== 'Recipe' || !entry.recipe) {
      return null;
    }
    const hasLinkedLeftover = this.allScheduledEntries().some(
      (other) => other.sourceMealPlanEntryId === entry.id,
    );
    const target = entry.targetServings ?? entry.recipe.baseServings;
    const base = entry.recipe.baseServings;
    if (target > base && base > 0) {
      const ratio = Math.round((target / base) * 10) / 10;
      return hasLinkedLeftover ? `${ratio}x batch · leftovers linked` : `${ratio}x batch prep`;
    }
    return hasLinkedLeftover ? 'Leftovers planned' : null;
  }

  protected openRandomizerDialog(): void {
    const periodStart = this.activePeriodStart();
    const defaultDate =
      this.viewMode() === 'month'
        ? this.todayIso
        : this.todayIso >= periodStart && this.todayIso <= addDaysIso(periodStart, 6)
          ? this.todayIso
          : periodStart;
    const weekStart = normalizeToSundayIso(this.viewMode() === 'month' ? defaultDate : periodStart);

    this.dialog.open<RecipeRandomizerDialogComponent, RecipeRandomizerDialogData, boolean>(
      RecipeRandomizerDialogComponent,
      {
        width: '580px',
        maxWidth: '95vw',
        autoFocus: false,
        data: {
          initialDate: defaultDate,
          initialSlot: 'Dinner',
          initialWeekStartDate: weekStart,
          onMealAdded: () => this.loadCurrentView(),
        },
      },
    );
  }

  protected editEntry(entry: MealPlanEntryDto): void {
    const week = this.weekData();
    const allWeekScheduled: MealPlanEntryDto[] = week
      ? week.days.flatMap((d) => d.entries).filter((e) => e.id !== entry.id)
      : [];

    const dialogRef = this.dialog.open<
      MealPlanEntryDialogComponent,
      MealPlanEntryDialogData,
      MealPlanEntryDto
    >(MealPlanEntryDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        entry,
        weekScheduledEntries: allWeekScheduled,
      },
    });

    dialogRef.afterClosed().subscribe((updated) => {
      if (updated) {
        this.snackBar.open(`Updated: ${updated.displayTitle}`, 'Close', { duration: 3000 });
        this.loadCurrentView();
      }
    });
  }

  protected scheduleLeftoversFrom(source: MealPlanEntryDto): void {
    const nextDay = source.scheduledDate
      ? addDaysIso(source.scheduledDate, 1)
      : addDaysIso(this.todayIso, 1);

    this.openAddEntryDialog({
      date: nextDay,
      slot: 'Lunch',
      isOnDeck: false,
      entryType: 'Leftovers',
      sourceMealPlanEntryId: source.id,
    });
  }

  protected cookTonight(entry: MealPlanEntryDto): void {
    this.mealPlanService
      .cookTonight(entry.id, { targetDate: this.todayIso, slot: 'Dinner' })
      .subscribe({
        next: (cooked) => {
          this.snackBar.open(`Moved "${cooked.displayTitle}" to Tonight's Dinner!`, 'Close', {
            duration: 3000,
          });
          this.loadCurrentView();
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to cook tonight.', 'Close', {
            duration: 4000,
          });
        },
      });
  }

  protected moveToOnDeck(entry: MealPlanEntryDto): void {
    this.mealPlanService
      .moveEntry(entry.id, {
        isOnDeck: true,
        weekStartDate: this.activePeriodStart(),
      })
      .subscribe({
        next: () => {
          this.snackBar.open(`Moved "${entry.displayTitle}" to On-Deck!`, 'Close', {
            duration: 3000,
          });
          this.loadCurrentView();
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to move to On-Deck.', 'Close', {
            duration: 4000,
          });
        },
      });
  }

  protected getCookableSlotEntries(entries: MealPlanEntryDto[]): MealPlanEntryDto[] {
    return entries.filter((e) => !e.isLeftovers && !!e.recipe?.id);
  }

  protected startCooking(entry: MealPlanEntryDto): void {
    if (!entry.recipe?.id) return;
    void this.router.navigate(['/recipes', entry.recipe.id, 'cook'], {
      queryParams: {
        servings: entry.targetServings,
        from: 'meal-plan',
        mealPlanEntryId: entry.id,
      },
    });
  }

  protected startCookingSlot(entries: MealPlanEntryDto[]): void {
    const cookable = this.getCookableSlotEntries(entries);
    if (cookable.length === 0) return;
    if (cookable.length === 1) {
      this.startCooking(cookable[0]);
      return;
    }

    const first = cookable[0];
    const dishes = cookable.map((e) => e.recipe!.id).join(',');
    const servingsMap = cookable.map((e) => `${e.recipe!.id}:${e.targetServings ?? 4}`).join(',');

    void this.router.navigate(['/recipes', first.recipe!.id, 'cook'], {
      queryParams: {
        servings: first.targetServings,
        dishes,
        servingsMap,
        from: 'meal-plan',
      },
    });
  }

  protected logCook(entry: MealPlanEntryDto): void {
    if (!entry.recipe?.id) return;
    const ref = this.dialog.open(CookLogDialogComponent, {
      data: {
        recipeId: entry.recipe.id,
        recipeTitle: entry.displayTitle,
        targetServings: entry.targetServings,
        mealPlanEntryId: entry.id,
      },
      width: '520px',
      maxWidth: '96vw',
    });
    ref.afterClosed().subscribe((result) => {
      if (result) {
        this.loadCurrentView();
      }
    });
  }

  protected deleteEntry(entry: MealPlanEntryDto): void {
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Remove Meal',
        message: `Remove "${entry.displayTitle}" from your meal plan?`,
        confirmText: 'Remove',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;

      this.mealPlanService.deleteEntry(entry.id).subscribe({
        next: () => {
          this.snackBar.open(`Removed "${entry.displayTitle}".`, 'Close', { duration: 3000 });
          this.loadCurrentView();
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to remove meal.', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  protected openGenerateShoppingListDialog(): void {
    const start = this.activePeriodStart();
    const end = addDaysIso(start, 6);

    const ref = this.dialog.open(GenerateShoppingListDialogComponent, {
      data: {
        startDate: start,
        endDate: end,
      },
      width: '680px',
      maxWidth: '95vw',
    });

    ref.afterClosed().subscribe((result?: ShoppingListGenerationResultDto) => {
      if (!result) {
        return;
      }

      const snack = this.snackBar.open(
        `Generated shopping list for ${result.importedMealsCount} meal(s)`,
        'Open List',
        { duration: 5000 },
      );

      snack.onAction().subscribe(() => {
        this.router.navigate(['/shopping'], {
          queryParams: { listId: result.shoppingList.id },
        });
      });
    });
  }

  protected openDraftMealPlanDialog(): void {
    const ref = this.dialog.open<
      DraftMealPlanDialogComponent,
      DraftMealPlanDialogData,
      MealPlanWeekDto
    >(DraftMealPlanDialogComponent, {
      width: '880px',
      maxWidth: '96vw',
      data: {
        weekStartDate: this.activePeriodStart(),
        existingWeekData: this.weekData(),
      },
    });

    ref.afterClosed().subscribe((updatedWeek) => {
      if (updatedWeek) {
        this.loadCurrentView();
      }
    });
  }

  protected openTemplatesDialog(): void {
    const targetWeekSunday = normalizeToSundayIso(this.activePeriodStart());
    const ref = this.dialog.open<
      MealPlanTemplatesDialogComponent,
      MealPlanTemplatesDialogData,
      MealPlanWeekDto
    >(MealPlanTemplatesDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      data: {
        currentWeekStartDate: targetWeekSunday,
        currentWeekLabel: formatWeekRangeLabel(targetWeekSunday),
        currentWeekEntryCount: this.totalWeekMealsCount(),
      },
    });

    ref.afterClosed().subscribe((updatedWeek) => {
      if (updatedWeek) {
        this.loadCurrentView();
      }
    });
  }

  protected clearCurrentWeek(): void {
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Clear Week Meal Plan',
        message: `Clear all scheduled meals for ${formatWeekRangeLabel(this.activeWeekStart())}? (On-Deck meals will be preserved)`,
        confirmText: 'Clear Week',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;

      this.mealPlanService.clearWeek(this.activeWeekStart(), false).subscribe({
        next: () => {
          this.snackBar.open('Week meal plan cleared.', 'Close', { duration: 3000 });
          this.loadWeek(this.activeWeekStart());
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to clear week.', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  protected onWindowKeyEvent(event: KeyboardEvent): void {
    const nextAlt = event.altKey;
    if (this.isAltPressed() !== nextAlt) {
      this.isAltPressed.set(nextAlt);
      this.syncDragCopyClass();
    }
  }

  protected onWindowBlur(): void {
    this.isAltPressed.set(false);
    this.isDragging.set(false);
    this.syncDragCopyClass();
  }

  protected onDragStarted(event: CdkDragStart): void {
    this.isDragging.set(true);
    const nativeEvt = event.event as MouseEvent | TouchEvent | undefined;
    if (nativeEvt && 'altKey' in nativeEvt) {
      this.isAltPressed.set(Boolean(nativeEvt.altKey));
    }
    this.syncDragCopyClass();
  }

  protected onDragEnded(): void {
    this.isDragging.set(false);
    this.syncDragCopyClass();
  }

  private syncDragCopyClass(): void {
    this.doc.body?.classList.toggle(
      'meal-drag-copy-mode',
      this.isDragging() && this.isAltPressed(),
    );
  }

  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  protected onDrop(event: CdkDragDrop<any>): void {
    const entry = event.item.data as MealPlanEntryDto;
    const dest = event.container.data as DropZoneData;
    const nativeEvt = event.event as MouseEvent | TouchEvent | undefined;
    const isDuplicate =
      Boolean(nativeEvt && 'altKey' in nativeEvt && nativeEvt.altKey) || this.isAltPressed();

    this.isDragging.set(false);
    this.syncDragCopyClass();

    if (
      !isDuplicate &&
      event.previousContainer === event.container &&
      event.previousIndex === event.currentIndex
    ) {
      return;
    }

    if (isDuplicate) {
      const targetWeekStart = dest.isOnDeck
        ? (dest.weekStartDate ?? this.activePeriodStart())
        : null;
      this.mealPlanService
        .createEntry({
          entryType: entry.entryType,
          isOnDeck: dest.isOnDeck,
          weekStartDate: targetWeekStart,
          scheduledDate: dest.isOnDeck ? null : (dest.date ?? null),
          slot: dest.isOnDeck ? null : (dest.slot ?? null),
          recipeId: entry.recipe?.id ?? null,
          targetServings: entry.targetServings,
          sourceMealPlanEntryId:
            entry.entryType === 'Leftovers' ? entry.sourceMealPlanEntryId : null,
          customTitle: entry.customTitle,
          notes: entry.notes,
        })
        .subscribe({
          next: (created) => {
            this.snackBar.open(`Duplicated "${created.displayTitle}"`, 'Close', { duration: 2500 });
            this.loadCurrentView();
          },
          error: (err) => {
            this.snackBar.open(err?.error?.detail || 'Failed to duplicate meal.', 'Close', {
              duration: 4000,
            });
            this.loadCurrentView();
          },
        });
      return;
    }

    this.mealPlanService
      .moveEntry(entry.id, {
        isOnDeck: dest.isOnDeck,
        scheduledDate: dest.date ?? null,
        slot: dest.slot ?? null,
        weekStartDate: dest.weekStartDate ?? this.activePeriodStart(),
        targetSortOrder: event.currentIndex,
      })
      .subscribe({
        next: () => {
          this.loadCurrentView();
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to move meal.', 'Close', {
            duration: 4000,
          });
          this.loadCurrentView();
        },
      });
  }

  protected getDayHeader(dateIso: string) {
    return formatDayHeader(dateIso);
  }

  protected getSlotEntries(day: MealPlanDayDto, slot: MealSlot): MealPlanEntryDto[] {
    return day.entries.filter((e) => e.slot === slot);
  }

  protected toggleMobileOnDeck(): void {
    this.mobileOnDeckOpen.update((v) => !v);
  }
}

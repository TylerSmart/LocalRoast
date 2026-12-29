import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MEAL_SLOTS, MealPlanEntryDto, MealSlot } from '../../../core/models/meal-plan.models';
import { MealPlanService } from '../../../core/services/meal-plan/meal-plan.service';
import { formatDayHeader } from '../../../core/utils/meal-plan-date';

export interface QuickScheduleDialogData {
  entry: MealPlanEntryDto;
  dayIsos: string[];
}

@Component({
  selector: 'app-quick-schedule-dialog',
  imports: [
    MatDialogModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './quick-schedule-dialog.component.html',
  styleUrl: './quick-schedule-dialog.component.scss',
})
export class QuickScheduleDialogComponent {
  protected readonly data = inject<QuickScheduleDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(
    MatDialogRef<QuickScheduleDialogComponent, MealPlanEntryDto | undefined>,
  );
  private readonly mealPlanService = inject(MealPlanService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly slots = MEAL_SLOTS;
  protected readonly selectedDate = signal<string | null>(null);
  protected readonly isSaving = signal<boolean>(false);

  protected readonly dayOptions = computed(() =>
    this.data.dayIsos.map((iso) => ({
      iso,
      ...formatDayHeader(iso),
    })),
  );

  protected pickDay(dayIso: string): void {
    this.selectedDate.set(dayIso);
  }

  protected pickSlot(slot: MealSlot): void {
    const scheduledDate = this.selectedDate();
    if (!scheduledDate || this.isSaving()) return;

    this.isSaving.set(true);
    this.mealPlanService
      .moveEntry(this.data.entry.id, {
        isOnDeck: false,
        scheduledDate,
        slot,
      })
      .subscribe({
        next: (moved) => {
          this.isSaving.set(false);
          this.snackBar.open(
            `Scheduled "${moved.displayTitle}" for ${scheduledDate} (${slot})`,
            'Close',
            { duration: 3000 },
          );
          this.dialogRef.close(moved);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isSaving.set(false);
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to schedule meal.',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  protected cancel(): void {
    this.dialogRef.close(undefined);
  }
}

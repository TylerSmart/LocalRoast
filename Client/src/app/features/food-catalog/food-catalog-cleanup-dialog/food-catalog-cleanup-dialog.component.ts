import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import {
  MatDialog,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSnackBar } from '@angular/material/snack-bar';
import { forkJoin } from 'rxjs';
import {
  FoodCatalogDuplicateCandidateDto,
  FoodCatalogHygieneSummaryDto,
  foodCategoryLabel,
} from '../../../core/models/food-catalog.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';

@Component({
  selector: 'app-food-catalog-cleanup-dialog',
  imports: [
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
  ],
  templateUrl: './food-catalog-cleanup-dialog.component.html',
  styleUrl: './food-catalog-cleanup-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class FoodCatalogCleanupDialogComponent implements OnInit {
  private readonly catalogService = inject(FoodCatalogService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialogRef = inject(MatDialogRef<FoodCatalogCleanupDialogComponent>);

  readonly summary = signal<FoodCatalogHygieneSummaryDto | null>(null);
  readonly duplicates = signal<FoodCatalogDuplicateCandidateDto[]>([]);
  readonly isLoading = signal<boolean>(true);
  readonly isActing = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly hasMutated = signal<boolean>(false);
  readonly categoryLabel = foodCategoryLabel;

  ngOnInit(): void {
    this.loadDiagnostics();
  }

  loadDiagnostics(): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      summary: this.catalogService.getHygieneSummary(),
      duplicates: this.catalogService.getDuplicateCandidates(100),
    }).subscribe({
      next: ({ summary, duplicates }) => {
        this.summary.set(summary);
        this.duplicates.set(duplicates);
        this.isLoading.set(false);
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isLoading.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to inspect catalog hygiene.',
        );
      },
    });
  }

  mergePair(pair: FoodCatalogDuplicateCandidateDto, reverse = false): void {
    if (this.isActing()) return;
    const target = reverse ? pair.candidateSource : pair.suggestedTarget;
    const source = reverse ? pair.suggestedTarget : pair.candidateSource;

    this.isActing.set(true);
    this.catalogService
      .mergeFoodItems({
        targetFoodItemId: target.id,
        sourceFoodItemIds: [source.id],
        keepSourceNamesAsAliases: true,
      })
      .subscribe({
        next: () => {
          this.isActing.set(false);
          this.hasMutated.set(true);
          this.snackBar.open(`Merged "${source.name}" into "${target.name}"`, 'Close', {
            duration: 3000,
          });
          this.loadDiagnostics();
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isActing.set(false);
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to merge items.',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  alignStapleFlag(pair: FoodCatalogDuplicateCandidateDto): void {
    if (this.isActing()) return;
    const desiredStaple =
      pair.suggestedTarget.isPantryStaple || pair.candidateSource.isPantryStaple;
    this.isActing.set(true);
    this.catalogService
      .bulkUpdateFoodItems({
        foodItemIds: [pair.suggestedTarget.id, pair.candidateSource.id],
        isPantryStaple: desiredStaple,
      })
      .subscribe({
        next: () => {
          this.isActing.set(false);
          this.hasMutated.set(true);
          this.snackBar.open(
            `Aligned pantry staple status for "${pair.suggestedTarget.name}" & "${pair.candidateSource.name}"`,
            'Close',
            { duration: 3000 },
          );
          this.loadDiagnostics();
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isActing.set(false);
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to align staple flag.',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  linkAsChildVariant(pair: FoodCatalogDuplicateCandidateDto): void {
    if (this.isActing()) return;
    this.isActing.set(true);
    this.catalogService
      .bulkUpdateFoodItems({
        foodItemIds: [pair.candidateSource.id],
        parentFoodItemId: pair.suggestedTarget.id,
      })
      .subscribe({
        next: () => {
          this.isActing.set(false);
          this.hasMutated.set(true);
          this.snackBar.open(
            `Linked "${pair.candidateSource.name}" as variant of "${pair.suggestedTarget.name}"`,
            'Close',
            { duration: 3000 },
          );
          this.loadDiagnostics();
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isActing.set(false);
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to link food variant.',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  purgeUnusedOrphans(): void {
    const count = this.summary()?.unusedOrphanCount ?? 0;
    if (count === 0 || this.isActing()) return;

    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Purge Unused Food Items',
        message: `Delete all ${count} unused food catalog items with zero recipe, shopping list, or child variant references?`,
        confirmText: `Purge ${count} Unused`,
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;

      this.isActing.set(true);
      this.catalogService.purgeUnusedFoodItems().subscribe({
        next: (result) => {
          this.isActing.set(false);
          this.hasMutated.set(true);
          this.snackBar.open(
            `Purged ${result.deletedCount} unused food catalog item(s).`,
            'Close',
            { duration: 3500 },
          );
          this.loadDiagnostics();
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isActing.set(false);
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to purge unused food items.',
            'Close',
            { duration: 4000 },
          );
        },
      });
    });
  }

  close(): void {
    this.dialogRef.close(this.hasMutated());
  }
}

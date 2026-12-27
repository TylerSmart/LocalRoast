import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { firstValueFrom } from 'rxjs';
import {
  DuplicateFoodItemGroupSuggestionDto,
  DuplicateFoodItemMemberDto,
  DuplicateRecipeIngredientEditPreviewDto,
  FoodCategory,
  MergeFoodItemsRequest,
  RecipeIngredientMergePatchInput,
  foodCategoryLabel,
} from '../../../core/models/food-catalog.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';

export interface DuplicateFoodItemsDialogData {
  categoryFilter?: FoodCategory | null;
  searchFilter?: string | null;
}

export interface DuplicateFoodItemsDialogResult {
  mergedGroupCount: number;
  mergedSourceCount: number;
}

interface TargetMemberOption {
  id: string;
  name: string;
  category: FoodCategory;
  isPantryStaple: boolean;
  referencedRecipeCount: number;
  referencedShoppingListItemCount: number;
  aliases: string[];
  suggestedKeepAsAlias: boolean;
}

interface EditableSourceState {
  member: DuplicateFoodItemMemberDto;
  included: boolean;
  keepAsAlias: boolean;
}

interface EditableRecipePatchState {
  preview: DuplicateRecipeIngredientEditPreviewDto;
  applyEdit: boolean;
  proposedDisplayName: string;
  proposedPreparationNote: string;
}

interface EditableDuplicateGroup {
  groupId: string;
  targetFoodItemId: string;
  targetCurrentName: string;
  allMembers: TargetMemberOption[];
  suggestedCanonicalName: string;
  suggestedCategory: FoodCategory;
  reason: string;
  sources: EditableSourceState[];
  recipeEdits: EditableRecipePatchState[];
  isApplying: boolean;
  errorMessage: string | null;
}

@Component({
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
    MatTooltipModule,
  ],
  selector: 'app-duplicate-food-items-dialog',
  templateUrl: './duplicate-food-items-dialog.component.html',
  styleUrl: './duplicate-food-items-dialog.component.scss',
})
export class DuplicateFoodItemsDialogComponent implements OnInit {
  protected readonly data = inject<DuplicateFoodItemsDialogData | null>(MAT_DIALOG_DATA, {
    optional: true,
  });
  protected readonly dialogRef = inject(
    MatDialogRef<DuplicateFoodItemsDialogComponent, DuplicateFoodItemsDialogResult>,
  );
  private readonly foodCatalogService = inject(FoodCatalogService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly categoryLabel = foodCategoryLabel;
  protected readonly isScanning = signal<boolean>(false);
  protected readonly isApplyingAll = signal<boolean>(false);
  protected readonly scanError = signal<string | null>(null);
  protected readonly modelUsed = signal<string | null>(null);
  protected readonly totalScanned = signal<number>(0);
  protected readonly clustersEvaluated = signal<number>(0);
  protected readonly groups = signal<EditableDuplicateGroup[]>([]);
  protected readonly useActiveFilters = signal<boolean>(
    Boolean(this.data?.categoryFilter || this.data?.searchFilter?.trim()),
  );
  protected readonly mergedGroupCount = signal<number>(0);
  protected readonly mergedSourceCount = signal<number>(0);

  protected readonly hasActiveFilterContext = computed(() =>
    Boolean(this.data?.categoryFilter || this.data?.searchFilter?.trim()),
  );
  protected readonly applicableGroupCount = computed(
    () => this.groups().filter((g) => this.canApplyGroup(g)).length,
  );
  protected readonly isBusy = computed(
    () => this.isScanning() || this.isApplyingAll() || this.groups().some((g) => g.isApplying),
  );

  ngOnInit(): void {
    this.scanForDuplicates();
  }

  scanForDuplicates(): void {
    if (this.isBusy()) {
      return;
    }

    this.isScanning.set(true);
    this.scanError.set(null);

    const applyFilters = this.useActiveFilters();
    this.foodCatalogService
      .suggestDuplicates({
        category: applyFilters ? (this.data?.categoryFilter ?? null) : null,
        search: applyFilters ? this.data?.searchFilter?.trim() || null : null,
        maxGroups: 15,
      })
      .subscribe({
        next: (res) => {
          this.modelUsed.set(res.modelUsed);
          this.totalScanned.set(res.totalCatalogItemsScanned);
          this.clustersEvaluated.set(res.candidateClustersEvaluated);
          this.groups.set(res.groups.map((g) => this.toEditableGroup(g)));
          this.isScanning.set(false);
        },
        error: (err) => {
          this.isScanning.set(false);
          this.scanError.set(
            err?.error?.detail ||
              err?.error?.title ||
              'Failed to scan food catalog for duplicate ingredients.',
          );
        },
      });
  }

  onToggleFilterScope(useFilters: boolean): void {
    this.useActiveFilters.set(useFilters);
    this.scanForDuplicates();
  }

  onTargetChange(groupId: string, newTargetId: string): void {
    this.groups.update((list) =>
      list.map((group) => {
        if (group.groupId !== groupId || group.targetFoodItemId === newTargetId) {
          return group;
        }
        const nextTarget = group.allMembers.find((m) => m.id === newTargetId);
        if (!nextTarget) {
          return group;
        }

        const prevKeepAlias = new Map<string, boolean>(
          group.sources.map((s) => [s.member.foodItemId, s.keepAsAlias]),
        );

        const nextSources: EditableSourceState[] = group.allMembers
          .filter((m) => m.id !== newTargetId)
          .map((m) => ({
            member: {
              foodItemId: m.id,
              name: m.name,
              category: m.category,
              isPantryStaple: m.isPantryStaple,
              referencedRecipeCount: m.referencedRecipeCount,
              referencedShoppingListItemCount: m.referencedShoppingListItemCount,
              aliases: m.aliases,
              suggestedKeepAsAlias: m.suggestedKeepAsAlias,
            },
            included: true,
            keepAsAlias: prevKeepAlias.get(m.id) ?? m.suggestedKeepAsAlias,
          }));

        return {
          ...group,
          targetFoodItemId: newTargetId,
          targetCurrentName: nextTarget.name,
          sources: nextSources,
          errorMessage: null,
        };
      }),
    );
  }

  canApplyGroup(group: EditableDuplicateGroup): boolean {
    const hasSources = group.sources.some((s) => s.included);
    const hasValidName = group.suggestedCanonicalName.trim().length > 0;
    const hasValidEdits = group.recipeEdits
      .filter((e) => e.applyEdit)
      .every((e) => e.proposedDisplayName.trim().length > 0);
    return hasSources && hasValidName && hasValidEdits && !group.isApplying;
  }

  dismissGroup(groupId: string): void {
    this.groups.update((list) => list.filter((g) => g.groupId !== groupId));
  }

  async applyGroup(group: EditableDuplicateGroup): Promise<void> {
    if (!this.canApplyGroup(group)) {
      return;
    }

    this.setGroupApplying(group.groupId, true, null);
    try {
      const request = this.buildMergeRequest(group);
      const result = await firstValueFrom(this.foodCatalogService.mergeFoodItems(request));

      this.mergedGroupCount.update((c) => c + 1);
      this.mergedSourceCount.update((c) => c + result.mergedSourceCount);
      this.groups.update((list) => list.filter((g) => g.groupId !== group.groupId));

      const updatedSuffix =
        (result.updatedRecipeIngredientCount ?? 0) > 0
          ? ` and updated ${result.updatedRecipeIngredientCount} recipe ingredient(s)`
          : '';
      this.snackBar.open(
        `Combined ${result.mergedSourceCount} item(s) into "${result.targetFoodItem.name}"${updatedSuffix}`,
        'Close',
        { duration: 4000 },
      );
    } catch (err: unknown) {
      const e = err as { error?: { detail?: string; title?: string } };
      this.setGroupApplying(
        group.groupId,
        false,
        e?.error?.detail || e?.error?.title || 'Failed to combine duplicate group.',
      );
    }
  }

  async applyAllGroups(): Promise<void> {
    if (this.isBusy() || this.applicableGroupCount() === 0) {
      return;
    }

    this.isApplyingAll.set(true);
    const snapshot = this.groups().filter((g) => this.canApplyGroup(g));
    let combinedInRun = 0;

    for (const group of snapshot) {
      const current = this.groups().find((g) => g.groupId === group.groupId);
      if (!current || !this.canApplyGroup(current)) {
        continue;
      }

      this.setGroupApplying(current.groupId, true, null);
      try {
        const request = this.buildMergeRequest(current);
        const result = await firstValueFrom(this.foodCatalogService.mergeFoodItems(request));
        combinedInRun++;
        this.mergedGroupCount.update((c) => c + 1);
        this.mergedSourceCount.update((c) => c + result.mergedSourceCount);
        this.groups.update((list) => list.filter((g) => g.groupId !== current.groupId));
      } catch (err: unknown) {
        const e = err as { error?: { detail?: string; title?: string } };
        this.setGroupApplying(
          current.groupId,
          false,
          e?.error?.detail || e?.error?.title || 'Failed to combine duplicate group.',
        );
      }
    }

    this.isApplyingAll.set(false);
    if (combinedInRun > 0) {
      this.snackBar.open(
        `Combined ${combinedInRun} duplicate ${combinedInRun === 1 ? 'group' : 'groups'}.`,
        'Close',
        { duration: 4000 },
      );
    }
  }

  closeDialog(): void {
    this.dialogRef.close({
      mergedGroupCount: this.mergedGroupCount(),
      mergedSourceCount: this.mergedSourceCount(),
    });
  }

  private setGroupApplying(
    groupId: string,
    isApplying: boolean,
    errorMessage: string | null,
  ): void {
    this.groups.update((list) =>
      list.map((g) => (g.groupId === groupId ? { ...g, isApplying, errorMessage } : g)),
    );
  }

  private buildMergeRequest(group: EditableDuplicateGroup): MergeFoodItemsRequest {
    const includedSources = group.sources.filter((s) => s.included);
    const explicitAliasesToKeep = includedSources
      .filter((s) => s.keepAsAlias)
      .map((s) => s.member.name);

    const recipeIngredientPatches: RecipeIngredientMergePatchInput[] = group.recipeEdits
      .filter((e) => e.applyEdit && e.proposedDisplayName.trim().length > 0)
      .map((e) => ({
        recipeIngredientId: e.preview.recipeIngredientId,
        displayName: e.proposedDisplayName.trim(),
        preparationNote: e.proposedPreparationNote.trim() || null,
      }));

    return {
      targetFoodItemId: group.targetFoodItemId,
      sourceFoodItemIds: includedSources.map((s) => s.member.foodItemId),
      keepSourceNamesAsAliases: explicitAliasesToKeep.length > 0,
      targetCanonicalName: group.suggestedCanonicalName.trim() || null,
      explicitAliasesToKeep,
      recipeIngredientPatches,
    };
  }

  private toEditableGroup(dto: DuplicateFoodItemGroupSuggestionDto): EditableDuplicateGroup {
    const targetOption: TargetMemberOption = {
      id: dto.targetFoodItemId,
      name: dto.targetCurrentName,
      category: dto.suggestedCategory,
      isPantryStaple: false,
      referencedRecipeCount: dto.affectedRecipeIngredients.filter(
        (r) => r.currentFoodItemId === dto.targetFoodItemId,
      ).length,
      referencedShoppingListItemCount: 0,
      aliases: [],
      suggestedKeepAsAlias: false,
    };

    const sourceOptions: TargetMemberOption[] = dto.duplicateSources.map((s) => ({
      id: s.foodItemId,
      name: s.name,
      category: s.category,
      isPantryStaple: s.isPantryStaple,
      referencedRecipeCount: s.referencedRecipeCount,
      referencedShoppingListItemCount: s.referencedShoppingListItemCount,
      aliases: s.aliases,
      suggestedKeepAsAlias: s.suggestedKeepAsAlias,
    }));

    return {
      groupId: dto.groupId,
      targetFoodItemId: dto.targetFoodItemId,
      targetCurrentName: dto.targetCurrentName,
      allMembers: [targetOption, ...sourceOptions],
      suggestedCanonicalName: dto.suggestedCanonicalName,
      suggestedCategory: dto.suggestedCategory,
      reason: dto.reason,
      sources: dto.duplicateSources.map((s) => ({
        member: s,
        included: true,
        keepAsAlias: s.suggestedKeepAsAlias,
      })),
      recipeEdits: dto.affectedRecipeIngredients.map((r) => ({
        preview: r,
        applyEdit: r.hasChanges,
        proposedDisplayName: r.proposedDisplayName,
        proposedPreparationNote: r.proposedPreparationNote ?? '',
      })),
      isApplying: false,
      errorMessage: null,
    };
  }
}

import { RecipeAttachmentViewerDialogComponent } from '../recipe-attachment-viewer-dialog/recipe-attachment-viewer-dialog.component';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, DestroyRef, ElementRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subscription, interval } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { MealPlanEntryDto } from '../../../core/models/meal-plan.models';
import {
  CookLogDto,
  RecipeAttachmentDto,
  RecipeDetailDto,
  RecipeIngredientDto,
  RecipeStepDto,
  SimilarRecipeDto,
  SubRecipePreviewDto,
  UnitSystem,
} from '../../../core/models/recipe.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { IngestionService } from '../../../core/services/ingestion/ingestion.service';
import { AiKitchenHelperService } from '../../../core/services/ai-helpers/ai-kitchen-helper.service';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { KitchenTimerService } from '../../../core/services/kitchen-timer/kitchen-timer.service';
import { FoodItemDto } from '../../../core/models/food-catalog.models';
import {
  FoodItemDialogComponent,
  FoodItemDialogData,
} from '../../food-catalog/food-item-dialog/food-item-dialog.component';
import {
  FormattedQuantityResult,
  computeSubRecipeBatchMultiplier,
  formatDuration,
  formatIngredientReplacement,
  formatMinutes,
  scaleIngredient,
  scaleYieldDisplay,
  stripOuterParentheses,
} from '../../../core/utils/culinary-math';
import {
  calculatePanScaling,
  detectBakingPanInRecipe,
} from '../../../core/utils/kitchen-converter';
import { BAKING_PANS } from '../../../core/utils/kitchen-reference-data';
import { formatIngredientUseLines, ingredientUses } from '../../../core/utils/step-instruction';
import {
  parseEnumParam,
  parseOneBasedIndexSetParam,
  parsePositiveFloatParam,
  queryParamsMatch,
  serializeZeroBasedIndicesParam,
} from '../../../core/utils/query-param-state';
import {
  ContiguousSectionGroup,
  groupContiguousBySection,
} from '../../../core/utils/section-grouping';
import { createIngredientHighlightController } from '../../../core/utils/ingredient-highlight';
import { RecipeDescriptionComponent } from '../../../shared/components/recipe-description/recipe-description.component';
import { StepInstructionComponent } from '../../../shared/components/step-instruction/step-instruction.component';
import { getTodayIsoLocal } from '../../../core/utils/meal-plan-date';
import { shouldShowTimerLabel } from '../../../core/utils/step-token-parser';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  MealPlanEntryDialogComponent,
  MealPlanEntryDialogData,
} from '../../meal-plans/meal-plan-entry-dialog/meal-plan-entry-dialog.component';
import {
  RecipeOrganizationDialogComponent,
  RecipeOrganizationDialogData,
} from '../recipe-organization-dialog/recipe-organization-dialog.component';
import {
  RecipeShareDialogComponent,
  RecipeShareDialogData,
} from '../recipe-share-dialog/recipe-share-dialog.component';
import { ShoppingListGenerationResultDto } from '../../../core/models/shopping.models';
import { CookLogDialogComponent } from '../cook-log-dialog/cook-log-dialog.component';
import { AddRecipeToListDialogComponent } from '../../shopping/add-recipe-to-list-dialog/add-recipe-to-list-dialog.component';
import { IngredientSubstitutionDialogComponent } from '../ingredient-substitution-dialog/ingredient-substitution-dialog.component';
import {
  KitchenQuestionDialogComponent,
  KitchenQuestionDialogData,
} from '../kitchen-question-dialog/kitchen-question-dialog.component';
import { Title } from '@angular/platform-browser';
import { AuthService } from '../../../core/services/auth/auth.service';

export interface ScaledIngredientItem {
  ingredient: RecipeIngredientDto;
  scaled: FormattedQuantityResult;
  displayQuantityAndUnit: string;
}

export interface ScaledStepItem {
  step: RecipeStepDto;
}

export type IngredientSectionGroup = ContiguousSectionGroup<ScaledIngredientItem>;

export type StepSectionGroup = ContiguousSectionGroup<ScaledStepItem>;

@Component({
  imports: [
    FormsModule,
    RouterLink,
    DatePipe,
    DecimalPipe,
    MatCardModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatIconModule,
    MatChipsModule,
    MatDividerModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatInputModule,
    MatMenuModule,
    MatSelectModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    RecipeDescriptionComponent,
    StepInstructionComponent,
  ],
  selector: 'app-recipe-detail',
  templateUrl: './recipe-detail.component.html',
  styleUrl: './recipe-detail.component.scss',
})
export class RecipeDetailComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly recipeService = inject(RecipeService);
  private readonly ingestionService = inject(IngestionService);
  private readonly foodCatalogService = inject(FoodCatalogService);
  protected readonly kitchenTimerService = inject(KitchenTimerService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly authService = inject(AuthService);
  readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  protected readonly aiHelper = inject(AiKitchenHelperService);
  private readonly title = inject(Title);
  private readonly elementRef = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly ingredientHighlight = createIngredientHighlightController();

  protected readonly highlightedIngredientId = this.ingredientHighlight.highlightedIngredientId;

  constructor() {
    this.destroyRef.onDestroy(() => this.ingredientHighlight.clear());
  }

  protected highlightIngredient(id: string | null): void {
    this.ingredientHighlight.highlight(id);
  }

  protected scrollToIngredient(id: string): void {
    this.ingredientHighlight.scrollTo(this.elementRef.nativeElement, id);
  }

  protected readonly recipe = signal<RecipeDetailDto | null>(null);
  protected readonly similarRecipes = signal<SimilarRecipeDto[]>([]);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly errorMessage = signal<string | null>(null);

  // Culinary scaling & units state
  protected readonly targetServings = signal<number>(4);
  protected readonly targetSystem = signal<UnitSystem>('Original');
  protected readonly checkedIngredients = signal<Record<string, boolean>>({});
  protected readonly isEditingServings = signal<boolean>(false);
  protected readonly servingsInputDraft = signal<string>('');
  protected readonly showReverseScalePanel = signal<boolean>(false);
  protected readonly reverseScaleIngredientId = signal<string>('');
  protected readonly reverseScaleAvailableQty = signal<number | null>(null);
  protected readonly targetBakingPanId = signal<string | null>(null);
  protected readonly isForking = signal<boolean>(false);
  protected readonly isPromotingCover = signal<boolean>(false);
  protected readonly bakingPans = BAKING_PANS;
  protected readonly isUploadingAttachment = signal<boolean>(false);
  protected readonly isRerunningIngestion = signal<boolean>(false);
  protected readonly isQueueingRefinement = signal<boolean>(false);
  protected readonly isDismissingRefinement = signal<boolean>(false);
  protected readonly openingFoodItemId = signal<string | null>(null);
  protected readonly formatMinutes = formatMinutes;
  protected readonly formatReplacement = formatIngredientReplacement;
  protected readonly cleanPrepNote = stripOuterParentheses;
  private lightboxDialogRef: MatDialogRef<RecipeAttachmentViewerDialogComponent> | null = null;
  private refinementPollSub: Subscription | null = null;

  protected readonly hasRefinementModel = computed(() =>
    Boolean(this.aiHelper.hasRefinementModel?.()),
  );

  protected readonly isRefinementQueuedOrRunning = computed(() => {
    const status = this.recipe()?.refinementStatus;
    return status === 'Queued' || status === 'Running';
  });

  protected readonly canRefineRecipe = computed(() => {
    const r = this.recipe();
    if (!r || r.status === 'Archived') {
      return false;
    }
    return this.hasRefinementModel() || this.isRefinementQueuedOrRunning();
  });

  protected readonly refineMenuLabel = computed(() => {
    if (this.isQueueingRefinement()) {
      return 'Queueing Refinement...';
    }
    const r = this.recipe();
    if (r?.refinementStatus === 'Running') {
      return 'Refining Recipe...';
    }
    if (r?.refinementStatus === 'Queued') {
      return 'Refinement Queued...';
    }
    return r?.refinedModel ? 'Re-run Refinement' : 'Refine Recipe';
  });

  protected readonly refineMenuTooltip = computed(() => {
    const model = this.aiHelper.refineModel?.();
    return model
      ? `Run refinement via ${model} now (runs even when the queue is paused)`
      : 'Run refinement now (runs even when the queue is paused)';
  });

  protected readonly latestCookNote = computed<CookLogDto | null>(() => {
    const logs = this.recipe()?.cookLogs;
    if (!logs || logs.length === 0) return null;
    return logs.find((l) => !!l.notes && l.notes.trim().length > 0) ?? null;
  });

  protected readonly scaleFactor = computed(() => {
    const r = this.recipe();
    if (!r || r.baseServings <= 0) {
      return 1;
    }
    return this.targetServings() / r.baseServings;
  });

  protected readonly scaledYieldDisplay = computed(() =>
    scaleYieldDisplay(this.recipe()?.yieldDisplay, this.scaleFactor(), this.targetSystem()),
  );

  protected readonly reverseScalableIngredients = computed(() =>
    (this.recipe()?.ingredients ?? []).filter((ing) => ing.quantity != null && ing.quantity > 0),
  );

  protected readonly selectedReverseScaleIngredient = computed(() => {
    const list = this.reverseScalableIngredients();
    const id = this.reverseScaleIngredientId();
    return list.find((i) => i.id === id) ?? list[0] ?? null;
  });

  protected readonly detectedBakingPan = computed(() => {
    const r = this.recipe();
    if (!r) return null;
    return detectBakingPanInRecipe({
      title: r.title,
      yieldDisplay: r.yieldDisplay,
      notes: r.storageReheatNotes,
      stepInstructions: r.steps.map((s) => s.instruction),
    });
  });

  protected readonly panScalingPreview = computed(() => {
    const src = this.detectedBakingPan();
    const dst = this.targetBakingPanId();
    if (!src || !dst || src.id === dst) {
      return null;
    }
    return calculatePanScaling(src.id, dst);
  });
  protected readonly measurementPreferences = signal<Record<string, boolean>>({});

  toggleIngredientMeasurement(ingredient: RecipeIngredientDto): void {
    this.measurementPreferences.update((current) => ({
      ...current,
      [ingredient.id]: !(current[ingredient.id] ?? ingredient.preferAlternativeMeasurement),
    }));
    this.syncQueryParams();
  }

  // Map of ingredientId -> Scaled item for fast step callout resolution
  protected readonly scaledIngredientsMap = computed(() => {
    const r = this.recipe();
    const factor = this.scaleFactor();
    const sys = this.targetSystem();
    const map = new Map<string, ScaledIngredientItem>();

    if (!r) {
      return map;
    }

    for (const original of r.ingredients) {
      const ing = {
        ...original,
        preferAlternativeMeasurement:
          this.measurementPreferences()[original.id] ?? original.preferAlternativeMeasurement,
      };
      const scaled = scaleIngredient(ing, factor, sys);

      const qtyAndUnit = scaled.formattedMeasurement;

      map.set(ing.id, {
        ingredient: ing,
        scaled,
        displayQuantityAndUnit: qtyAndUnit,
      });
    }

    return map;
  });

  protected readonly displayIngredients = computed(() =>
    Array.from(this.scaledIngredientsMap().values()).map((item) => item.ingredient),
  );

  /** ingredientId -> divided use lines when the ingredient is split across tagged step amounts. */
  protected readonly ingredientUsesMap = computed(() => {
    const r = this.recipe();
    const result = new Map<string, string[]>();
    if (!r) return result;
    const ingredients = this.displayIngredients();
    for (const item of this.scaledIngredientsMap().values()) {
      const uses = ingredientUses(
        r.steps,
        item.ingredient.id,
        ingredients,
        this.scaleFactor(),
        this.targetSystem(),
      );
      if (uses.length > 1) {
        result.set(item.ingredient.id, formatIngredientUseLines(uses));
      }
    }
    return result;
  });

  // Ingredients grouped by contiguous section
  protected readonly groupedIngredients = computed<IngredientSectionGroup[]>(() => {
    const r = this.recipe();
    const map = this.scaledIngredientsMap();
    if (!r) {
      return [];
    }

    const items: ScaledIngredientItem[] = [];
    for (const ing of r.ingredients) {
      const item = map.get(ing.id);
      if (item) {
        items.push(item);
      }
    }

    return groupContiguousBySection(items, (item) => item.ingredient.sectionName);
  });

  // Steps grouped by contiguous section
  protected readonly groupedSteps = computed<StepSectionGroup[]>(() => {
    const r = this.recipe();
    if (!r) {
      return [];
    }

    return groupContiguousBySection(
      r.steps.map((step) => ({ step })),
      (item) => item.step.sectionName,
    );
  });

  ngOnInit(): void {
    this.destroyRef.onDestroy(() => this.stopRefinementPolling());
    this.aiHelper.checkStatus().subscribe();
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const id = params.get('id');
      if (id) {
        this.loadRecipe(id);
      }
    });
  }

  openIngredientSubstitution(item: ScaledIngredientItem): void {
    const r = this.recipe();
    if (!r) return;

    this.dialog.open(IngredientSubstitutionDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        recipeId: r.id,
        recipeIngredientId: item.ingredient.id,
        ingredientDisplayName: item.ingredient.displayName,
        scaledAmountDisplay: item.displayQuantityAndUnit,
        targetServings: this.targetServings(),
      },
    });
  }

  openKitchenQuestion(context: Partial<KitchenQuestionDialogData> = {}): void {
    const recipe = this.recipe();
    if (!recipe) return;

    this.dialog.open(KitchenQuestionDialogComponent, {
      width: '560px',
      maxWidth: 'calc(100vw - 24px)',
      maxHeight: '90vh',
      autoFocus: 'textarea',
      data: { ...context, recipeId: recipe.id, recipeTitle: recipe.title },
    });
  }

  openFoodItemDialog(foodItemId: string): void {
    if (this.openingFoodItemId()) {
      return;
    }

    this.openingFoodItemId.set(foodItemId);
    this.foodCatalogService.getFoodItemById(foodItemId).subscribe({
      next: (foodItem) => {
        this.openingFoodItemId.set(null);
        const dialogRef = this.dialog.open<
          FoodItemDialogComponent,
          FoodItemDialogData,
          FoodItemDto | null
        >(FoodItemDialogComponent, {
          width: '460px',
          maxWidth: '95vw',
          data: { item: foodItem },
        });

        dialogRef.afterClosed().subscribe((updated) => {
          if (!updated) {
            return;
          }

          this.applyUpdatedFoodItemToRecipe(updated);
          this.snackBar.open(`Updated "${updated.name}"`, 'Close', { duration: 3000 });
        });
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.openingFoodItemId.set(null);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to load food item.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  private applyUpdatedFoodItemToRecipe(updated: FoodItemDto): void {
    this.recipe.update((current) => {
      if (!current) {
        return current;
      }

      const mapIngredient = (ing: RecipeIngredientDto): RecipeIngredientDto => ({
        ...ing,
        foodItemName: ing.foodItemId === updated.id ? updated.name : ing.foodItemName,
        isPantryStaple: ing.foodItemId === updated.id ? updated.isPantryStaple : ing.isPantryStaple,
        replacements: ing.replacements?.map((rep) =>
          rep.foodItemId === updated.id
            ? {
                ...rep,
                foodItemName: updated.name,
                isPantryStaple: updated.isPantryStaple,
              }
            : rep,
        ),
      });

      return {
        ...current,
        ingredients: current.ingredients.map(mapIngredient),
        linkedSubRecipes: current.linkedSubRecipes.map((sub) => ({
          ...sub,
          ingredients: sub.ingredients.map(mapIngredient),
        })),
      };
    });
  }

  loadRecipe(id: string): void {
    this.stopRefinementPolling();
    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.similarRecipes.set([]);

    this.recipeService.getRecipeById(id).subscribe({
      next: (detail) => {
        this.recipe.set(detail);
        this.restoreStateFromQueryParams(detail);
        this.title.setTitle(`LocalRoast | ${detail.title}`);
        this.isLoading.set(false);
        this.loadSimilarRecipes(detail.id);
        if (detail.refinementStatus === 'Queued' || detail.refinementStatus === 'Running') {
          this.startRefinementPolling(detail.id);
        }
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isLoading.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to load recipe details.',
        );
      },
    });
  }

  private loadSimilarRecipes(recipeId: string): void {
    this.recipeService.getSimilarRecipes?.(recipeId, 6)?.subscribe({
      next: (similar) => {
        if (this.recipe()?.id === recipeId) {
          this.similarRecipes.set(similar ?? []);
        }
      },
      error: () => {
        // Non-blocking supplementary strip
      },
    });
  }

  private startRefinementPolling(recipeId: string): void {
    this.stopRefinementPolling();
    this.refinementPollSub = interval(2000)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.recipeService.getRecipeById(recipeId).subscribe({
          next: (detail) => {
            if (this.recipe()?.id !== recipeId) {
              this.stopRefinementPolling();
              return;
            }
            const wasActive = this.isRefinementQueuedOrRunning();
            this.recipe.set(detail);
            this.title.setTitle(`LocalRoast | ${detail.title}`);

            if (detail.refinementStatus !== 'Queued' && detail.refinementStatus !== 'Running') {
              this.stopRefinementPolling();
              if (wasActive && detail.refinementStatus !== 'Failed') {
                const suffix = detail.refinedModel ? ` via ${detail.refinedModel}` : '';
                this.snackBar.open(`Refinement complete${suffix}.`, 'Close', {
                  duration: 4000,
                });
              }
            }
          },
          error: () => {
            // Keep polling quietly on transient network hiccups
          },
        });
      });
  }

  private stopRefinementPolling(): void {
    if (this.refinementPollSub) {
      this.refinementPollSub.unsubscribe();
      this.refinementPollSub = null;
    }
  }

  openAddToShoppingListDialog(): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    const hasSubRecipes = r.ingredients.some((i) => !!i.linkedRecipeId);

    const ref = this.dialog.open(AddRecipeToListDialogComponent, {
      data: {
        recipeId: r.id,
        recipeTitle: r.title,
        targetServings: this.targetServings(),
        hasSubRecipes,
      },
      width: '520px',
      maxWidth: '95vw',
    });

    ref.afterClosed().subscribe((result?: ShoppingListGenerationResultDto) => {
      if (!result) {
        return;
      }

      const snack = this.snackBar.open(
        `Added ingredients to ${result.shoppingList.name}`,
        'View List',
        { duration: 5000 },
      );

      snack.onAction().subscribe(() => {
        this.router.navigate(['/shopping'], {
          queryParams: { listId: result.shoppingList.id },
        });
      });
    });
  }

  openPlanMealDialog(): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    const ref = this.dialog.open<
      MealPlanEntryDialogComponent,
      MealPlanEntryDialogData,
      MealPlanEntryDto
    >(MealPlanEntryDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        initialDate: getTodayIsoLocal(),
        initialSlot: 'Dinner',
        initialIsOnDeck: false,
        preselectedRecipe: {
          id: r.id,
          title: r.title,
          baseServings: r.baseServings,
          thumbnailImagePath: r.thumbnailImagePath,
        },
        initialTargetServings: this.targetServings(),
      },
    });

    ref.afterClosed().subscribe((created) => {
      if (created) {
        const snackRef = this.snackBar.open(
          `Planned "${r.title}" for meal plan!`,
          'View Meal Plan',
          { duration: 5000 },
        );
        snackRef.onAction().subscribe(() => {
          this.router.navigate(['/meal-plan']);
        });
      }
    });
  }

  openOrganizeDialog(): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    const ref = this.dialog.open<
      RecipeOrganizationDialogComponent,
      RecipeOrganizationDialogData,
      RecipeDetailDto
    >(RecipeOrganizationDialogComponent, {
      width: '520px',
      maxWidth: '95vw',
      data: {
        recipeId: r.id,
        recipeTitle: r.title,
        initialCollectionIds: r.collections.map((c) => c.id),
        initialTagIds: r.tags.map((t) => t.id),
      },
    });

    ref.afterClosed().subscribe((updated) => {
      if (updated) {
        this.recipe.set(updated);
        this.snackBar.open('Recipe collections & tags updated!', 'Close', { duration: 3000 });
      }
    });
  }

  openShareDialog(): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    this.dialog.open<RecipeShareDialogComponent, RecipeShareDialogData>(
      RecipeShareDialogComponent,
      {
        width: '560px',
        maxWidth: '95vw',
        data: {
          recipeId: r.id,
          recipeTitle: r.title,
          recipeStatus: r.status,
        },
      },
    );
  }

  printRecipe(): void {
    if (typeof globalThis !== 'undefined' && globalThis.print) {
      globalThis.print();
    }
  }

  setMultiplier(mult: number): void {
    const r = this.recipe();
    if (r) {
      const next = Math.max(0.25, Math.min(999, Math.round(r.baseServings * mult * 100) / 100));
      this.targetServings.set(next);
      this.syncQueryParams();
    }
  }

  adjustServings(delta: number): void {
    this.targetServings.update((curr) => {
      const stepDelta = curr <= 1 && delta < 0 ? Math.max(-0.5, delta) : delta;
      const next = Math.round((curr + stepDelta) * 100) / 100;
      if (next < 0.25) {
        return curr <= 0.25 ? curr : 0.25;
      }
      return Math.min(999, next);
    });
    this.syncQueryParams();
  }

  beginEditServings(): void {
    this.servingsInputDraft.set(String(this.targetServings()));
    this.isEditingServings.set(true);
  }

  commitEditServings(): void {
    if (!this.isEditingServings()) return;
    this.isEditingServings.set(false);
    const parsed = Number.parseFloat(this.servingsInputDraft());
    if (Number.isFinite(parsed) && parsed > 0) {
      const clamped = Math.max(0.25, Math.min(999, Math.round(parsed * 100) / 100));
      this.targetServings.set(clamped);
      this.syncQueryParams();
    }
  }

  cancelEditServings(): void {
    this.isEditingServings.set(false);
  }

  toggleReverseScalePanel(): void {
    this.showReverseScalePanel.update((v) => !v);
    if (this.showReverseScalePanel() && !this.reverseScaleIngredientId()) {
      const first = this.reverseScalableIngredients()[0];
      if (first) {
        this.reverseScaleIngredientId.set(first.id);
        this.reverseScaleAvailableQty.set(first.quantity ?? null);
      }
    }
  }

  onReverseIngredientChanged(id: string): void {
    this.reverseScaleIngredientId.set(id);
    const ing = this.reverseScalableIngredients().find((i) => i.id === id);
    if (ing?.quantity != null) {
      this.reverseScaleAvailableQty.set(ing.quantity);
    }
  }

  applyReverseScale(): void {
    const r = this.recipe();
    const ing = this.selectedReverseScaleIngredient();
    const qty = this.reverseScaleAvailableQty();
    if (!r || !ing || !ing.quantity || ing.quantity <= 0 || qty == null || qty <= 0) {
      return;
    }
    const factor = qty / ing.quantity;
    const nextServings = Math.max(
      0.25,
      Math.min(999, Math.round(r.baseServings * factor * 100) / 100),
    );
    this.targetServings.set(nextServings);
    this.showReverseScalePanel.set(false);
    this.syncQueryParams();
  }

  applyPanScaling(): void {
    const r = this.recipe();
    const preview = this.panScalingPreview();
    if (!r || !preview) return;
    const next = Math.max(
      0.25,
      Math.min(999, Math.round(r.baseServings * preview.recommendedMultiplier * 100) / 100),
    );
    this.targetServings.set(next);
    this.syncQueryParams();
    this.snackBar.open(
      `Scaled recipe ${preview.recommendedMultiplier}x for ${preview.toPan.label}.`,
      'Close',
      { duration: 3000 },
    );
  }

  setUnitSystem(system: UnitSystem): void {
    this.targetSystem.set(system);
    this.syncQueryParams();
  }

  toggleIngredientChecked(id: string): void {
    this.checkedIngredients.update((curr) => ({
      ...curr,
      [id]: !curr[id],
    }));
    this.syncQueryParams();
  }

  private restoreStateFromQueryParams(detail: RecipeDetailDto): void {
    const qp = this.route.snapshot?.queryParamMap;
    const servingsParam = parsePositiveFloatParam(qp?.get('servings'));
    this.targetServings.set(
      servingsParam !== null && servingsParam <= 999 ? servingsParam : detail.baseServings,
    );
    this.targetSystem.set(
      parseEnumParam(qp?.get('units'), ['Original', 'UsCustomary', 'Metric'] as const, 'Original'),
    );

    const checkedIndices = parseOneBasedIndexSetParam(qp?.get('ing'), detail.ingredients.length);
    const nextChecked: Record<string, boolean> = {};
    for (const idx of checkedIndices) {
      nextChecked[detail.ingredients[idx].id] = true;
    }
    this.checkedIngredients.set(nextChecked);

    const altIndices = parseOneBasedIndexSetParam(qp?.get('alt'), detail.ingredients.length);
    const nextPrefs: Record<string, boolean> = {};
    for (const idx of altIndices) {
      const ing = detail.ingredients[idx];
      nextPrefs[ing.id] = !ing.preferAlternativeMeasurement;
    }
    this.measurementPreferences.set(nextPrefs);
  }

  private serializeCheckedIngredientsParam(detail: RecipeDetailDto): string | null {
    const checked = this.checkedIngredients();
    const indices: number[] = [];
    detail.ingredients.forEach((ing, idx) => {
      if (checked[ing.id]) {
        indices.push(idx);
      }
    });
    return serializeZeroBasedIndicesParam(indices);
  }

  private serializeAltMeasurementsParam(detail: RecipeDetailDto): string | null {
    const prefs = this.measurementPreferences();
    const indices: number[] = [];
    detail.ingredients.forEach((ing, idx) => {
      const effective = prefs[ing.id] ?? ing.preferAlternativeMeasurement;
      if (effective !== ing.preferAlternativeMeasurement) {
        indices.push(idx);
      }
    });
    return serializeZeroBasedIndicesParam(indices);
  }

  private syncQueryParams(): void {
    const r = this.recipe();
    if (!r) return;

    const queryParams: Record<string, string | number | null> = {
      servings: this.targetServings() !== r.baseServings ? this.targetServings() : null,
      units: this.targetSystem() !== 'Original' ? this.targetSystem() : null,
      ing: this.serializeCheckedIngredientsParam(r),
      alt: this.serializeAltMeasurementsParam(r),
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

  formatTimerDuration(seconds: number): string {
    return formatDuration(seconds);
  }

  startStepTimer(
    timer: { durationSeconds: number; label: string },
    stepNumber: number | null,
    subRecipe?: SubRecipePreviewDto,
  ): void {
    const r = subRecipe ?? this.recipe();
    if (!r) return;
    const label = shouldShowTimerLabel(timer.label)
      ? timer.label
      : stepNumber
        ? `Step ${stepNumber} timer`
        : 'Kitchen Timer';
    this.kitchenTimerService.startTimer(r.id, r.title, label, timer.durationSeconds, stepNumber);
    this.snackBar.open(
      `Started ${formatDuration(timer.durationSeconds)} timer: ${label}`,
      'Close',
      { duration: 2500 },
    );
  }

  startInlineTimer(
    evt: { label: string; durationSeconds: number },
    stepNumber: number | null,
    subRecipe?: SubRecipePreviewDto,
  ): void {
    this.startStepTimer(
      { label: evt.label, durationSeconds: evt.durationSeconds },
      stepNumber,
      subRecipe,
    );
  }

  subRecipeScaledFactor(
    parentIngredient: RecipeIngredientDto,
    subRecipe: SubRecipePreviewDto,
  ): number {
    return this.scaleFactor() * computeSubRecipeBatchMultiplier(parentIngredient, subRecipe);
  }

  subRecipeCookServings(
    parentIngredient: RecipeIngredientDto,
    subRecipe: SubRecipePreviewDto,
  ): number {
    const base = subRecipe.baseServings > 0 ? subRecipe.baseServings : 1;
    const factor = this.subRecipeScaledFactor(parentIngredient, subRecipe);
    return Math.max(0.5, Math.round(base * factor * 2) / 2);
  }

  protected readonly shouldShowTimerLabel = shouldShowTimerLabel;

  getSubRecipe(subRecipeId: string | null): SubRecipePreviewDto | undefined {
    if (!subRecipeId) {
      return undefined;
    }
    return this.recipe()?.linkedSubRecipes.find((s) => s.id === subRecipeId);
  }

  subRecipeBatchMultiplier(
    parentIngredient: RecipeIngredientDto,
    subRecipe: SubRecipePreviewDto,
  ): number {
    return computeSubRecipeBatchMultiplier(parentIngredient, subRecipe);
  }

  formatSubRecipeBatchLabel(
    parentIngredient: RecipeIngredientDto,
    subRecipe: SubRecipePreviewDto,
  ): string | null {
    const effective =
      this.scaleFactor() * computeSubRecipeBatchMultiplier(parentIngredient, subRecipe);
    if (Math.abs(effective - 1) < 0.01) {
      return null;
    }
    const rounded = Math.round(effective * 100) / 100;
    return `${rounded}x batch`;
  }

  scaleSubRecipeIngredient(
    ingredient: RecipeIngredientDto,
    parentOrQty: RecipeIngredientDto | number | null = null,
    subRecipe?: SubRecipePreviewDto,
  ): string {
    const batchMultiplier =
      typeof parentOrQty === 'number' || parentOrQty === null
        ? (parentOrQty ?? 1)
        : computeSubRecipeBatchMultiplier(parentOrQty, subRecipe);
    const scaled = scaleIngredient(
      ingredient,
      this.scaleFactor() * batchMultiplier,
      this.targetSystem(),
    );
    return [scaled.formattedMeasurement, ingredient.displayName].filter(Boolean).join(' ');
  }

  isTextAttachment(att: RecipeAttachmentDto): boolean {
    if (!att) return false;
    const name = (att.fileName || '').toLowerCase();
    const type = (att.contentType || '').toLowerCase();
    return (
      type === 'text/plain' ||
      type === 'text/markdown' ||
      name.endsWith('.txt') ||
      name.endsWith('.md')
    );
  }

  openAttachmentViewer(initialIndex = 0): void {
    const attachments = this.recipe()?.attachments || [];
    if (attachments.length === 0) return;
    this.dialog.open(RecipeAttachmentViewerDialogComponent, {
      data: { attachments, initialIndex },
      width: '720px',
      maxWidth: '95vw',
      maxHeight: '90vh',
    });
  }

  onAttachmentSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    const r = this.recipe();
    if (!file || !r || this.isUploadingAttachment()) return;

    this.isUploadingAttachment.set(true);
    this.recipeService.addRecipeAttachment(r.id, file).subscribe({
      next: (newAttachment) => {
        this.recipe.update((current) => {
          if (!current) return current;
          const updated = [...(current.attachments || []), newAttachment];
          return { ...current, attachments: updated };
        });
        this.isUploadingAttachment.set(false);
        this.snackBar.open(`Attachment "${newAttachment.fileName}" added!`, 'Close', {
          duration: 3000,
        });
        input.value = '';
      },
      error: (err) => {
        this.isUploadingAttachment.set(false);
        this.snackBar.open(err?.error?.detail || 'Failed to add attachment.', 'Close', {
          duration: 4000,
        });
        input.value = '';
      },
    });
  }

  deleteAttachment(attachmentId: string, event: Event): void {
    event.stopPropagation();
    const r = this.recipe();
    if (!r) return;

    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Attachment',
        message: 'Are you sure you want to remove this attachment from the recipe?',
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;

      this.recipeService.deleteRecipeAttachment(r.id, attachmentId).subscribe({
        next: () => {
          this.recipe.update((current) => {
            if (!current) return current;
            return {
              ...current,
              attachments: (current.attachments || []).filter(
                (a: RecipeAttachmentDto) => a.id !== attachmentId,
              ),
            };
          });
          this.snackBar.open('Attachment removed.', 'Close', { duration: 3000 });
        },
        error: (err) => {
          this.snackBar.open(err?.error?.detail || 'Failed to remove attachment.', 'Close', {
            duration: 4000,
          });
        },
      });
    });
  }

  refineRecipeNow(): void {
    const r = this.recipe();
    if (!r || this.isQueueingRefinement() || this.isRefinementQueuedOrRunning()) {
      return;
    }

    this.isQueueingRefinement.set(true);
    this.recipeService.refineRecipeNow(r.id).subscribe({
      next: (updated) => {
        this.isQueueingRefinement.set(false);
        this.recipe.set(updated);
        const model = this.aiHelper.refineModel?.();
        this.snackBar.open(
          model
            ? `Queued refinement for "${r.title}" via ${model}.`
            : `Queued refinement for "${r.title}".`,
          'Close',
          { duration: 4000 },
        );
        if (updated.refinementStatus === 'Queued' || updated.refinementStatus === 'Running') {
          this.startRefinementPolling(updated.id);
        }
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isQueueingRefinement.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to queue recipe refinement.',
          'Close',
          { duration: 5000 },
        );
      },
    });
  }

  dismissRefinementFailure(): void {
    const r = this.recipe();
    if (!r || this.isDismissingRefinement()) {
      return;
    }

    this.isDismissingRefinement.set(true);
    this.recipeService.dismissRefinementFailure(r.id).subscribe({
      next: (updated) => {
        this.isDismissingRefinement.set(false);
        this.recipe.set(updated);
      },
      error: () => {
        this.isDismissingRefinement.set(false);
      },
    });
  }

  rerunIngestion(): void {
    const r = this.recipe();
    if (!r?.ingestionJobId || this.isRerunningIngestion()) {
      return;
    }

    this.isRerunningIngestion.set(true);
    this.ingestionService.retryJob(r.ingestionJobId).subscribe({
      next: () => {
        this.isRerunningIngestion.set(false);
        this.snackBar.open(
          `Re-queued '${r.title}' for extraction with current LLM model.`,
          'Close',
          { duration: 4000 },
        );
        this.router.navigate(['/ingest']);
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isRerunningIngestion.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to rerun recipe ingestion.',
          'Close',
          { duration: 5000 },
        );
      },
    });
  }

  deleteRecipe(): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Recipe',
        message: `Are you sure you want to delete "${r.title}"?`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) {
        return;
      }

      this.recipeService.deleteRecipe(r.id).subscribe({
        next: () => {
          this.snackBar.open(`Deleted "${r.title}"`, 'Close', { duration: 3000 });
          this.router.navigate(['/recipes']);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Cannot delete recipe.',
            'Close',
            { duration: 5000 },
          );
        },
      });
    });
  }

  startCooking(): void {
    const r = this.recipe();
    if (!r) {
      return;
    }
    const queryParams: Record<string, string | number> = {
      servings: this.targetServings(),
      units: this.targetSystem(),
      from: 'recipe',
    };
    const ingParam = this.serializeCheckedIngredientsParam(r);
    if (ingParam) {
      queryParams['ing'] = ingParam;
    }
    const altParam = this.serializeAltMeasurementsParam(r);
    if (altParam) {
      queryParams['alt'] = altParam;
    }
    this.router.navigate(['/recipes', r.id, 'cook'], { queryParams });
  }

  openCookLogDialog(logToEdit?: CookLogDto): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    const ref = this.dialog.open(CookLogDialogComponent, {
      data: {
        recipeId: r.id,
        recipeTitle: r.title,
        targetServings: this.targetServings(),
        logToEdit,
      },
      width: '520px',
      maxWidth: '96vw',
    });

    ref.afterClosed().subscribe((saved: boolean) => {
      if (saved) {
        this.loadRecipe(r.id);
      }
    });
  }

  deleteCookLog(logId: string): void {
    const r = this.recipe();
    if (!r) {
      return;
    }

    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Cook Log',
        message: 'Are you sure you want to delete this cook log entry?',
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) {
        return;
      }

      this.recipeService.deleteCookLog(r.id, logId).subscribe({
        next: () => {
          this.snackBar.open('Cook log deleted', 'Close', { duration: 3000 });
          this.loadRecipe(r.id);
        },
        error: () => {
          this.snackBar.open('Failed to delete cook log', 'Close', { duration: 3000 });
        },
      });
    });
  }

  openPhotoLightbox(url: string): void {
    this.lightboxDialogRef?.close();
    const ref = this.dialog.open(RecipeAttachmentViewerDialogComponent, {
      data: {
        attachments: [
          {
            id: 'dish-photo',
            sortOrder: 0,
            fileName: 'dish-photo.webp',
            mediaUrlPath: url,
            contentType: 'image/webp',
            fileSizeBytes: 0,
            label: 'Dish photo preview',
            createdAt: '',
          },
        ],
        initialIndex: 0,
      },
      width: '720px',
      maxWidth: '95vw',
      maxHeight: '90vh',
    });
    this.lightboxDialogRef = ref;
    ref.afterClosed?.().subscribe?.(() => {
      if (this.lightboxDialogRef === ref) {
        this.lightboxDialogRef = null;
      }
    });
  }

  closePhotoLightbox(): void {
    this.lightboxDialogRef?.close();
    this.lightboxDialogRef = null;
  }

  forkRecipe(): void {
    const r = this.recipe();
    if (!r || this.isForking()) {
      return;
    }
    this.isForking.set(true);
    this.recipeService.forkRecipe(r.id).subscribe({
      next: (forked) => {
        this.isForking.set(false);
        const snack = this.snackBar.open(`Created variation "${forked.title}"`, 'Edit', {
          duration: 4500,
        });
        snack?.onAction()?.subscribe(() => {
          void this.router.navigate(['/recipes', forked.id, 'edit']);
        });
        void this.router.navigate(['/recipes', forked.id]);
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isForking.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to fork recipe variation.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  promoteCookLogPhoto(cookLogId: string): void {
    const r = this.recipe();
    if (!r || this.isPromotingCover()) {
      return;
    }
    this.isPromotingCover.set(true);
    this.recipeService.promoteCookLogPhotoToCover(r.id, cookLogId).subscribe({
      next: (updated) => {
        this.isPromotingCover.set(false);
        this.recipe.update((curr) =>
          curr
            ? {
                ...curr,
                coverImagePath: updated.coverImagePath,
                thumbnailImagePath: updated.thumbnailImagePath,
              }
            : curr,
        );
        this.snackBar.open('Updated recipe cover photo from cook log.', 'Close', {
          duration: 3000,
        });
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isPromotingCover.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to update recipe cover photo.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }
}

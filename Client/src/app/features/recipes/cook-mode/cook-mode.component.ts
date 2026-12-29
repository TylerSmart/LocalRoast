import { A11yModule } from '@angular/cdk/a11y';
import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatTabsModule } from '@angular/material/tabs';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router } from '@angular/router';
import {
  CookLogDto,
  RecipeDetailDto,
  RecipeIngredientDto,
  RecipeStepDto,
  RecipeStepTimerDto,
  SubRecipePreviewDto,
  UnitSystem,
} from '../../../core/models/recipe.models';
import {
  ActiveKitchenTimer,
  KitchenTimerService,
} from '../../../core/services/kitchen-timer/kitchen-timer.service';
import { KitchenReferenceService } from '../../../core/services/kitchen-reference/kitchen-reference.service';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { WakeLockService } from '../../../core/services/wake-lock/wake-lock.service';
import { SpeechNarrationService } from '../../../core/services/speech-narration/speech-narration.service';
import {
  VoiceCommandEvent,
  VoiceControlService,
} from '../../../core/services/voice-control/voice-control.service';
import { Subscription } from 'rxjs';
import { AiKitchenHelperService } from '../../../core/services/ai-helpers/ai-kitchen-helper.service';
import { IngredientSubstitutionDialogComponent } from '../ingredient-substitution-dialog/ingredient-substitution-dialog.component';
import {
  KitchenQuestionDialogComponent,
  KitchenQuestionDialogData,
} from '../kitchen-question-dialog/kitchen-question-dialog.component';
import {
  FormattedQuantityResult,
  computeSubRecipeBatchMultiplier,
  formatDuration,
  formatIngredientReplacement,
  formatTimerDisplay,
  scaleIngredient,
  scaleYieldDisplay,
  stripOuterParentheses,
} from '../../../core/utils/culinary-math';
import { renderScaledInstruction } from '../../../core/utils/step-instruction';
import {
  formatDimensionDisplay,
  formatTemperatureDisplay,
  parseStepInstruction,
  shouldShowTimerLabel,
} from '../../../core/utils/step-token-parser';
import { StepDimensionToken, StepTemperatureToken } from '../../../core/models/step-token.models';
import {
  parseEnumParam,
  parseOneBasedIndexSetParam,
  parsePositiveFloatParam,
  parsePositiveIntParam,
  parsePositiveIntSetParam,
  parseStringListParam,
  queryParamsMatch,
  serializePositiveIntsParam,
  serializeZeroBasedIndicesParam,
} from '../../../core/utils/query-param-state';
import {
  ContiguousSectionGroup,
  groupContiguousBySection,
} from '../../../core/utils/section-grouping';
import { createIngredientHighlightController } from '../../../core/utils/ingredient-highlight';
import { StepInstructionComponent } from '../../../shared/components/step-instruction/step-instruction.component';
import {
  CookLogDialogComponent,
  CookLogDialogData,
} from '../cook-log-dialog/cook-log-dialog.component';
import { Title } from '@angular/platform-browser';

export interface CookDishSession {
  recipe: RecipeDetailDto;
  targetServings: number;
  targetSystem: UnitSystem;
  activeStepIndex: number;
  checkedIngredients: Record<string, boolean>;
  checkedSteps: Record<string, boolean>;
  measurementPreferences: Record<string, boolean>;
  showPrepView: boolean;
}

export interface MiseEnPlaceSummary {
  preheatTemps: string[];
  equipment: string[];
  prepIngredients: ScaledCookIngredient[];
  subRecipes: SubRecipePreviewDto[];
  hasContent: boolean;
}

export interface ScaledCookIngredient {
  ingredient: RecipeIngredientDto;
  scaled: FormattedQuantityResult;
  displayQuantityAndUnit: string;
}

export interface ScaledCookStep {
  step: RecipeStepDto;
}

export type CookIngredientSection = ContiguousSectionGroup<ScaledCookIngredient>;

@Component({
  imports: [
    A11yModule,
    NgTemplateOutlet,
    FormsModule,
    MatButtonModule,
    MatButtonToggleModule,
    MatIconModule,
    MatCheckboxModule,
    MatExpansionModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatSidenavModule,
    MatTabsModule,
    MatTooltipModule,
    MatDividerModule,
    MatProgressSpinnerModule,
    StepInstructionComponent,
  ],
  selector: 'app-cook-mode',
  templateUrl: './cook-mode.component.html',
  styleUrl: './cook-mode.component.scss',
  host: {
    '(window:keydown)': 'onWindowKeydown($event)',
  },
})
export class CookModeComponent implements OnInit, OnDestroy {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly recipeService = inject(RecipeService);
  protected readonly wakeLockService = inject(WakeLockService);
  protected readonly kitchenTimerService = inject(KitchenTimerService);
  protected readonly speechNarrationService = inject(SpeechNarrationService);
  protected readonly voiceControlService = inject(VoiceControlService);
  protected readonly aiHelper = inject(AiKitchenHelperService);
  private readonly kitchenReferenceService = inject(KitchenReferenceService);
  private readonly dialog = inject(MatDialog);
  private readonly title = inject(Title);
  private readonly destroyRef = inject(DestroyRef);
  private readonly elementRef = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly mobileDrawerCloseBtn = viewChild('mobileDrawerCloseBtn', {
    read: ElementRef<HTMLButtonElement>,
  });
  private readonly mobileIngredientsBtn = viewChild('mobileIngredientsBtn', {
    read: ElementRef<HTMLButtonElement>,
  });
  private drawerFocusRafId: number | null = null;
  private readonly ingredientHighlight = createIngredientHighlightController((hostEl) => {
    const desktopPane = hostEl.querySelector<HTMLElement>('.cook-ingredients-pane');
    const isDesktopHidden = desktopPane ? getComputedStyle(desktopPane).display === 'none' : false;
    if (isDesktopHidden && !this.isMobileDrawerOpen()) {
      this.isMobileDrawerOpen.set(true);
      return 80;
    }
    return 0;
  });

  protected readonly highlightedIngredientId = this.ingredientHighlight.highlightedIngredientId;

  constructor() {
    this.destroyRef.onDestroy(() => {
      this.ingredientHighlight.clear();
      this.cancelDrawerFocusAttempt();
    });
  }

  protected highlightIngredient(id: string | null): void {
    this.ingredientHighlight.highlight(id);
  }

  protected scrollToIngredient(id: string): void {
    this.ingredientHighlight.scrollTo(this.elementRef.nativeElement, id);
  }

  protected readonly showVoiceHelp = signal<boolean>(false);
  private voiceSub?: Subscription;
  private kitchenQuestionOpen = false;

  protected readonly recipe = signal<RecipeDetailDto | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly errorMessage = signal<string | null>(null);

  protected readonly dishSessions = signal<CookDishSession[]>([]);
  protected readonly activeDishId = signal<string | null>(null);
  protected readonly showPrepView = signal<boolean>(false);
  protected readonly isMobileControlsExpanded = signal<boolean>(false);

  protected readonly targetServings = signal<number>(4);
  protected readonly targetSystem = signal<UnitSystem>('Original');
  protected readonly fromSource = signal<'meal-plan' | 'recipe'>('recipe');
  protected readonly mealPlanEntryId = signal<string | null>(null);
  protected readonly isEditingServings = signal<boolean>(false);
  protected readonly servingsInputDraft = signal<string>('');
  protected readonly showReverseScalePanel = signal<boolean>(false);
  protected readonly reverseScaleIngredientId = signal<string>('');
  protected readonly reverseScaleAvailableQty = signal<number | null>(null);

  protected readonly activeStepIndex = signal<number>(0);
  protected readonly checkedIngredients = signal<Record<string, boolean>>({});
  protected readonly checkedSteps = signal<Record<string, boolean>>({});
  protected readonly isMobileDrawerOpen = signal<boolean>(false);
  protected readonly isNoteCalloutDismissed = signal<boolean>(false);

  private primaryDishId: string | null = null;
  private pendingDishOrder: string[] = [];
  private pendingDishServingsMap = new Map<string, number>();
  private swipeStartX: number | null = null;
  private swipeStartY: number | null = null;
  private swipePointerId: number | null = null;

  // Custom timer adder state
  protected readonly showCustomTimerForm = signal<boolean>(false);
  protected readonly customTimerMinutes = signal<number>(5);
  protected readonly customTimerLabel = signal<string>('Kitchen Timer');

  protected readonly formatTimerDisplay = formatTimerDisplay;
  protected readonly formatDuration = formatDuration;
  protected readonly formatReplacement = formatIngredientReplacement;
  protected readonly cleanPrepNote = stripOuterParentheses;
  protected readonly shouldShowTimerLabel = shouldShowTimerLabel;

  protected readonly scaleFactor = computed(() => {
    const r = this.recipe();
    if (!r || r.baseServings <= 0) return 1;
    return this.targetServings() / r.baseServings;
  });

  protected readonly scaledYieldDisplay = computed(() =>
    scaleYieldDisplay(this.recipe()?.yieldDisplay, this.scaleFactor(), this.targetSystem()),
  );

  protected readonly reverseScalableIngredients = computed(() =>
    (this.recipe()?.ingredients ?? []).filter((ing) => ing.quantity != null && ing.quantity > 0),
  );

  protected readonly activeDishIndex = computed(() => {
    const activeId = this.activeDishId();
    const idx = this.dishSessions().findIndex((s) => s.recipe.id === activeId);
    return idx >= 0 ? idx : 0;
  });

  protected readonly selectedReverseScaleIngredient = computed(() => {
    const list = this.reverseScalableIngredients();
    const id = this.reverseScaleIngredientId();
    return list.find((i) => i.id === id) ?? list[0] ?? null;
  });

  protected readonly scaledIngredientsMap = computed(() => {
    const r = this.recipe();
    const factor = this.scaleFactor();
    const sys = this.targetSystem();
    const map = new Map<string, ScaledCookIngredient>();

    if (!r) return map;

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

  protected readonly groupedIngredients = computed<CookIngredientSection[]>(() => {
    const r = this.recipe();
    const map = this.scaledIngredientsMap();
    if (!r) return [];

    const items: ScaledCookIngredient[] = [];
    for (const ing of r.ingredients) {
      const item = map.get(ing.id);
      if (item) {
        items.push(item);
      }
    }

    return groupContiguousBySection(items, (item) => item.ingredient.sectionName);
  });

  protected readonly subRecipesList = computed<SubRecipePreviewDto[]>(() => {
    return this.recipe()?.linkedSubRecipes ?? [];
  });

  protected readonly flattenedSteps = computed<ScaledCookStep[]>(() => {
    const r = this.recipe();
    if (!r) return [];

    return r.steps.map((step) => ({ step }));
  });

  protected readonly currentStep = computed<ScaledCookStep | null>(() => {
    const steps = this.flattenedSteps();
    const idx = this.activeStepIndex();
    if (idx >= 0 && idx < steps.length) {
      return steps[idx];
    }
    return null;
  });
  protected readonly measurementPreferences = signal<Record<string, boolean>>({});

  toggleIngredientMeasurement(ingredient: RecipeIngredientDto): void {
    this.measurementPreferences.update((current) => ({
      ...current,
      [ingredient.id]: !(current[ingredient.id] ?? ingredient.preferAlternativeMeasurement),
    }));
    this.syncQueryParams();
  }
  subRecipeScaledFactor(sub: SubRecipePreviewDto): number {
    const parentIng = this.recipe()?.ingredients.find((i) => i.linkedRecipeId === sub.id);
    return this.scaleFactor() * computeSubRecipeBatchMultiplier(parentIng, sub);
  }

  subRecipeCookServings(sub: SubRecipePreviewDto): number {
    const base = sub.baseServings > 0 ? sub.baseServings : 1;
    const factor = this.subRecipeScaledFactor(sub);
    return Math.max(0.5, Math.round(base * factor * 2) / 2);
  }

  scaleSubRecipeIngredient(ingredient: RecipeIngredientDto, sub: SubRecipePreviewDto): string {
    const scaled = scaleIngredient(
      ingredient,
      this.subRecipeScaledFactor(sub),
      this.targetSystem(),
    );
    return [scaled.formattedMeasurement, ingredient.displayName].filter(Boolean).join(' ');
  }

  protected startInlineStepTimer(
    evt: { label: string; durationSeconds: number },
    stepNumber: number,
  ): void {
    const r = this.recipe();
    if (!r) return;
    const label = shouldShowTimerLabel(evt.label)
      ? evt.label
      : stepNumber
        ? `Step ${stepNumber} timer`
        : 'Kitchen Timer';
    this.kitchenTimerService.startTimer(r.id, r.title, label, evt.durationSeconds, stepNumber);
  }

  protected startSubRecipeInlineTimer(
    evt: { label: string; durationSeconds: number },
    stepNumber: number | null,
    sub: SubRecipePreviewDto,
  ): void {
    const label = shouldShowTimerLabel(evt.label)
      ? evt.label
      : stepNumber
        ? `Step ${stepNumber} timer`
        : 'Kitchen Timer';
    this.kitchenTimerService.startTimer(sub.id, sub.title, label, evt.durationSeconds, stepNumber);
  }

  protected readonly miseEnPlaceSummary = computed<MiseEnPlaceSummary>(() => {
    const r = this.recipe();
    const sys = this.targetSystem();
    if (!r) {
      return {
        preheatTemps: [],
        equipment: [],
        prepIngredients: [],
        subRecipes: [],
        hasContent: false,
      };
    }

    const tempCandidates: { priority: number; text: string }[] = [];
    const seenEquipment = new Set<string>();
    const equipment: string[] = [];

    for (const tag of r.tags) {
      if (tag.category === 'Equipment' && tag.name.trim()) {
        const key = tag.name.trim().toLowerCase();
        if (!seenEquipment.has(key)) {
          seenEquipment.add(key);
          equipment.push(tag.name.trim());
        }
      }
    }

    for (const step of r.steps) {
      const lowerInst = (step.instruction ?? '').toLowerCase();
      const isPreheat =
        lowerInst.includes('preheat') || lowerInst.includes('oven') || lowerInst.includes('heat ');
      for (const seg of parseStepInstruction(step.instruction)) {
        if (!seg.token) continue;
        if (seg.token.type === 'temperature') {
          const text = formatTemperatureDisplay(seg.token as StepTemperatureToken, sys).text;
          if (text) {
            tempCandidates.push({ priority: isPreheat ? 0 : 1, text });
          }
        } else if (seg.token.type === 'dimension') {
          const dimText = formatDimensionDisplay(seg.token as StepDimensionToken, sys).text;
          if (dimText) {
            const key = dimText.toLowerCase();
            if (!seenEquipment.has(key)) {
              seenEquipment.add(key);
              equipment.push(dimText);
            }
          }
        }
      }
    }

    tempCandidates.sort((a, b) => a.priority - b.priority);
    const seenTemps = new Set<string>();
    const preheatTemps: string[] = [];
    for (const candidate of tempCandidates) {
      const key = candidate.text.toLowerCase();
      if (!seenTemps.has(key)) {
        seenTemps.add(key);
        preheatTemps.push(candidate.text);
      }
    }

    const prepIngredients = Array.from(this.scaledIngredientsMap().values()).filter((item) =>
      Boolean(this.cleanPrepNote(item.ingredient.preparationNote)),
    );
    const subRecipes = r.linkedSubRecipes ?? [];

    return {
      preheatTemps,
      equipment,
      prepIngredients,
      subRecipes,
      hasContent:
        preheatTemps.length > 0 ||
        equipment.length > 0 ||
        prepIngredients.length > 0 ||
        subRecipes.length > 0,
    };
  });

  protected readonly totalStepsCount = computed<number>(() => this.flattenedSteps().length);

  protected readonly totalIngredientsCount = computed<number>(() => {
    return this.recipe()?.ingredients.length ?? 0;
  });

  protected readonly checkedIngredientsCount = computed<number>(() => {
    const checked = this.checkedIngredients();
    return Object.values(checked).filter(Boolean).length;
  });

  protected readonly latestTweakNote = computed<CookLogDto | null>(() => {
    const logs = this.recipe()?.cookLogs;
    if (!logs || logs.length === 0) return null;
    return logs.find((l) => !!l.notes && l.notes.trim().length > 0) ?? null;
  });

  ngOnInit(): void {
    this.aiHelper.checkStatus().subscribe();
    const recipeId = this.route.snapshot.paramMap.get('id');
    if (!recipeId) {
      this.errorMessage.set('Recipe ID is missing.');
      this.isLoading.set(false);
      return;
    }

    this.primaryDishId = recipeId;
    const qp = this.route.snapshot?.queryParamMap;
    const servingsParam = parsePositiveFloatParam(qp?.get('servings'));
    if (servingsParam !== null && servingsParam <= 999) {
      this.targetServings.set(servingsParam);
    }

    this.targetSystem.set(
      parseEnumParam(qp?.get('units'), ['Original', 'UsCustomary', 'Metric'] as const, 'Original'),
    );

    if (qp?.get('from') === 'meal-plan') {
      this.fromSource.set('meal-plan');
    }
    this.mealPlanEntryId.set(qp?.get('mealPlanEntryId') ?? null);

    this.pendingDishServingsMap = this.parseServingsMapParam(qp?.get('servingsMap'));
    this.pendingDishOrder = this.parseDishesParam(qp?.get('dishes'), recipeId);
    this.dishSessions.set([]);

    this.voiceSub = this.voiceControlService.command$.subscribe((cmd) => {
      this.handleVoiceCommand(cmd);
    });

    if (this.voiceControlService.isEnabled()) {
      this.voiceControlService.startListening();
    }

    void this.wakeLockService.acquire();
    this.loadRecipe(recipeId);
    this.loadAdditionalDishes(recipeId);
  }

  ngOnDestroy(): void {
    void this.wakeLockService.release();
    this.speechNarrationService.stop();
    this.voiceControlService.stopListening();
    this.voiceSub?.unsubscribe();
  }

  private loadRecipe(id: string): void {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    this.recipeService.getRecipeById(id).subscribe({
      next: (data) => {
        this.recipe.set(data);
        this.restoreRecipeStateFromQueryParams(data);
        this.upsertSession({
          recipe: data,
          targetServings: this.targetServings(),
          targetSystem: this.targetSystem(),
          activeStepIndex: this.activeStepIndex(),
          checkedIngredients: { ...this.checkedIngredients() },
          checkedSteps: { ...this.checkedSteps() },
          measurementPreferences: { ...this.measurementPreferences() },
          showPrepView: this.showPrepView(),
        });
        this.activeDishId.set(data.id);
        this.isLoading.set(false);
        this.title.setTitle(`LocalRoast | Cook ${data.title}`);
        this.narrateCurrentStepIfEnabled();
      },
      error: (err) => {
        this.errorMessage.set(err?.error?.detail || err?.error?.title || 'Failed to load recipe.');
        this.isLoading.set(false);
      },
    });
  }

  private loadAdditionalDishes(primaryId: string): void {
    const extraIds = this.pendingDishOrder.filter((id) => id !== primaryId);
    for (const extraId of extraIds) {
      this.recipeService.getRecipeById(extraId).subscribe({
        next: (detail) => {
          const mappedServings = this.pendingDishServingsMap.get(extraId);
          const servings =
            mappedServings !== undefined && mappedServings <= 999
              ? mappedServings
              : detail.baseServings;
          this.upsertSession({
            recipe: detail,
            targetServings: servings,
            targetSystem: this.targetSystem(),
            activeStepIndex: 0,
            checkedIngredients: {},
            checkedSteps: {},
            measurementPreferences: {},
            showPrepView: false,
          });
        },
        error: () => {
          // Non-blocking: extra dish may have been removed or inaccessible
        },
      });
    }
  }

  private parseServingsMapParam(raw: string | null | undefined): Map<string, number> {
    const map = new Map<string, number>();
    if (!raw) return map;
    for (const part of raw.split(',')) {
      const idx = part.indexOf(':');
      if (idx <= 0) continue;
      const id = part.slice(0, idx).trim();
      const val = parsePositiveFloatParam(part.slice(idx + 1));
      if (id && val !== null) {
        map.set(id, val);
      }
    }
    return map;
  }

  private parseDishesParam(raw: string | null | undefined, primaryId: string): string[] {
    const parsed = parseStringListParam(raw);
    if (!parsed.includes(primaryId)) {
      return [primaryId, ...parsed];
    }
    return parsed;
  }

  private upsertSession(session: CookDishSession): void {
    this.dishSessions.update((list) => {
      const existingIdx = list.findIndex((s) => s.recipe.id === session.recipe.id);
      if (existingIdx >= 0) {
        return list.map((s, idx) => (idx === existingIdx ? session : s));
      }
      const next = [...list, session];
      if (this.pendingDishOrder.length > 0) {
        next.sort((a, b) => {
          const idxA = this.pendingDishOrder.indexOf(a.recipe.id);
          const idxB = this.pendingDishOrder.indexOf(b.recipe.id);
          const rankA = idxA === -1 ? Number.MAX_SAFE_INTEGER : idxA;
          const rankB = idxB === -1 ? Number.MAX_SAFE_INTEGER : idxB;
          return rankA - rankB;
        });
      }
      return next;
    });
  }

  protected snapshotActiveSession(): void {
    const currentRecipe = this.recipe();
    if (!currentRecipe) return;
    const exists = this.dishSessions().some((s) => s.recipe.id === currentRecipe.id);
    if (!exists) return;

    this.upsertSession({
      recipe: currentRecipe,
      targetServings: this.targetServings(),
      targetSystem: this.targetSystem(),
      activeStepIndex: this.activeStepIndex(),
      checkedIngredients: { ...this.checkedIngredients() },
      checkedSteps: { ...this.checkedSteps() },
      measurementPreferences: { ...this.measurementPreferences() },
      showPrepView: this.showPrepView(),
    });
  }

  protected switchDish(dishId: string): void {
    if (this.activeDishId() === dishId && this.recipe()?.id === dishId) {
      return;
    }
    this.snapshotActiveSession();
    const target = this.dishSessions().find((s) => s.recipe.id === dishId);
    if (!target) return;

    this.speechNarrationService.stop();
    this.recipe.set(target.recipe);
    this.activeDishId.set(target.recipe.id);
    this.targetServings.set(target.targetServings);
    this.targetSystem.set(target.targetSystem);
    this.activeStepIndex.set(target.activeStepIndex);
    this.checkedIngredients.set({ ...target.checkedIngredients });
    this.checkedSteps.set({ ...target.checkedSteps });
    this.measurementPreferences.set({ ...target.measurementPreferences });
    this.showPrepView.set(target.showPrepView);
    this.title.setTitle(`LocalRoast | Cook ${target.recipe.title}`);
    this.narrateCurrentStepIfEnabled();
  }

  protected pinSubRecipeAsDishTab(sub: SubRecipePreviewDto, event?: Event): void {
    event?.stopPropagation();
    const currentRecipe = this.recipe();
    if (currentRecipe && !this.dishSessions().some((s) => s.recipe.id === currentRecipe.id)) {
      this.upsertSession({
        recipe: currentRecipe,
        targetServings: this.targetServings(),
        targetSystem: this.targetSystem(),
        activeStepIndex: this.activeStepIndex(),
        checkedIngredients: { ...this.checkedIngredients() },
        checkedSteps: { ...this.checkedSteps() },
        measurementPreferences: { ...this.measurementPreferences() },
        showPrepView: this.showPrepView(),
      });
    }

    if (this.dishSessions().some((s) => s.recipe.id === sub.id)) {
      this.switchDish(sub.id);
      return;
    }

    const scaledServings = this.subRecipeCookServings(sub);
    this.recipeService.getRecipeById(sub.id).subscribe({
      next: (detail) => {
        this.upsertSession({
          recipe: detail,
          targetServings: scaledServings,
          targetSystem: this.targetSystem(),
          activeStepIndex: 0,
          checkedIngredients: {},
          checkedSteps: {},
          measurementPreferences: {},
          showPrepView: false,
        });
        this.switchDish(detail.id);
      },
    });
  }

  protected closeDishTab(dishId: string, event: Event): void {
    event.stopPropagation();
    const sessions = this.dishSessions();
    if (sessions.length <= 1) {
      return;
    }
    this.snapshotActiveSession();
    const remaining = this.dishSessions().filter((s) => s.recipe.id !== dishId);
    this.dishSessions.set(remaining);
    if (this.activeDishId() === dishId && remaining.length > 0) {
      this.switchDish(remaining[0].recipe.id);
    }
  }

  protected openPrepView(): void {
    this.showPrepView.set(true);
    this.snapshotActiveSession();
  }

  protected beginStepOne(): void {
    this.showPrepView.set(false);
    this.activeStepIndex.set(0);
    this.snapshotActiveSession();
    this.syncQueryParams();
    this.narrateCurrentStepIfEnabled();
  }

  protected toggleMobileControls(): void {
    this.isMobileControlsExpanded.update((v) => !v);
  }

  protected onStepCardPointerDown(event: PointerEvent): void {
    if (event.pointerType !== 'touch') {
      return;
    }
    const target = event.target as HTMLElement | null;
    if (
      target?.closest(
        'button, a, input, textarea, select, mat-checkbox, [role="button"], .fixed-amount.is-interactive, .inline-amount.is-linked',
      )
    ) {
      return;
    }
    this.swipeStartX = event.clientX;
    this.swipeStartY = event.clientY;
    this.swipePointerId = event.pointerId;
  }

  protected onStepCardPointerUp(event: PointerEvent): void {
    if (
      event.pointerType !== 'touch' ||
      this.swipeStartX === null ||
      this.swipeStartY === null ||
      this.swipePointerId !== event.pointerId
    ) {
      return;
    }
    const dx = event.clientX - this.swipeStartX;
    const dy = event.clientY - this.swipeStartY;
    this.onStepCardPointerCancel();

    if (Math.abs(dx) >= 60 && Math.abs(dx) > Math.abs(dy) * 1.5) {
      if (dx < 0) {
        if (this.activeStepIndex() < this.totalStepsCount() - 1) {
          this.nextStep();
        }
      } else {
        this.prevStep();
      }
    }
  }

  protected onStepCardPointerCancel(): void {
    this.swipeStartX = null;
    this.swipeStartY = null;
    this.swipePointerId = null;
  }

  protected onWindowKeydown(event: KeyboardEvent): void {
    if (event.repeat || this.kitchenQuestionOpen || this.dialog.openDialogs.length > 0) {
      return;
    }

    if (this.isMobileDrawerOpen()) {
      if (event.key === 'Escape') {
        event.preventDefault();
        this.closeMobileDrawer();
      }
      return;
    }

    const target = event.target as HTMLElement | null;
    if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) {
      return;
    }

    if (event.key === 'ArrowRight') {
      this.nextStep();
    } else if (event.key === 'ArrowLeft') {
      this.prevStep();
    }
  }

  protected prevStep(): void {
    if (this.showPrepView()) {
      return;
    }
    const current = this.activeStepIndex();
    if (current > 0) {
      this.activeStepIndex.set(current - 1);
      this.snapshotActiveSession();
      this.syncQueryParams();
      this.narrateCurrentStepIfEnabled();
    }
  }

  protected nextStep(): void {
    if (this.showPrepView()) {
      this.beginStepOne();
      return;
    }
    const current = this.activeStepIndex();
    if (current < this.totalStepsCount() - 1) {
      this.activeStepIndex.set(current + 1);
      this.snapshotActiveSession();
      this.syncQueryParams();
      this.narrateCurrentStepIfEnabled();
    } else {
      this.speechNarrationService.stop();
      this.openCookLogDialog();
    }
  }

  protected goToStep(index: number): void {
    if (index >= 0 && index < this.totalStepsCount()) {
      this.showPrepView.set(false);
      this.activeStepIndex.set(index);
      this.snapshotActiveSession();
      this.syncQueryParams();
      this.narrateCurrentStepIfEnabled();
    }
  }

  protected toggleIngredient(id: string): void {
    this.checkedIngredients.update((map) => ({
      ...map,
      [id]: !map[id],
    }));
    this.syncQueryParams();
  }

  openIngredientSubstitution(item: ScaledCookIngredient, event?: Event): void {
    event?.stopPropagation();
    const r = this.recipe();
    if (!r) return;

    this.dialog.open(IngredientSubstitutionDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        recipeId: r.id,
        recipeTitle: r.title,
        recipeIngredientId: item.ingredient.id,
        ingredientDisplayName: item.ingredient.displayName,
        scaledAmountDisplay: item.displayQuantityAndUnit,
        targetServings: this.targetServings(),
      },
    });
  }

  openKitchenQuestion(context: Partial<KitchenQuestionDialogData> = {}, event?: Event): void {
    event?.stopPropagation();
    const recipe = this.recipe();
    if (!recipe) return;

    const ref = this.dialog.open(KitchenQuestionDialogComponent, {
      width: '560px',
      maxWidth: 'calc(100vw - 24px)',
      maxHeight: '90vh',
      autoFocus: 'textarea',
      data: { ...context, recipeId: recipe.id, recipeTitle: recipe.title },
    });
    this.kitchenQuestionOpen = true;
    ref.afterClosed().subscribe(() => {
      this.kitchenQuestionOpen = false;
    });
  }

  openKitchenReference(): void {
    this.kitchenReferenceService.openDialog();
  }

  protected toggleStepChecked(stepId: string): void {
    this.checkedSteps.update((map) => ({
      ...map,
      [stepId]: !map[stepId],
    }));
    this.syncQueryParams();
  }

  protected adjustServings(delta: number): void {
    const current = this.targetServings();
    const next = Math.max(0.25, Math.min(999, Math.round((current + delta) * 100) / 100));
    this.targetServings.set(next);
    this.syncQueryParams();
  }

  protected setMultiplier(mult: number): void {
    const r = this.recipe();
    if (r && r.baseServings > 0) {
      this.targetServings.set(
        Math.max(0.25, Math.min(999, Math.round(r.baseServings * mult * 100) / 100)),
      );
      this.syncQueryParams();
    }
  }

  protected beginEditServings(): void {
    this.servingsInputDraft.set(String(this.targetServings()));
    this.isEditingServings.set(true);
  }

  protected commitEditServings(): void {
    if (!this.isEditingServings()) return;
    this.isEditingServings.set(false);
    const parsed = Number.parseFloat(this.servingsInputDraft());
    if (Number.isFinite(parsed) && parsed > 0) {
      const clamped = Math.max(0.25, Math.min(999, Math.round(parsed * 100) / 100));
      this.targetServings.set(clamped);
      this.syncQueryParams();
    }
  }

  protected cancelEditServings(): void {
    this.isEditingServings.set(false);
  }

  protected toggleReverseScalePanel(): void {
    this.showReverseScalePanel.update((v) => !v);
    if (this.showReverseScalePanel() && !this.reverseScaleIngredientId()) {
      const first = this.reverseScalableIngredients()[0];
      if (first) {
        this.reverseScaleIngredientId.set(first.id);
        this.reverseScaleAvailableQty.set(first.quantity ?? null);
      }
    }
  }

  protected onReverseIngredientChanged(id: string): void {
    this.reverseScaleIngredientId.set(id);
    const ing = this.reverseScalableIngredients().find((i) => i.id === id);
    if (ing?.quantity != null) {
      this.reverseScaleAvailableQty.set(ing.quantity);
    }
  }

  protected applyReverseScale(): void {
    const r = this.recipe();
    const ing = this.selectedReverseScaleIngredient();
    const qty = this.reverseScaleAvailableQty();
    if (!r || !ing || !ing.quantity || ing.quantity <= 0 || qty == null || qty <= 0) {
      return;
    }
    const next = Math.max(
      0.25,
      Math.min(999, Math.round(r.baseServings * (qty / ing.quantity) * 100) / 100),
    );
    this.targetServings.set(next);
    this.showReverseScalePanel.set(false);
    this.syncQueryParams();
  }

  protected setUnitSystem(system: UnitSystem): void {
    this.targetSystem.set(system);
    this.syncQueryParams();
  }

  private restoreRecipeStateFromQueryParams(data: RecipeDetailDto): void {
    const qp = this.route.snapshot?.queryParamMap;
    const mappedServings = this.pendingDishServingsMap.get(data.id);
    const servingsParam = parsePositiveFloatParam(qp?.get('servings'));
    if (servingsParam !== null && servingsParam <= 999) {
      this.targetServings.set(servingsParam);
    } else if (mappedServings !== undefined && mappedServings <= 999) {
      this.targetServings.set(mappedServings);
    } else {
      this.targetServings.set(data.baseServings);
    }

    const stepParam = parsePositiveIntParam(qp?.get('step'));
    if (stepParam !== null && data.steps.length > 0) {
      this.activeStepIndex.set(Math.min(stepParam - 1, data.steps.length - 1));
    } else {
      this.activeStepIndex.set(0);
    }

    const checkedIngIndices = parseOneBasedIndexSetParam(qp?.get('ing'), data.ingredients.length);
    const nextCheckedIngs: Record<string, boolean> = {};
    for (const idx of checkedIngIndices) {
      nextCheckedIngs[data.ingredients[idx].id] = true;
    }
    this.checkedIngredients.set(nextCheckedIngs);

    const checkedStepNums = parsePositiveIntSetParam(qp?.get('steps'));
    const nextCheckedSteps: Record<string, boolean> = {};
    for (const step of data.steps) {
      if (checkedStepNums.has(step.stepNumber)) {
        nextCheckedSteps[step.id] = true;
      }
    }
    this.checkedSteps.set(nextCheckedSteps);

    const altIndices = parseOneBasedIndexSetParam(qp?.get('alt'), data.ingredients.length);
    const nextPrefs: Record<string, boolean> = {};
    for (const idx of altIndices) {
      const ing = data.ingredients[idx];
      nextPrefs[ing.id] = !ing.preferAlternativeMeasurement;
    }
    this.measurementPreferences.set(nextPrefs);
  }

  private buildRecipeStateQueryParams(
    data: RecipeDetailDto,
    includeCookModeParams: boolean,
  ): Record<string, string | number | null> {
    const checkedIngs = this.checkedIngredients();
    const checkedIngIndices: number[] = [];
    const prefs = this.measurementPreferences();
    const altIndices: number[] = [];

    data.ingredients.forEach((ing, idx) => {
      if (checkedIngs[ing.id]) {
        checkedIngIndices.push(idx);
      }
      const effective = prefs[ing.id] ?? ing.preferAlternativeMeasurement;
      if (effective !== ing.preferAlternativeMeasurement) {
        altIndices.push(idx);
      }
    });

    const params: Record<string, string | number | null> = {
      servings: this.targetServings() !== data.baseServings ? this.targetServings() : null,
      units: this.targetSystem() !== 'Original' ? this.targetSystem() : null,
      ing: serializeZeroBasedIndicesParam(checkedIngIndices),
      alt: serializeZeroBasedIndicesParam(altIndices),
    };

    if (includeCookModeParams) {
      const checkedSteps = this.checkedSteps();
      const completedStepNumbers = data.steps
        .filter((s) => checkedSteps[s.id])
        .map((s) => s.stepNumber);
      params['step'] = this.activeStepIndex() > 0 ? this.activeStepIndex() + 1 : null;
      params['steps'] = serializePositiveIntsParam(completedStepNumbers);
    }

    return params;
  }

  private syncQueryParams(): void {
    const r = this.recipe();
    if (!r) return;
    if (this.activeDishId() && this.primaryDishId && this.activeDishId() !== this.primaryDishId) {
      return;
    }

    const queryParams = this.buildRecipeStateQueryParams(r, true);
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

  protected toggleMobileDrawer(): void {
    const nextOpen = !this.isMobileDrawerOpen();
    this.isMobileDrawerOpen.set(nextOpen);
    if (nextOpen) {
      this.scheduleDrawerCloseButtonFocus();
    } else {
      this.restoreIngredientsTriggerFocus();
    }
  }

  protected closeMobileDrawer(): void {
    this.isMobileDrawerOpen.set(false);
    this.restoreIngredientsTriggerFocus();
  }

  protected onDrawerOpenedChange(opened: boolean): void {
    this.isMobileDrawerOpen.set(opened);
    if (opened) {
      this.scheduleDrawerCloseButtonFocus();
    } else {
      this.restoreIngredientsTriggerFocus();
    }
  }

  private cancelDrawerFocusAttempt(): void {
    if (this.drawerFocusRafId !== null && typeof cancelAnimationFrame === 'function') {
      cancelAnimationFrame(this.drawerFocusRafId);
      this.drawerFocusRafId = null;
    }
  }

  private scheduleDrawerCloseButtonFocus(attemptsRemaining = 20): void {
    this.cancelDrawerFocusAttempt();
    const attempt = (remaining: number): void => {
      this.drawerFocusRafId = null;
      if (!this.isMobileDrawerOpen()) {
        return;
      }
      const btn = this.mobileDrawerCloseBtn()?.nativeElement;
      if (btn && getComputedStyle(btn).visibility !== 'hidden') {
        btn.focus({ preventScroll: true });
        if (document.activeElement === btn) {
          return;
        }
      }
      if (remaining > 0 && typeof requestAnimationFrame === 'function') {
        this.drawerFocusRafId = requestAnimationFrame(() => attempt(remaining - 1));
      }
    };
    if (typeof requestAnimationFrame === 'function') {
      this.drawerFocusRafId = requestAnimationFrame(() => attempt(attemptsRemaining));
    } else {
      attempt(0);
    }
  }

  private restoreIngredientsTriggerFocus(): void {
    queueMicrotask(() => {
      if (!this.isMobileDrawerOpen()) {
        const trigger = this.mobileIngredientsBtn()?.nativeElement;
        if (trigger && document.activeElement !== trigger) {
          trigger.focus({ preventScroll: true });
        }
      }
    });
  }

  protected onDishTabIndexChange(index: number): void {
    const session = this.dishSessions()[index];
    if (session) {
      this.switchDish(session.recipe.id);
    }
  }

  protected dismissNoteCallout(): void {
    this.isNoteCalloutDismissed.set(true);
  }

  protected startStepTimer(timer: RecipeStepTimerDto, stepNumber: number): void {
    const r = this.recipe();
    if (!r) return;
    this.kitchenTimerService.startTimer(
      r.id,
      r.title,
      timer.label,
      timer.durationSeconds,
      stepNumber,
    );
  }

  protected toggleCustomTimerForm(): void {
    this.showCustomTimerForm.update((show) => !show);
  }

  protected submitCustomTimer(): void {
    const r = this.recipe();
    if (!r) return;
    const minutes = Math.max(1, this.customTimerMinutes());
    const label = this.customTimerLabel().trim() || 'Kitchen Timer';
    this.kitchenTimerService.startTimer(r.id, r.title, label, minutes * 60, null);
    this.showCustomTimerForm.set(false);
    this.customTimerLabel.set('Kitchen Timer');
  }

  protected openCookLogDialog(): void {
    this.speechNarrationService.stop();
    const r = this.recipe();
    if (!r) return;

    const dialogData: CookLogDialogData = {
      recipeId: r.id,
      recipeTitle: r.title,
      targetServings: this.targetServings(),
      mealPlanEntryId: this.mealPlanEntryId(),
    };

    const ref = this.dialog.open(CookLogDialogComponent, {
      data: dialogData,
      width: '520px',
      maxWidth: '96vw',
    });

    ref.afterClosed().subscribe((result) => {
      if (result) {
        this.exitCookMode(false);
      }
    });
  }

  protected exitCookMode(preserveSessionParams = true): void {
    this.speechNarrationService.stop();
    this.voiceControlService.stopListening();
    const r = this.recipe();
    if (this.fromSource() === 'meal-plan') {
      void this.router.navigate(['/meal-plan']);
    } else if (r) {
      if (!preserveSessionParams) {
        void this.router.navigate(['/recipes', r.id]);
        return;
      }
      const stateParams = this.buildRecipeStateQueryParams(r, false);
      const nonNullParams: Record<string, string | number> = {};
      for (const [key, value] of Object.entries(stateParams)) {
        if (value !== null) {
          nonNullParams[key] = value;
        }
      }
      void this.router.navigate(
        ['/recipes', r.id],
        Object.keys(nonNullParams).length > 0 ? { queryParams: nonNullParams } : undefined,
      );
    } else {
      void this.router.navigate(['/recipes']);
    }
  }

  protected narrateCurrentStep(): void {
    const step = this.currentStep();
    if (step) {
      const instruction = renderScaledInstruction(
        step.step,
        this.displayIngredients(),
        this.scaleFactor(),
        this.targetSystem(),
      );
      this.speechNarrationService.speakStep(
        step.step.stepNumber,
        instruction,
        step.step.sectionName,
      );
    }
  }

  protected narrateCurrentStepIfEnabled(): void {
    if (this.speechNarrationService.isEnabled()) {
      this.narrateCurrentStep();
    }
  }

  protected toggleNarration(): void {
    const isNowEnabled = this.speechNarrationService.toggleNarration();
    if (isNowEnabled) {
      this.narrateCurrentStep();
    }
  }

  protected toggleStepAudioManual(): void {
    if (this.speechNarrationService.isSpeaking()) {
      this.speechNarrationService.stop();
    } else {
      this.narrateCurrentStep();
    }
  }

  protected toggleVoiceControl(): void {
    this.voiceControlService.toggleListening();
  }

  protected toggleVoiceHelp(): void {
    this.showVoiceHelp.update((v) => !v);
  }

  private lastVoiceCommandTime = 0;

  protected handleVoiceCommand(cmd: VoiceCommandEvent): void {
    const now = Date.now();
    // Cooldown guard to prevent rapid duplicate voice actions
    if (now - this.lastVoiceCommandTime < 800) {
      return;
    }
    this.lastVoiceCommandTime = now;

    switch (cmd.action) {
      case 'next':
        this.nextStep();
        break;
      case 'previous':
        this.prevStep();
        break;
      case 'repeat':
        this.narrateCurrentStep();
        break;
      case 'timer':
        this.startCurrentStepTimer(cmd.transcript);
        break;
      case 'pause_timer':
        this.pauseActiveTimerVoice(cmd.transcript);
        break;
      case 'resume_timer':
        this.resumeActiveTimerVoice(cmd.transcript);
        break;
      case 'restart_timer':
        this.restartActiveTimerVoice(cmd.transcript);
        break;
      case 'cancel_timer':
        this.cancelActiveTimerVoice(cmd.transcript);
        break;
      case 'check': {
        const current = this.currentStep();
        if (current) {
          this.toggleStepChecked(current.step.id);
        }
        break;
      }
      case 'show_ingredients': {
        const lower = cmd.transcript.toLowerCase();
        if (lower.includes('hide') || lower.includes('close')) {
          this.isMobileDrawerOpen.set(false);
          this.voiceControlService.setFeedback('Closed ingredients drawer');
        } else if (lower.includes('show') || lower.includes('open')) {
          this.isMobileDrawerOpen.set(true);
          this.voiceControlService.setFeedback('Opened ingredients drawer');
        } else {
          this.toggleMobileDrawer();
          this.voiceControlService.setFeedback(
            this.isMobileDrawerOpen() ? 'Opened ingredients drawer' : 'Closed ingredients drawer',
          );
        }
        break;
      }
      case 'read_ingredients':
        this.narrateIngredientsVoice();
        break;
      case 'custom_timer':
        this.startCustomDurationTimerVoice(cmd);
        break;
      case 'help':
        this.showVoiceHelp.set(true);
        break;
      case 'stop':
        this.speechNarrationService.stop();
        break;
    }
  }

  protected narrateIngredientsVoice(): void {
    const items = Array.from(this.scaledIngredientsMap().values());
    if (items.length === 0) {
      this.voiceControlService.setFeedback('No ingredients listed for this recipe', 2500);
      return;
    }
    const parts = items.map((item) => {
      const base = [item.displayQuantityAndUnit, item.ingredient.displayName]
        .filter(Boolean)
        .join(' ');
      const prep = this.cleanPrepNote(item.ingredient.preparationNote);
      return prep ? `${base}, ${prep}` : base;
    });
    this.speechNarrationService.speakText(
      `Ingredients for ${this.recipe()?.title ?? 'recipe'}: ${parts.join(', ')}.`,
    );
    this.voiceControlService.setFeedback(`Reading ${items.length} ingredients aloud`);
  }

  protected startCustomDurationTimerVoice(cmd: VoiceCommandEvent): void {
    const r = this.recipe();
    const durationSeconds = cmd.durationSeconds ?? 0;
    if (!r || durationSeconds <= 0) {
      this.voiceControlService.setFeedback('Could not determine timer duration', 2500);
      return;
    }
    const current = this.currentStep();
    const matchingStepTimer = current?.step.timers.find(
      (t) => t.durationSeconds === durationSeconds,
    );
    const label = matchingStepTimer?.label ?? cmd.timerLabel ?? 'Voice Timer';
    const stepNumber = matchingStepTimer && current ? current.step.stepNumber : null;
    this.kitchenTimerService.startTimer(r.id, r.title, label, durationSeconds, stepNumber);
    this.voiceControlService.setFeedback(
      `Started timer: ${label} · ${formatDuration(durationSeconds)}`,
    );
  }

  private findStepOrActiveTimer(
    predicate?: (timer: ActiveKitchenTimer) => boolean,
    transcript?: string,
  ): ActiveKitchenTimer | null {
    const allTimers = this.kitchenTimerService.timers();
    const filtered = predicate ? allTimers.filter(predicate) : allTimers;
    if (filtered.length === 0) return null;

    if (transcript) {
      const lower = transcript.toLowerCase();
      // Match by duration mention (e.g. "10 minute", "20 min")
      for (const t of filtered) {
        const mins = Math.round(t.totalDurationSeconds / 60);
        if (
          (mins > 0 && (lower.includes(`${mins} min`) || lower.includes(`${mins} minute`))) ||
          (t.totalDurationSeconds < 60 && lower.includes(`${t.totalDurationSeconds} sec`))
        ) {
          return t;
        }
      }
      // Match by ordinal
      if (lower.includes('second') || lower.includes(' 2') || lower.includes('two')) {
        if (filtered.length > 1) return filtered[1];
      } else if (lower.includes('first') || lower.includes(' 1') || lower.includes('one')) {
        return filtered[0];
      }
    }

    const currentStepNum = this.currentStep()?.step.stepNumber;
    if (currentStepNum != null) {
      const stepMatch = filtered.find((t) => t.stepNumber === currentStepNum);
      if (stepMatch) return stepMatch;
    }

    return filtered[filtered.length - 1];
  }

  protected pauseActiveTimerVoice(transcript?: string): void {
    const target = this.findStepOrActiveTimer((t) => t.state === 'running', transcript);
    if (!target) {
      this.voiceControlService.setFeedback('No running timer to pause', 2500);
      return;
    }
    this.kitchenTimerService.pauseTimer(target.id);
    this.voiceControlService.setFeedback(`Paused timer: ${target.label}`);
  }

  protected resumeActiveTimerVoice(transcript?: string): void {
    const target = this.findStepOrActiveTimer((t) => t.state === 'paused', transcript);
    if (!target) {
      this.voiceControlService.setFeedback('No paused timer to resume', 2500);
      return;
    }
    this.kitchenTimerService.resumeTimer(target.id);
    this.voiceControlService.setFeedback(`Resumed timer: ${target.label}`);
  }

  protected restartActiveTimerVoice(transcript?: string): void {
    const target = this.findStepOrActiveTimer(undefined, transcript);
    if (!target) {
      const current = this.currentStep();
      if (current && current.step.timers.length > 0) {
        const stepTimer = current.step.timers[0];
        this.startStepTimer(stepTimer, current.step.stepNumber);
        this.voiceControlService.setFeedback(`Started timer: ${stepTimer.label}`);
        return;
      }
      this.voiceControlService.setFeedback('No timer to restart', 2500);
      return;
    }
    this.kitchenTimerService.restartTimer(target.id);
    this.voiceControlService.setFeedback(`Restarted timer: ${target.label}`);
  }

  protected cancelActiveTimerVoice(transcript?: string): void {
    const target = this.findStepOrActiveTimer(undefined, transcript);
    if (!target) {
      this.voiceControlService.setFeedback('No timer to cancel', 2500);
      return;
    }
    this.kitchenTimerService.cancelTimer(target.id);
    this.voiceControlService.setFeedback(`Cancelled timer: ${target.label}`);
  }

  protected startCurrentStepFirstTimer(): void {
    this.startCurrentStepTimer();
  }

  protected startCurrentStepTimer(transcript?: string): void {
    const current = this.currentStep();
    if (!current || current.step.timers.length === 0) {
      this.voiceControlService.setFeedback('No timer on this step', 2500);
      return;
    }

    const timers = current.step.timers;
    let targetTimer: RecipeStepTimerDto | undefined;

    if (transcript) {
      const lower = transcript.toLowerCase();

      // Check for ordinal/number references: "first", "second", "third", "1", "2", "3"
      if (lower.includes('second') || lower.includes(' 2') || lower.includes('two')) {
        targetTimer = timers[1];
      } else if (lower.includes('third') || lower.includes(' 3') || lower.includes('three')) {
        targetTimer = timers[2];
      } else if (lower.includes('first') || lower.includes(' 1') || lower.includes('one')) {
        targetTimer = timers[0];
      }

      // Check for duration mention in transcript (e.g. "10 minute", "20 min", "45 second")
      if (!targetTimer) {
        for (const t of timers) {
          const mins = Math.round(t.durationSeconds / 60);
          if (
            (mins > 0 && (lower.includes(`${mins} min`) || lower.includes(`${mins} minute`))) ||
            (t.durationSeconds < 60 && lower.includes(`${t.durationSeconds} sec`))
          ) {
            targetTimer = t;
            break;
          }
        }
      }
    }

    // Default sequential fallback: find the first timer on this step that isn't already active
    if (!targetTimer) {
      const activeTimers = this.kitchenTimerService.timers();
      const unstarted = timers.find(
        (st) =>
          !activeTimers.some(
            (at) =>
              at.stepNumber === current.step.stepNumber &&
              at.totalDurationSeconds === st.durationSeconds &&
              at.state !== 'completed',
          ),
      );
      targetTimer = unstarted ?? timers[0];
    }

    const index = timers.indexOf(targetTimer);
    const countInfo = timers.length > 1 ? ` (${index + 1} of ${timers.length})` : '';
    this.startStepTimer(targetTimer, current.step.stepNumber);
    this.voiceControlService.setFeedback(
      `Started timer: ${targetTimer.label} · ${formatDuration(targetTimer.durationSeconds)}${countInfo}`,
    );
  }
}

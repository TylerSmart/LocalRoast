import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { Subject, of } from 'rxjs';
import { RecipeDetailDto } from '../../../core/models/recipe.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { IngestionService } from '../../../core/services/ingestion/ingestion.service';
import { KitchenTimerService } from '../../../core/services/kitchen-timer/kitchen-timer.service';
import { AiKitchenHelperService } from '../../../core/services/ai-helpers/ai-kitchen-helper.service';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { FoodItemDto } from '../../../core/models/food-catalog.models';
import { FoodItemDialogComponent } from '../../food-catalog/food-item-dialog/food-item-dialog.component';
import { RecipeShareDialogComponent } from '../recipe-share-dialog/recipe-share-dialog.component';
import { KitchenQuestionDialogComponent } from '../kitchen-question-dialog/kitchen-question-dialog.component';
import { RecipeAttachmentViewerDialogComponent } from '../recipe-attachment-viewer-dialog/recipe-attachment-viewer-dialog.component';
import { RecipeDetailComponent } from './recipe-detail.component';

describe('RecipeDetailComponent', () => {
  let component: RecipeDetailComponent;
  let fixture: ComponentFixture<RecipeDetailComponent>;

  const sampleRecipe: RecipeDetailDto = {
    id: 'r-1',
    title: 'Homemade Chicken Noodle Soup',
    slug: 'homemade-chicken-noodle-soup',
    description: 'Comfort in a bowl',
    status: 'Published',
    baseServings: 4,
    yieldDisplay: '4 large bowls',
    prepTimeMinutes: 15,
    cookTimeMinutes: 30,
    totalTimeMinutes: 45,
    difficulty: 'Easy',
    sourceUrl: 'https://example.com/soup',
    sourceName: 'Family Tradition',
    sourceAuthor: 'Grandma',
    sourceBookTitle: null,
    sourceBookPage: null,
    extractedModel: 'llama3.2-vision',
    ingestionJobId: 'job-100',
    coverImagePath: null,
    thumbnailImagePath: null,
    timesCooked: 2,
    lastCookedAt: null,
    averageRating: null,
    ingredients: [
      {
        id: 'i-1',
        sortOrder: 0,
        sectionName: null,
        quantity: 2,
        maxQuantity: null,
        unit: 'Cup',
        customUnitName: null,
        foodItemId: null,
        foodItemName: null,
        isPantryStaple: false,
        linkedRecipeId: null,
        linkedRecipeTitle: null,
        linkedRecipeSlug: null,
        displayName: 'Egg Noodles',
        preparationNote: 'uncooked',
        isOptional: false,
        originalRawText: null,
      },
      {
        id: 'i-2',
        sortOrder: 1,
        sectionName: null,
        quantity: 4,
        maxQuantity: null,
        unit: 'Cup',
        customUnitName: null,
        foodItemId: null,
        foodItemName: null,
        isPantryStaple: true,
        linkedRecipeId: null,
        linkedRecipeTitle: null,
        linkedRecipeSlug: null,
        displayName: 'Chicken Broth',
        preparationNote: null,
        isOptional: false,
        originalRawText: null,
      },
    ],
    steps: [
      {
        id: 's-1',
        stepNumber: 1,
        sectionName: null,
        instruction: 'Bring broth to a boil and stir in noodles.',
        imagePath: null,
        timers: [
          {
            id: 't-1',
            sortOrder: 0,
            durationSeconds: 480,
            label: 'Boil noodles until tender',
          },
        ],
      },
    ],
    linkedSubRecipes: [],
    collections: [{ id: 'c1', name: 'Weeknight Staples', slug: 'weeknight-staples' }],
    tags: [{ id: 't1', name: 'Sheet Pan', slug: 'equipment-sheet-pan', category: 'Equipment' }],
    createdAt: '2026-01-01T00:00:00Z',
    createdBy: 'test-user',
    modifiedAt: '2026-01-01T00:00:00Z',
    modifiedBy: 'test-user',
  };

  const mockIngestionService = {
    retryJob: vi.fn().mockReturnValue(of({ id: 'job-100', status: 'Queued' })),
  };

  const mockRecipeService = {
    getRecipeById: vi.fn().mockReturnValue(of(sampleRecipe)),
    deleteRecipe: vi.fn(),
    refineRecipeNow: vi.fn().mockReturnValue(
      of({
        ...sampleRecipe,
        refinementStatus: 'Queued' as const,
        refinementStatusDetail: 'Queued for refinement via gemma4:26b-a4b...',
      }),
    ),
    dismissRefinementFailure: vi.fn().mockReturnValue(
      of({
        ...sampleRecipe,
        refinementStatus: 'None' as const,
        refinementStatusDetail: null,
      }),
    ),
    forkRecipe: vi.fn().mockReturnValue(
      of({
        ...sampleRecipe,
        id: 'r-fork-1',
        title: 'Homemade Chicken Noodle Soup (Variation)',
        parentRecipeId: 'r-1',
        parentRecipe: {
          id: 'r-1',
          title: 'Homemade Chicken Noodle Soup',
          slug: 'homemade-chicken-noodle-soup',
          thumbnailImagePath: null,
          createdAt: '2026-01-01T00:00:00Z',
        },
      }),
    ),
    promoteCookLogPhotoToCover: vi.fn().mockReturnValue(
      of({
        recipeId: 'r-1',
        coverImagePath: '/media/cook-cover.jpg',
        thumbnailImagePath: '/media/cook-thumb.jpg',
      }),
    ),
  };

  const mockDialog = {
    open: vi.fn().mockReturnValue({ afterClosed: () => of(null) }),
  };

  const mockSnackBar = {
    open: vi.fn().mockReturnValue({ onAction: () => of(undefined) }),
  };

  const sampleFoodItem: FoodItemDto = {
    id: 'f-1',
    name: 'Egg Noodles',
    isPantryStaple: false,
    aliases: ['Wide Egg Noodles'],
    referencedRecipeCount: 3,
    referencedShoppingListItemCount: 1,
    category: 'PantryDryGoods',
    createdAt: '2026-01-01T00:00:00Z',
    modifiedAt: '2026-01-01T00:00:00Z',
  };

  const mockFoodCatalogService = {
    getFoodItemById: vi.fn().mockReturnValue(of(sampleFoodItem)),
  };

  const mockKitchenTimerService = {
    startTimer: vi.fn().mockReturnValue('timer-1'),
  };

  const mockAiIsAvailable = signal(true);
  const mockHasRefinementModel = signal(true);
  const mockRefineModel = signal<string | null>('gemma4:26b-a4b');

  const mockAiHelperService = {
    checkStatus: vi.fn().mockReturnValue(
      of({
        isAvailable: true,
        provider: 'Ollama',
        latencyMs: 25,
        refineModel: 'gemma4:26b-a4b',
      }),
    ),
    status: signal({
      isAvailable: true,
      provider: 'Ollama',
      latencyMs: 25,
      refineModel: 'gemma4:26b-a4b',
    }),
    isAvailable: mockAiIsAvailable,
    refineModel: mockRefineModel,
    hasRefinementModel: mockHasRefinementModel,
  };

  beforeEach(async () => {
    mockAiIsAvailable.set(true);
    mockHasRefinementModel.set(true);
    mockRefineModel.set('gemma4:26b-a4b');
    mockFoodCatalogService.getFoodItemById.mockClear();
    mockFoodCatalogService.getFoodItemById.mockReturnValue(of(sampleFoodItem));
    mockRecipeService.refineRecipeNow.mockClear();
    mockRecipeService.dismissRefinementFailure.mockClear();
    mockKitchenTimerService.startTimer.mockClear();
    await TestBed.configureTestingModule({
      imports: [RecipeDetailComponent],
      providers: [
        provideRouter([]),
        { provide: RecipeService, useValue: mockRecipeService },
        { provide: IngestionService, useValue: mockIngestionService },
        { provide: FoodCatalogService, useValue: mockFoodCatalogService },
        { provide: KitchenTimerService, useValue: mockKitchenTimerService },
        { provide: MatDialog, useValue: mockDialog },
        { provide: MatSnackBar, useValue: mockSnackBar },
        { provide: AiKitchenHelperService, useValue: mockAiHelperService },
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'u-1',
              email: 'a@example.com',
              username: 'alice',
              isAdmin: true,
              role: 'Admin',
            }),
          },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(RecipeDetailComponent);
    component = fixture.componentInstance;
    component.loadRecipe('r-1');
    fixture.detectChanges();
  });

  it('opens Kitchen AI with the selected ingredient, step, or recipe', () => {
    mockDialog.open.mockClear();
    const ingredientMenuBtn: HTMLButtonElement =
      fixture.nativeElement.querySelector('.ingredient-menu-btn');
    expect(ingredientMenuBtn).toBeTruthy();
    ingredientMenuBtn.click();
    fixture.detectChanges();

    const ingredientButton = document.querySelector('.explain-ing-btn') as HTMLButtonElement;
    expect(ingredientButton).toBeTruthy();
    ingredientButton.click();
    expect(mockDialog.open).toHaveBeenLastCalledWith(
      KitchenQuestionDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({
          recipeId: 'r-1',
          recipeIngredientId: 'i-1',
          ingredientName: 'Egg Noodles',
        }),
      }),
    );

    const stepButton: HTMLButtonElement = fixture.nativeElement.querySelector('.explain-step-btn');
    stepButton.click();
    expect(mockDialog.open).toHaveBeenLastCalledWith(
      KitchenQuestionDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({ recipeId: 'r-1', recipeStepId: 's-1', stepNumber: 1 }),
      }),
    );

    component.openKitchenQuestion();
    expect(mockDialog.open).toHaveBeenLastCalledWith(
      KitchenQuestionDialogComponent,
      expect.objectContaining({
        data: { recipeId: 'r-1', recipeTitle: sampleRecipe.title },
      }),
    );
  });

  it('moves "I Made This!" into the circular actions menu next to Start Cooking', () => {
    const hostEl = fixture.nativeElement as HTMLElement;
    expect(hostEl.querySelector('.detail-top-actions .log-cook-btn')).toBeNull();

    const startBtn = hostEl.querySelector(
      '.detail-top-actions .start-cooking-btn',
    ) as HTMLButtonElement | null;
    const actionsBtn = hostEl.querySelector(
      '.detail-top-actions .recipe-actions-menu-btn',
    ) as HTMLButtonElement | null;
    expect(startBtn).not.toBeNull();
    expect(actionsBtn).not.toBeNull();
    expect(startBtn?.nextElementSibling).toBe(actionsBtn);
    expect(actionsBtn?.hasAttribute('mat-icon-button')).toBe(true);
    expect(actionsBtn?.querySelector('span')?.textContent?.trim() ?? '').toBe('');

    mockDialog.open.mockClear();
    actionsBtn!.click();
    fixture.detectChanges();

    const logCookMenuItem = document.querySelector(
      '.log-cook-menu-item',
    ) as HTMLButtonElement | null;
    expect(logCookMenuItem).not.toBeNull();
    expect(logCookMenuItem?.textContent).toContain('I Made This!');
    logCookMenuItem!.click();
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('renders recipe title, collections, tags, ingredients, and step instructions', () => {
    expect(component).toBeTruthy();
    const text = fixture.nativeElement.textContent;
    expect(text).toContain('Homemade Chicken Noodle Soup');
    expect(text).toContain('Weeknight Staples');
    expect(text).toContain('Sheet Pan');
    expect(text).toContain('Egg Noodles');
    expect(text).toContain('Chicken Broth');
    expect(text).toContain('Bring broth to a boil and stir in noodles.');
    expect(text).toContain('8 min');
  });

  it('identifies an unresolved recipe component and explains how to link it', async () => {
    mockRecipeService.getRecipeById.mockReturnValueOnce(
      of({
        ...sampleRecipe,
        ingredients: [
          ...sampleRecipe.ingredients,
          {
            id: 'i-3',
            sortOrder: 2,
            sectionName: null,
            quantity: 1,
            maxQuantity: null,
            unit: 'Custom',
            customUnitName: 'recipe',
            foodItemId: null,
            foodItemName: null,
            isPantryStaple: false,
            linkedRecipeId: null,
            linkedRecipeTitle: null,
            linkedRecipeSlug: null,
            displayName: 'Foolproof All-Butter Dough',
            preparationNote: null,
            isOptional: false,
            originalRawText: '1 recipe Foolproof All-Butter Dough',
            unresolvedRecipeTitle: 'Foolproof All-Butter Dough',
          },
        ],
      }),
    );

    component.loadRecipe('r-1');
    fixture.detectChanges();

    const warning = fixture.nativeElement.querySelector('.unresolved-recipe-reference');
    expect(warning?.textContent).toContain('Foolproof All-Butter Dough');
    expect(warning?.textContent).toContain('Edit this recipe to link it');
  });

  it('opens organize dialog on openOrganizeDialog()', () => {
    component.openOrganizeDialog();
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('opens share dialog on openShareDialog()', () => {
    component.openShareDialog();
    expect(mockDialog.open).toHaveBeenCalledWith(
      RecipeShareDialogComponent,
      expect.objectContaining({
        width: '560px',
        data: {
          recipeId: 'r-1',
          recipeTitle: 'Homemade Chicken Noodle Soup',
          recipeStatus: 'Published',
        },
      }),
    );
  });

  it('triggers globalThis.print on printRecipe()', () => {
    const printSpy = vi.spyOn(globalThis, 'print').mockImplementation(() => undefined);
    component.printRecipe();
    expect(printSpy).toHaveBeenCalled();
    printSpy.mockRestore();
  });

  it('scales quantities when 2x multiplier is selected', () => {
    component.setMultiplier(2);
    fixture.detectChanges();
    expect(component['scaleFactor']()).toBe(2);

    const map = component['scaledIngredientsMap']();
    const noodles = map.get('i-1');
    expect(noodles?.scaled.quantity).toBe(4);
    expect(noodles?.displayQuantityAndUnit).toBe('4 cups');
  });

  it('scales inline step tokens using authored equivalent without changing other ingredients', () => {
    const ingredient = {
      ...sampleRecipe.ingredients[0],
      quantity: 5,
      unit: 'Cup' as const,
      alternativeMeasurement: { quantity: 25, unit: 'Oz' as const },
      preferAlternativeMeasurement: true,
    };
    const step = {
      ...sampleRecipe.steps[0],
      instruction: `Mix ||{"ingredient":"${ingredient.displayName}","amount":1,"unit":"cup"}||.`,
    };
    component['recipe'].set({
      ...sampleRecipe,
      ingredients: [ingredient, sampleRecipe.ingredients[1]],
      steps: [step],
    });
    component['targetSystem'].set('Metric');
    fixture.detectChanges();
    const text = () =>
      fixture.nativeElement.querySelector('.step-instruction-text')?.textContent?.trim();
    expect(text()).toBe(`Mix 142 g ${ingredient.displayName}.`);
    component.setMultiplier(0.5);
    fixture.detectChanges();
    expect(text()).toBe(`Mix 71 g ${ingredient.displayName}.`);
    component.toggleIngredientMeasurement(ingredient);
    fixture.detectChanges();
    expect(text()).toBe(`Mix 118 ml ${ingredient.displayName}.`);
    component.toggleIngredientMeasurement(ingredient);
    fixture.detectChanges();
    expect(text()).toBe(`Mix 71 g ${ingredient.displayName}.`);
    expect(
      component['scaledIngredientsMap']().get(sampleRecipe.ingredients[1].id)?.ingredient
        .preferAlternativeMeasurement,
    ).toBeUndefined();
  });

  it('renders inline step tokens as scaled chips with a divided breakdown and no step callouts', () => {
    component['recipe'].set({
      ...sampleRecipe,
      steps: [
        {
          ...sampleRecipe.steps[0],
          id: 's-a',
          stepNumber: 1,
          instruction:
            'Whisk ||{"ingredient":"Egg Noodles","amount":1,"unit":"cup"}||, then reduce to 1 cup.',
        },
        {
          ...sampleRecipe.steps[0],
          id: 's-b',
          stepNumber: 2,
          instruction:
            'Stir in the remaining ||{"ingredient":"Egg Noodles","amount":1,"unit":"cup"}||.',
        },
      ],
    });
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const instructions = () =>
      Array.from(el.querySelectorAll('.step-instruction-text')).map((p) => p.textContent?.trim());
    expect(instructions()).toEqual([
      'Whisk 1 cup Egg Noodles, then reduce to 1 cup.',
      'Stir in the remaining 1 cup Egg Noodles.',
    ]);
    expect(el.querySelector('.step-callouts-strip')).toBeNull();

    component.setMultiplier(2);
    fixture.detectChanges();
    expect(instructions()).toEqual([
      'Whisk 2 cups Egg Noodles, then reduce to 1 cup.',
      'Stir in the remaining 2 cups Egg Noodles.',
    ]);
    expect(el.querySelectorAll('.inline-amount.is-scaled').length).toBe(2);
    const useLines = Array.from(el.querySelectorAll('.ingredient-uses .ingredient-use-item')).map(
      (node) => node.textContent?.trim(),
    );
    expect(useLines).toEqual(['2 cups Egg Noodles (step 1)', '2 cups Egg Noodles (step 2)']);
  });

  it('scales quantities when 1.5x multiplier is selected', () => {
    component.setMultiplier(1.5);
    fixture.detectChanges();
    expect(component['targetServings']()).toBe(6);
    expect(component['scaleFactor']()).toBe(1.5);
  });

  it('switches units to metric when metric is selected', () => {
    component['targetSystem'].set('Metric');
    fixture.detectChanges();

    const map = component['scaledIngredientsMap']();
    const noodles = map.get('i-1');
    // 2 cups ~ 473 ml
    expect(noodles?.scaled.unit).toBe('Ml');
    expect(noodles?.scaled.unitLabel).toBe('ml');
  });

  it('opens meal plan entry dialog on openPlanMealDialog()', () => {
    component.openPlanMealDialog();
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('opens add to shopping list dialog on openAddToShoppingListDialog()', () => {
    component.openAddToShoppingListDialog();
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('navigates to Cook Mode on startCooking()', () => {
    const navSpy = vi.spyOn(component['router'], 'navigate').mockResolvedValue(true);
    component.startCooking();
    expect(navSpy).toHaveBeenCalledWith(['/recipes', 'r-1', 'cook'], {
      queryParams: {
        servings: 4,
        units: 'Original',
        from: 'recipe',
      },
    });
  });

  it('opens cook log dialog on openCookLogDialog()', () => {
    component.openCookLogDialog();
    expect(mockDialog.open).toHaveBeenCalled();
  });

  it('opens and closes photo lightbox via MatDialog', () => {
    const mockClose = vi.fn();
    const closed$ = new Subject<void>();
    mockDialog.open.mockClear();
    mockDialog.open.mockReturnValueOnce({
      close: () => {
        mockClose();
        closed$.next();
        closed$.complete();
      },
      afterClosed: () => closed$.asObservable(),
    });

    component.openPhotoLightbox('/api/uploads/cook-logs/dish.webp');
    expect(mockDialog.open).toHaveBeenCalledWith(
      RecipeAttachmentViewerDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({
          initialIndex: 0,
          attachments: [
            expect.objectContaining({
              mediaUrlPath: '/api/uploads/cook-logs/dish.webp',
            }),
          ],
        }),
      }),
    );

    component.closePhotoLightbox();
    expect(mockClose).toHaveBeenCalledTimes(1);
  });
  it('displays extracted model pill in stats strip when recipe was ingested and links to ingestion review', () => {
    const modelPill = fixture.nativeElement.querySelector(
      '[data-testid="recipe-extracted-model-pill"]',
    );
    expect(modelPill).toBeTruthy();
    expect(modelPill.textContent).toContain('Ingested Model');
    expect(modelPill.textContent).toContain('llama3.2-vision');
    expect(modelPill.getAttribute('href')).toContain('/ingest/review/job-100');
    expect(
      fixture.nativeElement.querySelector('[data-testid="recipe-refined-model-pill"]'),
    ).toBeNull();
  });

  it('displays refined model pill in stats strip when recipe was refined', () => {
    mockRecipeService.getRecipeById.mockReturnValueOnce(
      of({
        ...sampleRecipe,
        refinedModel: 'gemma4:26b-a4b',
      }),
    );
    component.loadRecipe('r-1');
    fixture.detectChanges();

    const refinedPill = fixture.nativeElement.querySelector(
      '[data-testid="recipe-refined-model-pill"]',
    );
    expect(refinedPill).toBeTruthy();
    expect(refinedPill.textContent).toContain('Refined Model');
    expect(refinedPill.textContent).toContain('gemma4:26b-a4b');
    expect(refinedPill.getAttribute('href')).toContain('/ingest/review/job-100');
  });

  it('reruns ingestion and navigates to /ingest when rerun button is clicked', () => {
    const navSpy = vi.spyOn(component['router'], 'navigate').mockResolvedValue(true);
    component.rerunIngestion();
    expect(mockIngestionService.retryJob).toHaveBeenCalledWith('job-100');
    expect(navSpy).toHaveBeenCalledWith(['/ingest']);
  });

  it('renders and scales structured ingredient replacements', () => {
    const withReplacements: RecipeDetailDto = {
      ...sampleRecipe,
      ingredients: [
        {
          ...sampleRecipe.ingredients[0],
          replacements: [
            {
              id: 'rep-1',
              sortOrder: 0,
              displayName: 'rice noodles',
              quantity: 2,
              maxQuantity: null,
              unit: 'Cup',
              customUnitName: null,
              foodItemId: null,
              foodItemName: null,
              isPantryStaple: false,
              preparationNote: 'dried',
            },
          ],
        },
        sampleRecipe.ingredients[1],
      ],
    };
    mockRecipeService.getRecipeById.mockReturnValueOnce(of(withReplacements));
    component.loadRecipe('r-1');
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('2 cups rice noodles (dried)');

    component.setMultiplier(2);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('4 cups rice noodles (dried)');
  });

  it('queues immediate refinement on non-ingested recipes and displays status banner', () => {
    const manualRecipe: RecipeDetailDto = {
      ...sampleRecipe,
      id: 'r-manual',
      ingestionJobId: null,
      extractedModel: null,
      refinedModel: null,
      refinementStatus: 'None',
      refinementStatusDetail: null,
    };
    mockRecipeService.getRecipeById.mockReturnValueOnce(of(manualRecipe));
    mockRecipeService.refineRecipeNow.mockReturnValueOnce(
      of({
        ...manualRecipe,
        refinementStatus: 'Queued',
        refinementStatusDetail: 'Queued for refinement via gemma4:26b-a4b...',
      }),
    );

    component.loadRecipe('r-manual');
    fixture.detectChanges();

    expect(component['canRefineRecipe']()).toBe(true);
    expect(component['refineMenuLabel']()).toBe('Refine Recipe');

    component.refineRecipeNow();
    fixture.detectChanges();

    expect(mockRecipeService.refineRecipeNow).toHaveBeenCalledWith('r-manual');
    const banner = fixture.nativeElement.querySelector(
      '[data-testid="recipe-refinement-status-banner"]',
    );
    expect(banner?.textContent).toContain('Queued for refinement via gemma4:26b-a4b...');
    expect(component['refineMenuLabel']()).toBe('Refinement Queued...');
  });

  it('hides refine action when no refinement model is configured and shows Re-run when already refined', () => {
    mockHasRefinementModel.set(false);
    mockRefineModel.set(null);
    fixture.detectChanges();
    expect(component['canRefineRecipe']()).toBe(false);

    mockHasRefinementModel.set(true);
    mockRefineModel.set('gemma4:26b-a4b');
    component['recipe'].set({
      ...sampleRecipe,
      refinedModel: 'gemma4:12b',
    });
    fixture.detectChanges();
    expect(component['canRefineRecipe']()).toBe(true);
    expect(component['refineMenuLabel']()).toBe('Re-run Refinement');
  });

  it('displays refinement failure banner with retry and dismiss actions', () => {
    component['recipe'].set({
      ...sampleRecipe,
      refinementStatus: 'Failed',
      refinementStatusDetail: 'Refinement host unavailable.',
    });
    fixture.detectChanges();

    const errBanner = fixture.nativeElement.querySelector(
      '[data-testid="recipe-refinement-error-banner"]',
    );
    expect(errBanner?.textContent).toContain('Refinement host unavailable.');

    const dismissBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '[data-testid="dismiss-refinement-error-btn"]',
    );
    dismissBtn.click();
    fixture.detectChanges();

    expect(mockRecipeService.dismissRefinementFailure).toHaveBeenCalledWith('r-1');
    expect(
      fixture.nativeElement.querySelector('[data-testid="recipe-refinement-error-banner"]'),
    ).toBeNull();
  });

  it('syncs servings, units, and checked ingredients to query params and carries checked ingredients into Cook Mode', () => {
    const navSpy = vi.spyOn(component['router'], 'navigate').mockResolvedValue(true);

    component.setMultiplier(2);
    expect(navSpy).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ servings: 8, units: null, ing: null }),
        replaceUrl: true,
      }),
    );

    component.setUnitSystem('Metric');
    expect(navSpy).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ servings: 8, units: 'Metric', ing: null }),
        replaceUrl: true,
      }),
    );

    component.toggleIngredientChecked('i-1');
    expect(navSpy).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: expect.objectContaining({ servings: 8, units: 'Metric', ing: '1' }),
        replaceUrl: true,
        scroll: 'manual',
      }),
    );

    component.startCooking();
    expect(navSpy).toHaveBeenLastCalledWith(['/recipes', 'r-1', 'cook'], {
      queryParams: {
        servings: 8,
        units: 'Metric',
        from: 'recipe',
        ing: '1',
      },
    });
  });

  it('restores servings, units, and checked ingredients from route query params on load', () => {
    const activatedRoute = TestBed.inject(ActivatedRoute);
    vi.spyOn(activatedRoute.snapshot, 'queryParamMap', 'get').mockReturnValue(
      convertToParamMap({
        servings: '6',
        units: 'UsCustomary',
        ing: '1',
      }),
    );

    component.loadRecipe('r-1');
    expect(component['targetServings']()).toBe(6);
    expect(component['targetSystem']()).toBe('UsCustomary');
    expect(component['checkedIngredients']()['i-1']).toBe(true);
  });

  it('opens FoodItemDialogComponent from ingredient menu and updates ingredient pantry status in place', () => {
    const updatedFood: FoodItemDto = {
      ...sampleFoodItem,
      name: 'Artisan Egg Noodles',
      isPantryStaple: true,
    };
    mockDialog.open.mockReturnValueOnce({ afterClosed: () => of(updatedFood) });

    component['recipe'].set({
      ...sampleRecipe,
      ingredients: [
        { ...sampleRecipe.ingredients[0], foodItemId: 'f-1', foodItemName: 'Egg Noodles' },
        sampleRecipe.ingredients[1],
      ],
    });
    fixture.detectChanges();

    const firstRow = fixture.nativeElement.querySelector('.ingredient-row') as HTMLElement;
    expect(firstRow.querySelector('.pantry-tag')).toBeNull();

    const menuBtn = firstRow.querySelector('.ingredient-menu-btn') as HTMLButtonElement;
    expect(menuBtn).toBeTruthy();
    menuBtn.click();
    fixture.detectChanges();

    const editFoodBtn = document.querySelector('.edit-food-item-btn') as HTMLButtonElement;
    expect(editFoodBtn).toBeTruthy();
    editFoodBtn.click();
    fixture.detectChanges();

    expect(mockFoodCatalogService.getFoodItemById).toHaveBeenCalledWith('f-1');
    expect(mockDialog.open).toHaveBeenLastCalledWith(
      FoodItemDialogComponent,
      expect.objectContaining({
        data: { item: sampleFoodItem },
      }),
    );
    expect(component['recipe']()?.ingredients[0].isPantryStaple).toBe(true);
    expect(component['recipe']()?.ingredients[0].foodItemName).toBe('Artisan Egg Noodles');
    expect(firstRow.querySelector('.pantry-tag')).toBeTruthy();
  });

  it('keeps ingredient menu visible for linked food items when Kitchen AI is unavailable and hides AI actions', () => {
    mockAiIsAvailable.set(false);
    component['recipe'].set({
      ...sampleRecipe,
      ingredients: [
        { ...sampleRecipe.ingredients[0], foodItemId: 'f-1', foodItemName: 'Egg Noodles' },
        { ...sampleRecipe.ingredients[1], foodItemId: null, foodItemName: null },
      ],
    });
    fixture.detectChanges();

    const rows = fixture.nativeElement.querySelectorAll('.ingredient-row');
    const firstMenuBtn = rows[0].querySelector('.ingredient-menu-btn') as HTMLButtonElement | null;
    const secondMenuBtn = rows[1].querySelector('.ingredient-menu-btn') as HTMLButtonElement | null;
    expect(firstMenuBtn).toBeTruthy();
    expect(secondMenuBtn).toBeNull();

    firstMenuBtn!.click();
    fixture.detectChanges();

    expect(document.querySelector('.edit-food-item-btn')).toBeTruthy();
    expect(document.querySelector('.substitute-ing-btn')).toBeNull();
    expect(document.querySelector('.explain-ing-btn')).toBeNull();
  });

  it('renders long descriptions with app-recipe-description expand/collapse toggle', () => {
    const longDescription =
      'Slow-braised short ribs finished with gremolata and bone marrow butter. '.repeat(4);
    component['recipe'].set({
      ...sampleRecipe,
      description: longDescription,
    });
    fixture.detectChanges();

    const hostEl = fixture.nativeElement as HTMLElement;
    const descComponent = hostEl.querySelector('app-recipe-description');
    expect(descComponent).toBeTruthy();

    const descEl = hostEl.querySelector('app-recipe-description .recipe-description');
    const toggleBtn = hostEl.querySelector(
      'app-recipe-description .description-toggle-btn',
    ) as HTMLButtonElement | null;
    expect(descEl?.textContent).toBe(longDescription);
    expect(toggleBtn).toBeTruthy();
    expect(toggleBtn?.textContent).toContain('Show more');

    toggleBtn!.click();
    fixture.detectChanges();

    expect(descEl?.classList.contains('is-expanded')).toBe(true);
    expect(toggleBtn?.textContent).toContain('Show less');
  });

  it('starts timers from step timer badges and inline tokens and renders scaled sub-recipe steps', () => {
    component['recipe'].set({
      ...sampleRecipe,
      ingredients: [
        {
          ...sampleRecipe.ingredients[0],
          linkedRecipeId: 'sub-1',
          linkedRecipeTitle: 'Homemade Stock',
          quantity: 1,
          unit: 'Whole',
        },
        sampleRecipe.ingredients[1],
      ],
      steps: [
        {
          ...sampleRecipe.steps[0],
          instruction: 'Simmer for ||{"type":"timer","seconds":300,"label":"Gentle Simmer"}||.',
        },
      ],
      linkedSubRecipes: [
        {
          id: 'sub-1',
          title: 'Homemade Stock',
          slug: 'homemade-stock',
          baseServings: 4,
          yieldDisplay: '4 cups',
          ingredients: [
            {
              ...sampleRecipe.ingredients[1],
              id: 'sub-ing-1',
              displayName: 'Bones',
              quantity: 2,
              unit: 'Lb',
            },
          ],
          steps: [
            {
              id: 'sub-s-1',
              stepNumber: 1,
              sectionName: null,
              instruction: 'Roast bones for ||{"type":"timer","seconds":900,"label":"Roast"}||.',
              imagePath: null,
              timers: [],
            },
          ],
        },
      ],
    });
    fixture.detectChanges();

    const stepBadge = fixture.nativeElement.querySelector(
      '[data-testid="detail-step-timer-btn"]',
    ) as HTMLButtonElement;
    expect(stepBadge).toBeTruthy();
    stepBadge.click();
    expect(mockKitchenTimerService.startTimer).toHaveBeenCalledWith(
      'r-1',
      sampleRecipe.title,
      'Boil noodles until tender',
      480,
      1,
    );

    const inlineTimer = fixture.nativeElement.querySelector(
      '.steps-list .fixed-amount.is-timer.is-interactive',
    ) as HTMLElement;
    expect(inlineTimer).toBeTruthy();
    inlineTimer.click();
    expect(mockKitchenTimerService.startTimer).toHaveBeenCalledWith(
      'r-1',
      sampleRecipe.title,
      'Gentle Simmer',
      300,
      1,
    );

    expect(fixture.nativeElement.textContent).toContain('Sub-Recipe Steps:');
    expect(fixture.nativeElement.textContent).toContain('Roast bones for 15m (Roast).');
  });

  it('supports editable exact servings down to 0.25, scaled yield display, and reverse scaling', () => {
    component.beginEditServings();
    component['servingsInputDraft'].set('2');
    component.commitEditServings();
    expect(component['targetServings']()).toBe(2);
    expect(component['scaledYieldDisplay']()).toBe('2 large bowls');

    // Fractional down to 0.25
    component.beginEditServings();
    component['servingsInputDraft'].set('0.25');
    component.commitEditServings();
    expect(component['targetServings']()).toBe(0.25);

    // Reverse scale by Egg Noodles (base qty 2 cups -> have 3 cups => 1.5x => 6 servings)
    component.toggleReverseScalePanel();
    component.onReverseIngredientChanged('i-1');
    component['reverseScaleAvailableQty'].set(3);
    component.applyReverseScale();
    expect(component['targetServings']()).toBe(6);
  });

  it('detects baking pan and applies pan scaling', () => {
    component['recipe'].set({
      ...sampleRecipe,
      steps: [
        {
          id: 's-pan',
          stepNumber: 1,
          sectionName: null,
          instruction: 'Bake batter in an 8x8 square pan for 25 minutes.',
          imagePath: null,
          timers: [],
        },
      ],
    });
    fixture.detectChanges();

    expect(component['detectedBakingPan']()?.id).toBe('square-8');
    component['targetBakingPanId'].set('rect-9x13');
    fixture.detectChanges();
    expect(component['panScalingPreview']()?.recommendedMultiplier).toBeGreaterThan(1);

    component.applyPanScaling();
    expect(component['targetServings']()).toBeCloseTo(
      sampleRecipe.baseServings * (component['panScalingPreview']()?.recommendedMultiplier ?? 1),
      2,
    );
  });

  it('forks recipe variation and promotes cook log photo to cover', () => {
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    component.forkRecipe();
    expect(mockRecipeService.forkRecipe).toHaveBeenCalledWith('r-1');
    expect(navSpy).toHaveBeenCalledWith(['/recipes', 'r-fork-1']);

    component.promoteCookLogPhoto('log-1');
    expect(mockRecipeService.promoteCookLogPhotoToCover).toHaveBeenCalledWith('r-1', 'log-1');
    expect(component['recipe']()?.coverImagePath).toBe('/media/cook-cover.jpg');
  });
});

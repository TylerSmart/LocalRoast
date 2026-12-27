import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of, throwError } from 'rxjs';
import {
  MergeFoodItemsResultDto,
  SuggestDuplicateFoodItemsResponseDto,
} from '../../../core/models/food-catalog.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import {
  DuplicateFoodItemsDialogComponent,
  DuplicateFoodItemsDialogData,
} from './duplicate-food-items-dialog.component';

describe('DuplicateFoodItemsDialogComponent', () => {
  let component: DuplicateFoodItemsDialogComponent;
  let fixture: ComponentFixture<DuplicateFoodItemsDialogComponent>;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  const sampleResponse: SuggestDuplicateFoodItemsResponseDto = {
    modelUsed: 'gemma4:e4b',
    totalCatalogItemsScanned: 42,
    candidateClustersEvaluated: 2,
    groups: [
      {
        groupId: 'cluster-1',
        targetFoodItemId: 'f-chicken',
        targetCurrentName: 'chicken breast',
        suggestedCanonicalName: 'chicken breast',
        suggestedCategory: 'MeatAndSeafood',
        reason: 'Trim typo variant of chicken breast.',
        duplicateSources: [
          {
            foodItemId: 'f-chicken-typo',
            name: 'skiness chicken breast',
            category: 'Other',
            isPantryStaple: false,
            referencedRecipeCount: 1,
            referencedShoppingListItemCount: 0,
            aliases: [],
            suggestedKeepAsAlias: false,
          },
        ],
        affectedRecipeIngredients: [
          {
            recipeId: 'r-1',
            recipeTitle: 'Lemon Chicken',
            recipeSlug: 'lemon-chicken',
            recipeIngredientId: 'ri-1',
            currentFoodItemId: 'f-chicken-typo',
            currentFoodItemName: 'skiness chicken breast',
            currentDisplayName: 'skiness chicken breasts',
            currentPreparationNote: 'pounded thin',
            originalRawText: '1 1/2 lb skiness chicken breasts, pounded thin',
            proposedDisplayName: 'chicken breasts',
            proposedPreparationNote: 'skinless, pounded thin',
            hasChanges: true,
          },
        ],
      },
      {
        groupId: 'cluster-2',
        targetFoodItemId: 'f-green-onion',
        targetCurrentName: 'green onion',
        suggestedCanonicalName: 'green onion',
        suggestedCategory: 'Produce',
        reason: 'Scallion is a synonym for green onion.',
        duplicateSources: [
          {
            foodItemId: 'f-scallion',
            name: 'scallion',
            category: 'Produce',
            isPantryStaple: false,
            referencedRecipeCount: 2,
            referencedShoppingListItemCount: 1,
            aliases: [],
            suggestedKeepAsAlias: true,
          },
        ],
        affectedRecipeIngredients: [],
      },
    ],
  };

  const mockCatalogService = {
    suggestDuplicates: vi.fn(),
    mergeFoodItems: vi.fn(),
  };

  const mockSnackBar = {
    open: vi.fn(),
  };

  const dialogData: DuplicateFoodItemsDialogData = {
    categoryFilter: null,
    searchFilter: null,
  };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    mockCatalogService.suggestDuplicates.mockReset();
    mockCatalogService.mergeFoodItems.mockReset();
    mockCatalogService.suggestDuplicates.mockReturnValue(of(sampleResponse));

    await TestBed.configureTestingModule({
      imports: [DuplicateFoodItemsDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: dialogData },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: FoodCatalogService, useValue: mockCatalogService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(DuplicateFoodItemsDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('scans on init and renders suggested groups with alias and recipe-edit defaults', () => {
    expect(component).toBeTruthy();
    expect(mockCatalogService.suggestDuplicates).toHaveBeenCalledWith({
      category: null,
      search: null,
      maxGroups: 15,
    });
    expect(component['groups']().length).toBe(2);
    expect(component['groups']()[0].sources[0].keepAsAlias).toBe(false);
    expect(component['groups']()[0].recipeEdits[0].applyEdit).toBe(true);
    expect(component['groups']()[1].sources[0].keepAsAlias).toBe(true);
  });

  it('applies a single duplicate group with recipe patches and selective aliases', async () => {
    const mergeResult: MergeFoodItemsResultDto = {
      targetFoodItem: {
        id: 'f-chicken',
        name: 'chicken breast',
        isPantryStaple: false,
        aliases: [],
        referencedRecipeCount: 1,
        createdAt: '2026-01-01T00:00:00Z',
        modifiedAt: '2026-01-01T00:00:00Z',
      },
      mergedSourceCount: 1,
      repointedRecipeIngredientCount: 1,
      repointedShoppingListItemCount: 0,
      consolidatedShoppingListItemCount: 0,
      addedAliases: [],
      updatedRecipeIngredientCount: 1,
    };
    mockCatalogService.mergeFoodItems.mockReturnValue(of(mergeResult));

    await component.applyGroup(component['groups']()[0]);
    fixture.detectChanges();

    expect(mockCatalogService.mergeFoodItems).toHaveBeenCalledWith({
      targetFoodItemId: 'f-chicken',
      sourceFoodItemIds: ['f-chicken-typo'],
      keepSourceNamesAsAliases: false,
      targetCanonicalName: 'chicken breast',
      explicitAliasesToKeep: [],
      recipeIngredientPatches: [
        {
          recipeIngredientId: 'ri-1',
          displayName: 'chicken breasts',
          preparationNote: 'skinless, pounded thin',
        },
      ],
    });
    expect(component['groups']().length).toBe(1);
    expect(component['mergedGroupCount']()).toBe(1);
  });

  it('applies all remaining groups sequentially and closes with merge counts', async () => {
    mockCatalogService.mergeFoodItems.mockImplementation((req) =>
      of({
        targetFoodItem: {
          id: req.targetFoodItemId,
          name: req.targetCanonicalName ?? 'item',
          isPantryStaple: false,
          aliases: req.explicitAliasesToKeep ?? [],
          referencedRecipeCount: 1,
          createdAt: '2026-01-01T00:00:00Z',
          modifiedAt: '2026-01-01T00:00:00Z',
        },
        mergedSourceCount: req.sourceFoodItemIds.length,
        repointedRecipeIngredientCount: 1,
        repointedShoppingListItemCount: 0,
        consolidatedShoppingListItemCount: 0,
        addedAliases: req.explicitAliasesToKeep ?? [],
        updatedRecipeIngredientCount: req.recipeIngredientPatches?.length ?? 0,
      } satisfies MergeFoodItemsResultDto),
    );

    await component.applyAllGroups();
    fixture.detectChanges();

    expect(mockCatalogService.mergeFoodItems).toHaveBeenCalledTimes(2);
    expect(component['groups']().length).toBe(0);
    expect(component['mergedGroupCount']()).toBe(2);
    expect(component['mergedSourceCount']()).toBe(2);

    component.closeDialog();
    expect(mockDialogRef.close).toHaveBeenCalledWith({
      mergedGroupCount: 2,
      mergedSourceCount: 2,
    });
  });

  it('surfaces scan errors and supports dismissing groups', () => {
    mockCatalogService.suggestDuplicates.mockReturnValue(
      throwError(() => ({ error: { detail: 'Ollama offline' } })),
    );

    component.scanForDuplicates();
    fixture.detectChanges();

    expect(component['scanError']()).toBe('Ollama offline');
    component.dismissGroup('cluster-1');
    expect(component['groups']().length).toBe(1);
  });
});

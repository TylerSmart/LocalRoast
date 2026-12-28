import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { FoodItemDto } from '../../../core/models/food-catalog.models';
import { IngredientMatchResultDto } from '../../../core/models/recipe.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { ShoppingService } from '../../../core/services/shopping/shopping.service';
import { TaxonomyService } from '../../../core/services/taxonomy/taxonomy.service';
import { FridgeMatcherComponent } from './fridge-matcher.component';

describe('FridgeMatcherComponent', () => {
  let component: FridgeMatcherComponent;
  let fixture: ComponentFixture<FridgeMatcherComponent>;

  const mockFoodItems: FoodItemDto[] = [
    {
      id: 'fi-1',
      name: 'Chicken Thighs',
      isPantryStaple: false,
      aliases: ['Boneless Chicken Thighs'],
      referencedRecipeCount: 2,
      createdAt: '2026-01-01T00:00:00Z',
      modifiedAt: '2026-01-01T00:00:00Z',
    },
    {
      id: 'fi-2',
      name: 'Lime',
      isPantryStaple: false,
      aliases: ['Lime Juice'],
      referencedRecipeCount: 3,
      createdAt: '2026-01-01T00:00:00Z',
      modifiedAt: '2026-01-01T00:00:00Z',
    },
    {
      id: 'fi-3',
      name: 'Kosher Salt',
      isPantryStaple: true,
      aliases: [],
      referencedRecipeCount: 10,
      createdAt: '2026-01-01T00:00:00Z',
      modifiedAt: '2026-01-01T00:00:00Z',
    },
  ];

  const mockCatalogService = {
    getFoodItems: vi.fn().mockReturnValue(of(mockFoodItems)),
  };

  const mockRecipeService = {
    matchRecipesByIngredients: vi.fn(),
  };

  const mockShoppingService = {
    getRecentPurchasedFoods: vi
      .fn()
      .mockReturnValue(
        of([{ foodItemId: 'fi-2', name: 'Lime', lastSeenAt: '2026-12-20T00:00:00Z' }]),
      ),
    getShoppingLists: vi.fn().mockReturnValue(of([{ id: 'list-1', name: 'Groceries' }])),
    createShoppingList: vi.fn().mockReturnValue(of({ id: 'list-created', name: 'Shopping List' })),
    addItem: vi.fn().mockReturnValue(of({ id: 'item-1', displayName: 'Cilantro' })),
  };

  const mockTaxonomyService = {
    getCollections: vi
      .fn()
      .mockReturnValue(
        of([{ id: 'col-1', name: 'Quick Dinners', slug: 'quick-dinners', recipeCount: 2 }]),
      ),
    getTags: vi
      .fn()
      .mockReturnValue(
        of([{ id: 'tag-1', name: 'Spicy', slug: 'spicy', category: 'Cuisine', recipeCount: 1 }]),
      ),
  };

  const mockSnackBar = {
    open: vi.fn().mockReturnValue({ onAction: () => of(undefined) }),
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    mockCatalogService.getFoodItems.mockReturnValue(of(mockFoodItems));
    mockShoppingService.getRecentPurchasedFoods.mockReturnValue(
      of([{ foodItemId: 'fi-2', name: 'Lime', lastSeenAt: '2026-12-20T00:00:00Z' }]),
    );
    mockTaxonomyService.getCollections.mockReturnValue(
      of([{ id: 'col-1', name: 'Quick Dinners', slug: 'quick-dinners', recipeCount: 2 }]),
    );
    mockTaxonomyService.getTags.mockReturnValue(
      of([{ id: 'tag-1', name: 'Spicy', slug: 'spicy', category: 'Cuisine', recipeCount: 1 }]),
    );
    mockRecipeService.matchRecipesByIngredients.mockReset();

    await TestBed.configureTestingModule({
      imports: [FridgeMatcherComponent],
      providers: [
        provideRouter([]),
        { provide: FoodCatalogService, useValue: mockCatalogService },
        { provide: RecipeService, useValue: mockRecipeService },
        { provide: ShoppingService, useValue: mockShoppingService },
        { provide: TaxonomyService, useValue: mockTaxonomyService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(FridgeMatcherComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads food catalog on init', () => {
    expect(component).toBeTruthy();
    expect(component['foodItems']().length).toBe(3);
  });

  it('updates filtered options reactively when search control value changes', () => {
    // Initial state: empty query shows available items ordered by usage
    expect(component['filteredFoodItems']().length).toBe(3);

    // Typing a query reactively filters to matching items
    component['searchControl'].setValue('Lim');
    expect(component['filteredFoodItems']().length).toBe(1);
    expect(component['filteredFoodItems']()[0].name).toBe('Lime');

    // Matching an alias reactively updates
    component['searchControl'].setValue('Boneless');
    expect(component['filteredFoodItems']().length).toBe(1);
    expect(component['filteredFoodItems']()[0].name).toBe('Chicken Thighs');

    // Non-matching query yields empty results
    component['searchControl'].setValue('Dragonfruit');
    expect(component['filteredFoodItems']().length).toBe(0);

    // Clearing search restores options
    component.clearSearchInput();
    expect(component['searchControl'].value).toBe('');
    expect(component['filteredFoodItems']().length).toBe(3);
  });

  it('ranks popular suggestions by referencedRecipeCount descending and excludes items with 0 recipes or staples', () => {
    component['foodItems'].set([
      ...mockFoodItems,
      {
        id: 'fi-4',
        name: 'Dragonfruit',
        isPantryStaple: false,
        aliases: [],
        referencedRecipeCount: 0,
        createdAt: '2026-01-01T00:00:00Z',
        modifiedAt: '2026-01-01T00:00:00Z',
      },
      {
        id: 'fi-5',
        name: 'Avocado',
        isPantryStaple: false,
        aliases: [],
        referencedRecipeCount: 5,
        createdAt: '2026-01-01T00:00:00Z',
        modifiedAt: '2026-01-01T00:00:00Z',
      },
    ]);

    const suggested = component['suggestedFoodItems']();
    // Expected order: Avocado (5), Lime (3), Chicken Thighs (2)
    // Dragonfruit (0) is excluded; Kosher Salt (staple) is excluded
    expect(suggested.map((i) => i.name)).toEqual(['Avocado', 'Lime', 'Chicken Thighs']);
  });

  it('adds multiple food items rapidly and debounces to a single match request', async () => {
    vi.useFakeTimers();
    try {
      const matchResults: IngredientMatchResultDto[] = [
        {
          recipe: {
            id: 'r1',
            title: 'Lime Chicken',
            slug: 'lime-chicken',
            description: 'Tangy chicken',
            status: 'Published',
            baseServings: 4,
            yieldDisplay: null,
            prepTimeMinutes: 10,
            cookTimeMinutes: 20,
            totalTimeMinutes: 30,
            difficulty: 'Easy',
            sourceName: null,
            thumbnailImagePath: null,
            collections: [],
            tags: [],
            ingredientCount: 3,
            stepCount: 2,
            timesCooked: 0,
            averageRating: null,
            createdAt: '2026-01-01T00:00:00Z',
            modifiedAt: '2026-01-01T00:00:00Z',
          },
          matchedCount: 2,
          selectedOnHandCount: 2,
          additionalNonStapleCount: 0,
          pantryStaplesUsedCount: 1,
          matchedIngredientNames: ['Chicken Thighs', 'Lime'],
          missingNonStapleNames: [],
        },
      ];
      mockRecipeService.matchRecipesByIngredients.mockReturnValue(of(matchResults));

      component.addFoodItem(mockFoodItems[0]);
      component.addFoodItem(mockFoodItems[1]);
      component.addFoodItem(mockFoodItems[2]);

      expect(component['selectedFoodItems']().length).toBe(3);
      expect(mockRecipeService.matchRecipesByIngredients).not.toHaveBeenCalled();

      await vi.advanceTimersByTimeAsync(300);

      expect(mockRecipeService.matchRecipesByIngredients).toHaveBeenCalledTimes(1);
      expect(mockRecipeService.matchRecipesByIngredients).toHaveBeenCalledWith({
        foodItemIds: ['fi-1', 'fi-2', 'fi-3'],
      });
      expect(component['matchResults']().length).toBe(1);
      expect(component['matchResults']()[0].additionalNonStapleCount).toBe(0);
    } finally {
      vi.useRealTimers();
    }
  });

  it('clears all selected ingredients and cancels pending debounced match', async () => {
    vi.useFakeTimers();
    try {
      mockRecipeService.matchRecipesByIngredients.mockReturnValue(of([]));
      component.addFoodItem(mockFoodItems[0]);
      expect(component['selectedFoodItems']().length).toBe(1);

      component.clearSelected();
      await vi.advanceTimersByTimeAsync(350);

      expect(component['selectedFoodItems']().length).toBe(0);
      expect(component['matchResults']().length).toBe(0);
      expect(component['isMatching']()).toBe(false);
      expect(mockRecipeService.matchRecipesByIngredients).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
    }
  });

  it('excludes placeholder food items from filtered and suggested items', () => {
    component['foodItems'].set([
      ...mockFoodItems,
      {
        id: 'fi-null',
        name: 'Null',
        isPantryStaple: false,
        aliases: [],
        referencedRecipeCount: 42,
        createdAt: '2026-01-01T00:00:00Z',
        modifiedAt: '2026-01-01T00:00:00Z',
      },
      {
        id: 'fi-none',
        name: 'none',
        isPantryStaple: false,
        aliases: [],
        referencedRecipeCount: 5,
        createdAt: '2026-01-01T00:00:00Z',
        modifiedAt: '2026-01-01T00:00:00Z',
      },
    ]);

    const suggested = component['suggestedFoodItems']();
    expect(suggested.some((i) => i.name.toLowerCase() === 'null')).toBe(false);
    expect(suggested.some((i) => i.name.toLowerCase() === 'none')).toBe(false);

    component['searchControl'].setValue('nu');
    const filtered = component['filteredFoodItems']();
    expect(filtered.some((i) => i.name.toLowerCase() === 'null')).toBe(false);
  });

  it('restores selected ingredients from query params and syncs updates back to URL', async () => {
    mockRecipeService.matchRecipesByIngredients.mockReturnValue(of([]));
    const queryParamMap = convertToParamMap({ ingredients: 'fi-1,fi-2' });

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [FridgeMatcherComponent],
      providers: [
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap } } },
        { provide: FoodCatalogService, useValue: mockCatalogService },
        { provide: RecipeService, useValue: mockRecipeService },
        { provide: ShoppingService, useValue: mockShoppingService },
        { provide: TaxonomyService, useValue: mockTaxonomyService },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const restoredFixture = TestBed.createComponent(FridgeMatcherComponent);
    const restoredComp = restoredFixture.componentInstance;
    restoredFixture.detectChanges();

    expect(restoredComp['selectedFoodItems']().map((f) => f.id)).toEqual(['fi-1', 'fi-2']);
    expect(mockRecipeService.matchRecipesByIngredients).toHaveBeenCalledWith({
      foodItemIds: ['fi-1', 'fi-2'],
    });

    restoredComp.removeFoodItem(mockFoodItems[0]);
    expect(navSpy).toHaveBeenLastCalledWith(
      [],
      expect.objectContaining({
        queryParams: { ingredients: 'fi-2' },
        replaceUrl: true,
      }),
    );
  });

  it('renders recently bought chips, forwards Readiness sort + filters, and adds missing ingredients to shopping list', () => {
    mockRecipeService.matchRecipesByIngredients.mockReturnValue(
      of([
        {
          recipe: {
            id: 'r-Shop',
            title: 'Citrus Chicken',
            slug: 'citrus-chicken',
            description: null,
            status: 'Published',
            baseServings: 4,
            yieldDisplay: null,
            prepTimeMinutes: 10,
            cookTimeMinutes: 15,
            totalTimeMinutes: 25,
            difficulty: 'Easy',
            sourceName: null,
            thumbnailImagePath: null,
            collections: [],
            tags: [],
            ingredientCount: 3,
            stepCount: 2,
            timesCooked: 0,
            averageRating: null,
            createdAt: '2026-01-01T00:00:00Z',
            modifiedAt: '2026-01-01T00:00:00Z',
          },
          matchedCount: 1,
          selectedOnHandCount: 1,
          additionalNonStapleCount: 1,
          pantryStaplesUsedCount: 0,
          matchedIngredientNames: ['Lime'],
          missingNonStapleNames: ['Cilantro'],
          missingNonStapleItems: [
            { foodItemId: 'fi-cilantro', displayName: 'Cilantro', quantity: 1, unit: 'Bunch' },
          ],
        },
      ]),
    );

    const recentChips = fixture.nativeElement.querySelectorAll(
      '[data-testid="matcher-recent-chip"]',
    );
    expect(recentChips.length).toBe(1);
    expect(recentChips[0].textContent).toContain('Lime');

    component.addFoodItem(mockFoodItems[1]);
    component.onSortChange('Readiness');
    component.onMaxTimeChange('30');
    component.onCollectionFilterChange('col-1');
    component.addExcludedFoodItem(mockFoodItems[0]);

    expect(mockRecipeService.matchRecipesByIngredients).toHaveBeenLastCalledWith({
      foodItemIds: ['fi-2'],
      excludeFoodItemIds: ['fi-1'],
      maxTotalTimeMinutes: 30,
      collectionId: 'col-1',
      sortBy: 'Readiness',
    });

    fixture.detectChanges();
    const router = TestBed.inject(Router);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const addBtn = fixture.nativeElement.querySelector(
      '[data-testid="matcher-add-missing-btn"]',
    ) as HTMLButtonElement;
    expect(addBtn).toBeTruthy();
    addBtn.click();

    expect(navSpy).toHaveBeenCalledWith(['/shopping'], { queryParams: { listId: 'list-1' } });
    expect(mockShoppingService.addItem).toHaveBeenCalledWith('list-1', {
      displayName: 'Cilantro',
      quantity: 1,
      unit: 'Bunch',
      customUnitName: null,
      foodItemId: 'fi-cilantro',
      consolidateIfCompatible: true,
    });
  });
});

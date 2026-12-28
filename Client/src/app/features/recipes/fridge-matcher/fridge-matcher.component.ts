import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  MatAutocompleteModule,
  MatAutocompleteSelectedEvent,
} from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatCardModule } from '@angular/material/card';
import { MatChipsModule } from '@angular/material/chips';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router } from '@angular/router';
import { EMPTY, Subject, catchError, forkJoin, of, switchMap, timer } from 'rxjs';
import { FoodItemDto } from '../../../core/models/food-catalog.models';
import {
  IngredientMatchRequest,
  IngredientMatchResultDto,
  IngredientMatchSortBy,
} from '../../../core/models/recipe.models';
import { RecentPurchasedFoodDto } from '../../../core/models/shopping.models';
import { CollectionDto, TagDto } from '../../../core/models/taxonomy.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { ShoppingService } from '../../../core/services/shopping/shopping.service';
import { TaxonomyService } from '../../../core/services/taxonomy/taxonomy.service';
import { formatMinutes } from '../../../core/utils/culinary-math';
import {
  parseEnumParam,
  parsePositiveIntParam,
  parseStringListParam,
  queryParamsMatch,
  serializeStringListParam,
} from '../../../core/utils/query-param-state';

@Component({
  imports: [
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatAutocompleteModule,
    MatButtonToggleModule,
    MatChipsModule,
    MatButtonModule,
    MatCardModule,
    MatIconModule,
    MatProgressSpinnerModule,
    MatSelectModule,
  ],
  selector: 'app-fridge-matcher',
  templateUrl: './fridge-matcher.component.html',
  styleUrl: './fridge-matcher.component.scss',
})
export class FridgeMatcherComponent implements OnInit {
  private static readonly MATCH_DEBOUNCE_MS = 300;
  private readonly catalogService = inject(FoodCatalogService);
  private readonly recipeService = inject(RecipeService);
  private readonly shoppingService = inject(ShoppingService, { optional: true });
  private readonly taxonomyService = inject(TaxonomyService, { optional: true });
  private readonly snackBar = inject(MatSnackBar, { optional: true });
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly matchRequests$ = new Subject<{ immediate: boolean }>();

  protected readonly searchControl = new FormControl<string>('', { nonNullable: true });
  protected readonly searchQuery = toSignal(this.searchControl.valueChanges, {
    initialValue: this.searchControl.value,
  });

  protected readonly excludeSearchControl = new FormControl<string>('', { nonNullable: true });
  protected readonly excludeSearchQuery = toSignal(this.excludeSearchControl.valueChanges, {
    initialValue: this.excludeSearchControl.value,
  });

  protected readonly foodItems = signal<FoodItemDto[]>([]);
  protected readonly selectedFoodItems = signal<FoodItemDto[]>([]);
  protected readonly excludedFoodItems = signal<FoodItemDto[]>([]);
  protected readonly recentPurchasedFoods = signal<RecentPurchasedFoodDto[]>([]);
  protected readonly collections = signal<CollectionDto[]>([]);
  protected readonly tags = signal<TagDto[]>([]);

  protected readonly sortBy = signal<IngredientMatchSortBy>('MatchedCount');
  protected readonly maxTotalTimeMinutes = signal<number | null>(null);
  protected readonly selectedCollectionId = signal<string | null>(null);
  protected readonly selectedTagId = signal<string | null>(null);

  protected readonly matchResults = signal<IngredientMatchResultDto[]>([]);
  protected readonly addingMissingForRecipeId = signal<string | null>(null);

  protected readonly isLoadingCatalog = signal<boolean>(false);
  protected readonly isMatching = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly formatMinutes = formatMinutes;

  private static readonly DISALLOWED_NAMES = new Set([
    'null',
    'none',
    'n/a',
    'na',
    'undefined',
    'unknown',
    'nil',
    'empty',
    'ingredient',
    'ingredients',
    'food',
    'food item',
    'item',
    '-',
    '--',
  ]);

  private isPlaceholderFood(name: string): boolean {
    const trimmed = name?.trim().toLowerCase();
    return !trimmed || FridgeMatcherComponent.DISALLOWED_NAMES.has(trimmed);
  }

  protected readonly normalizedCatalogItems = computed(() =>
    this.foodItems()
      .filter((item) => !this.isPlaceholderFood(item.name))
      .map((item) => ({
        item,
        lowerName: item.name.toLowerCase(),
        lowerAliases: item.aliases.map((alias) => alias.toLowerCase()),
      }))
      .sort(
        (a, b) =>
          b.item.referencedRecipeCount - a.item.referencedRecipeCount ||
          a.item.name.localeCompare(b.item.name),
      ),
  );

  protected readonly filteredFoodItems = computed(() => {
    const raw = this.searchQuery();
    const query = (typeof raw === 'string' ? raw : '').trim().toLowerCase();
    const selectedIds = new Set(this.selectedFoodItems().map((f) => f.id));
    const available = this.normalizedCatalogItems().filter(
      (entry) => !selectedIds.has(entry.item.id),
    );

    if (!query) {
      return available.slice(0, 15).map((entry) => entry.item);
    }

    return available
      .filter(
        (entry) =>
          entry.lowerName.includes(query) ||
          entry.lowerAliases.some((alias) => alias.includes(query)),
      )
      .sort((a, b) => {
        const aStarts =
          a.lowerName.startsWith(query) || a.lowerAliases.some((al) => al.startsWith(query));
        const bStarts =
          b.lowerName.startsWith(query) || b.lowerAliases.some((al) => al.startsWith(query));
        if (aStarts && !bStarts) return -1;
        if (!aStarts && bStarts) return 1;

        if (b.item.referencedRecipeCount !== a.item.referencedRecipeCount) {
          return b.item.referencedRecipeCount - a.item.referencedRecipeCount;
        }
        return a.item.name.localeCompare(b.item.name);
      })
      .slice(0, 15)
      .map((entry) => entry.item);
  });

  protected readonly suggestedFoodItems = computed(() => {
    const selectedIds = new Set(this.selectedFoodItems().map((f) => f.id));
    const excludedIds = new Set(this.excludedFoodItems().map((f) => f.id));
    return this.normalizedCatalogItems()
      .filter(
        (entry) =>
          !selectedIds.has(entry.item.id) &&
          !excludedIds.has(entry.item.id) &&
          !entry.item.isPantryStaple &&
          entry.item.referencedRecipeCount > 0,
      )
      .slice(0, 10)
      .map((entry) => entry.item);
  });

  protected readonly availableRecentPurchasedItems = computed(() => {
    const recent = this.recentPurchasedFoods();
    if (recent.length === 0) return [];
    const byId = new Map(this.foodItems().map((f) => [f.id, f]));
    const selectedIds = new Set(this.selectedFoodItems().map((f) => f.id));
    const excludedIds = new Set(this.excludedFoodItems().map((f) => f.id));
    return recent
      .map((r) => byId.get(r.foodItemId))
      .filter(
        (item): item is FoodItemDto =>
          !!item && !selectedIds.has(item.id) && !excludedIds.has(item.id),
      );
  });

  protected readonly filteredExcludeFoodItems = computed(() => {
    const raw = this.excludeSearchQuery();
    const query = (typeof raw === 'string' ? raw : '').trim().toLowerCase();
    const selectedIds = new Set(this.selectedFoodItems().map((f) => f.id));
    const excludedIds = new Set(this.excludedFoodItems().map((f) => f.id));
    const available = this.normalizedCatalogItems().filter(
      (entry) => !selectedIds.has(entry.item.id) && !excludedIds.has(entry.item.id),
    );
    if (!query) {
      return available.slice(0, 12).map((entry) => entry.item);
    }
    return available
      .filter(
        (entry) =>
          entry.lowerName.includes(query) ||
          entry.lowerAliases.some((alias) => alias.includes(query)),
      )
      .slice(0, 12)
      .map((entry) => entry.item);
  });

  ngOnInit(): void {
    this.setupMatchPipeline();
    this.loadCatalog();
    this.loadRecentPurchasedAndTaxonomy();
  }

  private loadRecentPurchasedAndTaxonomy(): void {
    this.shoppingService
      ?.getRecentPurchasedFoods?.(10)
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => this.recentPurchasedFoods.set(items),
        error: () => this.recentPurchasedFoods.set([]),
      });

    this.taxonomyService
      ?.getCollections?.()
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (cols) => this.collections.set(cols),
        error: () => this.collections.set([]),
      });

    this.taxonomyService
      ?.getTags?.()
      ?.pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (tagList) => this.tags.set(tagList),
        error: () => this.tags.set([]),
      });
  }

  private buildMatchRequest(): IngredientMatchRequest {
    const req: IngredientMatchRequest = {
      foodItemIds: this.selectedFoodItems().map((f) => f.id),
    };
    const excludedIds = this.excludedFoodItems().map((f) => f.id);
    if (excludedIds.length > 0) {
      req.excludeFoodItemIds = excludedIds;
    }
    const maxTime = this.maxTotalTimeMinutes();
    if (maxTime !== null && maxTime > 0) {
      req.maxTotalTimeMinutes = maxTime;
    }
    const collectionId = this.selectedCollectionId();
    if (collectionId) {
      req.collectionId = collectionId;
    }
    const tagId = this.selectedTagId();
    if (tagId) {
      req.tagIds = [tagId];
    }
    if (this.sortBy() !== 'MatchedCount') {
      req.sortBy = this.sortBy();
    }
    return req;
  }

  private setupMatchPipeline(): void {
    this.matchRequests$
      .pipe(
        switchMap(({ immediate }) => {
          if (this.selectedFoodItems().length === 0) {
            this.isMatching.set(false);
            this.matchResults.set([]);
            return EMPTY;
          }

          return (immediate ? of(0) : timer(FridgeMatcherComponent.MATCH_DEBOUNCE_MS)).pipe(
            switchMap(() => {
              if (this.selectedFoodItems().length === 0) {
                this.isMatching.set(false);
                this.matchResults.set([]);
                return EMPTY;
              }

              this.isMatching.set(true);
              this.errorMessage.set(null);
              return this.recipeService.matchRecipesByIngredients(this.buildMatchRequest()).pipe(
                catchError((err: { error?: { detail?: string; title?: string } }) => {
                  this.isMatching.set(false);
                  this.errorMessage.set(
                    err?.error?.detail || err?.error?.title || 'Failed to match recipes.',
                  );
                  return EMPTY;
                }),
              );
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((results) => {
        this.matchResults.set(results);
        this.isMatching.set(false);
      });
  }

  loadCatalog(): void {
    this.isLoadingCatalog.set(true);
    this.catalogService.getFoodItems().subscribe({
      next: (items) => {
        this.foodItems.set(items);
        this.isLoadingCatalog.set(false);
        this.restoreSelectionFromQueryParams(items);
      },
      error: () => {
        this.isLoadingCatalog.set(false);
        this.errorMessage.set('Failed to load ingredient catalog.');
      },
    });
  }

  private restoreSelectionFromQueryParams(items: FoodItemDto[]): void {
    const qp = this.route.snapshot?.queryParamMap;
    this.sortBy.set(
      parseEnumParam(qp?.get('sort'), ['MatchedCount', 'Readiness'] as const, 'MatchedCount'),
    );
    const maxTime = parsePositiveIntParam(qp?.get('maxTime'));
    this.maxTotalTimeMinutes.set(maxTime);
    this.selectedCollectionId.set(qp?.get('collectionId')?.trim() || null);
    this.selectedTagId.set(qp?.get('tagId')?.trim() || null);

    const byId = new Map(items.map((item) => [item.id, item]));
    const excludedIds = parseStringListParam(qp?.get('exclude'));
    if (excludedIds.length > 0) {
      this.excludedFoodItems.set(
        excludedIds.map((id) => byId.get(id)).filter((item): item is FoodItemDto => !!item),
      );
    }

    const requestedIds = parseStringListParam(qp?.get('ingredients'));
    if (requestedIds.length === 0) {
      return;
    }

    const restored = requestedIds
      .map((id) => byId.get(id))
      .filter((item): item is FoodItemDto => !!item);

    if (restored.length > 0) {
      this.selectedFoodItems.set(restored);
      this.triggerMatch(true);
    }
  }

  private syncQueryParams(): void {
    const current = this.route.snapshot?.queryParamMap;
    const queryParams: Record<string, string | null> = {
      ingredients: serializeStringListParam(this.selectedFoodItems().map((f) => f.id)),
    };

    if (this.sortBy() !== 'MatchedCount' || current?.has('sort')) {
      queryParams['sort'] = this.sortBy() !== 'MatchedCount' ? this.sortBy() : null;
    }
    if (this.maxTotalTimeMinutes() !== null || current?.has('maxTime')) {
      queryParams['maxTime'] =
        this.maxTotalTimeMinutes() !== null ? String(this.maxTotalTimeMinutes()) : null;
    }
    if (this.selectedCollectionId() || current?.has('collectionId')) {
      queryParams['collectionId'] = this.selectedCollectionId();
    }
    if (this.selectedTagId() || current?.has('tagId')) {
      queryParams['tagId'] = this.selectedTagId();
    }
    if (this.excludedFoodItems().length > 0 || current?.has('exclude')) {
      queryParams['exclude'] = serializeStringListParam(this.excludedFoodItems().map((f) => f.id));
    }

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

  onOptionSelected(event: MatAutocompleteSelectedEvent): void {
    const item = event.option.value as FoodItemDto;
    if (item && item.id) {
      this.addFoodItem(item);
    }
    this.searchControl.setValue('');
  }

  clearSearchInput(): void {
    this.searchControl.setValue('');
  }

  addFoodItem(item: FoodItemDto): void {
    const current = this.selectedFoodItems();
    if (current.some((f) => f.id === item.id)) {
      return;
    }
    this.selectedFoodItems.set([...current, item]);
    this.syncQueryParams();
    this.scheduleMatch();
  }

  removeFoodItem(item: FoodItemDto): void {
    this.selectedFoodItems.set(this.selectedFoodItems().filter((f) => f.id !== item.id));
    this.syncQueryParams();
    this.scheduleMatch();
  }

  clearSelected(): void {
    this.selectedFoodItems.set([]);
    this.matchResults.set([]);
    this.isMatching.set(false);
    this.errorMessage.set(null);
    this.syncQueryParams();
    this.matchRequests$.next({ immediate: true });
  }

  scheduleMatch(): void {
    this.triggerMatch(false);
  }

  triggerMatch(immediate = true): void {
    const selected = this.selectedFoodItems();
    if (selected.length === 0) {
      this.matchResults.set([]);
      this.isMatching.set(false);
      this.errorMessage.set(null);
      this.matchRequests$.next({ immediate: true });
      return;
    }

    this.isMatching.set(true);
    this.errorMessage.set(null);
    this.matchRequests$.next({ immediate });
  }

  navigateToRecipe(recipeId: string): void {
    this.router.navigate(['/recipes', recipeId]);
  }

  onSortChange(nextSort: IngredientMatchSortBy): void {
    this.sortBy.set(nextSort);
    this.syncQueryParams();
    if (this.selectedFoodItems().length > 0) {
      this.triggerMatch(true);
    }
  }

  onMaxTimeChange(rawValue: string): void {
    const parsed = Number.parseInt(rawValue, 10);
    this.maxTotalTimeMinutes.set(Number.isFinite(parsed) && parsed > 0 ? parsed : null);
    this.syncQueryParams();
    if (this.selectedFoodItems().length > 0) {
      this.triggerMatch(true);
    }
  }

  onCollectionFilterChange(collectionId: string): void {
    this.selectedCollectionId.set(collectionId || null);
    this.syncQueryParams();
    if (this.selectedFoodItems().length > 0) {
      this.triggerMatch(true);
    }
  }

  onTagFilterChange(tagId: string): void {
    this.selectedTagId.set(tagId || null);
    this.syncQueryParams();
    if (this.selectedFoodItems().length > 0) {
      this.triggerMatch(true);
    }
  }

  onExcludeOptionSelected(event: MatAutocompleteSelectedEvent): void {
    const item = event.option.value as FoodItemDto;
    if (item && item.id) {
      this.addExcludedFoodItem(item);
    }
    this.excludeSearchControl.setValue('');
  }

  addExcludedFoodItem(item: FoodItemDto): void {
    if (this.excludedFoodItems().some((f) => f.id === item.id)) return;
    this.excludedFoodItems.update((curr) => [...curr, item]);
    this.syncQueryParams();
    if (this.selectedFoodItems().length > 0) {
      this.triggerMatch(true);
    }
  }

  removeExcludedFoodItem(item: FoodItemDto): void {
    this.excludedFoodItems.update((curr) => curr.filter((f) => f.id !== item.id));
    this.syncQueryParams();
    if (this.selectedFoodItems().length > 0) {
      this.triggerMatch(true);
    }
  }

  addMissingToShoppingList(result: IngredientMatchResultDto, event: Event): void {
    event.stopPropagation();
    event.preventDefault();
    if (!this.shoppingService || this.addingMissingForRecipeId() === result.recipe.id) {
      return;
    }

    const structuredItems = result.missingNonStapleItems ?? [];
    const fallbackItems =
      structuredItems.length > 0
        ? structuredItems
        : result.missingNonStapleNames.map((displayName) => ({
            displayName,
            foodItemId: null,
            quantity: null,
            unit: null,
            customUnitName: null,
          }));

    if (fallbackItems.length === 0) {
      return;
    }

    this.addingMissingForRecipeId.set(result.recipe.id);
    this.shoppingService
      .getShoppingLists()
      .pipe(
        switchMap((lists) => {
          const target = lists[0];
          const ensureList$ = target
            ? of(target.id)
            : this.shoppingService!.createShoppingList({ name: 'Shopping List' }).pipe(
                switchMap((created) => of(created.id)),
              );

          return ensureList$.pipe(
            switchMap((listId) =>
              forkJoin(
                fallbackItems.map((item) =>
                  this.shoppingService!.addItem(listId, {
                    displayName: item.displayName,
                    quantity: item.quantity ?? null,
                    unit: item.unit ?? null,
                    customUnitName: item.customUnitName ?? null,
                    foodItemId: item.foodItemId ?? null,
                    consolidateIfCompatible: true,
                  }),
                ),
              ).pipe(switchMap(() => of({ listId, count: fallbackItems.length }))),
            ),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ listId, count }) => {
          this.addingMissingForRecipeId.set(null);
          const ref = this.snackBar?.open(
            `Added ${count} missing ingredient(s) from "${result.recipe.title}".`,
            'Open List',
            { duration: 4000 },
          );
          ref?.onAction().subscribe(() => {
            void this.router.navigate(['/shopping'], { queryParams: { listId } });
          });
        },
        error: () => {
          this.addingMissingForRecipeId.set(null);
          this.snackBar?.open('Failed to add missing ingredients to shopping list.', 'Close', {
            duration: 4000,
          });
        },
      });
  }
}

import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, ParamMap, Router, RouterLink } from '@angular/router';
import { Subscription, forkJoin } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import {
  BulkRecipeOrganizationResultDto,
  RecipeDifficulty,
  RecipeQueryParameters,
  RecipeSortBy,
  RecipeSortDirection,
  RecipeStatus,
  RecipeSummaryDto,
  SourceBookOptionDto,
} from '../../../core/models/recipe.models';
import {
  AllTagCategories,
  CollectionDto,
  TagCategory,
  TagCategoryLabels,
  TagDto,
} from '../../../core/models/taxonomy.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { TaxonomyService } from '../../../core/services/taxonomy/taxonomy.service';
import { formatMinutes } from '../../../core/utils/culinary-math';
import {
  parseBooleanFlagParam,
  parseEnumParam,
  parsePositiveFloatParam,
  parsePositiveIntParam,
  parseStringListParam,
  queryParamsMatch,
  serializeStringListParam,
} from '../../../core/utils/query-param-state';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';
import {
  CollectionDialogComponent,
  CollectionDialogData,
} from '../collection-dialog/collection-dialog.component';
import { TagDialogComponent, TagDialogData } from '../tag-dialog/tag-dialog.component';

@Component({
  imports: [
    FormsModule,
    RouterLink,
    MatCardModule,
    MatButtonModule,
    MatCheckboxModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatMenuModule,
    MatSelectModule,
    MatChipsModule,
    MatTooltipModule,
    MatProgressSpinnerModule,
    SearchableSelectComponent,
  ],
  selector: 'app-recipe-list',
  templateUrl: './recipe-list.component.html',
  styleUrl: './recipe-list.component.scss',
})
export class RecipeListComponent implements OnInit {
  constructor() {
    effect(() => {
      const sentinel = this.scrollSentinel()?.nativeElement;
      if (!sentinel) return;

      if (this.observer) {
        this.observer.disconnect();
      }

      if (typeof IntersectionObserver !== 'undefined') {
        this.observer = new IntersectionObserver(
          (entries) => {
            if (
              entries[0]?.isIntersecting &&
              !this.isLoading() &&
              !this.isLoadingMore() &&
              this.hasMore()
            ) {
              this.loadMoreRecipes();
            }
          },
          { rootMargin: '300px' },
        );
        this.observer.observe(sentinel);
      }
    });

    this.destroyRef.onDestroy(() => {
      this.observer?.disconnect();
      this.clearSearchTimer();
      this.clearTagFilterTimer();
      this.recipesRequest?.unsubscribe();
      this.loadMoreRequest?.unsubscribe();
    });
  }

  private readonly recipeService = inject(RecipeService);
  private readonly authService = inject(AuthService);
  readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  private readonly taxonomyService = inject(TaxonomyService);
  private readonly foodCatalogService = inject(FoodCatalogService, { optional: true });
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private initializedFromRoute = false;

  protected readonly recipes = signal<RecipeSummaryDto[]>([]);
  protected readonly collections = signal<CollectionDto[]>([]);
  protected readonly tags = signal<TagDto[]>([]);
  protected readonly sourceBooks = signal<SourceBookOptionDto[]>([]);
  protected readonly selectedFoodItemLabel = signal<string | null>(null);

  protected readonly tagOptions = computed<SearchableSelectOption[]>(() =>
    this.tags().map((t) => ({
      value: t.id,
      label: t.name,
      group: t.category,
    })),
  );

  protected readonly sortOptions: readonly { value: RecipeSortBy; label: string }[] = [
    { value: 'Relevance', label: 'Pinned & Recent' },
    { value: 'ModifiedAt', label: 'Recently Updated' },
    { value: 'Title', label: 'Title (A-Z)' },
    { value: 'TotalTimeMinutes', label: 'Total Time' },
    { value: 'ActiveTimeMinutes', label: 'Active Time' },
    { value: 'AverageRating', label: 'Highest Rated' },
    { value: 'TimesCooked', label: 'Most Cooked' },
    { value: 'CreatedAt', label: 'Newest Added' },
  ];

  protected readonly searchQuery = signal<string>('');
  protected readonly selectedStatus = signal<RecipeStatus | 'All'>('Published');
  protected readonly selectedDifficulty = signal<RecipeDifficulty | 'All'>('All');
  protected readonly maxTimeMinutes = signal<number | null>(null);
  protected readonly maxActiveTimeMinutes = signal<number | null>(null);
  protected readonly currentPage = signal<number>(1);
  protected readonly pageSize = signal<number>(24);
  protected readonly totalCount = signal<number>(0);
  protected readonly isLoadingMore = signal<boolean>(false);
  protected readonly hasMore = signal<boolean>(false);
  protected readonly fuzzySearch = signal<boolean>(false);
  protected readonly scrollSentinel = viewChild<ElementRef<HTMLElement>>('scrollSentinel');
  private readonly destroyRef = inject(DestroyRef);
  private observer: IntersectionObserver | null = null;
  protected readonly selectedCollectionId = signal<string | null>(null);
  protected readonly selectedTagIds = signal<string[]>([]);
  protected readonly selectedFoodItemId = signal<string | null>(null);
  protected readonly selectedSourceBook = signal<string | null>(null);
  protected readonly sortBy = signal<RecipeSortBy>('Relevance');
  protected readonly sortDirection = signal<RecipeSortDirection>('Desc');
  protected readonly forgottenFavoritesOnly = signal<boolean>(false);
  protected readonly neverCookedOnly = signal<boolean>(false);
  protected readonly minRating = signal<number | null>(null);
  protected readonly filtersExpanded = signal<boolean>(false);
  protected readonly tagsManagerExpanded = signal<boolean>(false);
  protected readonly tagManagerSearch = signal<string>('');
  protected readonly bulkSelectionMode = signal<boolean>(false);
  protected readonly selectedRecipeIds = signal<Set<string>>(new Set());
  protected readonly selectedRecipeCount = computed(() => this.selectedRecipeIds().size);
  private readonly viewModeStorageKey = `${APP_STORAGE_PREFIX}:cookbook-view-mode`;
  protected readonly viewMode = signal<'grid' | 'compact'>(this.readInitialViewMode());
  protected readonly maxVisibleCardTags = 4;
  private searchTimer: ReturnType<typeof setTimeout> | null = null;
  private tagFilterTimer: ReturnType<typeof setTimeout> | null = null;
  private recipesRequest: Subscription | null = null;
  private loadMoreRequest: Subscription | null = null;

  protected readonly isLoading = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly formatMinutes = formatMinutes;

  protected readonly tagCategories: TagCategory[] = AllTagCategories;

  protected categoryLabel(cat: TagCategory): string {
    return TagCategoryLabels[cat] ?? cat;
  }

  protected readonly activeDrawerFilterCount = computed(() => {
    let count = 0;
    if (this.selectedStatus() !== 'Published') count++;
    if (this.selectedDifficulty() !== 'All') count++;
    if (this.maxTimeMinutes() !== null) count++;
    if (this.maxActiveTimeMinutes() !== null) count++;
    if (this.selectedTagIds().length > 0) count++;
    if (this.selectedSourceBook() !== null) count++;
    if (this.selectedFoodItemId() !== null) count++;
    if (this.forgottenFavoritesOnly()) count++;
    if (this.neverCookedOnly()) count++;
    if (this.minRating() !== null) count++;
    return count;
  });

  protected readonly hasActiveFilters = computed(() => {
    return (
      this.searchQuery().trim() !== '' ||
      this.selectedStatus() !== 'Published' ||
      this.selectedDifficulty() !== 'All' ||
      this.maxTimeMinutes() !== null ||
      this.maxActiveTimeMinutes() !== null ||
      this.selectedCollectionId() !== null ||
      this.selectedTagIds().length > 0 ||
      this.selectedSourceBook() !== null ||
      this.selectedFoodItemId() !== null ||
      this.forgottenFavoritesOnly() ||
      this.neverCookedOnly() ||
      this.sortBy() !== 'Relevance' ||
      this.minRating() !== null
    );
  });

  protected readonly activeFilterChips = computed(() => {
    const chips: { key: string; label: string; remove: () => void }[] = [];
    const status = this.selectedStatus();
    if (status !== 'Published') {
      const statusLabel =
        status === 'DraftReview' ? 'Draft / Review' : status === 'All' ? 'All Recipes' : status;
      chips.push({
        key: 'status',
        label: `Status: ${statusLabel}`,
        remove: () => this.onStatusChange('Published'),
      });
    }
    const diff = this.selectedDifficulty();
    if (diff !== 'All') {
      chips.push({
        key: 'difficulty',
        label: `Difficulty: ${diff}`,
        remove: () => this.onDifficultyChange('All'),
      });
    }
    const maxTime = this.maxTimeMinutes();
    if (maxTime !== null) {
      chips.push({
        key: 'maxTime',
        label: maxTime >= 120 ? 'Under 2 hours' : `Under ${maxTime} min`,
        remove: () => this.onMaxTimeChange(null),
      });
    }
    const maxActive = this.maxActiveTimeMinutes();
    if (maxActive !== null) {
      chips.push({
        key: 'maxActive',
        label: `Active <= ${maxActive}m`,
        remove: () => this.onMaxActiveTimeChange(null),
      });
    }
    const rating = this.minRating();
    if (rating !== null) {
      chips.push({
        key: 'rating',
        label: `${rating}${rating < 5 ? '+' : ''} Stars`,
        remove: () => this.onMinRatingChange(null),
      });
    }
    const sourceBook = this.selectedSourceBook();
    if (sourceBook) {
      chips.push({
        key: 'sourceBook',
        label: `Book: ${sourceBook}`,
        remove: () => this.onSourceBookChange(null),
      });
    }
    const foodItemId = this.selectedFoodItemId();
    if (foodItemId) {
      chips.push({
        key: 'foodItem',
        label: `Ingredient: ${this.selectedFoodItemLabel() ?? 'Selected item'}`,
        remove: () => this.onFoodItemFilterClear(),
      });
    }
    const tagMap = new Map(this.tags().map((t) => [t.id, t.name]));
    for (const tagId of this.selectedTagIds()) {
      chips.push({
        key: `tag-${tagId}`,
        label: tagMap.get(tagId) ?? 'Tag',
        remove: () => this.onTagSelectionChange(this.selectedTagIds().filter((id) => id !== tagId)),
      });
    }
    if (this.neverCookedOnly()) {
      chips.push({
        key: 'neverCooked',
        label: 'Never Cooked',
        remove: () => this.toggleNeverCooked(),
      });
    }
    if (this.forgottenFavoritesOnly()) {
      chips.push({
        key: 'forgotten',
        label: 'Forgotten Favorites',
        remove: () => this.toggleForgottenFavorites(),
      });
    }
    return chips;
  });

  protected readonly hasFilteredManagerTags = computed(() => {
    const q = this.tagManagerSearch().trim().toLowerCase();
    if (!q) {
      return this.tags().length > 0;
    }
    return this.tags().some((t) => t.name.toLowerCase().includes(q));
  });

  protected readonly filteredRecipes = computed(() => this.recipes());

  ngOnInit(): void {
    this.loadTaxonomy();

    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const { changed, targetPage } = this.applyQueryParams(params);
      if (!this.initializedFromRoute || changed) {
        this.initializedFromRoute = true;
        this.loadRecipes(targetPage, false);
      }
    });
  }

  private applyQueryParams(params: ParamMap): { changed: boolean; targetPage: number } {
    const nextSearch = params.get('q') ?? '';
    const nextStatus = parseEnumParam<RecipeStatus | 'All'>(
      params.get('status'),
      ['All', 'Published', 'DraftReview', 'Archived'] as const,
      'Published',
    );
    const nextDifficulty = parseEnumParam<RecipeDifficulty | 'All'>(
      params.get('difficulty'),
      ['All', 'Easy', 'Medium', 'Project'] as const,
      'All',
    );
    const nextMaxTime = parsePositiveIntParam(params.get('maxTime'));
    const nextMaxActiveTime = parsePositiveIntParam(params.get('maxActiveTime'));
    const nextMinRating = parsePositiveFloatParam(params.get('minRating'));
    const nextCollectionId = params.get('collectionId')?.trim() || null;
    const nextTagIds = parseStringListParam(params.get('tags'));
    const nextFoodItemId = params.get('foodItemId')?.trim() || null;
    const nextSourceBook = params.get('sourceBook')?.trim() || null;
    const nextSortBy = parseEnumParam<RecipeSortBy>(
      params.get('sort'),
      [
        'Relevance',
        'ModifiedAt',
        'Title',
        'TotalTimeMinutes',
        'ActiveTimeMinutes',
        'AverageRating',
        'TimesCooked',
        'CreatedAt',
      ] as const,
      'Relevance',
    );
    const nextSortDir = parseEnumParam<RecipeSortDirection>(
      params.get('dir'),
      ['Desc', 'Asc'] as const,
      nextSortBy === 'Title' ? 'Asc' : 'Desc',
    );
    const nextForgotten = parseBooleanFlagParam(params.get('forgotten'));
    const nextNeverCooked = parseBooleanFlagParam(params.get('neverCooked'));
    const parsedPage = parsePositiveIntParam(params.get('page'));
    const targetPage = parsedPage !== null ? Math.min(parsedPage, 20) : 1;

    const currentTags = this.selectedTagIds();
    const effectiveNextSearch =
      this.initializedFromRoute && this.searchTimer !== null ? this.searchQuery() : nextSearch;
    const effectiveNextTags =
      this.initializedFromRoute && this.tagFilterTimer !== null ? currentTags : nextTagIds;
    const tagsDiffer =
      currentTags.length !== effectiveNextTags.length ||
      currentTags.some((id, idx) => id !== effectiveNextTags[idx]);

    const changed =
      this.searchQuery().trim() !== effectiveNextSearch.trim() ||
      this.selectedStatus() !== nextStatus ||
      this.selectedDifficulty() !== nextDifficulty ||
      this.maxTimeMinutes() !== nextMaxTime ||
      this.maxActiveTimeMinutes() !== nextMaxActiveTime ||
      this.minRating() !== nextMinRating ||
      this.selectedCollectionId() !== nextCollectionId ||
      this.selectedFoodItemId() !== nextFoodItemId ||
      this.selectedSourceBook() !== nextSourceBook ||
      this.sortBy() !== nextSortBy ||
      this.sortDirection() !== nextSortDir ||
      tagsDiffer ||
      this.forgottenFavoritesOnly() !== nextForgotten ||
      this.neverCookedOnly() !== nextNeverCooked ||
      this.currentPage() !== targetPage;

    if (!this.initializedFromRoute || changed) {
      if (!this.initializedFromRoute || this.searchTimer === null) {
        this.searchQuery.set(nextSearch);
      }
      this.selectedStatus.set(nextStatus);
      this.selectedDifficulty.set(nextDifficulty);
      this.maxTimeMinutes.set(nextMaxTime);
      this.maxActiveTimeMinutes.set(nextMaxActiveTime);
      this.minRating.set(nextMinRating);
      this.selectedCollectionId.set(nextCollectionId);
      if (this.selectedFoodItemId() !== nextFoodItemId) {
        this.selectedFoodItemId.set(nextFoodItemId);
        this.resolveSelectedFoodItemLabel(nextFoodItemId);
      }
      this.selectedSourceBook.set(nextSourceBook);
      this.sortBy.set(nextSortBy);
      this.sortDirection.set(nextSortDir);
      if (!this.initializedFromRoute || this.tagFilterTimer === null) {
        this.selectedTagIds.set(nextTagIds);
      }
      this.forgottenFavoritesOnly.set(nextForgotten);
      this.neverCookedOnly.set(nextNeverCooked);
      this.currentPage.set(targetPage);
    }

    return { changed, targetPage };
  }

  private resolveSelectedFoodItemLabel(foodItemId: string | null): void {
    if (!foodItemId || !this.foodCatalogService) {
      this.selectedFoodItemLabel.set(null);
      return;
    }
    this.foodCatalogService.getFoodItemById?.(foodItemId)?.subscribe({
      next: (item) => {
        if (this.selectedFoodItemId() === foodItemId) {
          this.selectedFoodItemLabel.set(item.name);
        }
      },
      error: () => {
        this.selectedFoodItemLabel.set(null);
      },
    });
  }

  private syncQueryParams(): void {
    const trimmedSearch = this.searchQuery().trim();
    const defaultDir: RecipeSortDirection = this.sortBy() === 'Title' ? 'Asc' : 'Desc';
    const queryParams: Record<string, string | number | null> = {
      q: trimmedSearch || null,
      status: this.selectedStatus() !== 'Published' ? this.selectedStatus() : null,
      difficulty: this.selectedDifficulty() !== 'All' ? this.selectedDifficulty() : null,
      maxTime: this.maxTimeMinutes(),
      maxActiveTime: this.maxActiveTimeMinutes(),
      minRating: this.minRating(),
      collectionId: this.selectedCollectionId(),
      foodItemId: this.selectedFoodItemId(),
      sourceBook: this.selectedSourceBook(),
      sort: this.sortBy() !== 'Relevance' ? this.sortBy() : null,
      dir:
        this.sortBy() !== 'Relevance' && this.sortDirection() !== defaultDir
          ? this.sortDirection()
          : null,
      tags: serializeStringListParam(this.selectedTagIds()),
      forgotten: this.forgottenFavoritesOnly() ? '1' : null,
      neverCooked: this.neverCookedOnly() ? '1' : null,
      page: this.currentPage() > 1 ? this.currentPage() : null,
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

  loadTaxonomy(): void {
    this.taxonomyService.getCollections().subscribe({
      next: (colls) => this.collections.set(colls),
    });
    this.taxonomyService.getTags().subscribe({
      next: (tgs) => this.tags.set(tgs),
    });
    this.recipeService.getSourceBooks?.()?.subscribe({
      next: (books) => this.sourceBooks.set(books ?? []),
    });
  }

  private buildQueryParams(page: number): RecipeQueryParameters {
    const params: RecipeQueryParameters = {
      page,
      pageSize: this.pageSize(),
      includeTotalCount: page === 1,
      fuzzySearch: page > 1 && this.fuzzySearch(),
    };
    if (this.selectedStatus() !== 'All') {
      params.status = this.selectedStatus() as RecipeStatus;
    }
    if (this.selectedDifficulty() !== 'All') {
      params.difficulty = this.selectedDifficulty() as RecipeDifficulty;
    }
    if (this.maxTimeMinutes() !== null) {
      params.maxTotalTimeMinutes = this.maxTimeMinutes();
    }
    if (this.maxActiveTimeMinutes() !== null) {
      params.maxActiveTimeMinutes = this.maxActiveTimeMinutes();
    }
    if (this.selectedCollectionId()) {
      params.collectionId = this.selectedCollectionId();
    }
    if (this.selectedTagIds().length > 0) {
      params.tagIds = this.selectedTagIds();
    }
    if (this.selectedFoodItemId()) {
      params.foodItemId = this.selectedFoodItemId();
    }
    if (this.selectedSourceBook()) {
      params.sourceBookTitle = this.selectedSourceBook();
    }
    if (this.sortBy() !== 'Relevance') {
      params.sortBy = this.sortBy();
      params.sortDirection = this.sortDirection();
    }
    if (this.forgottenFavoritesOnly()) {
      params.forgottenFavoritesOnly = true;
    }
    if (this.neverCookedOnly()) {
      params.neverCookedOnly = true;
    }
    if (this.minRating() !== null) {
      params.minRating = this.minRating();
    }
    const searchVal = this.searchQuery().trim();
    if (searchVal) {
      params.search = searchVal;
    }
    return params;
  }

  loadRecipes(targetPage = 1, syncUrl = true): void {
    this.clearSearchTimer();
    this.clearTagFilterTimer();
    this.recipesRequest?.unsubscribe();
    this.loadMoreRequest?.unsubscribe();
    this.loadMoreRequest = null;
    const clampedTargetPage = Math.max(1, Math.min(targetPage, 20));
    this.currentPage.set(clampedTargetPage);
    if (syncUrl) {
      this.syncQueryParams();
    }
    this.totalCount.set(0);
    this.hasMore.set(false);
    this.fuzzySearch.set(false);
    this.isLoading.set(true);
    this.isLoadingMore.set(false);
    this.errorMessage.set(null);

    this.recipesRequest = this.recipeService.getRecipesPaged(this.buildQueryParams(1)).subscribe({
      next: (res) => {
        this.recipes.set(res.items);
        this.totalCount.set(res.totalCount ?? res.items.length);
        this.hasMore.set(res.hasMore);
        this.fuzzySearch.set(res.isFuzzySearch);

        if (clampedTargetPage > 1 && res.hasMore) {
          const extraPageRequests = Array.from({ length: clampedTargetPage - 1 }, (_, i) =>
            this.recipeService.getRecipesPaged({
              ...this.buildQueryParams(i + 2),
              fuzzySearch: res.isFuzzySearch,
            }),
          );
          this.loadMoreRequest = forkJoin(extraPageRequests).subscribe({
            next: (extraPages) => {
              const combined = [...res.items];
              let reachedPage = 1;
              let lastHasMore = res.hasMore;
              for (let i = 0; i < extraPages.length; i++) {
                const pageRes = extraPages[i];
                if (pageRes.items.length > 0) {
                  combined.push(...pageRes.items);
                  reachedPage = i + 2;
                }
                lastHasMore = pageRes.hasMore;
                if (pageRes.totalCount !== null) {
                  this.totalCount.set(pageRes.totalCount);
                }
                if (!pageRes.hasMore) {
                  break;
                }
              }
              this.recipes.set(combined);
              this.currentPage.set(reachedPage);
              this.hasMore.set(lastHasMore);
              this.isLoading.set(false);
              if (reachedPage !== clampedTargetPage) {
                this.syncQueryParams();
              }
            },
            error: () => {
              this.isLoading.set(false);
            },
          });
          return;
        }

        if (clampedTargetPage > 1) {
          this.currentPage.set(1);
          this.syncQueryParams();
        }
        this.isLoading.set(false);
      },
      error: (err: { error?: { detail?: string; title?: string } }) => {
        this.isLoading.set(false);
        this.hasMore.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to load cookbook recipes.',
        );
      },
    });
  }

  loadMoreRecipes(): void {
    if (this.isLoading() || this.isLoadingMore() || !this.hasMore()) {
      return;
    }

    const nextPage = this.currentPage() + 1;
    this.isLoadingMore.set(true);

    this.loadMoreRequest = this.recipeService
      .getRecipesPaged(this.buildQueryParams(nextPage))
      .subscribe({
        next: (res) => {
          this.currentPage.set(nextPage);
          this.recipes.update((prev) => [...prev, ...res.items]);
          if (res.totalCount !== null) {
            this.totalCount.set(res.totalCount);
          }
          this.hasMore.set(res.hasMore);
          this.fuzzySearch.set(res.isFuzzySearch);
          this.isLoadingMore.set(false);
          this.syncQueryParams();
        },
        error: () => {
          this.isLoadingMore.set(false);
        },
      });
  }

  selectCollection(id: string | null): void {
    this.selectedCollectionId.set(id);
    this.loadRecipes();
  }

  onTagSelectionChange(tags: string[]): void {
    this.selectedTagIds.set(tags);
    this.clearTagFilterTimer();
    this.tagFilterTimer = setTimeout(() => {
      this.tagFilterTimer = null;
      this.loadRecipes();
    }, 250);
  }

  private clearTagFilterTimer(): void {
    if (this.tagFilterTimer) {
      clearTimeout(this.tagFilterTimer);
      this.tagFilterTimer = null;
    }
  }

  tagsByCategory(category: TagCategory): TagDto[] {
    const q = this.tagManagerSearch().trim().toLowerCase();
    return this.tags().filter(
      (t) => t.category === category && (!q || t.name.toLowerCase().includes(q)),
    );
  }

  hiddenTagsTooltip(recipe: RecipeSummaryDto): string {
    return recipe.tags
      .slice(this.maxVisibleCardTags)
      .map((t) => t.name)
      .join(', ');
  }

  onSearchChange(val: string): void {
    this.searchQuery.set(val);
    this.clearSearchTimer();
    this.searchTimer = setTimeout(() => {
      this.searchTimer = null;
      this.loadRecipes();
    }, 300);
  }

  private clearSearchTimer(): void {
    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
      this.searchTimer = null;
    }
  }

  toggleForgottenFavorites(): void {
    this.forgottenFavoritesOnly.update((v) => !v);
    this.loadRecipes();
  }

  toggleNeverCooked(): void {
    this.neverCookedOnly.update((v) => !v);
    this.loadRecipes();
  }

  onMinRatingChange(val: number | null): void {
    this.minRating.set(val);
    this.loadRecipes();
  }

  onMaxActiveTimeChange(minutes: number | null): void {
    this.maxActiveTimeMinutes.set(minutes);
    this.loadRecipes();
  }

  onSourceBookChange(bookTitle: string | null): void {
    this.selectedSourceBook.set(bookTitle);
    this.loadRecipes();
  }

  onFoodItemFilterClear(): void {
    this.selectedFoodItemId.set(null);
    this.selectedFoodItemLabel.set(null);
    this.loadRecipes();
  }

  onSortByChange(nextSort: RecipeSortBy): void {
    this.sortBy.set(nextSort);
    this.sortDirection.set(nextSort === 'Title' ? 'Asc' : 'Desc');
    this.loadRecipes();
  }

  toggleSortDirection(): void {
    this.sortDirection.update((dir) => (dir === 'Asc' ? 'Desc' : 'Asc'));
    this.loadRecipes();
  }

  onCardCollectionClick(collectionId: string, event: Event): void {
    event.preventDefault();
    event.stopPropagation();
    this.selectCollection(this.selectedCollectionId() === collectionId ? null : collectionId);
  }

  onCardTagClick(tagId: string, event: Event): void {
    event.preventDefault();
    event.stopPropagation();
    const current = this.selectedTagIds();
    const next = current.includes(tagId)
      ? current.filter((id) => id !== tagId)
      : [...current, tagId];
    this.selectedTagIds.set(next);
    this.loadRecipes();
  }

  togglePinCollection(collection: CollectionDto, event: Event): void {
    event.stopPropagation();
    const nextPinned = !collection.isPinned;
    this.taxonomyService
      .updateCollection(collection.id, {
        name: collection.name,
        description: collection.description,
        sortOrder: collection.sortOrder,
        isPinned: nextPinned,
      })
      .subscribe({
        next: (updated) => {
          this.collections.update((prev) =>
            prev
              .map((c) => (c.id === updated.id ? updated : c))
              .sort(
                (a, b) =>
                  Number(Boolean(b.isPinned)) - Number(Boolean(a.isPinned)) ||
                  a.sortOrder - b.sortOrder ||
                  a.name.localeCompare(b.name),
              ),
          );
          this.loadRecipes();
          this.snackBar.open(
            nextPinned ? `Pinned "${collection.name}" to top` : `Unpinned "${collection.name}"`,
            'Close',
            { duration: 2500 },
          );
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to update collection pin.',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  async openSurpriseMeDialog(): Promise<void> {
    const { RecipeRandomizerDialogComponent } =
      await import('../../meal-plans/recipe-randomizer-dialog/recipe-randomizer-dialog.component');
    this.dialog.open(RecipeRandomizerDialogComponent, {
      width: '620px',
      maxWidth: '95vw',
      data: {
        initialCollectionId: this.selectedCollectionId() ?? undefined,
        initialTagIds: this.selectedTagIds().length > 0 ? this.selectedTagIds() : undefined,
        initialMaxTotalTimeMinutes: this.maxTimeMinutes() ?? undefined,
        initialMaxActiveTimeMinutes: this.maxActiveTimeMinutes() ?? undefined,
        initialDifficulty:
          this.selectedDifficulty() !== 'All'
            ? (this.selectedDifficulty() as RecipeDifficulty)
            : undefined,
        initialForgottenFavoritesOnly: this.forgottenFavoritesOnly() || undefined,
        initialNeverCookedOnly: this.neverCookedOnly() || undefined,
      },
    });
  }

  toggleBulkSelectionMode(): void {
    this.bulkSelectionMode.update((v) => !v);
    if (!this.bulkSelectionMode()) {
      this.selectedRecipeIds.set(new Set());
    }
  }

  isRecipeSelected(recipeId: string): boolean {
    return this.selectedRecipeIds().has(recipeId);
  }

  toggleRecipeSelected(recipeId: string, checked: boolean): void {
    this.selectedRecipeIds.update((prev) => {
      const next = new Set(prev);
      if (checked) {
        next.add(recipeId);
      } else {
        next.delete(recipeId);
      }
      return next;
    });
  }

  selectAllLoadedRecipes(): void {
    this.selectedRecipeIds.set(new Set(this.recipes().map((r) => r.id)));
  }

  clearBulkSelection(): void {
    this.selectedRecipeIds.set(new Set());
  }

  async openBulkOrganizeDialog(): Promise<void> {
    const ids = Array.from(this.selectedRecipeIds());
    if (ids.length === 0) return;

    const { BulkOrganizeRecipesDialogComponent } =
      await import('../bulk-organize-recipes-dialog/bulk-organize-recipes-dialog.component');
    const ref = this.dialog.open(BulkOrganizeRecipesDialogComponent, {
      width: '540px',
      maxWidth: '95vw',
      data: {
        recipeIds: ids,
        collections: this.collections(),
        tags: this.tags(),
      },
    });

    ref.afterClosed().subscribe((result?: BulkRecipeOrganizationResultDto) => {
      if (result) {
        this.selectedRecipeIds.set(new Set());
        this.bulkSelectionMode.set(false);
        this.loadTaxonomy();
        this.loadRecipes(this.currentPage(), false);
        this.snackBar.open(`Updated organization on ${result.updatedCount} recipe(s).`, 'Close', {
          duration: 3500,
        });
      }
    });
  }

  clearFilters(): void {
    this.searchQuery.set('');
    this.selectedStatus.set('Published');
    this.selectedDifficulty.set('All');
    this.maxTimeMinutes.set(null);
    this.maxActiveTimeMinutes.set(null);
    this.selectedCollectionId.set(null);
    this.selectedTagIds.set([]);
    this.selectedFoodItemId.set(null);
    this.selectedFoodItemLabel.set(null);
    this.selectedSourceBook.set(null);
    this.sortBy.set('Relevance');
    this.sortDirection.set('Desc');
    this.forgottenFavoritesOnly.set(false);
    this.neverCookedOnly.set(false);
    this.minRating.set(null);
    this.loadRecipes();
  }

  openNewCollectionDialog(): void {
    const ref = this.dialog.open<CollectionDialogComponent, CollectionDialogData, CollectionDto>(
      CollectionDialogComponent,
      { width: '420px', maxWidth: '95vw', data: {} },
    );
    ref.afterClosed().subscribe((created) => {
      if (created) {
        this.collections.update((prev) => [...prev, created]);
        this.selectCollection(created.id);
      }
    });
  }

  openEditCollectionDialog(collection: CollectionDto, event: Event): void {
    event.stopPropagation();
    const ref = this.dialog.open<CollectionDialogComponent, CollectionDialogData, CollectionDto>(
      CollectionDialogComponent,
      { width: '420px', maxWidth: '95vw', data: { collection } },
    );
    ref.afterClosed().subscribe((updated) => {
      if (updated) {
        this.collections.update((prev) => prev.map((c) => (c.id === updated.id ? updated : c)));
        this.loadRecipes();
      }
    });
  }

  deleteCollection(collection: CollectionDto, event: Event): void {
    event.stopPropagation();
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Collection',
        message: `Are you sure you want to delete the collection "${collection.name}"? Recipes inside it will not be deleted.`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) {
        return;
      }

      this.taxonomyService.deleteCollection(collection.id).subscribe({
        next: () => {
          this.collections.update((prev) => prev.filter((c) => c.id !== collection.id));
          if (this.selectedCollectionId() === collection.id) {
            this.selectedCollectionId.set(null);
          }
          this.loadRecipes();
          this.snackBar.open(`Deleted collection "${collection.name}"`, 'Close', {
            duration: 3000,
          });
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to delete collection.',
            'Close',
            { duration: 4000 },
          );
        },
      });
    });
  }

  toggleFiltersExpanded(): void {
    this.filtersExpanded.update((v) => !v);
  }

  toggleTagsManagerExpanded(): void {
    this.tagsManagerExpanded.update((v) => !v);
  }

  openNewTagDialog(defaultCategory: TagCategory = 'Custom'): void {
    const ref = this.dialog.open<TagDialogComponent, TagDialogData, TagDto>(TagDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: { defaultCategory },
    });
    ref.afterClosed().subscribe((created) => {
      if (created) {
        this.tags.update((prev) => [...prev, created]);
      }
    });
  }

  openEditTagDialog(tag: TagDto, event: Event): void {
    event.stopPropagation();
    const ref = this.dialog.open<TagDialogComponent, TagDialogData, TagDto>(TagDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: { tag },
    });
    ref.afterClosed().subscribe((updated) => {
      if (updated) {
        this.tags.update((prev) => prev.map((t) => (t.id === updated.id ? updated : t)));
        this.loadRecipes();
      }
    });
  }

  deleteTag(tag: TagDto, event: Event): void {
    event.stopPropagation();
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Tag',
        message: `Are you sure you want to delete the tag "${tag.name}"? It will be removed from all recipes.`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) {
        return;
      }

      this.taxonomyService.deleteTag(tag.id).subscribe({
        next: () => {
          this.tags.update((prev) => prev.filter((t) => t.id !== tag.id));
          if (this.selectedTagIds().includes(tag.id)) {
            this.selectedTagIds.update((ids) => ids.filter((id) => id !== tag.id));
          }
          this.loadRecipes();
          this.snackBar.open(`Deleted tag "${tag.name}"`, 'Close', {
            duration: 3000,
          });
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to delete tag.',
            'Close',
            { duration: 4000 },
          );
        },
      });
    });
  }

  onStatusChange(status: RecipeStatus | 'All'): void {
    this.selectedStatus.set(status);
    this.loadRecipes();
  }

  onDifficultyChange(difficulty: RecipeDifficulty | 'All'): void {
    this.selectedDifficulty.set(difficulty);
    this.loadRecipes();
  }

  protected setViewMode(mode: 'grid' | 'compact'): void {
    this.viewMode.set(mode);
    try {
      if (typeof window !== 'undefined' && window.localStorage) {
        window.localStorage.setItem(this.viewModeStorageKey, mode);
      }
    } catch {
      // Ignore storage errors
    }
  }

  private readInitialViewMode(): 'grid' | 'compact' {
    try {
      if (typeof window !== 'undefined' && window.localStorage) {
        const stored = window.localStorage.getItem(this.viewModeStorageKey);
        if (stored === 'compact' || stored === 'grid') {
          return stored;
        }
      }
    } catch {
      // Ignore storage errors
    }
    return 'grid';
  }

  protected getRecipeTintIndex(recipe: RecipeSummaryDto): number {
    const key = recipe.tags[0]?.category || recipe.title;
    let hash = 0;
    for (let i = 0; i < key.length; i++) {
      hash = (hash * 31 + key.charCodeAt(i)) | 0;
    }
    return Math.abs(hash) % 5;
  }

  protected getRecipePlaceholderIcon(recipe: RecipeSummaryDto): string {
    const cat = recipe.tags[0]?.category;
    switch (cat) {
      case 'Cuisine':
        return 'public';
      case 'Dietary':
        return 'eco';
      case 'Protein':
        return 'lunch_dining';
      case 'Equipment':
        return 'skillet';
      case 'Occasion':
        return 'celebration';
      case 'MealPrep':
        return 'inventory_2';
      default:
        return 'restaurant_menu';
    }
  }

  onMaxTimeChange(minutes: number | null): void {
    this.maxTimeMinutes.set(minutes);
    this.loadRecipes();
  }

  protected exportCookbook(format: 'markdown' | 'printable'): void {
    const collectionId = this.selectedCollectionId();
    const request$ =
      format === 'markdown'
        ? this.recipeService.exportCookbookMarkdown(collectionId)
        : this.recipeService.exportCookbookPrintable(collectionId);

    request$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (blob) => {
        const ext = format === 'markdown' ? 'md' : 'html';
        const filename = `localroast-cookbook.${ext}`;
        const url = URL.createObjectURL(blob);
        const anchor = document.createElement('a');
        anchor.href = url;
        anchor.download = filename;
        anchor.style.display = 'none';
        document.body.appendChild(anchor);
        try {
          anchor.click();
        } finally {
          document.body.removeChild(anchor);
          URL.revokeObjectURL(url);
        }
        this.snackBar.open(
          format === 'markdown'
            ? 'Cookbook Markdown exported.'
            : 'Printable cookbook HTML exported.',
          'Close',
          { duration: 3000 },
        );
      },
      error: () => {
        this.snackBar.open('Failed to export cookbook.', 'Close', { duration: 4000 });
      },
    });
  }
}

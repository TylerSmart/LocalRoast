import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  ViewChild,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatListModule } from '@angular/material/list';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, forkJoin, map, of, switchMap } from 'rxjs';
import { FoodItemDto } from '../../../core/models/food-catalog.models';
import { IngestionJobSummaryDto } from '../../../core/models/ingestion.models';
import { RecipeSummaryDto } from '../../../core/models/recipe.models';
import { ShoppingListSummaryDto } from '../../../core/models/shopping.models';
import { CollectionDto, TagDto } from '../../../core/models/taxonomy.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { IngestionService } from '../../../core/services/ingestion/ingestion.service';
import { KitchenReferenceService } from '../../../core/services/kitchen-reference/kitchen-reference.service';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { ShoppingService } from '../../../core/services/shopping/shopping.service';
import { TaxonomyService } from '../../../core/services/taxonomy/taxonomy.service';
import { ThemeService } from '../../../core/services/theme/theme.service';
import { formatMinutes } from '../../../core/utils/culinary-math';
import { searchKitchenReference } from '../../../core/utils/kitchen-converter';
import { KitchenReferenceTab } from '../../../core/utils/kitchen-reference-data';

export type SearchSectionLabel =
  | 'Quick Actions'
  | 'Collections'
  | 'Tags'
  | 'Food Catalog'
  | 'Shopping Lists'
  | 'Review Drafts'
  | 'Kitchen Reference'
  | 'Recipes';

export interface SearchResultItem {
  id: string;
  type: 'action' | 'collection' | 'tag' | 'food' | 'list' | 'draft' | 'recipe' | 'reference';
  section: SearchSectionLabel;
  title: string;
  subtitle?: string;
  icon: string;
  route: string;
  referenceTarget?: { tab?: KitchenReferenceTab; query?: string };
  inlineAction?: () => void;
}

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
    MatIconModule,
    MatListModule,
    MatDividerModule,
    MatProgressSpinnerModule,
    MatButtonModule,
  ],
  selector: 'app-global-search-dialog',
  templateUrl: './global-search-dialog.component.html',
  styleUrl: './global-search-dialog.component.scss',
  host: {
    '(keydown.arrowdown)': 'onArrowDown($event)',
    '(keydown.arrowup)': 'onArrowUp($event)',
    '(keydown.enter)': 'onEnter($event)',
  },
})
export class GlobalSearchDialogComponent implements OnInit {
  protected readonly dialogRef = inject(MatDialogRef<GlobalSearchDialogComponent>);
  private readonly hostRef = inject(ElementRef<HTMLElement>);
  private readonly router = inject(Router);
  private readonly recipeService = inject(RecipeService);
  private readonly taxonomyService = inject(TaxonomyService);
  private readonly kitchenReferenceService = inject(KitchenReferenceService);
  private readonly foodCatalogService = inject(FoodCatalogService, { optional: true });
  private readonly ingestionService = inject(IngestionService, { optional: true });
  private readonly shoppingListService = inject(ShoppingService, { optional: true });
  private readonly themeService = inject(ThemeService, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild('searchInput') private readonly searchInputRef?: ElementRef<HTMLInputElement>;

  protected readonly searchControl = new FormControl<string>('', { nonNullable: true });
  protected readonly searchQuery = signal<string>('');

  protected readonly isSearching = signal<boolean>(false);
  protected readonly activeIndex = signal<number>(0);

  protected readonly allCollections = signal<CollectionDto[]>([]);
  protected readonly allTags = signal<TagDto[]>([]);
  protected readonly shoppingLists = signal<ShoppingListSummaryDto[]>([]);
  protected readonly reviewDrafts = signal<IngestionJobSummaryDto[]>([]);
  protected readonly matchedFoods = signal<FoodItemDto[]>([]);
  protected readonly recipes = signal<RecipeSummaryDto[]>([]);

  protected readonly quickActions: SearchResultItem[] = [
    {
      id: 'action-new-recipe',
      type: 'action',
      section: 'Quick Actions',
      title: 'New Recipe',
      subtitle: 'Create a new recipe card',
      icon: 'add_circle',
      route: '/recipes/new',
    },
    {
      id: 'action-ingest',
      type: 'action',
      section: 'Quick Actions',
      title: 'Ingest Recipe',
      subtitle: 'Import from URL, text, photo, or PDF',
      icon: 'move_to_inbox',
      route: '/ingest',
    },
    {
      id: 'action-external-import',
      type: 'action',
      section: 'Quick Actions',
      title: 'Import Paprika / Mealie / Tandoor',
      subtitle: 'Zero-LLM recipe archive importer',
      icon: 'upload_file',
      route: '/ingest?tab=import',
    },
    {
      id: 'action-meal-plan',
      type: 'action',
      section: 'Quick Actions',
      title: 'Meal Plan',
      subtitle: 'Open weekly dinner calendar',
      icon: 'calendar_month',
      route: '/meal-plan',
    },
    {
      id: 'action-shopping',
      type: 'action',
      section: 'Quick Actions',
      title: 'Shopping Lists',
      subtitle: 'View and check off grocery lists',
      icon: 'shopping_cart',
      route: '/shopping',
    },
    {
      id: 'action-cook-journal',
      type: 'action',
      section: 'Quick Actions',
      title: 'Cook Journal',
      subtitle: 'Browse recent household cook notes & photos',
      icon: 'history_edu',
      route: '/journal',
    },
    {
      id: 'action-matcher',
      type: 'action',
      section: 'Quick Actions',
      title: 'Use Up Ingredients',
      subtitle: 'Match recipes to what is in your fridge',
      icon: 'blender',
      route: '/matcher',
    },
    {
      id: 'action-catalog',
      type: 'action',
      section: 'Quick Actions',
      title: 'Food Catalog',
      subtitle: 'Manage ingredients & pantry staples',
      icon: 'kitchen',
      route: '/catalog',
    },
    {
      id: 'action-kitchen-reference',
      type: 'action',
      section: 'Quick Actions',
      title: 'Kitchen Reference & Utilities',
      subtitle: 'Unit converter, safe temperatures, culinary glossary & swaps',
      icon: 'import_contacts',
      route: '',
      referenceTarget: {},
    },
    {
      id: 'action-toggle-theme',
      type: 'action',
      section: 'Quick Actions',
      title: 'Toggle Light / Dark Theme',
      subtitle: 'Switch appearance mode immediately',
      icon: 'contrast',
      route: '',
      inlineAction: () => {
        if (!this.themeService) return;
        this.themeService.setMode(this.themeService.mode() === 'dark' ? 'light' : 'dark');
      },
    },
  ];

  protected readonly searchResults = computed<SearchResultItem[]>(() => {
    const query = this.searchQuery().trim().toLowerCase();

    if (!query) {
      // When empty query, display quick actions and recent/seeded collections
      const collItems: SearchResultItem[] = this.allCollections()
        .slice(0, 4)
        .map((c) => ({
          id: `col-${c.id}`,
          type: 'collection',
          section: 'Collections',
          title: c.name,
          subtitle: `Collection • ${c.recipeCount} recipes`,
          icon: 'collections_bookmark',
          route: `/recipes?collectionId=${c.id}`,
        }));

      return [...this.quickActions, ...collItems];
    }

    // Filter quick actions
    const matchedActions = this.quickActions.filter(
      (a) =>
        a.title.toLowerCase().includes(query) ||
        (a.subtitle && a.subtitle.toLowerCase().includes(query)),
    );

    // Filter collections
    const matchedCollections: SearchResultItem[] = this.allCollections()
      .filter((c) => c.name.toLowerCase().includes(query))
      .map((c) => ({
        id: `col-${c.id}`,
        type: 'collection',
        section: 'Collections',
        title: c.name,
        subtitle: `Collection • ${c.recipeCount} recipes`,
        icon: 'collections_bookmark',
        route: `/recipes?collectionId=${c.id}`,
      }));

    // Filter tags
    const matchedTags: SearchResultItem[] = this.allTags()
      .filter((t) => t.name.toLowerCase().includes(query))
      .slice(0, 5)
      .map((t) => ({
        id: `tag-${t.id}`,
        type: 'tag',
        section: 'Tags',
        title: t.name,
        subtitle: `${t.category} • ${t.recipeCount} recipes`,
        icon: 'label',
        route: `/recipes?tags=${t.id}`,
      }));

    // Food catalog items
    const foodItems: SearchResultItem[] = this.matchedFoods()
      .slice(0, 5)
      .map((f) => ({
        id: `food-${f.id}`,
        type: 'food',
        section: 'Food Catalog',
        title: f.name,
        subtitle: f.isPantryStaple ? 'Pantry staple' : `${f.referencedRecipeCount} recipes`,
        icon: 'kitchen',
        route: `/recipes?foodItemId=${f.id}`,
      }));

    // Shopping lists
    const listItems: SearchResultItem[] = this.shoppingLists()
      .filter((l) => l.name.toLowerCase().includes(query))
      .slice(0, 4)
      .map((l) => ({
        id: `list-${l.id}`,
        type: 'list',
        section: 'Shopping Lists',
        title: l.name,
        subtitle: `${l.activeUncheckedCount} active items`,
        icon: 'shopping_cart',
        route: `/shopping?listId=${l.id}`,
      }));

    // Review drafts
    const draftItems: SearchResultItem[] = this.reviewDrafts()
      .filter((j) => j.displayTitle.toLowerCase().includes(query))
      .slice(0, 4)
      .map((j) => ({
        id: `draft-${j.id}`,
        type: 'draft',
        section: 'Review Drafts',
        title: j.displayTitle,
        subtitle: `Ready for review • ${j.channel}`,
        icon: 'rate_review',
        route: `/ingest/review/${j.id}`,
      }));

    // Filter recipes (fetched via API search)
    const recipeItems: SearchResultItem[] = this.recipes().map((r) => ({
      id: `rec-${r.id}`,
      type: 'recipe',
      section: 'Recipes',
      title: r.title,
      subtitle: r.description
        ? r.description
        : `${r.difficulty} • ${formatMinutes(r.totalTimeMinutes) || '--'}`,
      icon: 'restaurant_menu',
      route: `/recipes/${r.id}`,
    }));

    const refHits = searchKitchenReference(query);
    const referenceItems: SearchResultItem[] = [
      ...refHits.glossary.map((g) => ({
        id: `ref-${g.id}`,
        type: 'reference' as const,
        section: 'Kitchen Reference' as const,
        title: g.term,
        subtitle: g.specBadge ? `${g.category} • ${g.specBadge}` : g.category,
        icon: 'import_contacts',
        route: '',
        referenceTarget: { tab: 'glossary' as const, query: g.term },
      })),
      ...refHits.temperatures.map((t) => ({
        id: `ref-${t.id}`,
        type: 'reference' as const,
        section: 'Kitchen Reference' as const,
        title: `${t.item} (${t.donenessOrStage})`,
        subtitle: `${t.tempF}°F • ${t.category}`,
        icon: 'thermostat',
        route: '',
        referenceTarget: { tab: 'temps' as const, query: t.item },
      })),
      ...refHits.substitutions.map((s) => ({
        id: `ref-${s.id}`,
        type: 'reference' as const,
        section: 'Kitchen Reference' as const,
        title: `Swap: ${s.ingredient}`,
        subtitle: s.replacement,
        icon: 'swap_horiz',
        route: '',
        referenceTarget: { tab: 'swaps' as const, query: s.ingredient },
      })),
      ...refHits.timings.map((r) => ({
        id: `ref-${r.id}`,
        type: 'reference' as const,
        section: 'Kitchen Reference' as const,
        title: r.item,
        subtitle: `${r.ratioDisplay} • ${r.cookTimeLabel}`,
        icon: 'timer',
        route: '',
        referenceTarget: { tab: 'ratios' as const, query: r.item },
      })),
    ].slice(0, 4);

    return [
      ...matchedActions,
      ...matchedCollections,
      ...matchedTags,
      ...foodItems,
      ...listItems,
      ...draftItems,
      ...referenceItems,
      ...recipeItems,
    ];
  });

  constructor() {
    afterNextRender(() => {
      this.searchInputRef?.nativeElement.focus();
    });
  }

  ngOnInit(): void {
    this.loadInitialData();
    this.setupSearchSubscription();
  }

  private loadInitialData(): void {
    this.taxonomyService
      .getCollections()
      .pipe(catchError(() => of([] as CollectionDto[])))
      .subscribe({
        next: (colls) => this.allCollections.set(colls),
      });

    this.taxonomyService
      .getTags()
      .pipe(catchError(() => of([] as TagDto[])))
      .subscribe({
        next: (tags) => this.allTags.set(tags),
      });

    this.shoppingListService
      ?.getShoppingLists()
      .pipe(catchError(() => of([] as ShoppingListSummaryDto[])))
      .subscribe({
        next: (lists) => this.shoppingLists.set(lists),
      });

    this.ingestionService
      ?.getJobsPaged('ReadyForReview', null, 1, 20)
      .pipe(catchError(() => of({ items: [] as IngestionJobSummaryDto[] })))
      .subscribe({
        next: (res) => this.reviewDrafts.set(res.items),
      });
  }

  private setupSearchSubscription(): void {
    this.searchControl.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((value) => {
      this.searchQuery.set(value ?? '');
    });

    this.searchControl.valueChanges
      .pipe(
        debounceTime(250),
        map((query) => (query ?? '').trim()),
        distinctUntilChanged(),
        switchMap((q) => {
          this.activeIndex.set(0);
          if (!q) {
            this.recipes.set([]);
            this.matchedFoods.set([]);
            this.isSearching.set(false);
            return of({ recipes: [] as RecipeSummaryDto[], foods: [] as FoodItemDto[] });
          }

          this.isSearching.set(true);
          const recipes$ = this.recipeService
            .getRecipesPaged({
              search: q,
              page: 1,
              pageSize: 20,
              includeTotalCount: false,
            })
            .pipe(
              map((res) => res.items),
              catchError(() => of<RecipeSummaryDto[]>([])),
            );
          const foods$ = this.foodCatalogService
            ? this.foodCatalogService.getFoodItems({ search: q }).pipe(
                map((items) => items.slice(0, 5)),
                catchError(() => of<FoodItemDto[]>([])),
              )
            : of<FoodItemDto[]>([]);

          return forkJoin({ recipes: recipes$, foods: foods$ });
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ recipes, foods }) => {
        this.recipes.set(recipes);
        this.matchedFoods.set(foods);
        this.isSearching.set(false);
      });
  }

  onArrowDown(event: Event): void {
    event.preventDefault();
    const count = this.searchResults().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i + 1) % count);
      this.scrollActiveIntoView();
    }
  }

  onArrowUp(event: Event): void {
    event.preventDefault();
    const count = this.searchResults().length;
    if (count > 0) {
      this.activeIndex.update((i) => (i - 1 + count) % count);
      this.scrollActiveIntoView();
    }
  }

  private scrollActiveIntoView(): void {
    setTimeout(() => {
      const activeEl = this.hostRef.nativeElement.querySelector(
        '.result-item.active',
      ) as HTMLElement | null;
      if (typeof activeEl?.scrollIntoView === 'function') {
        activeEl.scrollIntoView({ block: 'nearest' });
      }
    });
  }

  clearSearch(): void {
    this.searchControl.setValue('');
    this.activeIndex.set(0);
    this.searchInputRef?.nativeElement.focus();
  }

  onEnter(event: Event): void {
    event.preventDefault();
    const results = this.searchResults();
    const index = this.activeIndex();
    if (results.length > index && index >= 0) {
      this.selectResult(results[index]);
    }
  }

  selectResult(item: SearchResultItem): void {
    this.dialogRef.close();
    if (item.inlineAction) {
      item.inlineAction();
      return;
    }
    if (item.referenceTarget) {
      this.kitchenReferenceService.openDialog(item.referenceTarget);
      return;
    }
    void this.router.navigateByUrl(item.route);
  }
}

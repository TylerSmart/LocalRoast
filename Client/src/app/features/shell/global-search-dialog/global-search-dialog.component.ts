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
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Router } from '@angular/router';
import { catchError, debounceTime, distinctUntilChanged, map, of, switchMap } from 'rxjs';
import { RecipeSummaryDto } from '../../../core/models/recipe.models';
import { CollectionDto } from '../../../core/models/taxonomy.models';
import { KitchenReferenceService } from '../../../core/services/kitchen-reference/kitchen-reference.service';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { TaxonomyService } from '../../../core/services/taxonomy/taxonomy.service';
import { formatMinutes } from '../../../core/utils/culinary-math';
import { searchKitchenReference } from '../../../core/utils/kitchen-converter';
import { KitchenReferenceTab } from '../../../core/utils/kitchen-reference-data';

export type SearchSectionLabel = 'Quick Actions' | 'Collections' | 'Kitchen Reference' | 'Recipes';

export interface SearchResultItem {
  id: string;
  type: 'action' | 'collection' | 'recipe' | 'reference';
  section: SearchSectionLabel;
  title: string;
  subtitle?: string;
  icon: string;
  route: string;
  referenceTarget?: { tab?: KitchenReferenceTab; query?: string };
}

@Component({
  imports: [
    A11yModule,
    ReactiveFormsModule,
    MatIconModule,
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
  private readonly destroyRef = inject(DestroyRef);

  @ViewChild('searchInput') private readonly searchInputRef?: ElementRef<HTMLInputElement>;

  protected readonly searchControl = new FormControl<string>('', { nonNullable: true });
  protected readonly searchQuery = signal<string>('');

  protected readonly isSearching = signal<boolean>(false);
  protected readonly activeIndex = signal<number>(0);

  protected readonly allCollections = signal<CollectionDto[]>([]);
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

    return [...matchedActions, ...matchedCollections, ...referenceItems, ...recipeItems];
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
    this.taxonomyService.getCollections().subscribe({
      next: (colls) => this.allCollections.set(colls),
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
            this.isSearching.set(false);
            return of<RecipeSummaryDto[]>([]);
          }

          this.isSearching.set(true);
          return this.recipeService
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
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((results) => {
        this.recipes.set(results);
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
    if (item.referenceTarget) {
      this.kitchenReferenceService.openDialog(item.referenceTarget);
      return;
    }
    if (item.route.startsWith('/recipes?')) {
      const parts = item.route.split('?');
      const params = new URLSearchParams(parts[1]);
      const collectionId = params.get('collectionId');
      this.router.navigate(['/recipes'], { queryParams: { collectionId } });
    } else {
      this.router.navigateByUrl(item.route);
    }
  }
}

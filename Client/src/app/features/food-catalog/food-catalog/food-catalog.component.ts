import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  afterRenderEffect,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, ParamMap, Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { MatBadgeModule } from '@angular/material/badge';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatDividerModule } from '@angular/material/divider';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatTooltipModule } from '@angular/material/tooltip';
import {
  BulkDeleteFoodItemsResultDto,
  FOOD_CATEGORY_OPTIONS,
  FoodCatalogHygieneSummaryDto,
  FoodCategory,
  FoodItemDto,
  FoodItemQueryParameters,
  FoodItemSortBy,
  FoodItemSortDirection,
  foodCategoryLabel,
  MergeFoodItemsResultDto,
} from '../../../core/models/food-catalog.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import {
  parseBooleanFlagParam,
  parseEnumParam,
  parsePositiveIntParam,
  queryParamsMatch,
} from '../../../core/utils/query-param-state';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { FoodItemDialogComponent } from '../food-item-dialog/food-item-dialog.component';
import {
  FoodItemRecipesDialogComponent,
  FoodItemRecipesDialogResult,
} from '../food-item-recipes-dialog/food-item-recipes-dialog.component';
import { MergeFoodItemsDialogComponent } from '../merge-food-items-dialog/merge-food-items-dialog.component';

export interface FoodCatalogSortOption {
  readonly value: FoodItemSortBy;
  readonly label: string;
}

export const FOOD_CATALOG_SORT_OPTIONS: readonly FoodCatalogSortOption[] = [
  { value: 'Name', label: 'Name' },
  { value: 'RecipeCount', label: 'Recipe Usage' },
  { value: 'CreatedAt', label: 'Created' },
  { value: 'ModifiedAt', label: 'Updated' },
];

@Component({
  imports: [
    FormsModule,
    MatBadgeModule,
    MatCardModule,
    MatButtonModule,
    MatCheckboxModule,
    MatDividerModule,
    MatIconModule,
    MatFormFieldModule,
    MatInputModule,
    MatMenuModule,
    MatSelectModule,
    MatSlideToggleModule,
    MatChipsModule,
    MatTooltipModule,
    MatPaginatorModule,
    MatProgressSpinnerModule,
  ],
  selector: 'app-food-catalog',
  templateUrl: './food-catalog.component.html',
  styleUrl: './food-catalog.component.scss',
  host: {
    '(mousedown)': 'onHostMouseDown($event)',
    '(click)': 'onHostClick($event)',
  },
})
export class FoodCatalogComponent implements OnInit {
  private static readonly DEFAULT_PAGE_SIZE = 30;
  private static readonly ALLOWED_PAGE_SIZES = new Set([15, 30, 60, 120]);
  private static readonly VALID_CATEGORIES = new Set<FoodCategory>(
    FOOD_CATEGORY_OPTIONS.map((opt) => opt.value),
  );

  private readonly catalogService = inject(FoodCatalogService);
  private readonly authService = inject(AuthService);
  readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostEl = inject<ElementRef<HTMLElement>>(ElementRef);
  private initializedFromRoute = false;

  protected readonly items = signal<FoodItemDto[]>([]);
  protected readonly searchQuery = signal<string>('');
  protected readonly onlyPantryStaples = signal<boolean>(false);
  protected readonly categoryFilter = signal<FoodCategory | null>(null);
  protected readonly categoryOptions = FOOD_CATEGORY_OPTIONS;
  protected readonly categoryLabel = foodCategoryLabel;
  protected readonly sortOptions = FOOD_CATALOG_SORT_OPTIONS;
  protected readonly sortBy = signal<FoodItemSortBy>('Name');
  protected readonly sortDirection = signal<FoodItemSortDirection>('Asc');
  protected readonly pageIndex = signal<number>(0);
  protected readonly pageSize = signal<number>(30);
  protected readonly totalCount = signal<number>(0);
  private searchTimer: ReturnType<typeof setTimeout> | null = null;
  private itemsRequest: Subscription | null = null;
  protected readonly isLoading = signal<boolean>(false);
  protected readonly isBulkDeleting = signal<boolean>(false);
  protected readonly isBulkUpdating = signal<boolean>(false);
  protected readonly hygieneSummary = signal<FoodCatalogHygieneSummaryDto | null>(null);
  protected readonly hygieneIssueCount = computed(() => {
    const s = this.hygieneSummary();
    return s ? s.suspectedDuplicateCount + s.unusedOrphanCount : 0;
  });
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly selectedIds = signal<Set<string>>(new Set());
  private lastToggledId: string | null = null;
  private pendingShiftSelect = false;

  protected readonly filteredItems = computed(() => this.items());
  protected readonly selectedCount = computed(() => this.selectedIds().size);
  protected readonly selectedItems = computed(() => {
    const selected = this.selectedIds();
    return this.items().filter((i) => selected.has(i.id));
  });

  constructor() {
    afterRenderEffect(() => {
      this.hygieneIssueCount();
      const badgeEl = this.hostEl.nativeElement.querySelector(
        '.catalog-cleanup-btn .mat-badge-content',
      );
      badgeEl?.setAttribute('data-testid', 'cleanup-count-badge');
    });
  }
  protected readonly unusedOnPageCount = computed(
    () => this.items().filter((i) => i.referencedRecipeCount === 0).length,
  );
  protected readonly allVisibleSelected = computed(
    () => this.items().length > 0 && this.selectedCount() === this.items().length,
  );
  protected readonly someVisibleSelected = computed(
    () => this.selectedCount() > 0 && this.selectedCount() < this.items().length,
  );

  ngOnInit(): void {
    const onCapturePointerDown = (event: PointerEvent) => {
      const target = event.target as HTMLElement | null;
      if (target?.closest('.item-select-checkbox')) {
        this.pendingShiftSelect = event.shiftKey;
      }
    };
    const onCaptureClick = (event: MouseEvent) => {
      const target = event.target as HTMLElement | null;
      if (target?.closest('.item-select-checkbox') && event.shiftKey) {
        this.pendingShiftSelect = true;
      }
    };
    const nativeHost = this.hostEl.nativeElement;
    nativeHost.addEventListener('pointerdown', onCapturePointerDown, { capture: true });
    nativeHost.addEventListener('click', onCaptureClick, { capture: true });

    this.destroyRef.onDestroy(() => {
      nativeHost.removeEventListener('pointerdown', onCapturePointerDown, { capture: true });
      nativeHost.removeEventListener('click', onCaptureClick, { capture: true });
      this.itemsRequest?.unsubscribe();
      if (this.searchTimer) {
        clearTimeout(this.searchTimer);
        this.searchTimer = null;
      }
    });

    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const changed = this.applyQueryParams(params);
      if (!this.initializedFromRoute || changed) {
        this.initializedFromRoute = true;
        this.loadItems();
      }
    });
  }

  private applyQueryParams(params: ParamMap): boolean {
    const nextSearch = params.get('q') ?? '';
    const nextStaples = parseBooleanFlagParam(params.get('staples'));
    const rawCat = params.get('category') as FoodCategory | null;
    const nextCategory =
      rawCat && FoodCatalogComponent.VALID_CATEGORIES.has(rawCat) ? rawCat : null;
    const nextSortBy = parseEnumParam<FoodItemSortBy>(
      params.get('sort'),
      ['Name', 'RecipeCount', 'CreatedAt', 'ModifiedAt'] as const,
      'Name',
    );
    const nextSortDir = parseEnumParam<FoodItemSortDirection>(
      params.get('dir'),
      ['Asc', 'Desc'] as const,
      'Asc',
    );
    const parsedPage = parsePositiveIntParam(params.get('page'));
    const nextPageIndex = parsedPage !== null ? parsedPage - 1 : 0;
    const parsedPageSize = parsePositiveIntParam(params.get('pageSize'));
    const nextPageSize =
      parsedPageSize !== null && FoodCatalogComponent.ALLOWED_PAGE_SIZES.has(parsedPageSize)
        ? parsedPageSize
        : FoodCatalogComponent.DEFAULT_PAGE_SIZE;

    const effectiveNextSearch =
      this.initializedFromRoute && this.searchTimer !== null ? this.searchQuery() : nextSearch;
    const changed =
      this.searchQuery().trim() !== effectiveNextSearch.trim() ||
      this.onlyPantryStaples() !== nextStaples ||
      this.categoryFilter() !== nextCategory ||
      this.sortBy() !== nextSortBy ||
      this.sortDirection() !== nextSortDir ||
      this.pageIndex() !== nextPageIndex ||
      this.pageSize() !== nextPageSize;

    if (!this.initializedFromRoute || changed) {
      if (!this.initializedFromRoute || this.searchTimer === null) {
        this.searchQuery.set(nextSearch);
      }
      this.onlyPantryStaples.set(nextStaples);
      this.categoryFilter.set(nextCategory);
      this.sortBy.set(nextSortBy);
      this.sortDirection.set(nextSortDir);
      this.pageIndex.set(nextPageIndex);
      this.pageSize.set(nextPageSize);
    }

    return changed;
  }

  private syncQueryParams(): void {
    const trimmedSearch = this.searchQuery().trim();
    const queryParams: Record<string, string | number | null> = {
      q: trimmedSearch || null,
      category: this.categoryFilter(),
      staples: this.onlyPantryStaples() ? '1' : null,
      sort: this.sortBy() !== 'Name' ? this.sortBy() : null,
      dir: this.sortDirection() !== 'Asc' ? this.sortDirection() : null,
      page: this.pageIndex() > 0 ? this.pageIndex() + 1 : null,
      pageSize: this.pageSize() !== FoodCatalogComponent.DEFAULT_PAGE_SIZE ? this.pageSize() : null,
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

  loadItems(): void {
    this.itemsRequest?.unsubscribe();
    this.isLoading.set(true);
    this.errorMessage.set(null);
    this.selectedIds.set(new Set());
    this.lastToggledId = null;

    const query: FoodItemQueryParameters = {
      page: this.pageIndex() + 1,
      pageSize: this.pageSize(),
      search: this.searchQuery().trim() || null,
      isPantryStaple: this.onlyPantryStaples() ? true : null,
      category: this.categoryFilter(),
      sortBy: this.sortBy(),
      sortDirection: this.sortDirection(),
    };

    this.itemsRequest = this.catalogService.getFoodItemsPaged(query).subscribe({
      next: (res) => {
        this.items.set(res.items);
        this.totalCount.set(res.totalCount);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to load food catalog items.',
        );
      },
    });

    if (this.isAdmin()) {
      this.catalogService.getHygieneSummary?.()?.subscribe({
        next: (summary) => this.hygieneSummary.set(summary),
      });
    }
  }

  onSearchChange(term: string): void {
    this.searchQuery.set(term);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => {
      this.searchTimer = null;
      this.pageIndex.set(0);
      this.syncQueryParams();
      this.loadItems();
    }, 300);
  }

  clearSearch(): void {
    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
      this.searchTimer = null;
    }
    this.searchQuery.set('');
    this.pageIndex.set(0);
    this.syncQueryParams();
    this.loadItems();
  }

  onStaplesToggleChange(checked: boolean): void {
    this.onlyPantryStaples.set(checked);
    this.pageIndex.set(0);
    this.syncQueryParams();
    this.loadItems();
  }

  onCategoryFilterChange(category: FoodCategory | null): void {
    this.categoryFilter.set(category);
    this.pageIndex.set(0);
    this.syncQueryParams();
    this.loadItems();
  }

  onSortByChange(value: FoodItemSortBy): void {
    this.sortBy.set(value);
    this.pageIndex.set(0);
    this.syncQueryParams();
    this.loadItems();
  }

  toggleSortDirection(): void {
    this.sortDirection.update((dir) => (dir === 'Asc' ? 'Desc' : 'Asc'));
    this.pageIndex.set(0);
    this.syncQueryParams();
    this.loadItems();
  }

  onPageChange(event: PageEvent): void {
    this.pageIndex.set(event.pageIndex);
    this.pageSize.set(event.pageSize);
    this.syncQueryParams();
    this.loadItems();
    window.scrollTo({ top: 0, behavior: 'smooth' });
  }

  openCreateDialog(): void {
    const dialogRef = this.dialog.open(FoodItemDialogComponent, {
      width: '460px',
      maxWidth: '95vw',
      data: { initialName: this.searchQuery().trim() },
    });

    dialogRef.afterClosed().subscribe((created: FoodItemDto | null) => {
      if (created) {
        this.items.update((list) => [created, ...list]);
        this.snackBar.open(`Added "${created.name}" to food catalog`, 'Close', {
          duration: 3000,
        });
      }
    });
  }

  openEditDialog(item: FoodItemDto): void {
    const dialogRef = this.dialog.open(FoodItemDialogComponent, {
      width: '460px',
      maxWidth: '95vw',
      data: { item },
    });

    dialogRef.afterClosed().subscribe((updated: FoodItemDto | null) => {
      if (updated) {
        this.items.update((list) => list.map((i) => (i.id === updated.id ? updated : i)));
        if ((item.parentFoodItemId ?? null) !== (updated.parentFoodItemId ?? null)) {
          this.loadItems();
        } else if (this.isAdmin()) {
          this.catalogService.getHygieneSummary?.()?.subscribe({
            next: (summary) => this.hygieneSummary.set(summary),
          });
        }
        this.snackBar.open(`Updated "${updated.name}"`, 'Close', { duration: 3000 });
      }
    });
  }

  openMergeDialog(preselectedItem?: FoodItemDto, sourceItems?: FoodItemDto[]): void {
    const dialogRef = this.dialog.open(MergeFoodItemsDialogComponent, {
      width: '560px',
      maxWidth: '95vw',
      data: preselectedItem ? { targetItem: preselectedItem, sourceItems } : null,
    });

    dialogRef.afterClosed().subscribe((result: MergeFoodItemsResultDto | null) => {
      if (result) {
        this.loadItems();
        this.snackBar.open(
          `Merged ${result.mergedSourceCount} item(s) into "${result.targetFoodItem.name}"`,
          'Close',
          { duration: 4000 },
        );
      }
    });
  }

  mergeSelectedItems(): void {
    const selected = [...this.selectedItems()];
    if (selected.length < 2) return;
    selected.sort(
      (a, b) => b.referencedRecipeCount - a.referencedRecipeCount || a.name.length - b.name.length,
    );
    const [targetItem, ...sourceItems] = selected;
    this.openMergeDialog(targetItem, sourceItems);
  }

  bulkSetCategory(category: FoodCategory): void {
    const ids = Array.from(this.selectedIds());
    if (ids.length === 0 || this.isBulkUpdating()) return;
    this.isBulkUpdating.set(true);
    this.catalogService.bulkUpdateFoodItems({ foodItemIds: ids, category }).subscribe({
      next: (res) => {
        this.isBulkUpdating.set(false);
        this.clearSelection();
        this.loadItems();
        this.snackBar.open(
          `Updated category to ${this.categoryLabel(category)} on ${res.updatedCount} item(s).`,
          'Close',
          { duration: 3000 },
        );
      },
      error: (err) => {
        this.isBulkUpdating.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to update category.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  bulkSetPantryStaple(isPantryStaple: boolean): void {
    const ids = Array.from(this.selectedIds());
    if (ids.length === 0 || this.isBulkUpdating()) return;
    this.isBulkUpdating.set(true);
    this.catalogService.bulkUpdateFoodItems({ foodItemIds: ids, isPantryStaple }).subscribe({
      next: (res) => {
        this.isBulkUpdating.set(false);
        this.clearSelection();
        this.loadItems();
        this.snackBar.open(
          `${isPantryStaple ? 'Marked' : 'Unmarked'} ${res.updatedCount} item(s) as pantry staple.`,
          'Close',
          { duration: 3000 },
        );
      },
      error: (err) => {
        this.isBulkUpdating.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to update pantry staple status.',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  async openCleanupDialog(): Promise<void> {
    const { FoodCatalogCleanupDialogComponent } =
      await import('../food-catalog-cleanup-dialog/food-catalog-cleanup-dialog.component');
    const dialogRef = this.dialog.open(FoodCatalogCleanupDialogComponent, {
      width: '680px',
      maxWidth: '95vw',
      autoFocus: false,
    });

    dialogRef.afterClosed().subscribe((mutated: boolean) => {
      if (mutated) {
        this.loadItems();
      }
    });
  }

  togglePantryStaple(item: FoodItemDto): void {
    const nextStaple = !item.isPantryStaple;
    this.catalogService
      .updateFoodItem(item.id, {
        name: item.name,
        isPantryStaple: nextStaple,
        aliases: item.aliases,
        category: item.category ?? null,
        parentFoodItemId: item.parentFoodItemId ?? null,
      })
      .subscribe({
        next: (updated) => {
          this.items.update((list) => list.map((i) => (i.id === updated.id ? updated : i)));
        },
        error: (err) => {
          this.snackBar.open(
            err?.error?.detail || 'Failed to update pantry staple status',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  viewReferencedRecipes(item: FoodItemDto): void {
    const dialogRef = this.dialog.open<
      FoodItemRecipesDialogComponent,
      { foodItem: FoodItemDto },
      FoodItemRecipesDialogResult
    >(FoodItemRecipesDialogComponent, {
      data: { foodItem: item },
      width: '600px',
      maxWidth: '90vw',
    });

    dialogRef.afterClosed().subscribe((result) => {
      if (result?.unlinked) {
        this.items.update((list) =>
          list.map((i) => (i.id === item.id ? { ...i, referencedRecipeCount: 0 } : i)),
        );
      }
    });
  }

  isSelected(id: string): boolean {
    return this.selectedIds().has(id);
  }

  onCheckboxKeyDown(event: KeyboardEvent): void {
    if (event.key === ' ' || event.code === 'Space') {
      this.pendingShiftSelect = event.shiftKey;
    }
  }

  onHostMouseDown(event: MouseEvent): void {
    if (event.shiftKey && (event.target as HTMLElement | null)?.closest('.food-item-card')) {
      event.preventDefault();
    }
  }

  onHostClick(event: MouseEvent): void {
    if (!event.shiftKey || this.isBulkDeleting()) {
      return;
    }
    const target = event.target as HTMLElement | null;
    if (target?.closest('mat-checkbox, button, a, input, label')) {
      return;
    }
    const cardEl = target?.closest<HTMLElement>('.food-item-card[data-food-item-id]');
    const itemId = cardEl?.dataset['foodItemId'];
    if (!itemId) {
      return;
    }
    const item = this.items().find((i) => i.id === itemId);
    if (!item) {
      return;
    }
    this.pendingShiftSelect = true;
    this.toggleItemSelection(item, !this.isSelected(item.id));
  }

  toggleItemSelection(item: FoodItemDto, checked: boolean): void {
    const useRange = this.pendingShiftSelect;
    this.pendingShiftSelect = false;

    if (useRange && this.lastToggledId) {
      const list = this.items();
      const startIdx = list.findIndex((i) => i.id === this.lastToggledId);
      const endIdx = list.findIndex((i) => i.id === item.id);
      if (startIdx >= 0 && endIdx >= 0) {
        const min = Math.min(startIdx, endIdx);
        const max = Math.max(startIdx, endIdx);
        this.selectedIds.update((prev) => {
          const next = new Set(prev);
          for (let idx = min; idx <= max; idx++) {
            if (checked) {
              next.add(list[idx].id);
            } else {
              next.delete(list[idx].id);
            }
          }
          return next;
        });
        this.lastToggledId = item.id;
        return;
      }
    }

    this.selectedIds.update((prev) => {
      const next = new Set(prev);
      if (checked) {
        next.add(item.id);
      } else {
        next.delete(item.id);
      }
      return next;
    });
    this.lastToggledId = item.id;
  }

  toggleSelectAllOnPage(checked: boolean): void {
    if (checked) {
      this.selectedIds.set(new Set(this.items().map((i) => i.id)));
    } else {
      this.selectedIds.set(new Set());
    }
    this.lastToggledId = null;
  }

  selectUnusedOnPage(): void {
    this.selectedIds.set(
      new Set(
        this.items()
          .filter((i) => i.referencedRecipeCount === 0)
          .map((i) => i.id),
      ),
    );
    this.lastToggledId = null;
  }

  clearSelection(): void {
    this.selectedIds.set(new Set());
    this.lastToggledId = null;
  }

  deleteSelectedItems(): void {
    const targets = this.selectedItems();
    if (targets.length === 0 || this.isBulkDeleting()) {
      return;
    }

    const count = targets.length;
    const referencedCount = targets.filter((i) => i.referencedRecipeCount > 0).length;
    const unlinkFromRecipes = referencedCount > 0;

    const title = unlinkFromRecipes
      ? count === 1
        ? 'Delete Food Item'
        : 'Unlink & Delete Selected Food Items'
      : count === 1
        ? 'Delete Food Item'
        : 'Delete Selected Food Items';

    const message = unlinkFromRecipes
      ? `${referencedCount} of the ${count} selected food ${count === 1 ? 'item' : 'items'} ${referencedCount === 1 ? 'is' : 'are'} currently used in recipes. Deleting ${count === 1 ? 'it' : 'them'} will unlink ${referencedCount === 1 ? 'it' : 'them'} from all referencing recipes. Are you sure you want to proceed?`
      : count === 1
        ? `Are you sure you want to delete "${targets[0].name}"?`
        : `Are you sure you want to delete ${count} selected food items? This action cannot be undone.`;

    const confirmText = unlinkFromRecipes
      ? `Unlink & Delete (${count})`
      : count === 1
        ? 'Delete'
        : `Delete ${count} Items`;

    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title,
        message,
        confirmText,
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) {
        return;
      }

      this.isBulkDeleting.set(true);
      this.catalogService
        .bulkDeleteFoodItems({
          foodItemIds: targets.map((i) => i.id),
          unlinkFromRecipes,
        })
        .subscribe({
          next: (result: BulkDeleteFoodItemsResultDto) => {
            this.isBulkDeleting.set(false);
            this.clearSelection();

            const remaining = Math.max(0, this.totalCount() - result.deletedCount);
            const maxPageIndex = remaining > 0 ? Math.floor((remaining - 1) / this.pageSize()) : 0;
            if (this.pageIndex() > maxPageIndex) {
              this.pageIndex.set(maxPageIndex);
              this.syncQueryParams();
            }

            this.loadItems();
            const unlinkedSuffix =
              result.unlinkedRecipeCount > 0
                ? ` and unlinked from ${result.unlinkedRecipeCount} ${result.unlinkedRecipeCount === 1 ? 'recipe' : 'recipes'}`
                : '';
            this.snackBar.open(
              `Deleted ${result.deletedCount} food ${result.deletedCount === 1 ? 'item' : 'items'}${unlinkedSuffix}`,
              'Close',
              { duration: 4000 },
            );
          },
          error: (err) => {
            this.isBulkDeleting.set(false);
            this.snackBar.open(
              err?.error?.detail || err?.error?.title || 'Failed to delete selected food items.',
              'Close',
              { duration: 5000 },
            );
          },
        });
    });
  }

  deleteItem(item: FoodItemDto): void {
    const hasRecipes = item.referencedRecipeCount > 0;
    const message = hasRecipes
      ? `"${item.name}" is currently used in ${item.referencedRecipeCount} ${item.referencedRecipeCount === 1 ? 'recipe' : 'recipes'}. Deleting it will unlink it from all referencing recipes. Are you sure you want to proceed?`
      : `Are you sure you want to delete "${item.name}"?`;
    const confirmText = hasRecipes ? 'Unlink & Delete' : 'Delete';

    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Food Item',
        message,
        confirmText,
        isDestructive: true,
      },
    });

    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) {
        return;
      }

      this.catalogService.deleteFoodItem(item.id, hasRecipes).subscribe({
        next: () => {
          this.items.update((list) => list.filter((i) => i.id !== item.id));
          this.selectedIds.update((prev) => {
            if (!prev.has(item.id)) return prev;
            const next = new Set(prev);
            next.delete(item.id);
            return next;
          });
          this.totalCount.update((c) => Math.max(0, c - 1));
          this.snackBar.open(`Deleted "${item.name}"`, 'Close', { duration: 3000 });
        },
        error: (err) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Cannot delete item.',
            'Close',
            { duration: 5000 },
          );
        },
      });
    });
  }
}

import { Component, DestroyRef, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReactiveFormsModule } from '@angular/forms';
import {
  MatAutocompleteModule,
  MatAutocompleteSelectedEvent,
} from '@angular/material/autocomplete';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipSelectionChange, MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatExpansionModule } from '@angular/material/expansion';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar, MatSnackBarRef, TextOnlySnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  EMPTY,
  Subject,
  Subscription,
  catchError,
  concatMap,
  debounceTime,
  distinctUntilChanged,
  finalize,
  from,
  of,
  switchMap,
  tap,
} from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import {
  FOOD_CATEGORY_OPTIONS,
  FoodCategory,
  FoodItemDto,
} from '../../../core/models/food-catalog.models';
import {
  ClearCheckedItemsResultDto,
  ClearShoppingListResultDto,
  CreateShoppingListItemRequest,
  FrequentShoppingItemDto,
  ShoppingListDetailDto,
  ShoppingListItemDto,
  ShoppingListSummaryDto,
} from '../../../core/models/shopping.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { ShoppingOfflineOutboxService } from '../../../core/services/shopping/shopping-offline-outbox.service';
import { ShoppingRealtimeService } from '../../../core/services/shopping/shopping-realtime.service';
import { ShoppingService } from '../../../core/services/shopping/shopping.service';
import { WakeLockService } from '../../../core/services/wake-lock/wake-lock.service';
import { parseIngredientLines } from '../../../core/utils/ingredient-line-parser';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import { GenerateShoppingListDialogComponent } from '../generate-shopping-list-dialog/generate-shopping-list-dialog.component';
import { ShoppingItemDialogComponent } from '../shopping-item-dialog/shopping-item-dialog.component';
import {
  ShoppingListDialogComponent,
  ShoppingListDialogResult,
} from '../shopping-list-dialog/shopping-list-dialog.component';

export const SHOPPING_GROUP_BY_CATEGORY_STORAGE_KEY = `${APP_STORAGE_PREFIX}:shopping-group-by-category`;

export interface ShoppingItemGroup {
  category: FoodCategory | null;
  label: string | null;
  items: ShoppingListItemDto[];
}

@Component({
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatAutocompleteModule,
    MatButtonModule,
    MatIconModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatMenuModule,
    MatChipsModule,
    MatExpansionModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
  ],
  selector: 'app-shopping-workspace',
  templateUrl: './shopping-workspace.component.html',
  styleUrl: './shopping-workspace.component.scss',
  host: {
    '(window:focus)': 'onWindowFocus()',
    '(document:visibilitychange)': 'onVisibilityChange()',
  },
})
export class ShoppingWorkspaceComponent implements OnInit, OnDestroy {
  private readonly shoppingService = inject(ShoppingService);
  protected readonly shoppingRealtime = inject(ShoppingRealtimeService);
  protected readonly outbox = inject(ShoppingOfflineOutboxService);
  protected readonly wakeLockService = inject(WakeLockService);
  private readonly foodCatalogService = inject(FoodCatalogService, { optional: true });
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  private readonly subscriptions = new Subscription();
  private readonly quickAddSearch$ = new Subject<string>();
  private readonly pendingCheckItemIds = new Map<string, boolean>();
  private readonly pendingCheckTokens = new Map<string, number>();
  private readonly inFlightCheckItemIds = new Set<string>();
  private readonly queuedCheckToggles = new Map<
    string,
    {
      listId: string;
      isChecked: boolean;
      token: number;
      previousItem: ShoppingListItemDto;
    }
  >();
  private nextCheckToken = 0;
  private activeCheckOffSnackRef: MatSnackBarRef<TextOnlySnackBar> | null = null;
  private activeCheckOffSnackItemId: string | null = null;
  private prefetchedListIds = new Set<string>();

  protected readonly lists = signal<ShoppingListSummaryDto[]>([]);
  protected readonly activeList = signal<ShoppingListDetailDto | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isAddingItem = signal<boolean>(false);
  protected readonly pantryDrawerExpanded = signal<boolean>(false);
  protected readonly checkedSectionExpanded = signal<boolean>(true);
  protected readonly frequentExpanded = signal<boolean>(true);
  protected readonly syncState = this.shoppingRealtime.syncState;
  protected readonly isOfflineCacheMode = signal<boolean>(false);

  protected readonly quickAddName = signal<string>('');
  protected readonly quickAddSuggestions = signal<FoodItemDto[]>([]);
  protected readonly selectedQuickAddFood = signal<FoodItemDto | null>(null);
  protected readonly frequentItems = signal<FrequentShoppingItemDto[]>([]);

  protected readonly activeItemNamesLower = computed(() => {
    const cur = this.activeList();
    if (!cur) return new Set<string>();
    const set = new Set<string>();
    for (const item of [...cur.activeItems, ...cur.checkedItems]) {
      set.add(item.displayName.trim().toLowerCase());
      if (item.foodItemName) {
        set.add(item.foodItemName.trim().toLowerCase());
      }
    }
    return set;
  });

  protected readonly availableFrequentItems = computed(() => {
    const existing = this.activeItemNamesLower();
    return this.frequentItems().filter((f) => !existing.has(f.displayName.trim().toLowerCase()));
  });

  protected readonly checkedItemsListCount = computed(
    () => this.activeList()?.checkedItems.length ?? 0,
  );

  onFrequentStapleChipSelected(event: MatChipSelectionChange, item: FrequentShoppingItemDto): void {
    if (!event.selected) {
      return;
    }
    event.source.deselect();
    this.addFrequentStaple(item);
  }

  protected readonly totalItemsOnActiveList = computed(() => {
    const cur = this.activeList();
    return cur
      ? cur.activeItems.length + cur.checkedItems.length + cur.excludedPantryItems.length
      : 0;
  });

  protected readonly hasAnyItemsOnActiveList = computed<boolean>(
    () => this.totalItemsOnActiveList() > 0,
  );

  protected readonly groupByCategory = signal<boolean>(this.readGroupByCategoryPreference());

  protected readonly activeItemGroups = computed<ShoppingItemGroup[]>(() => {
    const items = this.activeList()?.activeItems ?? [];
    if (!this.groupByCategory()) {
      return items.length > 0 ? [{ category: null, label: null, items }] : [];
    }

    return FOOD_CATEGORY_OPTIONS.map((option) => ({
      category: option.value,
      label: option.label,
      items: items.filter((item) => (item.category ?? 'Other') === option.value),
    })).filter((group) => group.items.length > 0);
  });

  protected toggleGroupByCategory(): void {
    const next = !this.groupByCategory();
    this.groupByCategory.set(next);
    try {
      localStorage.setItem(SHOPPING_GROUP_BY_CATEGORY_STORAGE_KEY, next ? 'true' : 'false');
    } catch {
      // Storage can be unavailable (private mode); the in-memory preference still applies.
    }
  }

  private readGroupByCategoryPreference(): boolean {
    try {
      return localStorage.getItem(SHOPPING_GROUP_BY_CATEGORY_STORAGE_KEY) !== 'false';
    } catch {
      return true;
    }
  }

  ngOnInit(): void {
    void this.shoppingRealtime.connect();
    this.loadFrequentItems();

    if (
      this.outbox.pendingCount() > 0 &&
      (typeof navigator === 'undefined' || navigator.onLine !== false)
    ) {
      void this.flushOutbox();
    }

    this.subscriptions.add(
      this.outbox.onlineRecovered$.subscribe(() => {
        void this.shoppingRealtime.connect();
        void this.flushOutbox();
      }),
    );

    if (this.foodCatalogService) {
      this.quickAddSearch$
        .pipe(
          debounceTime(180),
          distinctUntilChanged(),
          switchMap((rawQuery) => {
            const term = this.extractAutocompleteSearchTerm(rawQuery);
            if (term.length < 2) {
              return of([] as FoodItemDto[]);
            }
            return this.foodCatalogService!.getFoodItemsPaged({
              search: term,
              page: 1,
              pageSize: 7,
              sortBy: 'RecipeCount',
              sortDirection: 'Desc',
            }).pipe(
              switchMap((res) => of(res.items)),
              catchError(() => of([] as FoodItemDto[])),
            );
          }),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe((items) => {
          this.quickAddSuggestions.set(items);
        });
    }

    this.subscriptions.add(
      this.route.queryParamMap.subscribe((params) => {
        const listIdParam = params.get('listId');
        this.loadLists(listIdParam);
      }),
    );

    this.subscriptions.add(
      this.shoppingRealtime.listUpdated$.subscribe((event) => {
        if (event.shoppingListId === this.activeList()?.id) {
          if (event.shoppingList) {
            this.reconcileActiveListWithPendingToggles(event.shoppingList);
          }
        }
      }),
    );

    this.subscriptions.add(
      this.shoppingRealtime.catalogChanged$.subscribe((event) => {
        this.lists.set(event.lists);
        this.outbox.cacheListsSummary(event.lists);
        const currentActive = this.activeList();
        if (!currentActive && event.lists.length > 0) {
          this.selectList(event.lists[0].id);
        } else if (currentActive && !event.lists.some((l) => l.id === currentActive.id)) {
          if (event.lists.length > 0) {
            this.selectList(event.lists[0].id);
          } else {
            this.activeList.set(null);
            void this.shoppingRealtime.watchList(null);
          }
        }
      }),
    );

    this.subscriptions.add(
      this.shoppingRealtime.reconnected$.subscribe(() => {
        void this.flushOutbox(false);
        this.loadLists(this.activeList()?.id);
      }),
    );

    if (this.shoppingService.crossTabSync$) {
      this.subscriptions.add(
        this.shoppingService.crossTabSync$.subscribe((evt) => {
          this.silentRefreshListsAndActive(evt.listId);
        }),
      );
    }
  }

  onWindowFocus(): void {
    this.silentRefreshListsAndActive();
  }

  onVisibilityChange(): void {
    if (typeof document !== 'undefined' && document.visibilityState === 'visible') {
      this.silentRefreshListsAndActive();
    }
  }

  private silentRefreshListsAndActive(targetListId?: string): void {
    this.shoppingService.getShoppingLists().subscribe({
      next: (lists) => {
        this.lists.set(lists);
        const currentId = this.activeList()?.id ?? targetListId;
        if (currentId && lists.some((l) => l.id === currentId)) {
          this.shoppingService.getShoppingListById(currentId).subscribe({
            next: (detail) => this.reconcileActiveListWithPendingToggles(detail),
          });
        } else if (!this.activeList() && lists.length > 0) {
          this.selectList(lists[0].id, false);
        }
      },
    });
  }

  ngOnDestroy(): void {
    this.dismissCheckOffSnackBar();
    this.subscriptions.unsubscribe();
    void this.wakeLockService.release();
    void this.shoppingRealtime.disconnect();
  }

  toggleWakeLock(): void {
    if (this.wakeLockService.status() === 'active') {
      void this.wakeLockService.release();
    } else {
      void this.wakeLockService.acquire();
    }
  }

  async flushOutbox(notify = true): Promise<void> {
    if (this.outbox.pendingCount() === 0) {
      return;
    }

    const result = await this.outbox.flush(this.shoppingService);
    if (result.flushedCount > 0) {
      this.isOfflineCacheMode.set(false);
      this.silentRefreshListsAndActive();
      if (notify) {
        this.snackBar.open(`Synced ${result.flushedCount} offline shopping change(s)`, 'Close', {
          duration: 3000,
        });
      }
    }
  }

  reconnectRealtime(): void {
    void this.shoppingRealtime.connect();
    void this.flushOutbox();
  }

  loadLists(preferredListId?: string | null): void {
    this.isLoading.set(true);
    this.shoppingService.getShoppingLists().subscribe({
      next: (lists) => {
        this.isOfflineCacheMode.set(false);
        this.lists.set(lists);
        this.outbox.cacheListsSummary(lists);
        this.prefetchListsForOffline(lists);

        if (lists.length === 0) {
          this.activeList.set(null);
          void this.shoppingRealtime.watchList(null);
          this.isLoading.set(false);
          return;
        }

        const targetId =
          preferredListId && lists.some((l) => l.id === preferredListId)
            ? preferredListId
            : lists[0].id;

        this.selectList(targetId, false);
      },
      error: (err) => {
        if (this.outbox.isOfflineOrNetworkError(err)) {
          const cachedLists = this.outbox.readCachedListsSummary();
          if (cachedLists && cachedLists.length > 0) {
            this.isOfflineCacheMode.set(true);
            this.lists.set(cachedLists);
            const targetId =
              preferredListId && cachedLists.some((l) => l.id === preferredListId)
                ? preferredListId
                : cachedLists[0].id;
            const cachedDetail = this.outbox.readCachedListDetail(targetId);
            if (cachedDetail) {
              this.activeList.set(this.outbox.applyPendingMutationsToDetail(cachedDetail));
              this.isLoading.set(false);
              return;
            }
          }
        }
        this.isLoading.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to load shopping lists',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  selectList(id: string, updateUrl = true): void {
    if (this.activeList() && this.activeList()!.id !== id) {
      this.dismissCheckOffSnackBar();
    }

    void this.shoppingRealtime.watchList(id);

    if (updateUrl) {
      this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { listId: id },
        queryParamsHandling: 'merge',
        scroll: 'manual',
      });
    }

    this.shoppingService.getShoppingListById(id).subscribe({
      next: (detail) => {
        this.isOfflineCacheMode.set(false);
        this.outbox.cacheListDetail(detail);
        this.activeList.set(this.outbox.applyPendingMutationsToDetail(detail));
        this.isLoading.set(false);
      },
      error: (err) => {
        if (this.outbox.isOfflineOrNetworkError(err)) {
          const cachedDetail = this.outbox.readCachedListDetail(id);
          if (cachedDetail) {
            this.isOfflineCacheMode.set(true);
            this.activeList.set(this.outbox.applyPendingMutationsToDetail(cachedDetail));
            this.isLoading.set(false);
            return;
          }
        }
        this.isLoading.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to load shopping list',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  onQuickAddInput(value: string): void {
    this.quickAddName.set(value);
    const selected = this.selectedQuickAddFood();
    if (selected && !value.toLowerCase().includes(selected.name.toLowerCase())) {
      this.selectedQuickAddFood.set(null);
    }
    this.quickAddSearch$.next(value);
  }

  onQuickAddFoodSelected(event: MatAutocompleteSelectedEvent): void {
    const food = event.option.value as FoodItemDto;
    this.selectedQuickAddFood.set(food);
    const current = this.quickAddName().trim();
    const parsed = parseIngredientLines(current);
    let nextValue = food.name;
    if (parsed.length === 1 && parsed[0].quantity != null) {
      const prefix = current
        .slice(0, current.toLowerCase().lastIndexOf(parsed[0].displayName.toLowerCase()))
        .trim();
      nextValue = prefix ? `${prefix} ${food.name}` : food.name;
    }
    this.quickAddName.set(nextValue);
    this.quickAddSuggestions.set([]);
  }

  onQuickAddSubmit(): void {
    const raw = this.quickAddName().trim();
    const current = this.activeList();
    if (!raw || !current || this.isAddingItem()) {
      return;
    }

    const requests = this.buildQuickAddRequests(raw);
    if (requests.length === 0) {
      return;
    }

    this.isAddingItem.set(true);
    let anyOffline = false;
    let firstError: unknown = null;

    from(requests)
      .pipe(
        concatMap((req) =>
          this.shoppingService.addItem(current.id, req).pipe(
            tap((created) => this.applyAddedItemLocally(current.id, created)),
            catchError((err) => {
              if (this.outbox.isOfflineOrNetworkError(err)) {
                anyOffline = true;
                const tempId = `temp-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
                this.outbox.enqueueAddItem(current.id, tempId, req);
                this.applyOfflineAddedItemLocally(current.id, tempId, req);
              } else {
                firstError ??= err;
              }
              return EMPTY;
            }),
          ),
        ),
        finalize(() => {
          this.isAddingItem.set(false);
          if (!firstError) {
            this.quickAddName.set('');
            this.selectedQuickAddFood.set(null);
            this.quickAddSuggestions.set([]);
            if (!anyOffline) {
              this.refreshActiveList();
              this.loadFrequentItems();
            } else {
              this.isOfflineCacheMode.set(true);
            }
          } else {
            const errObj = firstError as { error?: { detail?: string; title?: string } };
            this.snackBar.open(
              errObj?.error?.detail || errObj?.error?.title || 'Failed to add item',
              'Close',
              { duration: 4000 },
            );
          }
        }),
      )
      .subscribe();
  }

  addFrequentStaple(item: FrequentShoppingItemDto): void {
    const current = this.activeList();
    if (!current || this.isAddingItem()) {
      return;
    }

    const request: CreateShoppingListItemRequest = {
      displayName: item.displayName,
      foodItemId: item.foodItemId ?? null,
      consolidateIfCompatible: true,
    };

    this.shoppingService.addItem(current.id, request).subscribe({
      next: () => {
        this.refreshActiveList();
        this.snackBar.open(`Added ${item.displayName}`, 'Close', { duration: 2500 });
      },
      error: (err) => {
        if (this.outbox.isOfflineOrNetworkError(err)) {
          const tempId = `temp-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`;
          this.outbox.enqueueAddItem(current.id, tempId, request);
          this.applyOfflineAddedItemLocally(current.id, tempId, request, item.category);
          this.isOfflineCacheMode.set(true);
        } else {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to add staple',
            'Close',
            { duration: 4000 },
          );
        }
      },
    });
  }

  openItemDialog(existingItem?: ShoppingListItemDto): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    const ref = this.dialog.open(ShoppingItemDialogComponent, {
      data: {
        listId: current.id,
        item: existingItem ?? undefined,
      },
      width: '500px',
      maxWidth: '95vw',
    });

    ref.afterClosed().subscribe((savedItem?: ShoppingListItemDto) => {
      if (!savedItem) {
        return;
      }

      this.refreshActiveList();
      this.snackBar.open(
        existingItem ? `Updated ${savedItem.displayName}` : `Added ${savedItem.displayName}`,
        'Close',
        { duration: 3000 },
      );
    });
  }

  toggleItemChecked(item: ShoppingListItemDto, isChecked: boolean): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    const token = ++this.nextCheckToken;
    this.pendingCheckTokens.set(item.id, token);
    this.pendingCheckItemIds.set(item.id, isChecked);

    // Optimistic local update
    const previousItem = { ...item };
    const activeId = current.id;

    const updatedItem: ShoppingListItemDto = {
      ...item,
      isChecked,
      checkedAt: isChecked ? new Date().toISOString() : null,
    };

    let nextActive = [...current.activeItems];
    let nextChecked = [...current.checkedItems];

    if (isChecked) {
      nextActive = nextActive.filter((i) => i.id !== item.id);
      nextChecked = [updatedItem, ...nextChecked.filter((i) => i.id !== item.id)];
    } else {
      nextChecked = nextChecked.filter((i) => i.id !== item.id);
      nextActive = [...nextActive.filter((i) => i.id !== item.id), updatedItem].sort((a, b) =>
        a.displayName.localeCompare(b.displayName),
      );
    }

    const updatedList: ShoppingListDetailDto = {
      ...current,
      activeItems: nextActive,
      checkedItems: nextChecked,
    };
    this.activeList.set(updatedList);
    this.outbox.cacheListDetail(updatedList);

    // Optimistic pill count update
    this.lists.update((currLists) =>
      currLists.map((l) => {
        if (l.id !== activeId) return l;
        return {
          ...l,
          activeUncheckedCount: Math.max(0, l.activeUncheckedCount + (isChecked ? -1 : 1)),
          checkedCount: Math.max(0, l.checkedCount + (isChecked ? 1 : -1)),
        };
      }),
    );

    if (isChecked) {
      const snackRef = this.snackBar.open(`Checked off ${item.displayName}`, 'Undo', {
        duration: 5000,
      });
      this.activeCheckOffSnackRef = snackRef ?? null;
      this.activeCheckOffSnackItemId = item.id;

      if (snackRef?.onAction) {
        this.subscriptions.add(
          snackRef.onAction().subscribe(() => {
            const latestList = this.activeList();
            if (!latestList || latestList.id !== activeId) {
              return;
            }
            const checkedItem = latestList.checkedItems.find((i) => i.id === item.id);
            if (!checkedItem) {
              return;
            }
            this.toggleItemChecked(checkedItem, false);
          }),
        );
      }

      if (snackRef?.afterDismissed) {
        this.subscriptions.add(
          snackRef.afterDismissed().subscribe(() => {
            if (this.activeCheckOffSnackRef === snackRef) {
              this.activeCheckOffSnackRef = null;
              this.activeCheckOffSnackItemId = null;
            }
          }),
        );
      }
    } else if (this.activeCheckOffSnackItemId === item.id) {
      this.dismissCheckOffSnackBar();
    }

    this.dispatchSetItemChecked(activeId, item.id, isChecked, token, previousItem);
  }

  private dispatchSetItemChecked(
    listId: string,
    itemId: string,
    isChecked: boolean,
    token: number,
    previousItem: ShoppingListItemDto,
  ): void {
    if (this.inFlightCheckItemIds.has(itemId)) {
      this.queuedCheckToggles.set(itemId, {
        listId,
        isChecked,
        token,
        previousItem,
      });
      return;
    }

    this.inFlightCheckItemIds.add(itemId);

    this.shoppingService.setItemChecked(listId, itemId, isChecked).subscribe({
      next: (serverItem) => {
        this.inFlightCheckItemIds.delete(itemId);

        let effectiveToken = token;
        const queued = this.queuedCheckToggles.get(itemId);
        if (queued) {
          this.queuedCheckToggles.delete(itemId);
          if (queued.isChecked !== isChecked || queued.listId !== listId) {
            this.dispatchSetItemChecked(
              queued.listId,
              itemId,
              queued.isChecked,
              queued.token,
              queued.previousItem,
            );
            return;
          }
          effectiveToken = queued.token;
        }

        if (this.pendingCheckTokens.get(itemId) !== effectiveToken) {
          return;
        }

        this.pendingCheckTokens.delete(itemId);
        this.pendingCheckItemIds.delete(itemId);

        const refreshed = this.activeList();
        if (refreshed && refreshed.id === listId) {
          const nextDetail: ShoppingListDetailDto = isChecked
            ? {
                ...refreshed,
                checkedItems: refreshed.checkedItems.map((i) =>
                  i.id === serverItem.id ? serverItem : i,
                ),
              }
            : {
                ...refreshed,
                activeItems: refreshed.activeItems.map((i) =>
                  i.id === serverItem.id ? serverItem : i,
                ),
              };
          this.activeList.set(nextDetail);
          this.outbox.cacheListDetail(nextDetail);
        }
      },
      error: (err) => {
        this.inFlightCheckItemIds.delete(itemId);

        const queued = this.queuedCheckToggles.get(itemId);
        if (queued) {
          this.queuedCheckToggles.delete(itemId);
          this.dispatchSetItemChecked(
            queued.listId,
            itemId,
            queued.isChecked,
            queued.token,
            queued.previousItem,
          );
          return;
        }

        if (this.pendingCheckTokens.get(itemId) !== token) {
          return;
        }

        this.pendingCheckTokens.delete(itemId);
        this.pendingCheckItemIds.delete(itemId);

        // Preserve optimistic UI in dead zones by queuing into offline outbox!
        if (this.outbox.isOfflineOrNetworkError(err)) {
          this.outbox.enqueueSetChecked(listId, itemId, isChecked);
          this.isOfflineCacheMode.set(true);
          return;
        }

        // Only revert the single failed item (never clobber concurrent taps on other items)
        this.revertSingleItemCheck(listId, itemId, previousItem);

        if (this.activeCheckOffSnackItemId === itemId) {
          this.activeCheckOffSnackRef = null;
          this.activeCheckOffSnackItemId = null;
        }

        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to update item status',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  private revertSingleItemCheck(
    listId: string,
    itemId: string,
    previousItem: ShoppingListItemDto,
  ): void {
    const cur = this.activeList();
    if (!cur || cur.id !== listId) {
      return;
    }

    const activeWithout = cur.activeItems.filter((i) => i.id !== itemId);
    const checkedWithout = cur.checkedItems.filter((i) => i.id !== itemId);
    const restoredActive = previousItem.isChecked
      ? activeWithout
      : [...activeWithout, previousItem].sort((a, b) => a.displayName.localeCompare(b.displayName));
    const restoredChecked = previousItem.isChecked
      ? [previousItem, ...checkedWithout]
      : checkedWithout;

    this.activeList.set({
      ...cur,
      activeItems: restoredActive,
      checkedItems: restoredChecked,
    });

    this.lists.update((currLists) =>
      currLists.map((l) =>
        l.id === listId
          ? {
              ...l,
              activeUncheckedCount: restoredActive.length,
              checkedCount: restoredChecked.length,
            }
          : l,
      ),
    );
  }

  private dismissCheckOffSnackBar(): void {
    this.activeCheckOffSnackRef?.dismiss();
    this.activeCheckOffSnackRef = null;
    this.activeCheckOffSnackItemId = null;
  }

  deleteItem(item: ShoppingListItemDto): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    const activeId = current.id;
    const prevItem = { ...item };
    const nextDetail: ShoppingListDetailDto = {
      ...current,
      activeItems: current.activeItems.filter((i) => i.id !== item.id),
      checkedItems: current.checkedItems.filter((i) => i.id !== item.id),
    };
    this.activeList.set(nextDetail);
    this.outbox.cacheListDetail(nextDetail);

    this.shoppingService.deleteItem(activeId, item.id).subscribe({
      next: () => {
        this.refreshActiveList();
        this.snackBar.open(`Removed ${item.displayName}`, 'Close', { duration: 3000 });
      },
      error: (err) => {
        if (this.outbox.isOfflineOrNetworkError(err)) {
          this.outbox.enqueueDeleteItem(activeId, item.id);
          this.isOfflineCacheMode.set(true);
          return;
        }
        this.revertSingleItemCheck(activeId, item.id, prevItem);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to delete item',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  promotePantryStaple(item: ShoppingListItemDto): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    this.shoppingService.promotePantryStaple(current.id, item.id).subscribe({
      next: (promoted) => {
        this.refreshActiveList();
        this.snackBar.open(`Added ${promoted.displayName} to active list`, 'Close', {
          duration: 3000,
        });
      },
      error: (err) => {
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to promote staple',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  clearCheckedItems(): void {
    const current = this.activeList();
    if (!current || current.checkedItems.length === 0) {
      return;
    }

    this.shoppingService.clearCheckedItems(current.id).subscribe({
      next: (result: ClearCheckedItemsResultDto) => {
        this.refreshActiveList();
        this.snackBar.open(`Cleared ${result.removedCount} checked item(s)`, 'Close', {
          duration: 3000,
        });
      },
      error: (err) => {
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to clear checked items',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  openNewListDialog(): void {
    const ref = this.dialog.open(ShoppingListDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
    });

    ref.afterClosed().subscribe((res: ShoppingListDialogResult | undefined) => {
      if (!res) {
        return;
      }

      this.shoppingService
        .createShoppingList({
          name: res.name,
          isPinned: res.isPinned,
        })
        .subscribe({
          next: (created) => {
            this.snackBar.open(`Created list "${created.name}"`, 'Close', { duration: 3000 });
            this.loadLists(created.id);
          },
          error: (err) => {
            this.snackBar.open(
              err?.error?.detail || err?.error?.title || 'Failed to create list',
              'Close',
              { duration: 4000 },
            );
          },
        });
    });
  }

  openRenameListDialog(): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    const ref = this.dialog.open(ShoppingListDialogComponent, {
      data: {
        list: {
          id: current.id,
          name: current.name,
          isPinned: current.isPinned,
          isDefault: current.isDefault,
          activeUncheckedCount: current.activeItems.length,
          checkedCount: current.checkedItems.length,
          excludedPantryCount: current.excludedPantryItems.length,
          createdAt: current.createdAt,
          modifiedAt: current.modifiedAt,
        },
      },
      width: '440px',
      maxWidth: '95vw',
    });

    ref.afterClosed().subscribe((res: ShoppingListDialogResult | undefined) => {
      if (!res) {
        return;
      }

      this.shoppingService
        .updateShoppingList(current.id, {
          name: res.name,
          isPinned: res.isPinned,
        })
        .subscribe({
          next: (updated) => {
            this.snackBar.open(`Renamed to "${updated.name}"`, 'Close', { duration: 3000 });
            this.loadLists(updated.id);
          },
          error: (err) => {
            this.snackBar.open(
              err?.error?.detail || err?.error?.title || 'Failed to rename list',
              'Close',
              { duration: 4000 },
            );
          },
        });
    });
  }

  toggleListPinned(): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    const nextPinned = !current.isPinned;
    this.shoppingService
      .updateShoppingList(current.id, {
        name: current.name,
        isPinned: nextPinned,
      })
      .subscribe({
        next: (updated) => {
          this.snackBar.open(nextPinned ? 'Pinned list to top' : 'Unpinned list', 'Close', {
            duration: 3000,
          });
          this.loadLists(updated.id);
        },
        error: (err) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to update pin',
            'Close',
            { duration: 4000 },
          );
        },
      });
  }

  clearActiveList(): void {
    const current = this.activeList();
    const totalItems = this.totalItemsOnActiveList();
    if (!current || totalItems === 0) {
      return;
    }

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Clear Shopping List',
        message: `Clear all ${totalItems} item(s) from "${current.name}"? This removes active, checked-off, and excluded pantry items.`,
        confirmText: 'Clear Items',
        cancelText: 'Cancel',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }

      this.shoppingService.clearAllItems(current.id).subscribe({
        next: (result: ClearShoppingListResultDto) => {
          this.refreshActiveList();
          this.lists.update((currLists) =>
            currLists.map((l) =>
              l.id === current.id
                ? {
                    ...l,
                    activeUncheckedCount: 0,
                    checkedCount: 0,
                    excludedPantryCount: 0,
                  }
                : l,
            ),
          );
          this.snackBar.open(
            `Cleared ${result.removedCount} item(s) from "${current.name}"`,
            'Close',
            { duration: 3000 },
          );
        },
        error: (err) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to clear list',
            'Close',
            { duration: 4000 },
          );
        },
      });
    });
  }

  deleteActiveList(): void {
    const current = this.activeList();
    if (!current || current.isDefault) {
      return;
    }

    const ref = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Shopping List',
        message: `Are you sure you want to delete "${current.name}" and all of its items?`,
        confirmText: 'Delete',
        cancelText: 'Cancel',
        isDestructive: true,
      },
    });

    ref.afterClosed().subscribe((confirmed) => {
      if (!confirmed) {
        return;
      }

      this.shoppingService.deleteShoppingList(current.id).subscribe({
        next: () => {
          this.snackBar.open(`Deleted "${current.name}"`, 'Close', { duration: 3000 });
          this.loadLists(null);
        },
        error: (err) => {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to delete list',
            'Close',
            { duration: 4000 },
          );
        },
      });
    });
  }

  openGenerateDialog(): void {
    const current = this.activeList();
    const ref = this.dialog.open(GenerateShoppingListDialogComponent, {
      data: {
        targetShoppingListId: current?.id,
      },
      width: '680px',
      maxWidth: '95vw',
    });

    ref.afterClosed().subscribe((result) => {
      if (!result) {
        return;
      }

      this.snackBar.open(
        `Imported ${result.importedMealsCount} meal(s) into ${result.shoppingList.name}`,
        'Close',
        { duration: 3500 },
      );
      this.loadLists(result.shoppingList.id);
    });
  }

  private refreshActiveList(): void {
    const current = this.activeList();
    if (!current) {
      return;
    }

    this.shoppingService.getShoppingListById(current.id).subscribe({
      next: (detail) => {
        this.outbox.cacheListDetail(detail);
        this.activeList.set(this.outbox.applyPendingMutationsToDetail(detail));
      },
      error: (err) => {
        if (!this.outbox.isOfflineOrNetworkError(err)) {
          this.snackBar.open(
            err?.error?.detail || err?.error?.title || 'Failed to refresh list',
            'Close',
            { duration: 4000 },
          );
        }
      },
    });
  }

  private loadFrequentItems(): void {
    const obs = this.shoppingService.getFrequentItems?.(10);
    if (!obs) return;
    obs.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (items) => this.frequentItems.set(items ?? []),
      error: () => undefined,
    });
  }

  private prefetchListsForOffline(lists: ShoppingListSummaryDto[]): void {
    for (const summary of lists.slice(0, 6)) {
      if (this.prefetchedListIds.has(summary.id)) continue;
      this.prefetchedListIds.add(summary.id);
      this.shoppingService.getShoppingListById(summary.id).subscribe({
        next: (detail) => this.outbox.cacheListDetail(detail),
        error: () => this.prefetchedListIds.delete(summary.id),
      });
    }
  }

  private extractAutocompleteSearchTerm(raw: string): string {
    const parsed = parseIngredientLines(raw.trim());
    if (parsed.length === 1 && parsed[0].displayName) {
      return parsed[0].displayName.trim();
    }
    return raw.trim();
  }

  private buildQuickAddRequests(raw: string): CreateShoppingListItemRequest[] {
    const trimmed = raw.trim();
    if (!trimmed) return [];

    const selected = this.selectedQuickAddFood();
    const prepLeadRegex =
      /^(diced|minced|chopped|sliced|grated|shredded|crushed|peeled|seeded|halved|quartered|melted|softened|divided|optional|for\s+garnish|to\s+taste|freshly|roughly|finely|thinly|coarsely|room\s+temperature|at\s+room\s+temperature|drained|rinsed|cooked|uncooked|boneless|skinless|pitted|stemmed|trimmed|thawed)\b/i;

    let linesInput = trimmed;
    if (!trimmed.includes('\n') && trimmed.includes(',')) {
      const commaParts = trimmed
        .split(',')
        .map((p) => p.trim())
        .filter((p) => p.length > 0);
      if (commaParts.length >= 2 && commaParts.slice(1).every((p) => !prepLeadRegex.test(p))) {
        linesInput = commaParts.join('\n');
      }
    }

    const parsed = parseIngredientLines(linesInput);
    if (parsed.length === 0) {
      return [
        {
          displayName: trimmed,
          ...(selected?.id ? { foodItemId: selected.id } : {}),
          consolidateIfCompatible: true,
        },
      ];
    }

    return parsed.map((row) => {
      const matchesSelected =
        selected && row.displayName.trim().toLowerCase() === selected.name.trim().toLowerCase();
      return {
        displayName: row.displayName,
        ...(row.quantity != null ? { quantity: row.quantity } : {}),
        ...(row.maxQuantity != null ? { maxQuantity: row.maxQuantity } : {}),
        ...(row.unit != null ? { unit: row.unit } : {}),
        ...(row.customUnitName ? { customUnitName: row.customUnitName } : {}),
        ...(row.preparationNote ? { notes: row.preparationNote } : {}),
        ...(matchesSelected ? { foodItemId: selected.id } : {}),
        consolidateIfCompatible: true,
      };
    });
  }

  private applyAddedItemLocally(listId: string, item: ShoppingListItemDto): void {
    const cur = this.activeList();
    if (!cur || cur.id !== listId) return;
    const exists = cur.activeItems.some((i) => i.id === item.id);
    const nextActive = exists
      ? cur.activeItems.map((i) => (i.id === item.id ? item : i))
      : [...cur.activeItems, item];
    const nextDetail = { ...cur, activeItems: nextActive };
    this.activeList.set(nextDetail);
    this.outbox.cacheListDetail(nextDetail);
  }

  private applyOfflineAddedItemLocally(
    listId: string,
    tempId: string,
    req: CreateShoppingListItemRequest,
    fallbackCategory?: FoodCategory,
  ): void {
    const cur = this.activeList();
    if (!cur || cur.id !== listId) return;
    const now = new Date().toISOString();
    const tempItem: ShoppingListItemDto = {
      id: tempId,
      shoppingListId: listId,
      foodItemId: req.foodItemId ?? null,
      displayName: req.displayName,
      quantity: req.quantity ?? null,
      maxQuantity: req.maxQuantity ?? null,
      unit: req.unit ?? null,
      customUnitName: req.customUnitName ?? null,
      unitLabel: req.unit ?? '',
      formattedAmount: req.quantity != null ? `${req.quantity}` : '',
      dimension: 'Unspecified',
      notes: req.notes ?? null,
      isPantryStapleExcluded: false,
      isChecked: false,
      checkedAt: null,
      checkedByUserId: null,
      checkedByDisplayName: null,
      sortOrder: cur.activeItems.length,
      sources: [],
      createdAt: now,
      modifiedAt: now,
      category: req.categoryOverride ?? fallbackCategory ?? 'Other',
      categoryOverride: req.categoryOverride ?? null,
    };
    const nextDetail = { ...cur, activeItems: [...cur.activeItems, tempItem] };
    this.activeList.set(nextDetail);
    this.outbox.cacheListDetail(nextDetail);
    this.lists.update((curr) =>
      curr.map((l) =>
        l.id === listId ? { ...l, activeUncheckedCount: l.activeUncheckedCount + 1 } : l,
      ),
    );
  }

  private reconcileActiveListWithPendingToggles(incoming: ShoppingListDetailDto): void {
    if (this.pendingCheckItemIds.size === 0) {
      this.activeList.set(incoming);
      return;
    }

    const allItems = [...incoming.activeItems, ...incoming.checkedItems];
    const reconciledActive: ShoppingListItemDto[] = [];
    const reconciledChecked: ShoppingListItemDto[] = [];

    for (const item of allItems) {
      const pendingChecked = this.pendingCheckItemIds.get(item.id);
      const isChecked = pendingChecked !== undefined ? pendingChecked : item.isChecked;
      if (isChecked) {
        reconciledChecked.push({ ...item, isChecked: true });
      } else {
        reconciledActive.push({ ...item, isChecked: false });
      }
    }

    this.activeList.set({
      ...incoming,
      activeItems: reconciledActive,
      checkedItems: reconciledChecked,
    });
  }
}

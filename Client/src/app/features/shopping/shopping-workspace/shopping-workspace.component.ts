import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatChipsModule } from '@angular/material/chips';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar, MatSnackBarRef, TextOnlySnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import { FOOD_CATEGORY_OPTIONS, FoodCategory } from '../../../core/models/food-catalog.models';
import {
  ClearCheckedItemsResultDto,
  ClearShoppingListResultDto,
  CreateShoppingListItemRequest,
  ShoppingListDetailDto,
  ShoppingListItemDto,
  ShoppingListSummaryDto,
} from '../../../core/models/shopping.models';
import { ShoppingRealtimeService } from '../../../core/services/shopping/shopping-realtime.service';
import { ShoppingService } from '../../../core/services/shopping/shopping.service';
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
    MatButtonModule,
    MatIconModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatMenuModule,
    MatChipsModule,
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
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  private readonly subscriptions = new Subscription();
  private readonly pendingCheckItemIds = new Map<string, boolean>();
  private readonly pendingCheckTokens = new Map<string, number>();
  private readonly inFlightCheckItemIds = new Set<string>();
  private readonly queuedCheckToggles = new Map<
    string,
    {
      listId: string;
      isChecked: boolean;
      token: number;
      rollbackState: {
        activeList: ShoppingListDetailDto;
        lists: ShoppingListSummaryDto[];
      };
    }
  >();
  private nextCheckToken = 0;
  private activeCheckOffSnackRef: MatSnackBarRef<TextOnlySnackBar> | null = null;
  private activeCheckOffSnackItemId: string | null = null;

  protected readonly lists = signal<ShoppingListSummaryDto[]>([]);
  protected readonly activeList = signal<ShoppingListDetailDto | null>(null);
  protected readonly isLoading = signal<boolean>(true);
  protected readonly isAddingItem = signal<boolean>(false);
  protected readonly pantryDrawerExpanded = signal<boolean>(false);
  protected readonly checkedSectionExpanded = signal<boolean>(true);
  protected readonly syncState = this.shoppingRealtime.syncState;

  protected readonly quickAddName = signal<string>('');

  protected readonly totalItemsOnActiveList = computed<number>(() => {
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
    void this.shoppingRealtime.disconnect();
  }

  reconnectRealtime(): void {
    void this.shoppingRealtime.connect();
  }

  loadLists(preferredListId?: string | null): void {
    this.isLoading.set(true);
    this.shoppingService.getShoppingLists().subscribe({
      next: (lists) => {
        this.lists.set(lists);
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
        this.activeList.set(detail);
        this.isLoading.set(false);
      },
      error: (err) => {
        this.isLoading.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to load shopping list',
          'Close',
          { duration: 4000 },
        );
      },
    });
  }

  onQuickAddSubmit(): void {
    const raw = this.quickAddName().trim();
    const current = this.activeList();
    if (!raw || !current || this.isAddingItem()) {
      return;
    }

    this.isAddingItem.set(true);
    const request: CreateShoppingListItemRequest = {
      displayName: raw,
      consolidateIfCompatible: true,
    };

    this.shoppingService.addItem(current.id, request).subscribe({
      next: () => {
        this.quickAddName.set('');
        this.isAddingItem.set(false);
        this.refreshActiveList();
      },
      error: (err) => {
        this.isAddingItem.set(false);
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to add item',
          'Close',
          { duration: 4000 },
        );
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
    const previousState = { ...current };
    const previousLists = [...this.lists()];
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

    this.activeList.set({
      ...current,
      activeItems: nextActive,
      checkedItems: nextChecked,
    });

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

    this.dispatchSetItemChecked(activeId, item.id, isChecked, token, {
      activeList: previousState,
      lists: previousLists,
    });
  }

  private dispatchSetItemChecked(
    listId: string,
    itemId: string,
    isChecked: boolean,
    token: number,
    rollbackState: {
      activeList: ShoppingListDetailDto;
      lists: ShoppingListSummaryDto[];
    },
  ): void {
    if (this.inFlightCheckItemIds.has(itemId)) {
      this.queuedCheckToggles.set(itemId, {
        listId,
        isChecked,
        token,
        rollbackState,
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
              queued.rollbackState,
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
          if (isChecked) {
            this.activeList.set({
              ...refreshed,
              checkedItems: refreshed.checkedItems.map((i) =>
                i.id === serverItem.id ? serverItem : i,
              ),
            });
          } else {
            this.activeList.set({
              ...refreshed,
              activeItems: refreshed.activeItems.map((i) =>
                i.id === serverItem.id ? serverItem : i,
              ),
            });
          }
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
            queued.rollbackState,
          );
          return;
        }

        if (this.pendingCheckTokens.get(itemId) !== token) {
          return;
        }

        this.pendingCheckTokens.delete(itemId);
        this.pendingCheckItemIds.delete(itemId);

        if (this.activeList()?.id === listId) {
          this.activeList.set(rollbackState.activeList);
        }
        this.lists.set(rollbackState.lists);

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

    this.shoppingService.deleteItem(current.id, item.id).subscribe({
      next: () => {
        this.refreshActiveList();
        this.snackBar.open(`Removed ${item.displayName}`, 'Close', { duration: 3000 });
      },
      error: (err) => {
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
        this.activeList.set(detail);
      },
      error: (err) => {
        this.snackBar.open(
          err?.error?.detail || err?.error?.title || 'Failed to refresh list',
          'Close',
          { duration: 4000 },
        );
      },
    });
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

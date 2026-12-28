import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Service, computed, inject, signal } from '@angular/core';
import { Subject, firstValueFrom } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import {
  CreateShoppingListItemRequest,
  ShoppingListDetailDto,
  ShoppingListItemDto,
  ShoppingListSummaryDto,
} from '../../models/shopping.models';
import { ShoppingService } from './shopping.service';

export type ShoppingOfflineMutation =
  | {
      id: string;
      kind: 'setChecked';
      listId: string;
      itemId: string;
      isChecked: boolean;
      queuedAt: string;
    }
  | {
      id: string;
      kind: 'addItem';
      listId: string;
      tempItemId: string;
      request: CreateShoppingListItemRequest;
      queuedAt: string;
    }
  | {
      id: string;
      kind: 'deleteItem';
      listId: string;
      itemId: string;
      queuedAt: string;
    };

export interface ShoppingOutboxFlushResult {
  flushedCount: number;
  remainingCount: number;
  stoppedOffline: boolean;
  droppedErrors: number;
}

const OUTBOX_STORAGE_KEY = `${APP_STORAGE_PREFIX}:shopping-outbox`;
const LISTS_CACHE_STORAGE_KEY = `${APP_STORAGE_PREFIX}:shopping-lists-cache`;
const DETAIL_CACHE_STORAGE_PREFIX = `${APP_STORAGE_PREFIX}:shopping-detail-cache:`;

@Service()
export class ShoppingOfflineOutboxService {
  private readonly destroyRef = inject(DestroyRef);
  private readonly _queue = signal<ShoppingOfflineMutation[]>(this.readQueue());
  private readonly _isFlushing = signal<boolean>(false);
  private flushInFlight: Promise<ShoppingOutboxFlushResult> | null = null;

  readonly queue = this._queue.asReadonly();
  readonly pendingCount = computed(() => this._queue().length);
  readonly isFlushing = this._isFlushing.asReadonly();
  readonly onlineRecovered$ = new Subject<void>();

  private readonly handleOnline = (): void => {
    this.onlineRecovered$.next();
  };

  constructor() {
    if (typeof window !== 'undefined' && typeof window.addEventListener === 'function') {
      window.addEventListener('online', this.handleOnline);
    }

    this.destroyRef.onDestroy(() => {
      if (typeof window !== 'undefined' && typeof window.removeEventListener === 'function') {
        window.removeEventListener('online', this.handleOnline);
      }
      this.onlineRecovered$.complete();
    });
  }

  isOfflineOrNetworkError(error: unknown): boolean {
    if (typeof navigator !== 'undefined' && navigator.onLine === false) {
      return true;
    }
    if (error instanceof HttpErrorResponse) {
      return (
        error.status === 0 || error.status === 502 || error.status === 503 || error.status === 504
      );
    }
    if (error && typeof error === 'object' && 'status' in error) {
      const status = Number((error as { status?: unknown }).status);
      return status === 0 || status === 502 || status === 503 || status === 504;
    }
    return false;
  }

  enqueueSetChecked(listId: string, itemId: string, isChecked: boolean): void {
    const queuedAt = new Date().toISOString();
    this._queue.update((curr) => {
      const filtered = curr.filter(
        (m) => !(m.kind === 'setChecked' && m.listId === listId && m.itemId === itemId),
      );
      return [
        ...filtered,
        {
          id: this.nextId(),
          kind: 'setChecked',
          listId,
          itemId,
          isChecked,
          queuedAt,
        },
      ];
    });
    this.writeQueue();
  }

  enqueueAddItem(listId: string, tempItemId: string, request: CreateShoppingListItemRequest): void {
    const queuedAt = new Date().toISOString();
    this._queue.update((curr) => [
      ...curr,
      {
        id: this.nextId(),
        kind: 'addItem',
        listId,
        tempItemId,
        request,
        queuedAt,
      },
    ]);
    this.writeQueue();
  }

  enqueueDeleteItem(listId: string, itemId: string): void {
    const queuedAt = new Date().toISOString();
    this._queue.update((curr) => {
      const hadUnsyncedAdd = curr.some(
        (m) => m.kind === 'addItem' && m.listId === listId && m.tempItemId === itemId,
      );
      const withoutPendingForItem = curr.filter(
        (m) =>
          !(
            m.listId === listId &&
            ((m.kind === 'addItem' && m.tempItemId === itemId) ||
              ((m.kind === 'setChecked' || m.kind === 'deleteItem') && m.itemId === itemId))
          ),
      );
      if (hadUnsyncedAdd) {
        return withoutPendingForItem;
      }
      return [
        ...withoutPendingForItem,
        {
          id: this.nextId(),
          kind: 'deleteItem',
          listId,
          itemId,
          queuedAt,
        },
      ];
    });
    this.writeQueue();
  }

  async flush(shoppingService: ShoppingService): Promise<ShoppingOutboxFlushResult> {
    if (this.flushInFlight) {
      return this.flushInFlight;
    }

    const work = this.executeFlush(shoppingService);
    this.flushInFlight = work;
    try {
      return await work;
    } finally {
      this.flushInFlight = null;
    }
  }

  private async executeFlush(shoppingService: ShoppingService): Promise<ShoppingOutboxFlushResult> {
    if (this._queue().length === 0) {
      return { flushedCount: 0, remainingCount: 0, stoppedOffline: false, droppedErrors: 0 };
    }

    this._isFlushing.set(true);
    let flushedCount = 0;
    let droppedErrors = 0;
    let stoppedOffline = false;

    try {
      while (this._queue().length > 0) {
        const next = this._queue()[0];
        try {
          if (next.kind === 'addItem') {
            const created = await firstValueFrom(
              shoppingService.addItem(next.listId, next.request),
            );
            this._queue.update((curr) =>
              curr.slice(1).map((m) => {
                if (
                  m.listId === next.listId &&
                  m.kind !== 'addItem' &&
                  m.itemId === next.tempItemId
                ) {
                  return { ...m, itemId: created.id };
                }
                return m;
              }),
            );
          } else if (next.kind === 'setChecked') {
            await firstValueFrom(
              shoppingService.setItemChecked(next.listId, next.itemId, next.isChecked),
            );
            this._queue.update((curr) => curr.slice(1));
          } else if (next.kind === 'deleteItem') {
            await firstValueFrom(shoppingService.deleteItem(next.listId, next.itemId));
            this._queue.update((curr) => curr.slice(1));
          }
          flushedCount++;
          this.writeQueue();
        } catch (err) {
          if (this.isOfflineOrNetworkError(err)) {
            stoppedOffline = true;
            break;
          }

          // Drop stale 404 or permanent 4xx mutations so remaining queued actions can proceed
          this._queue.update((curr) => curr.slice(1));
          this.writeQueue();
          droppedErrors++;
        }
      }
    } finally {
      this._isFlushing.set(false);
    }

    return {
      flushedCount,
      remainingCount: this._queue().length,
      stoppedOffline,
      droppedErrors,
    };
  }

  cacheListsSummary(lists: ShoppingListSummaryDto[]): void {
    try {
      localStorage.setItem(LISTS_CACHE_STORAGE_KEY, JSON.stringify(lists));
    } catch {
      // Best-effort cache
    }
  }

  readCachedListsSummary(): ShoppingListSummaryDto[] | null {
    try {
      const raw = localStorage.getItem(LISTS_CACHE_STORAGE_KEY);
      if (!raw) return null;
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) ? (parsed as ShoppingListSummaryDto[]) : null;
    } catch {
      return null;
    }
  }

  cacheListDetail(detail: ShoppingListDetailDto): void {
    try {
      localStorage.setItem(`${DETAIL_CACHE_STORAGE_PREFIX}${detail.id}`, JSON.stringify(detail));
    } catch {
      // Best-effort cache
    }
  }

  readCachedListDetail(listId: string): ShoppingListDetailDto | null {
    try {
      const raw = localStorage.getItem(`${DETAIL_CACHE_STORAGE_PREFIX}${listId}`);
      if (!raw) return null;
      return JSON.parse(raw) as ShoppingListDetailDto;
    } catch {
      return null;
    }
  }

  applyPendingMutationsToDetail(detail: ShoppingListDetailDto): ShoppingListDetailDto {
    const mutations = this._queue().filter((m) => m.listId === detail.id);
    if (mutations.length === 0) {
      return detail;
    }

    let activeItems = [...detail.activeItems];
    let checkedItems = [...detail.checkedItems];

    for (const mut of mutations) {
      if (mut.kind === 'addItem') {
        if (
          !activeItems.some((i) => i.id === mut.tempItemId) &&
          !checkedItems.some((i) => i.id === mut.tempItemId)
        ) {
          const tempItem: ShoppingListItemDto = {
            id: mut.tempItemId,
            shoppingListId: detail.id,
            foodItemId: mut.request.foodItemId ?? null,
            displayName: mut.request.displayName,
            quantity: mut.request.quantity ?? null,
            maxQuantity: mut.request.maxQuantity ?? null,
            unit: mut.request.unit ?? null,
            customUnitName: mut.request.customUnitName ?? null,
            unitLabel: mut.request.unit ?? '',
            formattedAmount: mut.request.quantity != null ? `${mut.request.quantity}` : '',
            dimension: 'Unspecified',
            notes: mut.request.notes ?? null,
            isPantryStapleExcluded: false,
            isChecked: false,
            checkedAt: null,
            checkedByUserId: null,
            checkedByDisplayName: null,
            sortOrder: activeItems.length,
            sources: [],
            createdAt: mut.queuedAt,
            modifiedAt: mut.queuedAt,
            category: mut.request.categoryOverride ?? 'Other',
            categoryOverride: mut.request.categoryOverride ?? null,
          };
          activeItems = [...activeItems, tempItem];
        }
      } else if (mut.kind === 'setChecked') {
        const existing =
          activeItems.find((i) => i.id === mut.itemId) ??
          checkedItems.find((i) => i.id === mut.itemId);
        if (existing) {
          const updated: ShoppingListItemDto = {
            ...existing,
            isChecked: mut.isChecked,
            checkedAt: mut.isChecked ? mut.queuedAt : null,
          };
          if (mut.isChecked) {
            activeItems = activeItems.filter((i) => i.id !== mut.itemId);
            checkedItems = [updated, ...checkedItems.filter((i) => i.id !== mut.itemId)];
          } else {
            checkedItems = checkedItems.filter((i) => i.id !== mut.itemId);
            activeItems = [...activeItems.filter((i) => i.id !== mut.itemId), updated];
          }
        }
      } else if (mut.kind === 'deleteItem') {
        activeItems = activeItems.filter((i) => i.id !== mut.itemId);
        checkedItems = checkedItems.filter((i) => i.id !== mut.itemId);
      }
    }

    return {
      ...detail,
      activeItems,
      checkedItems,
    };
  }

  clearQueue(): void {
    this._queue.set([]);
    this.writeQueue();
  }

  private nextId(): string {
    if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
      return crypto.randomUUID();
    }
    return `mut-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
  }

  private readQueue(): ShoppingOfflineMutation[] {
    try {
      const raw = localStorage.getItem(OUTBOX_STORAGE_KEY);
      if (!raw) return [];
      const parsed = JSON.parse(raw);
      return Array.isArray(parsed) ? (parsed as ShoppingOfflineMutation[]) : [];
    } catch {
      return [];
    }
  }

  private writeQueue(): void {
    try {
      if (this._queue().length === 0) {
        localStorage.removeItem(OUTBOX_STORAGE_KEY);
      } else {
        localStorage.setItem(OUTBOX_STORAGE_KEY, JSON.stringify(this._queue()));
      }
    } catch {
      // Ignore storage quota errors
    }
  }
}

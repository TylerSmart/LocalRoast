import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { of, throwError } from 'rxjs';
import { APP_STORAGE_PREFIX } from '../../../app.branding';
import { ShoppingListDetailDto, ShoppingListItemDto } from '../../models/shopping.models';
import { ShoppingService } from './shopping.service';
import { ShoppingOfflineOutboxService } from './shopping-offline-outbox.service';

const OUTBOX_STORAGE_KEY = `${APP_STORAGE_PREFIX}:shopping-outbox`;
const LISTS_CACHE_STORAGE_KEY = `${APP_STORAGE_PREFIX}:shopping-lists-cache`;
const DETAIL_CACHE_STORAGE_PREFIX = `${APP_STORAGE_PREFIX}:shopping-detail-cache:`;

describe('ShoppingOfflineOutboxService', () => {
  let service: ShoppingOfflineOutboxService;

  const baseItem = (overrides: Partial<ShoppingListItemDto> = {}): ShoppingListItemDto => ({
    id: 'item-1',
    shoppingListId: 'list-1',
    displayName: 'Avocados',
    unitLabel: '',
    formattedAmount: '2',
    dimension: 'Discrete',
    isPantryStapleExcluded: false,
    isChecked: false,
    sortOrder: 0,
    sources: [],
    createdAt: '2026-12-01T00:00:00Z',
    modifiedAt: '2026-12-01T00:00:00Z',
    ...overrides,
  });

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [ShoppingOfflineOutboxService],
    });
    service = TestBed.inject(ShoppingOfflineOutboxService);
  });

  afterEach(() => {
    service.clearQueue();
    localStorage.clear();
    vi.restoreAllMocks();
  });

  it('coalesces repeated setChecked mutations for the same item', () => {
    service.enqueueSetChecked('list-1', 'item-1', true);
    service.enqueueSetChecked('list-1', 'item-1', false);

    expect(service.pendingCount()).toBe(1);
    expect(service.queue()[0]).toMatchObject({
      kind: 'setChecked',
      listId: 'list-1',
      itemId: 'item-1',
      isChecked: false,
    });
  });

  it('rewrites tempItemId to server ID when flushing addItem followed by setChecked', async () => {
    service.enqueueAddItem('list-1', 'temp-1', { displayName: 'Oat Milk' });
    service.enqueueSetChecked('list-1', 'temp-1', true);
    expect(service.pendingCount()).toBe(2);

    const mockShoppingService = {
      addItem: vi.fn().mockReturnValue(of(baseItem({ id: 'server-99', displayName: 'Oat Milk' }))),
      setItemChecked: vi
        .fn()
        .mockReturnValue(
          of(baseItem({ id: 'server-99', displayName: 'Oat Milk', isChecked: true })),
        ),
      deleteItem: vi.fn(),
    } as unknown as ShoppingService;

    const result = await service.flush(mockShoppingService);

    expect(result).toEqual({
      flushedCount: 2,
      remainingCount: 0,
      stoppedOffline: false,
      droppedErrors: 0,
    });
    expect(mockShoppingService.addItem).toHaveBeenCalledWith('list-1', { displayName: 'Oat Milk' });
    expect(mockShoppingService.setItemChecked).toHaveBeenCalledWith('list-1', 'server-99', true);
    expect(service.pendingCount()).toBe(0);
  });

  it('drops unsynced addItem locally when deleted before sync', () => {
    service.enqueueAddItem('list-1', 'temp-2', { displayName: 'Cilantro' });
    service.enqueueSetChecked('list-1', 'temp-2', true);
    service.enqueueDeleteItem('list-1', 'temp-2');

    expect(service.pendingCount()).toBe(0);
  });

  it('stops flushing cleanly when network stays offline', async () => {
    service.enqueueSetChecked('list-1', 'item-1', true);

    const mockShoppingService = {
      setItemChecked: vi
        .fn()
        .mockReturnValue(
          throwError(() => new HttpErrorResponse({ status: 0, statusText: 'Offline' })),
        ),
    } as unknown as ShoppingService;

    const result = await service.flush(mockShoppingService);

    expect(result.stoppedOffline).toBe(true);
    expect(result.flushedCount).toBe(0);
    expect(result.remainingCount).toBe(1);
    expect(localStorage.getItem(OUTBOX_STORAGE_KEY)).toBeTruthy();
  });

  it('caches and hydrates lists and overlays pending offline mutations', () => {
    const detail: ShoppingListDetailDto = {
      id: 'list-1',
      name: 'Groceries',
      isPinned: true,
      activeItems: [baseItem({ id: 'item-1', displayName: 'Apples' })],
      checkedItems: [],
      excludedPantryItems: [],
      createdAt: '2026-12-01T00:00:00Z',
      modifiedAt: '2026-12-01T00:00:00Z',
    };

    service.cacheListsSummary([
      {
        id: 'list-1',
        name: 'Groceries',
        isPinned: true,
        activeUncheckedCount: 1,
        checkedCount: 0,
        excludedPantryCount: 0,
        createdAt: '2026-12-01T00:00:00Z',
        modifiedAt: '2026-12-01T00:00:00Z',
      },
    ]);
    service.cacheListDetail(detail);

    expect(localStorage.getItem(LISTS_CACHE_STORAGE_KEY)).toBeTruthy();
    expect(localStorage.getItem(`${DETAIL_CACHE_STORAGE_PREFIX}list-1`)).toBeTruthy();

    service.enqueueAddItem('list-1', 'temp-3', { displayName: 'Bananas' });
    service.enqueueSetChecked('list-1', 'item-1', true);

    const hydrated = service.applyPendingMutationsToDetail(service.readCachedListDetail('list-1')!);
    expect(hydrated.activeItems.map((i) => i.displayName)).toEqual(['Bananas']);
    expect(hydrated.checkedItems.map((i) => i.displayName)).toEqual(['Apples']);
  });
});

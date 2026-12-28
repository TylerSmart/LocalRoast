import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { of } from 'rxjs';
import {
  FoodCatalogDuplicateCandidateDto,
  FoodCatalogHygieneSummaryDto,
} from '../../../core/models/food-catalog.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import { FoodCatalogCleanupDialogComponent } from './food-catalog-cleanup-dialog.component';

describe('FoodCatalogCleanupDialogComponent', () => {
  let component: FoodCatalogCleanupDialogComponent;
  let fixture: ComponentFixture<FoodCatalogCleanupDialogComponent>;

  const summary: FoodCatalogHygieneSummaryDto = {
    totalCount: 100,
    unusedOrphanCount: 3,
    singleUseCount: 25,
    suspectedDuplicateCount: 1,
    stapleSplitCount: 1,
    aliasCount: 4,
  };

  const duplicate: FoodCatalogDuplicateCandidateDto = {
    suggestedTarget: {
      id: 'f-butter',
      name: 'Unsalted Butter',
      isPantryStaple: false,
      aliases: [],
      referencedRecipeCount: 20,
      createdAt: '2026-01-01T00:00:00Z',
      modifiedAt: '2026-01-01T00:00:00Z',
      category: 'DairyAndEggs',
    },
    candidateSource: {
      id: 'f-butter-2',
      name: 'Butter',
      isPantryStaple: true,
      aliases: [],
      referencedRecipeCount: 5,
      createdAt: '2026-01-01T00:00:00Z',
      modifiedAt: '2026-01-01T00:00:00Z',
      category: 'DairyAndEggs',
    },
    similarityScore: 0.93,
    reason: 'Shared base ingredient · Staple mismatch',
    isStapleSplit: true,
    isCategorySplit: false,
  };

  const mockCatalogService = {
    getHygieneSummary: vi.fn().mockReturnValue(of(summary)),
    getDuplicateCandidates: vi.fn().mockReturnValue(of([duplicate])),
    mergeFoodItems: vi.fn().mockReturnValue(
      of({
        targetFoodItem: duplicate.suggestedTarget,
        mergedSourceCount: 1,
        repointedRecipeIngredientCount: 5,
        repointedShoppingListItemCount: 0,
        consolidatedShoppingListItemCount: 0,
        addedAliases: ['Butter'],
      }),
    ),
    bulkUpdateFoodItems: vi.fn().mockReturnValue(of({ updatedCount: 2 })),
    purgeUnusedFoodItems: vi.fn().mockReturnValue(
      of({
        deletedCount: 3,
        unlinkedRecipeCount: 0,
        unlinkedIngredientCount: 0,
        unlinkedShoppingListItemCount: 0,
      }),
    ),
  };

  const mockDialogRef = { close: vi.fn() };
  const mockDialog = {
    open: vi.fn().mockReturnValue({ afterClosed: () => of(true) }),
  };
  const mockSnackBar = { open: vi.fn() };

  beforeEach(async () => {
    vi.clearAllMocks();

    await TestBed.configureTestingModule({
      imports: [FoodCatalogCleanupDialogComponent],
      providers: [
        { provide: FoodCatalogService, useValue: mockCatalogService },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: MatDialog, useValue: mockDialog },
        { provide: MatSnackBar, useValue: mockSnackBar },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(FoodCatalogCleanupDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads summary and duplicate candidates and supports align staple and purge', () => {
    expect(component.summary()?.unusedOrphanCount).toBe(3);
    expect(component.duplicates().length).toBe(1);

    component.alignStapleFlag(duplicate);
    expect(mockCatalogService.bulkUpdateFoodItems).toHaveBeenCalledWith({
      foodItemIds: ['f-butter', 'f-butter-2'],
      isPantryStaple: true,
    });
    expect(component.hasMutated()).toBe(true);

    component.purgeUnusedOrphans();
    expect(mockCatalogService.purgeUnusedFoodItems).toHaveBeenCalled();
  });
});

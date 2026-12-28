import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { of } from 'rxjs';
import {
  ShoppingListDetailDto,
  ShoppingListGenerationPreviewDto,
  ShoppingListGenerationResultDto,
  ShoppingListSummaryDto,
} from '../../../core/models/shopping.models';
import { ShoppingService } from '../../../core/services/shopping/shopping.service';
import {
  GenerateShoppingListDialogComponent,
  GenerateShoppingListDialogData,
  NEW_SHOPPING_LIST_ID,
} from './generate-shopping-list-dialog.component';

describe('GenerateShoppingListDialogComponent', () => {
  let component: GenerateShoppingListDialogComponent;
  let fixture: ComponentFixture<GenerateShoppingListDialogComponent>;

  const mockShoppingService = {
    getShoppingLists: vi.fn(),
    previewGenerateFromMealPlan: vi.fn(),
    previewGenerateFromNewList: vi.fn(),
    generateFromMealPlan: vi.fn(),
    createAndGenerateFromMealPlan: vi.fn(),
  };

  const mockDialogRef = {
    close: vi.fn(),
  };

  const dialogData: GenerateShoppingListDialogData = {
    targetShoppingListId: 'list-1',
    startDate: '2026-11-02',
    endDate: '2026-11-08',
  };

  const mockLists: ShoppingListSummaryDto[] = [
    {
      id: 'list-1',
      name: 'Shopping List',
      isPinned: true,
      isDefault: true,
      activeUncheckedCount: 0,
      checkedCount: 0,
      excludedPantryCount: 0,
      createdAt: '2026-11-02T00:00:00Z',
      modifiedAt: '2026-11-02T00:00:00Z',
    },
  ];

  const mockPreview: ShoppingListGenerationPreviewDto = {
    startDate: '2026-11-02',
    endDate: '2026-11-08',
    eligibleMealsCount: 3,
    newMealsToImportCount: 3,
    ignoredLeftoversCount: 1,
    ignoredNotesCount: 0,
    alreadyImportedMeals: [],
    activeCandidateItems: [
      {
        foodItemId: null,
        displayName: 'Garlic',
        isPantryStaple: false,
        quantity: 4,
        maxQuantity: null,
        unit: 'Clove',
        customUnitName: null,
        unitLabel: 'cloves',
        formattedAmount: '4',
        dimension: 'Discrete',
        notes: null,
        sourceLabels: ['Mon: Tacos'],
      },
    ],
    excludedPantryCandidateItems: [],
  };

  beforeEach(async () => {
    mockShoppingService.getShoppingLists.mockReset().mockReturnValue(of(mockLists));
    mockShoppingService.previewGenerateFromMealPlan.mockReset().mockReturnValue(of(mockPreview));
    mockShoppingService.previewGenerateFromNewList.mockReset().mockReturnValue(of(mockPreview));
    mockShoppingService.generateFromMealPlan.mockReset();
    mockShoppingService.createAndGenerateFromMealPlan.mockReset();
    mockDialogRef.close.mockReset();

    await TestBed.configureTestingModule({
      imports: [GenerateShoppingListDialogComponent],
      providers: [
        provideAnimationsAsync(),
        { provide: MAT_DIALOG_DATA, useValue: dialogData },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: ShoppingService, useValue: mockShoppingService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(GenerateShoppingListDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads lists and preview on init', () => {
    expect(component).toBeTruthy();
    expect(mockShoppingService.getShoppingLists).toHaveBeenCalled();
    expect(mockShoppingService.previewGenerateFromMealPlan).toHaveBeenCalled();
    expect(component.preview()).toEqual(mockPreview);
  });

  it('submits generation request and closes dialog', () => {
    const mockDetail: ShoppingListDetailDto = {
      id: 'list-1',
      name: 'Weekly Groceries',
      isPinned: true,
      activeItems: [],
      checkedItems: [],
      excludedPantryItems: [],
      createdAt: '2026-11-02T00:00:00Z',
      modifiedAt: '2026-11-02T00:00:00Z',
    };
    const mockResult: ShoppingListGenerationResultDto = {
      shoppingList: mockDetail,
      importedMealsCount: 3,
      skippedDuplicateMealsCount: 0,
      ignoredLeftoversCount: 1,
      ignoredNotesCount: 0,
      activeItemsAffectedCount: 1,
      excludedPantryItemsCount: 0,
    };

    mockShoppingService.generateFromMealPlan.mockReturnValue(of(mockResult));

    component.onSubmit();

    expect(mockShoppingService.generateFromMealPlan).toHaveBeenCalledWith(
      'list-1',
      expect.objectContaining({
        startDate: '2026-11-02',
        endDate: '2026-11-08',
      }),
    );
    expect(mockDialogRef.close).toHaveBeenCalledWith(mockResult);
  });

  it('pre-selects the default list when targetShoppingListId is omitted and supports switching to create new weekly list inline', async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [GenerateShoppingListDialogComponent],
      providers: [
        provideAnimationsAsync(),
        {
          provide: MAT_DIALOG_DATA,
          useValue: { startDate: '2026-11-02', endDate: '2026-11-08' },
        },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: ShoppingService, useValue: mockShoppingService },
      ],
    }).compileComponents();

    const weekFixture = TestBed.createComponent(GenerateShoppingListDialogComponent);
    const weekComponent = weekFixture.componentInstance;
    weekFixture.detectChanges();

    expect(weekComponent.form.controls.targetShoppingListId.value).toBe('list-1');
    expect(weekComponent.isCreatingNewList()).toBe(false);
    expect(mockShoppingService.previewGenerateFromMealPlan).toHaveBeenCalled();

    weekComponent.form.controls.targetShoppingListId.setValue(NEW_SHOPPING_LIST_ID);
    weekFixture.detectChanges();

    expect(weekComponent.isCreatingNewList()).toBe(true);
    expect(weekComponent.form.controls.newListName.value).toContain('Week of');
    expect(mockShoppingService.previewGenerateFromNewList).toHaveBeenCalled();

    const createdResult: ShoppingListGenerationResultDto = {
      shoppingList: {
        id: 'list-new',
        name: weekComponent.form.controls.newListName.value,
        isPinned: false,
        activeItems: [],
        checkedItems: [],
        excludedPantryItems: [],
        createdAt: '2026-11-02T00:00:00Z',
        modifiedAt: '2026-11-02T00:00:00Z',
      },
      importedMealsCount: 3,
      skippedDuplicateMealsCount: 0,
      ignoredLeftoversCount: 0,
      ignoredNotesCount: 0,
      activeItemsAffectedCount: 1,
      excludedPantryItemsCount: 0,
    };
    mockShoppingService.createAndGenerateFromMealPlan.mockReturnValue(of(createdResult));

    weekComponent.onSubmit();

    expect(mockShoppingService.createAndGenerateFromMealPlan).toHaveBeenCalledWith(
      expect.objectContaining({
        name: weekComponent.form.controls.newListName.value,
        isPinned: false,
        generation: expect.objectContaining({
          startDate: '2026-11-02',
          endDate: '2026-11-08',
        }),
      }),
    );
    expect(mockDialogRef.close).toHaveBeenCalledWith(createdResult);
  });

  it('renders dynamic weekday names in start and end date labels and falls back when cleared', () => {
    const compiled = fixture.nativeElement as HTMLElement;
    const startLabel = () =>
      compiled.querySelector('.start-date-field mat-label')?.textContent?.trim();
    const endLabel = () => compiled.querySelector('.end-date-field mat-label')?.textContent?.trim();

    // dialogData passes 2026-11-02 (Mon) through 2026-11-08 (Sun)
    expect(component.startDateLabel()).toBe('Start Date (Mon)');
    expect(component.endDateLabel()).toBe('End Date (Sun)');
    expect(startLabel()).toBe('Start Date (Mon)');
    expect(endLabel()).toBe('End Date (Sun)');

    component.form.controls.startDate.setValue(new Date(2026, 10, 4));
    component.form.controls.endDate.setValue(new Date(2026, 10, 10));
    fixture.detectChanges();

    expect(component.startDateLabel()).toBe('Start Date (Wed)');
    expect(component.endDateLabel()).toBe('End Date (Tue)');
    expect(startLabel()).toBe('Start Date (Wed)');
    expect(endLabel()).toBe('End Date (Tue)');

    component.form.controls.startDate.setValue(null as unknown as Date);
    component.form.controls.endDate.setValue(null as unknown as Date);
    fixture.detectChanges();

    expect(component.startDateLabel()).toBe('Start Date');
    expect(component.endDateLabel()).toBe('End Date');
    expect(startLabel()).toBe('Start Date');
    expect(endLabel()).toBe('End Date');
  });

  it('excludes unchecked active candidate consolidation keys from generation request', () => {
    const garlicCandidate = {
      ...mockPreview.activeCandidateItems[0],
      consolidationKey: 'garlic-clove',
    };
    const basilCandidate = {
      ...mockPreview.activeCandidateItems[0],
      displayName: 'Basil',
      consolidationKey: 'basil-bunch',
    };
    component.preview.set({
      ...mockPreview,
      activeCandidateItems: [garlicCandidate, basilCandidate],
    });
    fixture.detectChanges();

    component.toggleCandidateSelected(garlicCandidate);
    expect(component.isCandidateSelected(garlicCandidate)).toBe(false);
    expect(component.isCandidateSelected(basilCandidate)).toBe(true);

    mockShoppingService.generateFromMealPlan.mockReturnValue(
      of({
        shoppingList: {
          id: 'list-1',
          name: 'Shopping List',
          isPinned: true,
          activeItems: [],
          checkedItems: [],
          excludedPantryItems: [],
          createdAt: '2026-11-02T00:00:00Z',
          modifiedAt: '2026-11-02T00:00:00Z',
        },
        importedMealsCount: 1,
        skippedDuplicateMealsCount: 0,
        ignoredLeftoversCount: 0,
        ignoredNotesCount: 0,
        activeItemsAffectedCount: 1,
        excludedPantryItemsCount: 0,
      }),
    );

    component.onSubmit();

    expect(mockShoppingService.generateFromMealPlan).toHaveBeenCalledWith(
      'list-1',
      expect.objectContaining({
        excludeConsolidationKeys: ['garlic-clove'],
      }),
    );
  });
});

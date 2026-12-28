import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { of } from 'rxjs';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import {
  BulkOrganizeRecipesDialogComponent,
  BulkOrganizeRecipesDialogData,
} from './bulk-organize-recipes-dialog.component';

describe('BulkOrganizeRecipesDialogComponent', () => {
  let component: BulkOrganizeRecipesDialogComponent;
  let fixture: ComponentFixture<BulkOrganizeRecipesDialogComponent>;
  let mockDialogRef: { close: ReturnType<typeof vi.fn> };

  const mockRecipeService = {
    bulkUpdateRecipeOrganization: vi.fn().mockReturnValue(of({ updatedCount: 2 })),
  };

  const data: BulkOrganizeRecipesDialogData = {
    recipeIds: ['r-1', 'r-2'],
    collections: [
      {
        id: 'c-1',
        name: 'Family Recipes',
        slug: 'family-recipes',
        description: null,
        sortOrder: 0,
        isSystemSeeded: false,
        recipeCount: 5,
        isPinned: true,
      },
    ],
    tags: [
      {
        id: 't-1',
        name: 'Dinner',
        slug: 'course-dinner',
        category: 'Course',
        sortOrder: 0,
        isSystemSeeded: true,
        recipeCount: 10,
      },
    ],
  };

  beforeEach(async () => {
    mockDialogRef = { close: vi.fn() };
    mockRecipeService.bulkUpdateRecipeOrganization.mockClear();

    await TestBed.configureTestingModule({
      imports: [BulkOrganizeRecipesDialogComponent],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: data },
        { provide: MatDialogRef, useValue: mockDialogRef },
        { provide: RecipeService, useValue: mockRecipeService },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(BulkOrganizeRecipesDialogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('submits selected collection and tag changes and closes with result', () => {
    expect(component.hasChanges()).toBe(false);

    component.addCollectionIds.set(['c-1']);
    component.addTagIds.set(['t-1']);
    expect(component.hasChanges()).toBe(true);

    component.onSave();

    expect(mockRecipeService.bulkUpdateRecipeOrganization).toHaveBeenCalledWith({
      recipeIds: ['r-1', 'r-2'],
      addCollectionIds: ['c-1'],
      removeCollectionIds: null,
      addTagIds: ['t-1'],
      removeTagIds: null,
    });
    expect(mockDialogRef.close).toHaveBeenCalledWith({ updatedCount: 2 });
  });
});

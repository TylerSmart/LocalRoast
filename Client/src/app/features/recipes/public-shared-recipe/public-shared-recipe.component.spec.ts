import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { of, throwError } from 'rxjs';
import { APP_BRAND_MARK_SRC } from '../../../app.branding';
import { PublicSharedRecipeDto } from '../../../core/models/share-link.models';
import { ShareLinkService } from '../../../core/services/share-link/share-link.service';
import { RecipeAttachmentViewerDialogComponent } from '../recipe-attachment-viewer-dialog/recipe-attachment-viewer-dialog.component';
import { PublicSharedRecipeComponent } from './public-shared-recipe.component';

describe('PublicSharedRecipeComponent', () => {
  let component: PublicSharedRecipeComponent;
  let fixture: ComponentFixture<PublicSharedRecipeComponent>;
  let shareLinkServiceSpy: {
    getPublicSharedRecipe: ReturnType<typeof vi.fn>;
  };

  const mockPublicRecipe: PublicSharedRecipeDto = {
    title: 'Carnitas Tacos',
    description: 'Crispy braised pork',
    baseServings: 4,
    yieldDisplay: '8 tacos',
    prepTimeMinutes: 20,
    cookTimeMinutes: 120,
    totalTimeMinutes: 140,
    difficulty: 'Medium',
    sourceUrl: null,
    sourceName: 'Family Book',
    sourceAuthor: null,
    sourceBookTitle: null,
    sourceBookPage: null,
    coverImagePath: null,
    tags: [{ name: 'Mexican', category: 'Cuisine' }],
    ingredients: [
      {
        id: 'ing-1',
        sortOrder: 1,
        sectionName: 'Meat',
        quantity: 2,
        maxQuantity: null,
        unit: 'Lb',
        customUnitName: null,
        isPantryStaple: false,
        linkedSubRecipeId: 'sub-1',
        linkedSubRecipeTitle: 'Salsa',
        displayName: 'Pork Shoulder',
        preparationNote: 'cut into cubes',
        isOptional: false,
      },
    ],
    steps: [
      {
        id: 'step-1',
        stepNumber: 1,
        sectionName: null,
        instruction: 'Sear meat on high heat.',
        imagePath: null,
        timers: [{ id: 't-1', sortOrder: 1, durationSeconds: 600, label: 'Sear' }],
      },
    ],
    linkedSubRecipes: [
      {
        id: 'sub-1',
        title: 'Salsa',
        baseServings: 4,
        yieldDisplay: null,
        ingredients: [
          {
            id: 'sub-ing-1',
            sortOrder: 1,
            sectionName: null,
            quantity: 3,
            maxQuantity: null,
            unit: 'Whole',
            customUnitName: null,
            isPantryStaple: false,
            linkedSubRecipeId: null,
            linkedSubRecipeTitle: null,
            displayName: 'Roma Tomatoes',
            preparationNote: null,
            isOptional: false,
          },
        ],
        steps: [
          {
            id: 'sub-step-1',
            stepNumber: 1,
            sectionName: null,
            instruction: 'Roast tomatoes on comal.',
            imagePath: null,
            timers: [],
          },
        ],
      },
    ],
    includeCookLogs: false,
    expiresAt: null,
  };

  beforeEach(async () => {
    shareLinkServiceSpy = {
      getPublicSharedRecipe: vi.fn().mockReturnValue(of(mockPublicRecipe)),
    };

    await TestBed.configureTestingModule({
      imports: [PublicSharedRecipeComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ token: 'test-token-123456789012345678' })),
          },
        },
        { provide: ShareLinkService, useValue: shareLinkServiceSpy },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(PublicSharedRecipeComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads and renders the public shared recipe', () => {
    expect(shareLinkServiceSpy.getPublicSharedRecipe).toHaveBeenCalledWith(
      'test-token-123456789012345678',
    );
    expect(component['recipe']()?.title).toBe('Carnitas Tacos');
    expect(component['isUnavailable']()).toBe(false);
  });

  it('scales servings with multipliers and steppers', () => {
    component.setMultiplier(2);
    expect(component['targetServings']()).toBe(8);
    expect(component['scaleFactor']()).toBe(2);

    component.adjustServings(-1);
    expect(component['targetServings']()).toBe(7);
  });

  it('converts units between Original, UsCustomary, and Metric', () => {
    component['targetSystem'].set('Metric');
    const map = component['scaledIngredientsMap']();
    const item = map.get('ing-1');
    expect(item).toBeDefined();
    // 2 Lb in Metric converts to ~907g
    expect(item!.scaled.unitLabel).toBe('g');
  });

  it('renders sub-recipe preview and scales sub-recipe ingredient', () => {
    const subRecipe = component.getSubRecipe('sub-1');
    expect(subRecipe).toBeDefined();
    expect(subRecipe?.title).toBe('Salsa');

    const scaledLabel = component.scaleSubRecipeIngredient(subRecipe!.ingredients[0]);
    expect(scaledLabel).toContain('Roma Tomatoes');
  });

  it('scales inline step tokens using per-ingredient equivalents in public recipes', () => {
    const ingredient = {
      ...mockPublicRecipe.ingredients[0],
      quantity: 5,
      unit: 'Cup' as const,
      alternativeMeasurement: { quantity: 25, unit: 'Oz' as const },
      preferAlternativeMeasurement: true,
    };
    const step = {
      ...mockPublicRecipe.steps[0],
      instruction: `Mix ||{"ingredient":"${ingredient.displayName}","amount":1,"unit":"cup"}||.`,
    };
    component['recipe'].set({ ...mockPublicRecipe, ingredients: [ingredient], steps: [step] });
    component['targetSystem'].set('Metric');
    fixture.detectChanges();
    const text = () =>
      fixture.nativeElement.querySelector('.step-instruction-text')?.textContent?.trim();
    expect(text()).toBe(`Mix 142 g ${ingredient.displayName}.`);
    component.toggleIngredientMeasurement(ingredient);
    fixture.detectChanges();
    expect(text()).toBe(`Mix 237 ml ${ingredient.displayName}.`);
    component.toggleIngredientMeasurement(ingredient);
    fixture.detectChanges();
    expect(text()).toBe(`Mix 142 g ${ingredient.displayName}.`);
  });

  it('renders inline step tokens as scaled chips with a divided breakdown without callouts', () => {
    const ingredient = { ...mockPublicRecipe.ingredients[0], linkedSubRecipeId: null };
    component['recipe'].set({
      ...mockPublicRecipe,
      ingredients: [ingredient],
      steps: [
        {
          ...mockPublicRecipe.steps[0],
          instruction:
            'Sear ||{"ingredient":"Pork Shoulder","amount":1,"unit":"lb"}||, then ||{"ingredient":"Pork Shoulder","amount":1,"unit":"lb"}|| more.',
        },
      ],
    });
    component.setMultiplier(2);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.step-instruction-text')?.textContent?.trim()).toBe(
      'Sear 2 lb Pork Shoulder, then 2 lb Pork Shoulder more.',
    );
    const useLines = Array.from(el.querySelectorAll('.ingredient-uses .ingredient-use-item')).map(
      (node) => node.textContent?.trim(),
    );
    expect(useLines).toEqual(['2 lb Pork Shoulder (step 1)', '2 lb Pork Shoulder (step 1)']);
    expect(el.querySelector('.step-callouts-strip')).toBeNull();
  });

  it('sets isUnavailable true when API returns error', () => {
    shareLinkServiceSpy.getPublicSharedRecipe.mockReturnValue(
      throwError(() => new Error('Not found')),
    );
    component.loadSharedRecipe('bad-token');
    expect(component['isUnavailable']()).toBe(true);
  });

  it('toggles ingredient checked state', () => {
    component.toggleIngredientChecked('ing-1');
    expect(component['checkedIngredients']()['ing-1']).toBe(true);
    component.toggleIngredientChecked('ing-1');
    expect(component['checkedIngredients']()['ing-1']).toBe(false);
  });

  it('printRecipe calls globalThis.print', () => {
    const printSpy = vi.spyOn(globalThis, 'print').mockImplementation(() => undefined);
    component.printRecipe();
    expect(printSpy).toHaveBeenCalled();
  });

  it('renders cook notes when includeCookLogs is true and does not display user identity', () => {
    const recipeWithCookLogs: PublicSharedRecipeDto = {
      ...mockPublicRecipe,
      includeCookLogs: true,
      averageRating: 4.5,
      timesCooked: 3,
      cookLogs: [
        {
          cookedAt: '2026-11-01T12:00:00Z',
          rating: 5,
          notes: 'Crispier carnitas with higher broil temp!',
          photoImagePath: '/media/cook-logs/photo1.webp',
          photoThumbnailPath: '/media/cook-logs/thumb1.webp',
        },
      ],
    };

    shareLinkServiceSpy.getPublicSharedRecipe.mockReturnValue(of(recipeWithCookLogs));
    component.loadSharedRecipe('test-token');
    fixture.detectChanges();

    const notesSection = fixture.nativeElement.querySelector('.public-cook-notes-section');
    expect(notesSection).toBeTruthy();
    expect(notesSection.textContent).toContain('Crispier carnitas with higher broil temp!');
    // Privacy invariant: no user names, emails, or IDs
    expect(notesSection.textContent).not.toContain('chef');
    expect(notesSection.textContent).not.toContain('UserId');

    // Photo thumbnail is displayed
    const thumb = fixture.nativeElement.querySelector('.cook-photo-thumb');
    expect(thumb).toBeTruthy();
    expect(thumb.getAttribute('src')).toBe('/media/cook-logs/thumb1.webp');
  });

  it('hides cook notes section when includeCookLogs is false', () => {
    const recipeWithoutCookLogs: PublicSharedRecipeDto = {
      ...mockPublicRecipe,
      includeCookLogs: false,
      cookLogs: [
        {
          cookedAt: '2026-11-01T12:00:00Z',
          rating: 5,
          notes: 'Hidden note',
          photoImagePath: null,
          photoThumbnailPath: null,
        },
      ],
    };

    shareLinkServiceSpy.getPublicSharedRecipe.mockReturnValue(of(recipeWithoutCookLogs));
    component.loadSharedRecipe('test-token');
    fixture.detectChanges();

    const notesSection = fixture.nativeElement.querySelector('.public-cook-notes-section');
    expect(notesSection).toBeNull();
  });

  it('opens and closes photo lightbox via MatDialog', () => {
    const dialog = TestBed.inject(MatDialog);
    const mockClose = vi.fn();
    const afterClosed$ = { subscribe: vi.fn() };
    const openSpy = vi
      .spyOn(dialog, 'open')
      .mockReturnValue({ close: mockClose, afterClosed: () => afterClosed$ } as never);

    component.openPhotoLightbox('/media/cook-logs/photo1.webp');
    expect(openSpy).toHaveBeenCalledWith(
      RecipeAttachmentViewerDialogComponent,
      expect.objectContaining({
        data: expect.objectContaining({
          initialIndex: 0,
          attachments: [
            expect.objectContaining({
              mediaUrlPath: '/media/cook-logs/photo1.webp',
            }),
          ],
        }),
      }),
    );

    component.closePhotoLightbox();
    expect(mockClose).toHaveBeenCalledTimes(1);
  });

  it('renders the LocalRoast SVG brand mark in the public header', () => {
    const brandImg = fixture.nativeElement.querySelector(
      '.brand-badge img.brand-icon',
    ) as HTMLImageElement | null;
    expect(brandImg).toBeTruthy();
    expect(brandImg?.getAttribute('src')).toBe(APP_BRAND_MARK_SRC);
  });

  it('renders long descriptions with app-recipe-description expand/collapse toggle', () => {
    const longDescription =
      'Crisp pork carnitas braised slowly with citrus, garlic, and warm spices. '.repeat(4);
    shareLinkServiceSpy.getPublicSharedRecipe.mockReturnValue(
      of({
        ...mockPublicRecipe,
        description: longDescription,
      }),
    );

    component.loadSharedRecipe('test-token');
    fixture.detectChanges();

    const hostEl = fixture.nativeElement as HTMLElement;
    const descEl = hostEl.querySelector('app-recipe-description .recipe-description');
    const toggleBtn = hostEl.querySelector(
      'app-recipe-description .description-toggle-btn',
    ) as HTMLButtonElement | null;

    expect(descEl?.textContent).toBe(longDescription);
    expect(toggleBtn).toBeTruthy();
    expect(toggleBtn?.textContent).toContain('Show more');

    toggleBtn!.click();
    fixture.detectChanges();

    expect(descEl?.classList.contains('is-expanded')).toBe(true);
    expect(toggleBtn?.textContent).toContain('Show less');
  });

  it('toggles Screen Awake wake lock via public toggle button', () => {
    const acquireSpy = vi
      .spyOn(component['wakeLockService'], 'acquire')
      .mockResolvedValue(undefined);
    const releaseSpy = vi
      .spyOn(component['wakeLockService'], 'release')
      .mockResolvedValue(undefined);

    const btn = fixture.nativeElement.querySelector(
      '[data-testid="public-wake-lock-toggle"]',
    ) as HTMLButtonElement | null;
    expect(btn).toBeTruthy();

    btn?.click();
    expect(acquireSpy).toHaveBeenCalled();

    vi.spyOn(component['wakeLockService'], 'status').mockReturnValue('active');
    btn?.click();
    expect(releaseSpy).toHaveBeenCalled();
  });
});

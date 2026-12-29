import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { CookJournalPagedResultDto } from '../../../core/models/recipe.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { CookJournalComponent } from './cook-journal.component';

describe('CookJournalComponent', () => {
  let fixture: ComponentFixture<CookJournalComponent>;
  let component: CookJournalComponent;

  const page1Result: CookJournalPagedResultDto = {
    items: [
      {
        id: 'log-1',
        recipeId: 'r-1',
        recipeTitle: 'Weeknight Chili',
        recipeSlug: 'weeknight-chili',
        recipeThumbnailImagePath: null,
        cookedByUserId: 'u-1',
        cookedByDisplayName: 'Chef Alice',
        cookedAt: '2026-12-20T18:00:00Z',
        servingsMade: 4,
        rating: 5,
        notes: 'Added extra smoked paprika.',
        photoImagePath: null,
        photoThumbnailPath: null,
        createdAt: '2026-12-20T18:00:00Z',
        modifiedAt: '2026-12-20T18:00:00Z',
      },
    ],
    totalCount: 2,
    page: 1,
    pageSize: 20,
  };

  const mockRecipeService = {
    getRecentCookJournal: vi.fn().mockReturnValue(of(page1Result)),
  };

  beforeEach(async () => {
    vi.clearAllMocks();
    mockRecipeService.getRecentCookJournal.mockReturnValue(of(page1Result));

    await TestBed.configureTestingModule({
      imports: [CookJournalComponent],
      providers: [provideRouter([]), { provide: RecipeService, useValue: mockRecipeService }],
    }).compileComponents();

    fixture = TestBed.createComponent(CookJournalComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  it('loads journal entries and renders Apply Tweak link for logs with notes', () => {
    const el = fixture.nativeElement as HTMLElement;
    expect(mockRecipeService.getRecentCookJournal).toHaveBeenCalledTimes(1);
    const cards = el.querySelectorAll('[data-testid="cook-journal-entry"]');
    expect(cards.length).toBe(1);
    expect(cards[0].textContent).toContain('Weeknight Chili');
    expect(cards[0].textContent).toContain('Added extra smoked paprika.');
    expect(el.querySelector('[data-testid="journal-apply-tweak-btn"]')).toBeTruthy();
  });

  it('toggles filter pills and reloads journal with parameters', () => {
    const el = fixture.nativeElement as HTMLElement;
    (
      el.querySelector('[data-testid="journal-notes-only-toggle"] button') as HTMLButtonElement
    ).click();
    expect(mockRecipeService.getRecentCookJournal).toHaveBeenLastCalledWith(
      expect.objectContaining({
        page: 1,
        withNotesOnly: true,
      }),
    );

    component['onMinRatingChange']('5');
    expect(mockRecipeService.getRecentCookJournal).toHaveBeenLastCalledWith(
      expect.objectContaining({
        minRating: 5,
        withNotesOnly: true,
      }),
    );
  });

  it('appends next page on loadMore()', () => {
    mockRecipeService.getRecentCookJournal.mockReturnValueOnce(
      of({
        items: [{ ...page1Result.items[0], id: 'log-2', recipeTitle: 'Garlic Pasta', notes: null }],
        totalCount: 2,
        page: 2,
        pageSize: 20,
      }),
    );

    component['loadMore']();
    expect(component['entries']().length).toBe(2);
  });
});

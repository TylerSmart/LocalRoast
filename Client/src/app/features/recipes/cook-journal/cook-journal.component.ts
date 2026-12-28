import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import { Subject, debounceTime } from 'rxjs';
import { CookJournalEntryDto } from '../../../core/models/recipe.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';

@Component({
  imports: [
    DatePipe,
    RouterLink,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatSelectModule,
  ],
  selector: 'app-cook-journal',
  templateUrl: './cook-journal.component.html',
  styleUrl: './cook-journal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CookJournalComponent implements OnInit {
  private readonly recipeService = inject(RecipeService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly searchTrigger$ = new Subject<void>();

  protected readonly entries = signal<CookJournalEntryDto[]>([]);
  protected readonly totalCount = signal<number>(0);
  protected readonly page = signal<number>(1);
  protected readonly pageSize = 20;

  protected readonly searchQuery = signal<string>('');
  protected readonly minRating = signal<number | null>(null);
  protected readonly withNotesOnly = signal<boolean>(false);
  protected readonly withPhotosOnly = signal<boolean>(false);

  protected readonly isLoading = signal<boolean>(true);
  protected readonly isLoadingMore = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    this.searchTrigger$
      .pipe(debounceTime(250), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadJournal(1, false));

    this.loadJournal(1, false);
  }

  protected onSearchInput(value: string): void {
    this.searchQuery.set(value);
    this.searchTrigger$.next();
  }

  protected onMinRatingChange(value: string): void {
    const parsed = Number.parseInt(value, 10);
    this.minRating.set(Number.isFinite(parsed) && parsed > 0 ? parsed : null);
    this.loadJournal(1, false);
  }

  protected toggleNotesOnly(): void {
    this.withNotesOnly.update((v) => !v);
    this.loadJournal(1, false);
  }

  protected togglePhotosOnly(): void {
    this.withPhotosOnly.update((v) => !v);
    this.loadJournal(1, false);
  }

  protected clearFilters(): void {
    this.searchQuery.set('');
    this.minRating.set(null);
    this.withNotesOnly.set(false);
    this.withPhotosOnly.set(false);
    this.loadJournal(1, false);
  }

  protected loadMore(): void {
    if (this.isLoadingMore() || this.entries().length >= this.totalCount()) {
      return;
    }
    this.loadJournal(this.page() + 1, true);
  }

  protected loadJournal(targetPage: number, append: boolean): void {
    if (append) {
      this.isLoadingMore.set(true);
    } else {
      this.isLoading.set(true);
    }
    this.errorMessage.set(null);

    this.recipeService
      .getRecentCookJournal({
        page: targetPage,
        pageSize: this.pageSize,
        search: this.searchQuery().trim() || null,
        minRating: this.minRating(),
        withNotesOnly: this.withNotesOnly(),
        withPhotosOnly: this.withPhotosOnly(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => {
          this.page.set(res.page);
          this.totalCount.set(res.totalCount);
          if (append) {
            this.entries.update((prev) => [...prev, ...res.items]);
          } else {
            this.entries.set(res.items);
          }
          this.isLoading.set(false);
          this.isLoadingMore.set(false);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isLoading.set(false);
          this.isLoadingMore.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to load cook journal.',
          );
        },
      });
  }
}

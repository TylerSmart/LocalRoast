import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import {
  MAT_DIALOG_DATA,
  MatDialog,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RecipeDetailDto } from '../../../core/models/recipe.models';
import {
  AllTagCategories,
  CollectionDto,
  TagCategory,
  TagCategoryLabels,
  TagDto,
} from '../../../core/models/taxonomy.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import { AuthService } from '../../../core/services/auth/auth.service';
import { TaxonomyService } from '../../../core/services/taxonomy/taxonomy.service';
import { ConfirmDialogComponent } from '../../../shared/components/confirm-dialog/confirm-dialog.component';
import {
  CollectionDialogComponent,
  CollectionDialogData,
} from '../collection-dialog/collection-dialog.component';
import { TagDialogComponent, TagDialogData } from '../tag-dialog/tag-dialog.component';

export interface RecipeOrganizationDialogData {
  recipeId: string;
  recipeTitle: string;
  initialCollectionIds?: string[];
  initialTagIds?: string[];
}

@Component({
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
    MatButtonModule,
    MatChipsModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressSpinnerModule,
    MatTooltipModule,
  ],
  selector: 'app-recipe-organization-dialog',
  templateUrl: './recipe-organization-dialog.component.html',
  styleUrl: './recipe-organization-dialog.component.scss',
})
export class RecipeOrganizationDialogComponent implements OnInit {
  protected readonly data = inject<RecipeOrganizationDialogData>(MAT_DIALOG_DATA);
  protected readonly dialogRef = inject(MatDialogRef<RecipeOrganizationDialogComponent>);
  private readonly dialog = inject(MatDialog);
  private readonly taxonomyService = inject(TaxonomyService);
  private readonly recipeService = inject(RecipeService);
  private readonly authService = inject(AuthService);
  readonly isAdmin = computed(() => Boolean(this.authService.currentUser()?.isAdmin));

  protected readonly isLoading = signal<boolean>(true);
  protected readonly isSubmitting = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly filterQuery = signal<string>('');
  protected readonly manageMode = signal<boolean>(false);

  protected readonly collections = signal<CollectionDto[]>([]);
  protected readonly tags = signal<TagDto[]>([]);

  protected readonly selectedCollectionIds = signal<Set<string>>(
    new Set(this.data?.initialCollectionIds ?? []),
  );
  protected readonly selectedTagIds = signal<Set<string>>(new Set(this.data?.initialTagIds ?? []));

  protected readonly tagCategories: TagCategory[] = AllTagCategories;

  protected categoryLabel(cat: TagCategory): string {
    return TagCategoryLabels[cat] ?? cat;
  }

  protected readonly selectedCollectionsList = computed(() =>
    this.collections().filter((c) => this.selectedCollectionIds().has(c.id)),
  );

  protected readonly selectedTagsList = computed(() =>
    this.tags().filter((t) => this.selectedTagIds().has(t.id)),
  );

  protected readonly totalSelectedCount = computed(
    () => this.selectedCollectionIds().size + this.selectedTagIds().size,
  );

  protected readonly filteredCollections = computed(() => {
    const q = this.filterQuery().trim().toLowerCase();
    if (!q) {
      return this.collections();
    }
    return this.collections().filter((c) => c.name.toLowerCase().includes(q));
  });

  protected readonly tagsByCategory = computed(() => {
    const q = this.filterQuery().trim().toLowerCase();
    const map: Record<TagCategory, TagDto[]> = {
      Course: [],
      Cuisine: [],
      Dietary: [],
      Equipment: [],
      Protein: [],
      Occasion: [],
      MealPrep: [],
      Custom: [],
    };
    for (const t of this.tags()) {
      if (map[t.category] && (!q || t.name.toLowerCase().includes(q))) {
        map[t.category].push(t);
      }
    }
    return map;
  });

  protected readonly hasVisibleTags = computed(() => {
    const map = this.tagsByCategory();
    return this.tagCategories.some((cat) => (map[cat]?.length ?? 0) > 0);
  });

  ngOnInit(): void {
    this.loadTaxonomy();
  }

  toggleManageMode(): void {
    this.manageMode.update((v) => !v);
  }

  loadTaxonomy(): void {
    this.isLoading.set(true);
    let collectionsDone = false;
    let tagsDone = false;

    const checkComplete = () => {
      if (collectionsDone && tagsDone) {
        this.isLoading.set(false);
      }
    };

    this.taxonomyService.getCollections().subscribe({
      next: (colls) => {
        this.collections.set(colls);
        collectionsDone = true;
        checkComplete();
      },
      error: () => {
        collectionsDone = true;
        checkComplete();
      },
    });

    this.taxonomyService.getTags().subscribe({
      next: (tgs) => {
        this.tags.set(tgs);
        tagsDone = true;
        checkComplete();
      },
      error: () => {
        tagsDone = true;
        checkComplete();
      },
    });
  }

  toggleCollection(id: string): void {
    const next = new Set(this.selectedCollectionIds());
    if (next.has(id)) {
      next.delete(id);
    } else {
      next.add(id);
    }
    this.selectedCollectionIds.set(next);
  }

  toggleTag(id: string): void {
    const next = new Set(this.selectedTagIds());
    if (next.has(id)) {
      next.delete(id);
    } else {
      next.add(id);
    }
    this.selectedTagIds.set(next);
  }

  openNewCollection(): void {
    const ref = this.dialog.open<CollectionDialogComponent, CollectionDialogData, CollectionDto>(
      CollectionDialogComponent,
      { width: '440px', maxWidth: '95vw', data: {} },
    );
    ref.afterClosed().subscribe((created) => {
      if (created) {
        this.collections.update((prev) => [...prev, created]);
        this.toggleCollection(created.id);
      }
    });
  }

  openEditCollection(collection: CollectionDto, event: Event): void {
    event.stopPropagation();
    const ref = this.dialog.open<CollectionDialogComponent, CollectionDialogData, CollectionDto>(
      CollectionDialogComponent,
      { width: '440px', maxWidth: '95vw', data: { collection } },
    );
    ref.afterClosed().subscribe((updated) => {
      if (updated) {
        this.collections.update((prev) => prev.map((c) => (c.id === updated.id ? updated : c)));
      }
    });
  }

  deleteCollection(collection: CollectionDto, event: Event): void {
    event.stopPropagation();
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Collection',
        message: `Are you sure you want to delete "${collection.name}"? Recipes in this collection will not be deleted.`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });
    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.taxonomyService.deleteCollection(collection.id).subscribe({
        next: () => {
          this.collections.update((prev) => prev.filter((c) => c.id !== collection.id));
          const nextSelected = new Set(this.selectedCollectionIds());
          nextSelected.delete(collection.id);
          this.selectedCollectionIds.set(nextSelected);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to delete collection.',
          );
        },
      });
    });
  }

  openNewTag(defaultCategory: TagCategory = 'Custom'): void {
    const ref = this.dialog.open<TagDialogComponent, TagDialogData, TagDto>(TagDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: { defaultCategory },
    });
    ref.afterClosed().subscribe((created) => {
      if (created) {
        this.tags.update((prev) => [...prev, created]);
        this.toggleTag(created.id);
      }
    });
  }

  openEditTag(tag: TagDto, event: Event): void {
    event.stopPropagation();
    const ref = this.dialog.open<TagDialogComponent, TagDialogData, TagDto>(TagDialogComponent, {
      width: '440px',
      maxWidth: '95vw',
      data: { tag },
    });
    ref.afterClosed().subscribe((updated) => {
      if (updated) {
        this.tags.update((prev) => prev.map((t) => (t.id === updated.id ? updated : t)));
      }
    });
  }

  deleteTag(tag: TagDto, event: Event): void {
    event.stopPropagation();
    const confirmRef = this.dialog.open(ConfirmDialogComponent, {
      width: '420px',
      maxWidth: '95vw',
      data: {
        title: 'Delete Tag',
        message: `Are you sure you want to delete the tag "${tag.name}"? It will be removed from all recipes.`,
        confirmText: 'Delete',
        isDestructive: true,
      },
    });
    confirmRef.afterClosed().subscribe((confirmed: boolean) => {
      if (!confirmed) return;
      this.taxonomyService.deleteTag(tag.id).subscribe({
        next: () => {
          this.tags.update((prev) => prev.filter((t) => t.id !== tag.id));
          const nextSelected = new Set(this.selectedTagIds());
          nextSelected.delete(tag.id);
          this.selectedTagIds.set(nextSelected);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.errorMessage.set(err?.error?.detail || err?.error?.title || 'Failed to delete tag.');
        },
      });
    });
  }

  onSave(): void {
    this.isSubmitting.set(true);
    this.errorMessage.set(null);

    this.recipeService
      .updateRecipeOrganization(this.data.recipeId, {
        collectionIds: Array.from(this.selectedCollectionIds()),
        tagIds: Array.from(this.selectedTagIds()),
      })
      .subscribe({
        next: (updatedRecipe: RecipeDetailDto) => {
          this.isSubmitting.set(false);
          this.dialogRef.close(updatedRecipe);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isSubmitting.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to update recipe organization.',
          );
        },
      });
  }
}

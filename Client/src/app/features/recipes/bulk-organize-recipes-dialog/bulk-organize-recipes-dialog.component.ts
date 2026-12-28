import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { CollectionDto, TagDto } from '../../../core/models/taxonomy.models';
import { RecipeService } from '../../../core/services/recipe/recipe.service';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export interface BulkOrganizeRecipesDialogData {
  recipeIds: string[];
  collections: CollectionDto[];
  tags: TagDto[];
}

@Component({
  selector: 'app-bulk-organize-recipes-dialog',
  imports: [
    FormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatIconModule,
    MatProgressSpinnerModule,
    SearchableSelectComponent,
  ],
  templateUrl: './bulk-organize-recipes-dialog.component.html',
  styleUrl: './bulk-organize-recipes-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BulkOrganizeRecipesDialogComponent {
  protected readonly data = inject<BulkOrganizeRecipesDialogData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<BulkOrganizeRecipesDialogComponent>);
  private readonly recipeService = inject(RecipeService);

  readonly addCollectionIds = signal<string[]>([]);
  readonly removeCollectionIds = signal<string[]>([]);
  readonly addTagIds = signal<string[]>([]);
  readonly removeTagIds = signal<string[]>([]);
  readonly isSaving = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);

  readonly collectionOptions = computed<SearchableSelectOption[]>(() =>
    this.data.collections.map((c) => ({ value: c.id, label: c.name })),
  );

  readonly tagOptions = computed<SearchableSelectOption[]>(() =>
    this.data.tags.map((t) => ({ value: t.id, label: t.name, group: t.category })),
  );

  readonly hasChanges = computed(
    () =>
      this.addCollectionIds().length > 0 ||
      this.removeCollectionIds().length > 0 ||
      this.addTagIds().length > 0 ||
      this.removeTagIds().length > 0,
  );

  onSave(): void {
    if (!this.hasChanges() || this.isSaving()) return;

    this.isSaving.set(true);
    this.errorMessage.set(null);

    this.recipeService
      .bulkUpdateRecipeOrganization({
        recipeIds: this.data.recipeIds,
        addCollectionIds: this.addCollectionIds().length > 0 ? this.addCollectionIds() : null,
        removeCollectionIds:
          this.removeCollectionIds().length > 0 ? this.removeCollectionIds() : null,
        addTagIds: this.addTagIds().length > 0 ? this.addTagIds() : null,
        removeTagIds: this.removeTagIds().length > 0 ? this.removeTagIds() : null,
      })
      .subscribe({
        next: (result) => {
          this.isSaving.set(false);
          this.dialogRef.close(result);
        },
        error: (err: { error?: { detail?: string; title?: string } }) => {
          this.isSaving.set(false);
          this.errorMessage.set(
            err?.error?.detail || err?.error?.title || 'Failed to update recipe organization.',
          );
        },
      });
  }

  close(): void {
    this.dialogRef.close();
  }
}

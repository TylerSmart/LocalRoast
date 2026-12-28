import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import {
  MAT_DIALOG_DATA,
  MatDialogActions,
  MatDialogContent,
  MatDialogRef,
  MatDialogTitle,
} from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { MatSelectModule } from '@angular/material/select';
import {
  CreateFoodItemRequest,
  FOOD_CATEGORY_OPTIONS,
  FoodCategory,
  FoodItemDto,
} from '../../../core/models/food-catalog.models';
import { FoodCatalogService } from '../../../core/services/food-catalog/food-catalog.service';
import {
  SearchableSelectComponent,
  SearchableSelectOption,
} from '../../../shared/components/searchable-select/searchable-select.component';

export interface FoodItemDialogData {
  item?: FoodItemDto | null;
  initialName?: string;
}

@Component({
  imports: [
    ReactiveFormsModule,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    MatCheckboxModule,
    MatIconModule,
    MatProgressSpinnerModule,
    SearchableSelectComponent,
  ],
  selector: 'app-food-item-dialog',
  templateUrl: './food-item-dialog.component.html',
  styleUrl: './food-item-dialog.component.scss',
})
export class FoodItemDialogComponent implements OnInit {
  protected readonly data = inject<FoodItemDialogData | null>(MAT_DIALOG_DATA, { optional: true });
  protected readonly dialogRef = inject(MatDialogRef<FoodItemDialogComponent>);
  private readonly fb = inject(FormBuilder);
  private readonly catalogService = inject(FoodCatalogService);

  protected readonly isEdit = signal<boolean>(!!this.data?.item);
  protected readonly isSubmitting = signal<boolean>(false);
  protected readonly errorMessage = signal<string | null>(null);
  protected readonly allFoodItems = signal<FoodItemDto[]>([]);

  protected readonly parentOptions = computed<SearchableSelectOption<string>[]>(() => {
    const selfId = this.data?.item?.id;
    return this.allFoodItems()
      .filter((f) => f.id !== selfId && f.parentFoodItemId !== selfId)
      .map((f) => ({
        value: f.id,
        label: f.name,
        sublabel: f.referencedRecipeCount > 0 ? `${f.referencedRecipeCount} recipes` : undefined,
      }));
  });

  protected readonly selectedParentOption = computed<SearchableSelectOption<string> | null>(() => {
    const item = this.data?.item;
    if (!item?.parentFoodItemId) return null;
    return {
      value: item.parentFoodItemId,
      label: item.parentFoodItemName || 'Selected Parent',
    };
  });

  protected readonly form = this.fb.nonNullable.group({
    name: [
      this.data?.item?.name ?? this.data?.initialName ?? '',
      [Validators.required, Validators.maxLength(150)],
    ],
    isPantryStaple: [this.data?.item?.isPantryStaple ?? false],
    category: [(this.data?.item?.category ?? null) as FoodCategory | null],
    parentFoodItemId: [(this.data?.item?.parentFoodItemId ?? null) as string | null],
    aliasesText: [this.data?.item?.aliases ? this.data.item.aliases.join(', ') : ''],
  });

  protected readonly categoryOptions = FOOD_CATEGORY_OPTIONS;

  ngOnInit(): void {
    this.catalogService.getFoodItems?.()?.subscribe({
      next: (items) => this.allFoodItems.set(items ?? []),
    });
  }

  onSave(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const val = this.form.getRawValue();
    const rawAliases = val.aliasesText
      .split(',')
      .map((a) => a.trim())
      .filter((a) => a.length > 0);

    const request: CreateFoodItemRequest = {
      name: val.name.trim(),
      isPantryStaple: val.isPantryStaple,
      category: val.category,
      parentFoodItemId: val.parentFoodItemId || null,
      aliases: rawAliases.length > 0 ? rawAliases : null,
    };

    this.isSubmitting.set(true);
    this.errorMessage.set(null);

    const obs$ =
      this.isEdit() && this.data?.item
        ? this.catalogService.updateFoodItem(this.data.item.id, request)
        : this.catalogService.createFoodItem(request);

    obs$.subscribe({
      next: (savedItem) => {
        this.isSubmitting.set(false);
        this.dialogRef.close(savedItem);
      },
      error: (err) => {
        this.isSubmitting.set(false);
        this.errorMessage.set(
          err?.error?.detail || err?.error?.title || 'Failed to save food item.',
        );
      },
    });
  }
}

import { RecipeCollectionBadgeDto, RecipeTagBadgeDto } from './taxonomy.models';

export type RecipeStatus = 'DraftReview' | 'Published' | 'Archived';

export type RecipeRefinementStatus = 'None' | 'Queued' | 'Running' | 'Failed';

export type RecipeDifficulty = 'Easy' | 'Medium' | 'Project';

export type RecipeSortBy =
  | 'Relevance'
  | 'ModifiedAt'
  | 'Title'
  | 'TotalTimeMinutes'
  | 'ActiveTimeMinutes'
  | 'AverageRating'
  | 'TimesCooked'
  | 'CreatedAt';

export type RecipeSortDirection = 'Desc' | 'Asc';

export type MeasurementUnit =
  | 'Tsp'
  | 'Tbsp'
  | 'FlOz'
  | 'Cup'
  | 'Pt'
  | 'Qt'
  | 'Gal'
  | 'Ml'
  | 'L'
  | 'Oz'
  | 'Lb'
  | 'G'
  | 'Kg'
  | 'Pinch'
  | 'Dash'
  | 'Clove'
  | 'Can'
  | 'Bunch'
  | 'Slice'
  | 'Whole'
  | 'Custom';

export const MEASUREMENT_UNITS: { value: MeasurementUnit; label: string }[] = [
  { value: 'Tsp', label: 'Teaspoon (tsp)' },
  { value: 'Tbsp', label: 'Tablespoon (tbsp)' },
  { value: 'FlOz', label: 'Fluid Ounce (fl oz)' },
  { value: 'Cup', label: 'Cup (cup)' },
  { value: 'Pt', label: 'Pint (pt)' },
  { value: 'Qt', label: 'Quart (qt)' },
  { value: 'Gal', label: 'Gallon (gal)' },
  { value: 'Ml', label: 'Milliliter (ml)' },
  { value: 'L', label: 'Liter (l)' },
  { value: 'Oz', label: 'Ounce (oz)' },
  { value: 'Lb', label: 'Pound (lb)' },
  { value: 'G', label: 'Gram (g)' },
  { value: 'Kg', label: 'Kilogram (kg)' },
  { value: 'Pinch', label: 'Pinch' },
  { value: 'Dash', label: 'Dash' },
  { value: 'Clove', label: 'Clove' },
  { value: 'Can', label: 'Can' },
  { value: 'Bunch', label: 'Bunch' },
  { value: 'Slice', label: 'Slice' },
  { value: 'Whole', label: 'Whole' },
  { value: 'Custom', label: 'Custom Unit...' },
];

export type UnitSystem = 'Original' | 'UsCustomary' | 'Metric';

export interface RecipeMeasurement {
  quantity: number | null;
  unit: MeasurementUnit | null;
  maxQuantity?: number | null;
  customUnitName?: string | null;
}

export interface DetectedStepAmountDto {
  start: number;
  length: number;
  text: string;
  measurement: RecipeMeasurement;
  alternativeMeasurement: RecipeMeasurement | null;
}

export interface RecipeSummaryDto {
  id: string;
  title: string;
  slug: string;
  description: string | null;
  status: RecipeStatus;
  baseServings: number;
  yieldDisplay: string | null;
  prepTimeMinutes: number | null;
  cookTimeMinutes: number | null;
  totalTimeMinutes: number | null;
  activeTimeMinutes?: number | null;
  passiveTimeMinutes?: number | null;
  difficulty: RecipeDifficulty | null;
  sourceName: string | null;
  thumbnailImagePath: string | null;
  ingredientCount: number;
  stepCount: number;
  timesCooked: number;
  averageRating: number | null;
  createdAt: string;
  modifiedAt: string;
  collections: RecipeCollectionBadgeDto[];
  tags: RecipeTagBadgeDto[];
  lastCookedAt?: string | null;
  ratingCount?: number;
  latestCookNote?: string | null;
}

export interface RecipeAutocompleteItemDto {
  id: string;
  title: string;
  slug: string;
  status: RecipeStatus;
  baseServings: number;
  yieldDisplay: string | null;
}

export interface RecipeIngredientReplacementDto {
  id: string;
  sortOrder: number;
  displayName: string;
  quantity: number | null;
  maxQuantity: number | null;
  unit: MeasurementUnit | null;
  customUnitName: string | null;
  foodItemId: string | null;
  foodItemName: string | null;
  isPantryStaple: boolean;
  preparationNote: string | null;
}

export interface RecipeIngredientDto {
  id: string;
  sortOrder: number;
  sectionName: string | null;
  quantity: number | null;
  maxQuantity: number | null;
  unit: MeasurementUnit | null;
  customUnitName: string | null;
  foodItemId: string | null;
  foodItemName: string | null;
  isPantryStaple: boolean;
  linkedRecipeId: string | null;
  linkedRecipeTitle: string | null;
  linkedRecipeSlug: string | null;
  displayName: string;
  preparationNote: string | null;
  isOptional: boolean;
  originalRawText: string | null;
  alternativeMeasurement?: RecipeMeasurement | null;
  preferAlternativeMeasurement?: boolean;
  unresolvedRecipeTitle?: string | null;
  replacements?: RecipeIngredientReplacementDto[] | null;
}

export interface RecipeStepTimerDto {
  id: string;
  sortOrder: number;
  durationSeconds: number;
  label: string;
}

export interface RecipeStepDto {
  id: string;
  stepNumber: number;
  sectionName: string | null;
  instruction: string;
  imagePath: string | null;
  timers: RecipeStepTimerDto[];
}

export interface SubRecipePreviewDto {
  id: string;
  title: string;
  slug: string;
  baseServings: number;
  yieldDisplay: string | null;
  ingredients: RecipeIngredientDto[];
  steps: RecipeStepDto[];
}

export interface RecipeAttachmentDto {
  id: string;
  sortOrder: number;
  fileName: string;
  mediaUrlPath: string;
  contentType: string;
  fileSizeBytes: number;
  label: string | null;
  createdAt: string;
}

export interface RecipeVariationBadgeDto {
  id: string;
  title: string;
  slug: string;
  thumbnailImagePath: string | null;
  createdAt: string;
}

export interface ForkRecipeRequest {
  title?: string | null;
  variationNote?: string | null;
}

export interface RecipeDetailDto {
  id: string;
  title: string;
  slug: string;
  description: string | null;
  status: RecipeStatus;
  baseServings: number;
  yieldDisplay: string | null;
  prepTimeMinutes: number | null;
  cookTimeMinutes: number | null;
  totalTimeMinutes: number | null;
  activeTimeMinutes?: number | null;
  passiveTimeMinutes?: number | null;
  storageReheatNotes?: string | null;
  difficulty: RecipeDifficulty | null;
  sourceUrl: string | null;
  sourceName: string | null;
  sourceAuthor: string | null;
  sourceBookTitle: string | null;
  sourceBookPage: number | null;
  coverImagePath: string | null;
  thumbnailImagePath: string | null;
  timesCooked: number;
  lastCookedAt: string | null;
  averageRating: number | null;
  ingredients: RecipeIngredientDto[];
  steps: RecipeStepDto[];
  linkedSubRecipes: SubRecipePreviewDto[];
  createdAt: string;
  createdBy: string;
  modifiedAt: string;
  modifiedBy: string;
  collections: RecipeCollectionBadgeDto[];
  tags: RecipeTagBadgeDto[];
  attachments?: RecipeAttachmentDto[];
  ratingCount?: number;
  cookLogs?: CookLogDto[];
  extractedModel?: string | null;
  refinedModel?: string | null;
  ingestionJobId?: string | null;
  refinementStatus?: RecipeRefinementStatus;
  refinementStatusDetail?: string | null;
  parentRecipeId?: string | null;
  parentRecipe?: RecipeVariationBadgeDto | null;
  variations?: RecipeVariationBadgeDto[];
}

export interface RecipeQueryParameters {
  search?: string | null;
  status?: RecipeStatus | null;
  difficulty?: RecipeDifficulty | null;
  maxTotalTimeMinutes?: number | null;
  maxActiveTimeMinutes?: number | null;
  foodItemId?: string | null;
  collectionId?: string | null;
  tagIds?: string[] | null;
  minRating?: number | null;
  forgottenFavoritesOnly?: boolean;
  neverCookedOnly?: boolean;
  sourceBookTitle?: string | null;
  sortBy?: RecipeSortBy | null;
  sortDirection?: RecipeSortDirection | null;
  forgottenDaysThreshold?: number;
  page?: number;
  pageSize?: number;
  includeTotalCount?: boolean;
  fuzzySearch?: boolean;
  semanticSearch?: boolean;
}

export interface RandomRecipeQueryParameters {
  count?: number;
  status?: RecipeStatus | null;
  excludeIds?: string[] | null;
  collectionId?: string | null;
  tagIds?: string[] | null;
  maxTotalTimeMinutes?: number | null;
  maxActiveTimeMinutes?: number | null;
  difficulty?: RecipeDifficulty | null;
  forgottenFavoritesOnly?: boolean;
  neverCookedOnly?: boolean;
}

export interface RecipePagedResultDto {
  items: RecipeSummaryDto[];
  totalCount: number | null;
  pageNumber: number;
  pageSize: number;
  totalPages: number | null;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
  hasMore: boolean;
  isFuzzySearch: boolean;
}

export interface RecipeIngredientReplacementInput {
  displayName: string;
  quantity?: number | null;
  maxQuantity?: number | null;
  unit?: MeasurementUnit | null;
  customUnitName?: string | null;
  foodItemId?: string | null;
  preparationNote?: string | null;
}

export interface RecipeIngredientInput {
  sectionName?: string | null;
  quantity?: number | null;
  maxQuantity?: number | null;
  unit?: MeasurementUnit | null;
  customUnitName?: string | null;
  foodItemId?: string | null;
  linkedRecipeId?: string | null;
  displayName: string;
  preparationNote?: string | null;
  isOptional?: boolean;
  originalRawText?: string | null;
  alternativeMeasurement?: RecipeMeasurement | null;
  preferAlternativeMeasurement?: boolean;
  unresolvedRecipeTitle?: string | null;
  replacements?: RecipeIngredientReplacementInput[] | null;
}

export interface RecipeStepTimerInput {
  durationSeconds: number;
  label: string;
}

export interface RecipeStepInput {
  sectionName?: string | null;
  instruction: string;
  timers?: RecipeStepTimerInput[] | null;
  imagePath?: string | null;
}

export interface UpsertRecipeRequest {
  title: string;
  description?: string | null;
  status?: RecipeStatus;
  baseServings?: number;
  yieldDisplay?: string | null;
  prepTimeMinutes?: number | null;
  cookTimeMinutes?: number | null;
  totalTimeMinutes?: number | null;
  activeTimeMinutes?: number | null;
  passiveTimeMinutes?: number | null;
  storageReheatNotes?: string | null;
  difficulty?: RecipeDifficulty | null;
  sourceUrl?: string | null;
  sourceName?: string | null;
  sourceAuthor?: string | null;
  sourceBookTitle?: string | null;
  sourceBookPage?: number | null;
  ingredients?: RecipeIngredientInput[] | null;
  steps?: RecipeStepInput[] | null;
  coverImagePath?: string | null;
  thumbnailImagePath?: string | null;
  collectionIds?: string[] | null;
  tagIds?: string[] | null;
  extractedModel?: string | null;
  refinedModel?: string | null;
}

export interface UpdateRecipeOrganizationRequest {
  collectionIds?: string[] | null;
  tagIds?: string[] | null;
}

export interface SimilarRecipeDto {
  recipe: RecipeSummaryDto;
  similarityScore: number;
  matchReason: string;
}

export interface SourceBookOptionDto {
  title: string;
  recipeCount: number;
}

export interface BulkRecipeOrganizationRequest {
  recipeIds: string[];
  addCollectionIds?: string[] | null;
  removeCollectionIds?: string[] | null;
  addTagIds?: string[] | null;
  removeTagIds?: string[] | null;
}

export interface BulkRecipeOrganizationResultDto {
  updatedCount: number;
}

export type IngredientMatchSortBy = 'MatchedCount' | 'Readiness';

export interface MissingMatchIngredientDto {
  foodItemId?: string | null;
  displayName: string;
  quantity?: number | null;
  unit?: MeasurementUnit | null;
  customUnitName?: string | null;
}

export interface IngredientMatchRequest {
  foodItemIds: string[];
  excludeFoodItemIds?: string[] | null;
  maxTotalTimeMinutes?: number | null;
  maxActiveTimeMinutes?: number | null;
  collectionId?: string | null;
  tagIds?: string[] | null;
  sortBy?: IngredientMatchSortBy;
}

export interface IngredientMatchResultDto {
  recipe: RecipeSummaryDto;
  matchedCount: number;
  selectedOnHandCount: number;
  additionalNonStapleCount: number;
  pantryStaplesUsedCount: number;
  matchedIngredientNames: string[];
  missingNonStapleNames: string[];
  missingNonStapleItems?: MissingMatchIngredientDto[];
}

export interface CookLogDto {
  id: string;
  recipeId: string;
  cookedByUserId: string | null;
  cookedByDisplayName: string;
  cookedAt: string;
  servingsMade: number | null;
  rating: number | null;
  notes: string | null;
  photoImagePath: string | null;
  photoThumbnailPath: string | null;
  createdAt: string;
  modifiedAt: string;
}

export interface RecipeCookStatsSummaryDto {
  recipeId: string;
  timesCooked: number;
  lastCookedAt: string | null;
  averageRating: number | null;
  ratingCount: number;
  latestCookNote: string | null;
}

export interface CookLogMutationResultDto {
  cookLog: CookLogDto;
  recipeStats: RecipeCookStatsSummaryDto;
}

export interface UpsertCookLogRequest {
  cookedAt?: string | null;
  servingsMade?: number | null;
  rating?: number | null;
  notes?: string | null;
  photoImagePath?: string | null;
  photoThumbnailPath?: string | null;
  mealPlanEntryId?: string | null;
}

export interface CookLogCoverPromotionResultDto {
  recipeId: string;
  coverImagePath: string;
  thumbnailImagePath: string | null;
}

export interface CookJournalEntryDto {
  id: string;
  recipeId: string;
  recipeTitle: string;
  recipeSlug: string;
  recipeThumbnailImagePath: string | null;
  cookedByUserId: string | null;
  cookedByDisplayName: string;
  cookedAt: string;
  servingsMade: number | null;
  rating: number | null;
  notes: string | null;
  photoImagePath: string | null;
  photoThumbnailPath: string | null;
  createdAt: string;
  modifiedAt: string;
}

export interface CookJournalPagedResultDto {
  items: CookJournalEntryDto[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export type ExternalRecipeImportFormat = 'Auto' | 'Paprika' | 'Mealie' | 'Tandoor';

export interface ExternalRecipeImportResultDto {
  detectedFormat: string;
  importedCount: number;
  skippedCount: number;
  importedRecipeIds: string[];
  warnings: string[];
}

export interface RecipePreviewIngredient {
  id: string;
  index: number;
  sectionName?: string | null;
  quantity?: number | null;
  maxQuantity?: number | null;
  unit?: MeasurementUnit | null;
  customUnitName?: string | null;
  displayName: string;
  preparationNote?: string | null;
  isOptional?: boolean;
  isPantryStaple?: boolean;
  matchedFoodItemName?: string | null;
  alternativeMeasurement?: RecipeMeasurement | null;
  preferAlternativeMeasurement?: boolean;
  linkedRecipeId?: string | null;
  linkedRecipeTitle?: string | null;
  linkedRecipeSlug?: string | null;
  unresolvedRecipeTitle?: string | null;
  replacements?: RecipeIngredientReplacementDto[] | null;
}

export interface RecipePreviewStep {
  id: string;
  stepNumber: number;
  sectionName?: string | null;
  instruction: string;
  imagePath?: string | null;
  timers?: { durationSeconds: number; label?: string }[];
}

export interface RecipePreviewData {
  title: string;
  description?: string | null;
  baseServings: number;
  yieldDisplay?: string | null;
  prepTimeMinutes?: number | null;
  cookTimeMinutes?: number | null;
  totalTimeMinutes?: number | null;
  difficulty?: RecipeDifficulty | string | null;
  sourceName?: string | null;
  sourceAuthor?: string | null;
  sourceUrl?: string | null;
  sourceBookTitle?: string | null;
  sourceBookPage?: number | null;
  coverImagePath?: string | null;
  extractedModel?: string | null;
  refinedModel?: string | null;
  collections: { id?: string; name: string }[];
  tags: { id?: string; name: string; category?: string }[];
  ingredients: RecipePreviewIngredient[];
  steps: RecipePreviewStep[];
}

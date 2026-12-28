import { HttpClient, HttpParams } from '@angular/common/http';
import { Service, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { tap } from 'rxjs/operators';
import { apiUrl } from '../../api/api-url';
import { TaxonomyService } from '../taxonomy/taxonomy.service';
import {
  BulkRecipeOrganizationRequest,
  BulkRecipeOrganizationResultDto,
  CookJournalPagedResultDto,
  CookLogCoverPromotionResultDto,
  CookLogDto,
  CookLogMutationResultDto,
  DetectedStepAmountDto,
  ExternalRecipeImportFormat,
  ExternalRecipeImportResultDto,
  ForkRecipeRequest,
  IngredientMatchRequest,
  IngredientMatchResultDto,
  RandomRecipeQueryParameters,
  RecipeAttachmentDto,
  RecipeAutocompleteItemDto,
  RecipeDetailDto,
  RecipePagedResultDto,
  RecipeQueryParameters,
  RecipeSummaryDto,
  SimilarRecipeDto,
  SourceBookOptionDto,
  UpdateRecipeOrganizationRequest,
  UpsertCookLogRequest,
  UpsertRecipeRequest,
} from '../../models/recipe.models';

@Service()
export class RecipeService {
  private readonly http = inject(HttpClient);
  private readonly taxonomyService = inject(TaxonomyService, { optional: true });

  getRecipesPaged(query: RecipeQueryParameters): Observable<RecipePagedResultDto> {
    const params = this.buildRecipeQueryParams(query, true);

    return this.http.get<RecipePagedResultDto>(apiUrl('/recipes'), { params });
  }

  getRecipes(query?: RecipeQueryParameters): Observable<RecipeSummaryDto[]> {
    const params = this.buildRecipeQueryParams(query);
    return this.http.get<RecipeSummaryDto[]>(apiUrl('/recipes'), { params });
  }

  private buildRecipeQueryParams(query?: RecipeQueryParameters, paged = false): HttpParams {
    let params = new HttpParams();
    if (paged) {
      if (query?.page !== undefined && query?.page !== null) {
        params = params.set('page', query.page.toString());
      }
      if (query?.pageSize !== undefined && query?.pageSize !== null) {
        params = params.set('pageSize', query.pageSize.toString());
      }
      if (query?.includeTotalCount !== undefined && query?.includeTotalCount !== null) {
        params = params.set('includeTotalCount', query.includeTotalCount.toString());
      }
      if (query?.fuzzySearch !== undefined && query?.fuzzySearch !== null) {
        params = params.set('fuzzySearch', query.fuzzySearch.toString());
      }
    }
    if (query?.search) {
      params = params.set('search', query.search);
    }
    if (query?.status) {
      params = params.set('status', query.status);
    }
    if (query?.difficulty) {
      params = params.set('difficulty', query.difficulty);
    }
    if (query?.maxTotalTimeMinutes !== undefined && query?.maxTotalTimeMinutes !== null) {
      params = params.set('maxTotalTimeMinutes', query.maxTotalTimeMinutes.toString());
    }
    if (query?.maxActiveTimeMinutes !== undefined && query?.maxActiveTimeMinutes !== null) {
      params = params.set('maxActiveTimeMinutes', query.maxActiveTimeMinutes.toString());
    }
    if (query?.foodItemId) {
      params = params.set('foodItemId', query.foodItemId);
    }
    if (query?.collectionId) {
      params = params.set('collectionId', query.collectionId);
    }
    if (query?.tagIds && query.tagIds.length > 0) {
      for (const tagId of query.tagIds) {
        params = params.append('tagIds', tagId);
      }
    }
    if (query?.minRating !== undefined && query?.minRating !== null) {
      params = params.set('minRating', query.minRating.toString());
    }
    if (query?.forgottenFavoritesOnly !== undefined && query?.forgottenFavoritesOnly !== null) {
      params = params.set('forgottenFavoritesOnly', query.forgottenFavoritesOnly.toString());
    }
    if (query?.neverCookedOnly !== undefined && query?.neverCookedOnly !== null) {
      params = params.set('neverCookedOnly', query.neverCookedOnly.toString());
    }
    if (query?.sourceBookTitle) {
      params = params.set('sourceBookTitle', query.sourceBookTitle);
    }
    if (query?.sortBy) {
      params = params.set('sortBy', query.sortBy);
    }
    if (query?.sortDirection) {
      params = params.set('sortDirection', query.sortDirection);
    }
    if (query?.forgottenDaysThreshold !== undefined && query?.forgottenDaysThreshold !== null) {
      params = params.set('forgottenDaysThreshold', query.forgottenDaysThreshold.toString());
    }
    if (query?.semanticSearch !== undefined && query?.semanticSearch !== null) {
      params = params.set('semanticSearch', query.semanticSearch.toString());
    }
    return params;
  }

  autocompleteRecipes(
    query?: string | null,
    excludeRecipeId?: string | null,
    limit = 20,
  ): Observable<RecipeAutocompleteItemDto[]> {
    let params = new HttpParams().set('limit', limit.toString());
    if (query?.trim()) {
      params = params.set('query', query.trim());
    }
    if (excludeRecipeId) {
      params = params.set('excludeRecipeId', excludeRecipeId);
    }

    return this.http.get<RecipeAutocompleteItemDto[]>(apiUrl('/recipes/autocomplete'), { params });
  }

  getRecipeById(id: string): Observable<RecipeDetailDto> {
    return this.http.get<RecipeDetailDto>(apiUrl(`/recipes/${id}`));
  }

  getRandomRecipes(query?: RandomRecipeQueryParameters): Observable<RecipeDetailDto[]> {
    let params = new HttpParams();
    if (query?.count !== undefined && query?.count !== null) {
      params = params.set('count', query.count.toString());
    }
    if (query?.status) {
      params = params.set('status', query.status);
    }
    if (query?.excludeIds && query.excludeIds.length > 0) {
      for (const id of query.excludeIds) {
        params = params.append('excludeIds', id);
      }
    }
    if (query?.collectionId) {
      params = params.set('collectionId', query.collectionId);
    }
    if (query?.tagIds && query.tagIds.length > 0) {
      for (const tagId of query.tagIds) {
        params = params.append('tagIds', tagId);
      }
    }
    if (query?.maxTotalTimeMinutes !== undefined && query?.maxTotalTimeMinutes !== null) {
      params = params.set('maxTotalTimeMinutes', query.maxTotalTimeMinutes.toString());
    }
    if (query?.maxActiveTimeMinutes !== undefined && query?.maxActiveTimeMinutes !== null) {
      params = params.set('maxActiveTimeMinutes', query.maxActiveTimeMinutes.toString());
    }
    if (query?.difficulty) {
      params = params.set('difficulty', query.difficulty);
    }
    if (query?.forgottenFavoritesOnly) {
      params = params.set('forgottenFavoritesOnly', 'true');
    }
    if (query?.neverCookedOnly) {
      params = params.set('neverCookedOnly', 'true');
    }

    return this.http.get<RecipeDetailDto[]>(apiUrl('/recipes/random'), { params });
  }

  getSimilarRecipes(id: string, limit = 6): Observable<SimilarRecipeDto[]> {
    const params = new HttpParams().set('limit', limit.toString());
    return this.http.get<SimilarRecipeDto[]>(apiUrl(`/recipes/${id}/similar`), { params });
  }

  getSourceBooks(): Observable<SourceBookOptionDto[]> {
    return this.http.get<SourceBookOptionDto[]>(apiUrl('/recipes/source-books'));
  }

  bulkUpdateRecipeOrganization(
    request: BulkRecipeOrganizationRequest,
  ): Observable<BulkRecipeOrganizationResultDto> {
    return this.http
      .post<BulkRecipeOrganizationResultDto>(apiUrl('/recipes/bulk-organization'), request)
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  createRecipe(request: UpsertRecipeRequest): Observable<RecipeDetailDto> {
    return this.http
      .post<RecipeDetailDto>(apiUrl('/recipes'), request)
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  updateRecipe(id: string, request: UpsertRecipeRequest): Observable<RecipeDetailDto> {
    return this.http
      .put<RecipeDetailDto>(apiUrl(`/recipes/${id}`), request)
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  detectStepAmounts(instruction: string): Observable<DetectedStepAmountDto[]> {
    return this.http.post<DetectedStepAmountDto[]>(apiUrl('/recipes/step-amounts/detect'), {
      instruction,
    });
  }

  deleteRecipe(id: string): Observable<void> {
    return this.http
      .delete<void>(apiUrl(`/recipes/${id}`))
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  updateRecipeOrganization(
    id: string,
    request: UpdateRecipeOrganizationRequest,
  ): Observable<RecipeDetailDto> {
    return this.http
      .put<RecipeDetailDto>(apiUrl(`/recipes/${id}/organization`), request)
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  matchRecipesByIngredients(
    request: IngredientMatchRequest,
  ): Observable<IngredientMatchResultDto[]> {
    return this.http.post<IngredientMatchResultDto[]>(
      apiUrl('/recipes/match-ingredients'),
      request,
    );
  }

  addRecipeAttachment(
    recipeId: string,
    file: File,
    label?: string,
  ): Observable<RecipeAttachmentDto> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    if (label) {
      formData.append('label', label);
    }
    return this.http.post<RecipeAttachmentDto>(
      apiUrl(`/recipes/${recipeId}/attachments`),
      formData,
    );
  }

  deleteRecipeAttachment(recipeId: string, attachmentId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/recipes/${recipeId}/attachments/${attachmentId}`));
  }

  getCookLogs(recipeId: string): Observable<CookLogDto[]> {
    return this.http.get<CookLogDto[]>(apiUrl(`/recipes/${recipeId}/cook-logs`));
  }

  createCookLog(
    recipeId: string,
    request: UpsertCookLogRequest,
  ): Observable<CookLogMutationResultDto> {
    return this.http.post<CookLogMutationResultDto>(
      apiUrl(`/recipes/${recipeId}/cook-logs`),
      request,
    );
  }

  updateCookLog(
    recipeId: string,
    cookLogId: string,
    request: UpsertCookLogRequest,
  ): Observable<CookLogMutationResultDto> {
    return this.http.put<CookLogMutationResultDto>(
      apiUrl(`/recipes/${recipeId}/cook-logs/${cookLogId}`),
      request,
    );
  }

  deleteCookLog(recipeId: string, cookLogId: string): Observable<void> {
    return this.http.delete<void>(apiUrl(`/recipes/${recipeId}/cook-logs/${cookLogId}`));
  }

  refineRecipeNow(id: string): Observable<RecipeDetailDto> {
    return this.http.post<RecipeDetailDto>(apiUrl(`/recipes/${id}/refine-now`), {});
  }

  dismissRefinementFailure(id: string): Observable<RecipeDetailDto> {
    return this.http.delete<RecipeDetailDto>(apiUrl(`/recipes/${id}/refinement-status`));
  }

  forkRecipe(id: string, request?: ForkRecipeRequest): Observable<RecipeDetailDto> {
    return this.http
      .post<RecipeDetailDto>(apiUrl(`/recipes/${id}/fork`), request ?? {})
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  promoteCookLogPhotoToCover(
    recipeId: string,
    cookLogId: string,
  ): Observable<CookLogCoverPromotionResultDto> {
    return this.http.post<CookLogCoverPromotionResultDto>(
      apiUrl(`/recipes/${recipeId}/cook-logs/${cookLogId}/promote-cover`),
      {},
    );
  }

  getRecentCookJournal(query?: {
    page?: number;
    pageSize?: number;
    search?: string | null;
    minRating?: number | null;
    withNotesOnly?: boolean;
    withPhotosOnly?: boolean;
  }): Observable<CookJournalPagedResultDto> {
    let params = new HttpParams();
    if (query?.page) params = params.set('page', String(query.page));
    if (query?.pageSize) params = params.set('pageSize', String(query.pageSize));
    if (query?.search?.trim()) params = params.set('search', query.search.trim());
    if (query?.minRating) params = params.set('minRating', String(query.minRating));
    if (query?.withNotesOnly) params = params.set('withNotesOnly', 'true');
    if (query?.withPhotosOnly) params = params.set('withPhotosOnly', 'true');
    return this.http.get<CookJournalPagedResultDto>(apiUrl('/cook-logs/recent'), { params });
  }

  importExternalRecipes(
    file: File,
    format: ExternalRecipeImportFormat = 'Auto',
  ): Observable<ExternalRecipeImportResultDto> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('format', format);
    return this.http
      .post<ExternalRecipeImportResultDto>(apiUrl('/recipes/import-external'), formData)
      .pipe(tap(() => this.taxonomyService?.invalidateCache()));
  }

  exportCookbookMarkdown(collectionId?: string | null, recipeIds?: string[]): Observable<Blob> {
    let params = new HttpParams();
    if (collectionId) params = params.set('collectionId', collectionId);
    if (recipeIds?.length) {
      for (const id of recipeIds) params = params.append('recipeIds', id);
    }
    return this.http.get(apiUrl('/recipes/export/markdown'), {
      params,
      responseType: 'blob',
    });
  }

  exportCookbookPrintable(collectionId?: string | null, recipeIds?: string[]): Observable<Blob> {
    let params = new HttpParams();
    if (collectionId) params = params.set('collectionId', collectionId);
    if (recipeIds?.length) {
      for (const id of recipeIds) params = params.append('recipeIds', id);
    }
    return this.http.get(apiUrl('/recipes/export/printable'), {
      params,
      responseType: 'blob',
    });
  }
}

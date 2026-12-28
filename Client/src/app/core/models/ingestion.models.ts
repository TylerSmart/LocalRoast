import { FoodCategory } from './food-catalog.models';

export type PdfExtractionMode = 'DigitalText' | 'VisionRaster';

export interface IngestionSourceFileDto {
  pageNumber: number;
  originalFileName: string;
  urlPath: string;
  contentType: string;
  fileSizeBytes: number;
  width?: number | null;
  height?: number | null;
}

export interface PdfInspectionSummaryDto {
  totalPageCount: number;
  processedPageCount: number;
  totalExtractedCharacters: number;
  averageCharactersPerPage: number;
  extractionMode: PdfExtractionMode;
  renderedPageImages: IngestionSourceFileDto[];
}

export interface PromotePageToCoverRequest {
  pageNumber: number;
}

import {
  MeasurementUnit,
  RecipeDifficulty,
  RecipeMeasurement,
  RecipeStepTimerInput,
} from './recipe.models';

export type LlmProvider = 'Ollama' | 'OpenAiCompatible';

export type IngestionChannel = 'WebUrl' | 'RawText' | 'Images' | 'Pdf';

export type IngestionJobStatus =
  | 'Queued'
  | 'Preprocessing'
  | 'Extracting'
  | 'WaitingForLlmHost'
  | 'ReadyForReview'
  | 'Published'
  | 'Failed'
  | 'Discarded';

export type IngestionJobSortBy = 'CreatedAt' | 'ModifiedAt' | 'Name' | 'Confidence';

export type IngestionJobSortDirection = 'Asc' | 'Desc';

export interface LlmModelProfile {
  id: string;
  modelConfigurationId: string;
  modelConfigurationName: string;
  connectionId: string;
  connectionName: string;
  provider: LlmProvider;
  model: string;
  displayName: string;
  summary: string;
  enableThinking: boolean;
  temperature: number | null;
  topP: number | null;
  topK: number | null;
  contextWindowTokens: number;
  requestTimeoutSeconds: number;
  notes: string[];
  isDefault: boolean;
  assignedWorkflows: LlmWorkflow[];
  modifiedAt: string;
}

export interface UpsertLlmModelProfileRequest {
  modelConfigurationId: string;
  displayName: string;
  summary?: string | null;
  enableThinking?: boolean;
  temperature?: number | null;
  topP?: number | null;
  topK?: number | null;
  contextWindowTokens?: number;
  requestTimeoutSeconds?: number;
  notes?: string[];
}

export interface LlmSettingsDto {
  provider: LlmProvider;
  baseUrl: string;
  hasApiKey: boolean;
  apiKeyMasked: string | null;
  textModel: string | null;
  visionModel: string | null;
  ollamaKeepAlive: string;
  contextWindowTokens: number;
  requestTimeoutSeconds: number;
  autoPublishHighConfidenceText: boolean;
  enableThinking: boolean;
  enableIngestion: boolean;
  maxIngestionRetries: number;
  modifiedAt: string | null;
  ollamaCpuOnly?: boolean;
  temperature?: number | null;
  topP?: number | null;
  topK?: number | null;
  refineModel?: string | null;
  refineDuringIngestion?: boolean;
  refineDuringIdle?: boolean;
  refineEnableThinking?: boolean;
  refineTemperature?: number | null;
  refineTopP?: number | null;
  refineTopK?: number | null;
  refineRequestTimeoutSeconds?: number;
  enableRateLimitSafeguards?: boolean;
  maxConcurrentRequests?: number;
  requestsPerMinute?: number | null;
  dailyRequestQuota?: number | null;
  dailyQuotaResetTimezone?: string;
  dailyQuotaResetTime?: string;
  autoResumeQueue?: boolean;
  pausedUntilUtc?: string | null;
  pauseReason?: string | null;
  embeddingModel?: string | null;
  textModelProfileId?: string | null;
  visionModelProfileId?: string | null;
  refineModelProfileId?: string | null;
  embeddingModelProfileId?: string | null;
}

export type LlmWorkflow = 'Text' | 'Vision' | 'Refinement' | 'Embedding';

/** A saved machine or provider: where requests go, how to authenticate and its limits. */
export interface LlmConnectionDto {
  id: string;
  name: string;
  provider: LlmProvider;
  baseUrl: string;
  hasApiKey: boolean;
  apiKeyMasked: string | null;
  ollamaKeepAlive: string;
  ollamaCpuOnly: boolean;
  enableRateLimitSafeguards: boolean;
  maxConcurrentRequests: number;
  requestsPerMinute: number | null;
  dailyRequestQuota: number | null;
  dailyQuotaResetTimezone: string;
  dailyQuotaResetTime: string;
  modelConfigurationCount: number;
  modifiedAt: string;
}

export interface UpsertLlmConnectionRequest {
  name: string;
  provider: LlmProvider;
  baseUrl: string;
  apiKey?: string | null;
  clearApiKey?: boolean;
  ollamaKeepAlive: string;
  ollamaCpuOnly: boolean;
  enableRateLimitSafeguards: boolean;
  maxConcurrentRequests: number;
  requestsPerMinute: number | null;
  dailyRequestQuota: number | null;
  dailyQuotaResetTimezone: string;
  dailyQuotaResetTime: string;
}

/** A unique saved model on a connection together with optional hardware placement and per-model rate limits. */
export interface LlmModelConfigurationDto {
  id: string;
  name: string;
  connectionId: string;
  connectionName: string;
  provider: LlmProvider;
  model: string;
  ollamaGpuLayers: number | null;
  maxConcurrentRequests: number | null;
  requestsPerMinute: number | null;
  dailyRequestQuota: number | null;
  dailyQuotaResetTimezone: string | null;
  dailyQuotaResetTime: string | null;
  defaultProfileId: string;
  profileCount: number;
  assignedWorkflows: LlmWorkflow[];
  modifiedAt: string;
}

export interface UpsertLlmModelConfigurationRequest {
  name: string;
  connectionId: string;
  model: string;
  ollamaGpuLayers: number | null;
  maxConcurrentRequests: number | null;
  requestsPerMinute: number | null;
  dailyRequestQuota: number | null;
  dailyQuotaResetTimezone: string | null;
  dailyQuotaResetTime: string | null;
}

export interface UpdateLlmWorkflowsRequest {
  textModelProfileId: string | null;
  visionModelProfileId: string | null;
  refineModelProfileId: string | null;
  embeddingModelProfileId?: string | null;
  autoPublishHighConfidenceText: boolean;
  maxIngestionRetries: number;
  enableIngestion: boolean;
  autoResumeQueue: boolean;
  refineDuringIngestion?: boolean;
  refineDuringIdle?: boolean;
}

export interface UpdateLlmSettingsRequest {
  provider?: LlmProvider;
  baseUrl?: string;
  apiKey?: string | null;
  clearApiKey?: boolean;
  textModel?: string | null;
  visionModel?: string | null;
  ollamaKeepAlive?: string;
  contextWindowTokens?: number;
  requestTimeoutSeconds?: number;
  autoPublishHighConfidenceText?: boolean;
  enableThinking?: boolean;
  enableIngestion?: boolean;
  maxIngestionRetries?: number;
  ollamaCpuOnly?: boolean;
  temperature?: number | null;
  topP?: number | null;
  topK?: number | null;
  refineModel?: string | null;
  refineDuringIngestion?: boolean;
  refineDuringIdle?: boolean;
  refineEnableThinking?: boolean;
  refineTemperature?: number | null;
  refineTopP?: number | null;
  refineTopK?: number | null;
  refineRequestTimeoutSeconds?: number;
  enableRateLimitSafeguards?: boolean;
  maxConcurrentRequests?: number;
  requestsPerMinute?: number | null;
  dailyRequestQuota?: number | null;
  dailyQuotaResetTimezone?: string;
  dailyQuotaResetTime?: string;
  autoResumeQueue?: boolean;
  pausedUntilUtc?: string | null;
  pauseReason?: string | null;
}

export interface TestLlmConnectionRequest {
  provider?: LlmProvider | null;
  baseUrl?: string | null;
  apiKey?: string | null;
  clearApiKey?: boolean;
  timeoutSeconds?: number | null;
  connectionId?: string | null;
}

export interface LlmConnectionTestResultDto {
  isReachable: boolean;
  provider: LlmProvider;
  normalizedBaseUrl: string;
  latencyMs: number;
  models: string[];
  errorMessage: string | null;
}

export interface ScrapedWebRecipePayload {
  sourceUrl: string;
  pageTitle: string | null;
  siteName: string | null;
  author: string | null;
  primaryImageUrl: string | null;
  hasJsonLdRecipe: boolean;
  rawIngredientLines: string[];
  rawInstructionLines: string[];
  yieldText: string | null;
  prepTimeIso: string | null;
  cookTimeIso: string | null;
  totalTimeIso: string | null;
  cleanedBodyText: string | null;
}

export interface IngestionDraftReplacementDto {
  displayName: string;
  quantity?: number | null;
  maxQuantity?: number | null;
  unit?: MeasurementUnit | null;
  customUnitName?: string | null;
  preparationNote?: string | null;
  matchedFoodItemId?: string | null;
  matchedFoodItemName?: string | null;
  isNewFoodItem?: boolean;
  createNewFoodItem?: boolean;
  proposedFoodItemName?: string | null;
  suggestedCategory?: FoodCategory | null;
  suggestedIsPantryStaple?: boolean;
}

export interface IngestionDraftIngredientDto {
  sortOrder: number;
  sectionName: string | null;
  originalRawText: string | null;
  quantity: number | null;
  maxQuantity: number | null;
  unit: MeasurementUnit | null;
  customUnitName: string | null;
  displayName: string;
  preparationNote: string | null;
  isOptional: boolean;
  matchedFoodItemId: string | null;
  matchedFoodItemName: string | null;
  isNewFoodItem: boolean;
  createNewFoodItem?: boolean;
  proposedFoodItemName: string | null;
  suggestedIsPantryStaple: boolean;
  alternativeMeasurement?: RecipeMeasurement | null;
  preferAlternativeMeasurement?: boolean;
  suggestedCategory?: FoodCategory | null;
  isRecipeReference?: boolean;
  referencedRecipeTitle?: string | null;
  matchedRecipeId?: string | null;
  matchedRecipeTitle?: string | null;
  matchedRecipeSlug?: string | null;
  replacements?: IngestionDraftReplacementDto[] | null;
}

export interface IngestionDraftStepDto {
  stepNumber: number;
  sectionName: string | null;
  instruction: string;
  timers: RecipeStepTimerInput[];
  imagePath: string | null;
}

export interface IngestionExtractedDraftDto {
  title: string;
  description: string | null;
  baseServings: number;
  yieldDisplay: string | null;
  prepTimeMinutes: number | null;
  cookTimeMinutes: number | null;
  totalTimeMinutes: number | null;
  difficulty: RecipeDifficulty | null;
  sourceUrl: string | null;
  sourceName: string | null;
  sourceAuthor: string | null;
  coverImagePath: string | null;
  thumbnailImagePath: string | null;
  suggestedCollectionIds: string[] | null;
  suggestedTagIds: string[] | null;
  ingredients: IngestionDraftIngredientDto[];
  steps: IngestionDraftStepDto[];
  confidenceScore: number;
  sourceBookTitle?: string | null;
  sourceBookPage?: number | null;
  retainSourceAttachments?: boolean;
  extractedModel?: string | null;
  refinedModel?: string | null;
  proposedTagNames?: string[] | null;
  measurementWarnings?: string[] | null;
  qualityWarnings?: string[] | null;
  validationIssues?: string[] | null;
}

export interface IngestionDiagnosticTargetDto {
  message: string;
  severity: 'error' | 'warning';
  ingredientIndex?: number | null;
  stepNumber?: number | null;
}

export interface IngestionReviewDiagnosticsDto {
  validationIssues: string[];
  qualityWarnings: string[];
  targetedDiagnostics?: IngestionDiagnosticTargetDto[];
}

export interface EnqueueWebUrlIngestionRequest {
  urls: string[];
}

export interface EnqueueRawTextIngestionRequest {
  rawText: string;
  titleHint?: string | null;
  sourceName?: string | null;
  sourceAuthor?: string | null;
  sourceBookTitle?: string | null;
  sourceBookPage?: number | null;
  coverImagePath?: string | null;
  thumbnailImagePath?: string | null;
  collectionIds?: string[] | null;
  autoPublish?: boolean;
}

export interface EnqueuePdfBatchMetadata {
  sourceBookTitle?: string | null;
  splitMultiPage?: boolean;
}

export interface IngestionQueueSummaryDto {
  readyForReviewCount: number;
  activeProcessingCount: number;
  waitingForLlmHostCount: number;
  failedCount: number;
  allCount?: number;
  publishedCount?: number;
}

export interface IngestionJobSummaryDto {
  id: string;
  channel: IngestionChannel;
  status: IngestionJobStatus;
  displayTitle: string;
  sourceUrl: string | null;
  thumbnailImagePath: string | null;
  confidenceScore: number | null;
  statusDetail: string | null;
  attemptCount: number;
  nextRetryAt: string | null;
  resultingRecipeId: string | null;
  resultingRecipeSlug: string | null;
  submittedByUsername: string | null;
  createdAt: string;
  modifiedAt: string;
  sourceFileCount?: number;
  extractedModel?: string | null;
  refinedModel?: string | null;
  refinedAt?: string | null;
  refinementRunNowRequested?: boolean;
}

export interface IngestionJobDetailDto {
  id: string;
  channel: IngestionChannel;
  status: IngestionJobStatus;
  displayTitle: string;
  sourceUrl: string | null;
  rawText: string | null;
  scrapedPage: ScrapedWebRecipePayload | null;
  normalizedSourceText: string | null;
  downloadedCoverImagePath: string | null;
  downloadedThumbnailImagePath: string | null;
  extractedDraft: IngestionExtractedDraftDto | null;
  confidenceScore: number | null;
  statusDetail: string | null;
  attemptCount: number;
  nextRetryAt: string | null;
  processedAt: string | null;
  resultingRecipeId: string | null;
  resultingRecipeSlug: string | null;
  submittedByUsername: string | null;
  createdAt: string;
  modifiedAt: string;
  sourceFiles?: IngestionSourceFileDto[];
  pdfInspection?: PdfInspectionSummaryDto | null;
  sourceBookTitle?: string | null;
  sourceBookPage?: number | null;
  extractedModel?: string | null;
  refinedModel?: string | null;
  refinedAt?: string | null;
  refinementRunNowRequested?: boolean;
}

export interface RetryWaitingJobsResultDto {
  requeuedCount: number;
}

export interface RetryBatchJobsRequest {
  jobIds?: string[];
  filter?: string;
  search?: string;
}

export interface RetryBatchJobsResultDto {
  requeuedCount: number;
}

export type IngestionRealtimeSyncState = 'disconnected' | 'connecting' | 'live' | 'reconnecting';

export type LlmWorkloadKind =
  | 'RecipeIngestion'
  | 'JobRefinement'
  | 'RecipeRefinement'
  | 'EmbeddingSync'
  | 'MealPlanDraft'
  | 'KitchenHelper';

export type LlmWorkloadStatus = 'Running' | 'Completed' | 'Failed' | 'Canceled';

export type LlmWorkflowSegmentState = 'Pending' | 'Active' | 'Completed' | 'Skipped' | 'Failed';

export type LlmCallPhase =
  'WaitingForModel' | 'Thinking' | 'GeneratingOutput' | 'Completed' | 'Failed';

export interface LlmWorkflowSegmentDto {
  key: string;
  label: string;
  state: LlmWorkflowSegmentState;
  subStatus?: string | null;
  startedAtUtc?: string | null;
  completedAtUtc?: string | null;
}

export interface LlmCallTraceDto {
  callId: string;
  stageKey: string;
  stageLabel: string;
  model: string;
  thinkingEnabled: boolean;
  phase: LlmCallPhase;
  thinkingText: string;
  outputText: string;
  startedAtUtc: string;
  thinkingCompletedAtUtc?: string | null;
  completedAtUtc?: string | null;
  evalCount?: number | null;
  tokensPerSecond?: number | null;
  errorMessage?: string | null;
}

export interface LlmActiveWorkloadDto {
  workloadId: string;
  kind: LlmWorkloadKind;
  status: LlmWorkloadStatus;
  title: string;
  startedAtUtc: string;
  jobId?: string | null;
  recipeId?: string | null;
  channel?: IngestionChannel | null;
  subtitle?: string | null;
  thumbnailUrl?: string | null;
  activeModel?: string | null;
  statusDetail?: string | null;
  completedAtUtc?: string | null;
  segments: LlmWorkflowSegmentDto[];
  calls: LlmCallTraceDto[];
}

export interface IngestionLiveSnapshotDto {
  activeWorkloads: LlmActiveWorkloadDto[];
  recentWorkloads: LlmActiveWorkloadDto[];
}

export interface LlmWorkloadMetaUpdatedDto {
  workloadId: string;
  status: LlmWorkloadStatus;
  title: string;
  subtitle?: string | null;
  thumbnailUrl?: string | null;
  activeModel?: string | null;
  statusDetail?: string | null;
  completedAtUtc?: string | null;
  segments: LlmWorkflowSegmentDto[];
}

export interface LlmCallStartedDto {
  workloadId: string;
  call: LlmCallTraceDto;
}

export interface LlmCallStreamDeltaDto {
  workloadId: string;
  callId: string;
  phase: LlmCallPhase;
  thinkingDelta?: string | null;
  outputDelta?: string | null;
  thinkingCompletedAtUtc?: string | null;
  evalCount?: number | null;
  tokensPerSecond?: number | null;
}

export interface LlmCallCompletedDto {
  workloadId: string;
  callId: string;
  phase: LlmCallPhase;
  thinkingCompletedAtUtc?: string | null;
  completedAtUtc: string;
  evalCount?: number | null;
  tokensPerSecond?: number | null;
  errorMessage?: string | null;
}

export interface IngestionQueueChangedEventDto {
  reason: string;
  jobId?: string | null;
  summary?: IngestionQueueSummaryDto | null;
  enableIngestion?: boolean | null;
  pausedUntilUtc?: string | null;
  pauseReason?: string | null;
}

export interface DuplicateUrlMatchDto {
  url: string;
  normalizedUrl: string;
  existingRecipeId?: string | null;
  existingRecipeTitle?: string | null;
  existingJobId?: string | null;
  existingJobStatus?: IngestionJobStatus | null;
  existingJobTitle?: string | null;
}

export interface RevalidateReviewInboxResultDto {
  scannedCount: number;
  promotedCount: number;
  updatedCount: number;
  remainingReviewCount: number;
  promotedRecipeIds: string[];
}

export interface BulkIngestionJobActionRequest {
  jobIds: string[];
  action: 'publish' | 'discard';
}

export interface BulkIngestionJobActionResultDto {
  succeededCount: number;
  skippedCount: number;
  errors: string[];
  publishedRecipeIds: string[];
}

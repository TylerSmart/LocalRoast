using App.Core.Recipes;

namespace App.Data.Entities;

public sealed class Recipe : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Title { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string? Description { get; set; }

    public RecipeStatus Status { get; set; } = RecipeStatus.Published;

    public decimal BaseServings { get; set; } = 4m;

    public string? YieldDisplay { get; set; }

    public int? PrepTimeMinutes { get; set; }

    public int? CookTimeMinutes { get; set; }

    public int? TotalTimeMinutes { get; set; }

    public int? ActiveTimeMinutes { get; set; }

    public int? PassiveTimeMinutes { get; set; }

    public string? StorageReheatNotes { get; set; }

    public RecipeDifficulty? Difficulty { get; set; }

    public string? SourceUrl { get; set; }

    public string? SourceName { get; set; }

    public string? SourceAuthor { get; set; }

    public string? SourceBookTitle { get; set; }

    public int? SourceBookPage { get; set; }

    public string? CoverImagePath { get; set; }

    public string? ThumbnailImagePath { get; set; }

    public string? ExtractedModel { get; set; }

    public string? RefinedModel { get; set; }

    /// <summary>Tracks user-requested on-demand refinement state for this recipe.</summary>
    public RecipeRefinementStatus RefinementStatus { get; set; } = RecipeRefinementStatus.None;

    public DateTimeOffset? RefinementRequestedAt { get; set; }

    public string? RefinementStatusDetail { get; set; }

    public int TimesCooked { get; set; }

    public DateTimeOffset? LastCookedAt { get; set; }

    public decimal? AverageRating { get; set; }

    public int RatingCount { get; set; }

    public Guid? ParentRecipeId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public Recipe? ParentRecipe { get; set; }

    public ICollection<Recipe> ChildVariations { get; set; } = new List<Recipe>();

    public ICollection<RecipeIngredient> Ingredients { get; set; } = new List<RecipeIngredient>();

    public ICollection<RecipeIngredient> ReferencedAsSubRecipeIn { get; set; } =
        new List<RecipeIngredient>();

    public ICollection<RecipeStep> Steps { get; set; } = new List<RecipeStep>();

    public ICollection<RecipeCollection> RecipeCollections { get; set; } =
        new List<RecipeCollection>();

    public ICollection<RecipeTag> RecipeTags { get; set; } = new List<RecipeTag>();

    public ICollection<ShareLink> ShareLinks { get; set; } = new List<ShareLink>();

    public ICollection<IngestionJob> IngestionJobs { get; set; } = new List<IngestionJob>();

    public ICollection<RecipeAttachment> Attachments { get; set; } = new List<RecipeAttachment>();

    public ICollection<MealPlanEntry> MealPlanEntries { get; set; } = new List<MealPlanEntry>();

    public ICollection<MealPlanTemplateItem> MealPlanTemplateItems { get; set; } =
        new List<MealPlanTemplateItem>();

    public ICollection<CookLog> CookLogs { get; set; } = new List<CookLog>();

    public ICollection<RecipeEmbedding> Embeddings { get; set; } = new List<RecipeEmbedding>();
}

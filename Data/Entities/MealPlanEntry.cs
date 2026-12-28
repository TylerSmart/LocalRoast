using App.Core.MealPlans;

namespace App.Data.Entities;

public sealed class MealPlanEntry : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateOnly WeekStartDate { get; set; }

    public bool IsOnDeck { get; set; }

    public DateOnly? ScheduledDate { get; set; }

    public MealSlot? Slot { get; set; }

    public int SortOrder { get; set; }

    public MealPlanEntryType EntryType { get; set; } = MealPlanEntryType.Recipe;

    public Guid? RecipeId { get; set; }

    public decimal? TargetServings { get; set; }

    public bool IsLeftovers { get; set; }

    public Guid? SourceMealPlanEntryId { get; set; }

    public string? CustomTitle { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public Guid? CookLogId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public Recipe? Recipe { get; set; }

    public CookLog? CookLog { get; set; }

    public MealPlanEntry? SourceMealPlanEntry { get; set; }

    public ICollection<MealPlanEntry> DerivedLeftoverEntries { get; set; } =
        new List<MealPlanEntry>();
}

using System.Text.Json.Serialization;

namespace App.Core.Recipes;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExternalRecipeImportFormat
{
    Auto = 0,
    Paprika = 1,
    Mealie = 2,
    Tandoor = 3,
}

public sealed record ParsedExternalIngredient(
    string DisplayName,
    decimal? Quantity = null,
    decimal? MaxQuantity = null,
    MeasurementUnit? Unit = null,
    string? CustomUnitName = null,
    string? PreparationNote = null,
    string? SectionName = null,
    string? OriginalRawText = null
);

public sealed record ParsedExternalRecipe(
    string Title,
    string? Description = null,
    decimal BaseServings = 4m,
    string? YieldDisplay = null,
    int? PrepTimeMinutes = null,
    int? CookTimeMinutes = null,
    int? TotalTimeMinutes = null,
    int? ActiveTimeMinutes = null,
    int? PassiveTimeMinutes = null,
    string? SourceName = null,
    string? SourceAuthor = null,
    string? SourceUrl = null,
    string? StorageReheatNotes = null,
    IReadOnlyList<string>? TagNames = null,
    IReadOnlyList<string>? CollectionNames = null,
    IReadOnlyList<ParsedExternalIngredient>? Ingredients = null,
    IReadOnlyList<string>? Steps = null,
    byte[]? PhotoBytes = null,
    string? PhotoFileName = null
);

public sealed record ExternalRecipeImportResultDto(
    string DetectedFormat,
    int ImportedCount,
    int SkippedCount,
    IReadOnlyList<Guid> ImportedRecipeIds,
    IReadOnlyList<string> Warnings
);

public interface IExternalRecipeImportService
{
    Task<ExternalRecipeImportResultDto> ImportAsync(
        Stream fileStream,
        string fileName,
        ExternalRecipeImportFormat format = ExternalRecipeImportFormat.Auto,
        CancellationToken cancellationToken = default
    );
}

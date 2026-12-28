using App.Core.Recipes;

namespace App.Core.UnitTests;

[TestClass]
public sealed class RecipeExportFormatterTests
{
    private static RecipeDetailDto BuildSampleRecipe(
        string title,
        string instruction,
        string? description = null
    )
    {
        var now = DateTimeOffset.UtcNow;
        return new RecipeDetailDto(
            Id: Guid.NewGuid(),
            Title: title,
            Slug: title.ToLowerInvariant().Replace(' ', '-'),
            Description: description ?? "A delicious homemade recipe.",
            Status: RecipeStatus.Published,
            BaseServings: 4m,
            YieldDisplay: "4 bowls",
            PrepTimeMinutes: 10,
            CookTimeMinutes: 20,
            TotalTimeMinutes: 30,
            Difficulty: RecipeDifficulty.Easy,
            SourceUrl: "https://example.com/recipe",
            SourceName: "Kitchen Notes",
            SourceAuthor: "Chef Alex",
            SourceBookTitle: null,
            SourceBookPage: null,
            CoverImagePath: null,
            ThumbnailImagePath: null,
            TimesCooked: 2,
            LastCookedAt: now,
            AverageRating: 4.5m,
            Ingredients:
            [
                new RecipeIngredientDto(
                    Id: Guid.NewGuid(),
                    SortOrder: 0,
                    SectionName: "Base",
                    Quantity: 2m,
                    MaxQuantity: null,
                    Unit: MeasurementUnit.Cup,
                    CustomUnitName: null,
                    FoodItemId: null,
                    FoodItemName: "Broth",
                    IsPantryStaple: false,
                    LinkedRecipeId: null,
                    LinkedRecipeTitle: null,
                    LinkedRecipeSlug: null,
                    DisplayName: "Vegetable Broth",
                    PreparationNote: "warm",
                    IsOptional: false,
                    OriginalRawText: null
                ),
            ],
            Steps:
            [
                new RecipeStepDto(
                    Id: Guid.NewGuid(),
                    StepNumber: 1,
                    SectionName: null,
                    Instruction: instruction,
                    ImagePath: null,
                    Timers: []
                ),
            ],
            LinkedSubRecipes: [],
            CreatedAt: now,
            CreatedBy: "tester",
            ModifiedAt: now,
            ModifiedBy: "tester",
            ActiveTimeMinutes: 10,
            PassiveTimeMinutes: 20,
            StorageReheatNotes: "Keep chilled for up to 3 days."
        );
    }

    [TestMethod]
    public void FormatMarkdownCookbook_IncludesTocAndHumanizesInlineTokens()
    {
        var r1 = BuildSampleRecipe(
            "Hearty Stew",
            "Simmer ||{\"type\":\"ing\",\"label\":\"Vegetable Broth\"}|| for ||{\"type\":\"timer\",\"label\":\"15 minutes\",\"durationSeconds\":900}||."
        );
        var r2 = BuildSampleRecipe("Quick Salad", "Toss greens lightly.");

        var markdown = RecipeExportFormatter.FormatMarkdownCookbook([r1, r2], "Test Book");

        StringAssert.Contains(markdown, "# Test Book");
        StringAssert.Contains(markdown, "## Table of Contents");
        StringAssert.Contains(markdown, "- [Hearty Stew](#hearty-stew)");
        StringAssert.Contains(markdown, "- [Quick Salad](#quick-salad)");
        StringAssert.Contains(markdown, "Vegetable Broth");
        StringAssert.Contains(markdown, "15 minutes");
        Assert.IsFalse(markdown.Contains("||{"), "Inline JSON tokens must be humanized.");
    }

    [TestMethod]
    public void FormatPrintableCookbookHtml_EscapesUserContentAndIncludesPrintStyles()
    {
        var xssTitle = "Spicy <script>alert(1)</script> Chili";
        var xssDescription = "<b>Bold</b> & \"quoted\"";
        var recipe = BuildSampleRecipe(xssTitle, "Cook carefully.", xssDescription);

        var html = RecipeExportFormatter.FormatPrintableCookbookHtml([recipe], "My <Cookbook>");

        StringAssert.Contains(html, "<!DOCTYPE html>");
        StringAssert.Contains(html, "@media print");
        StringAssert.Contains(html, "My &lt;Cookbook&gt;");
        StringAssert.Contains(html, "&lt;script&gt;alert(1)&lt;/script&gt;");
        Assert.IsFalse(html.Contains("<script>alert(1)</script>"));
        Assert.IsFalse(html.Contains("<b>Bold</b>"));
    }

    [TestMethod]
    public void HumanizeStepTokens_HandlesEmptyAndPlainStrings()
    {
        Assert.AreEqual(string.Empty, RecipeExportFormatter.HumanizeStepTokens(null));
        Assert.AreEqual("Mix gently.", RecipeExportFormatter.HumanizeStepTokens("Mix gently."));
    }
}

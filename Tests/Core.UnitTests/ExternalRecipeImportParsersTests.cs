using System.IO.Compression;
using System.Text;
using System.Text.Json;
using App.Core.Exceptions;
using App.Core.Recipes;

namespace App.Core.UnitTests;

[TestClass]
public sealed class ExternalRecipeImportParsersTests
{
    [TestMethod]
    public void Parse_PaprikaZipArchive_ExtractsRecipesWithIngredientsAndMetadata()
    {
        var paprikaJson = JsonSerializer.Serialize(
            new
            {
                name = "Classic Pancakes",
                description = "Fluffy weekend pancakes.",
                servings = "4 servings",
                prep_time = "10 min",
                cook_time = "15 min",
                total_time = "25 min",
                ingredients = "1 ½ cups all-purpose flour\n2 tbsp sugar\nFor the topping:\n¼ cup maple syrup",
                directions = "Whisk dry ingredients.\nCook on a hot griddle until golden.",
                source = "Mom's Binder",
                source_url = "https://example.com/pancakes",
                categories = new[] { "Breakfast", "Weekend" },
                difficulty = "Easy",
            }
        );

        using var archiveStream = new MemoryStream();
        using (var zip = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("classic-pancakes.paprikarecipe");
            using var entryStream = entry.Open();
            using var gzip = new GZipStream(entryStream, CompressionLevel.Fastest);
            var bytes = Encoding.UTF8.GetBytes(paprikaJson);
            gzip.Write(bytes, 0, bytes.Length);
        }
        archiveStream.Position = 0;

        var (format, recipes, warnings) = ExternalRecipeImportParsers.Parse(
            archiveStream,
            "my-export.paprikarecipes",
            ExternalRecipeImportFormat.Auto
        );

        Assert.AreEqual(ExternalRecipeImportFormat.Paprika, format);
        Assert.AreEqual(1, recipes.Count);
        Assert.AreEqual(0, warnings.Count);

        var recipe = recipes[0];
        Assert.AreEqual("Classic Pancakes", recipe.Title);
        Assert.AreEqual(4m, recipe.BaseServings);
        Assert.AreEqual(10, recipe.PrepTimeMinutes);
        Assert.AreEqual(15, recipe.CookTimeMinutes);
        Assert.AreEqual(25, recipe.TotalTimeMinutes);
        Assert.AreEqual("https://example.com/pancakes", recipe.SourceUrl);
        Assert.AreEqual(3, recipe.Ingredients!.Count);
        Assert.AreEqual(1.5m, recipe.Ingredients[0].Quantity);
        Assert.AreEqual(MeasurementUnit.Cup, recipe.Ingredients[0].Unit);
        Assert.AreEqual("For the topping", recipe.Ingredients[2].SectionName);
        Assert.AreEqual(0.25m, recipe.Ingredients[2].Quantity);
        Assert.AreEqual(2, recipe.Steps!.Count);
        CollectionAssert.Contains(recipe.TagNames!.ToList(), "Breakfast");
    }

    [TestMethod]
    public void Parse_SingleGzipPaprikaRecipe_Succeeds()
    {
        var json = JsonSerializer.Serialize(
            new
            {
                name = "Simple Salsa",
                ingredients = "4 tomatoes\n1/2 onion",
                directions = "Chop and toss together.",
            }
        );

        using var gzStream = new MemoryStream();
        using (var gzip = new GZipStream(gzStream, CompressionLevel.Fastest, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            gzip.Write(bytes, 0, bytes.Length);
        }
        gzStream.Position = 0;

        var (format, recipes, _) = ExternalRecipeImportParsers.Parse(
            gzStream,
            "salsa.paprikarecipe",
            ExternalRecipeImportFormat.Auto
        );

        Assert.AreEqual(ExternalRecipeImportFormat.Paprika, format);
        Assert.AreEqual(1, recipes.Count);
        Assert.AreEqual("Simple Salsa", recipes[0].Title);
        Assert.AreEqual(2, recipes[0].Ingredients!.Count);
        Assert.AreEqual(0.5m, recipes[0].Ingredients![1].Quantity);
    }

    [TestMethod]
    public void Parse_MealieJson_ParsesIsoDurationsIngredientsAndSteps()
    {
        var mealieJson = """
            {
              "name": "Garlic Butter Shrimp",
              "description": "Quick weeknight skillet.",
              "recipeServings": 2,
              "prepTime": "PT10M",
              "cookTime": "PT1H5M",
              "totalTime": "PT1H15M",
              "orgURL": "https://mealie.local/shrimp",
              "recipeIngredient": [
                { "note": "1 lb large shrimp", "quantity": 1, "unit": { "name": "lb" }, "food": { "name": "shrimp" } },
                { "note": "3 tbsp butter" }
              ],
              "recipeInstructions": [
                { "text": "Melt butter in a skillet." },
                { "text": "Saute shrimp until pink." }
              ],
              "tags": [{ "name": "Seafood" }]
            }
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(mealieJson));
        var (format, recipes, _) = ExternalRecipeImportParsers.Parse(
            stream,
            "shrimp.json",
            ExternalRecipeImportFormat.Auto
        );

        Assert.AreEqual(ExternalRecipeImportFormat.Mealie, format);
        Assert.AreEqual(1, recipes.Count);
        var recipe = recipes[0];
        Assert.AreEqual("Garlic Butter Shrimp", recipe.Title);
        Assert.AreEqual(2m, recipe.BaseServings);
        Assert.AreEqual(10, recipe.PrepTimeMinutes);
        Assert.AreEqual(65, recipe.CookTimeMinutes);
        Assert.AreEqual(75, recipe.TotalTimeMinutes);
        Assert.AreEqual(2, recipe.Ingredients!.Count);
        Assert.AreEqual(MeasurementUnit.Lb, recipe.Ingredients[0].Unit);
        Assert.AreEqual(2, recipe.Steps!.Count);
        CollectionAssert.Contains(recipe.TagNames!.ToList(), "Seafood");
    }

    [TestMethod]
    public void Parse_TandoorJson_ExtractsStepIngredientsAndKeywords()
    {
        var tandoorJson = """
            {
              "name": "Tomato Soup",
              "description": "Creamy roasted soup.",
              "servings": 4,
              "working_time": 15,
              "waiting_time": 30,
              "source_url": "https://tandoor.local/soup",
              "keywords": [{ "name": "Comfort Food" }],
              "steps": [
                {
                  "instruction": "Roast the tomatoes until blistered.",
                  "ingredients": [
                    { "amount": 2, "unit": { "name": "lb" }, "food": { "name": "roma tomatoes" } }
                  ]
                },
                {
                  "instruction": "Blend until smooth and season.",
                  "ingredients": [
                    { "amount": 1, "unit": { "name": "tsp" }, "food": { "name": "salt" } }
                  ]
                }
              ]
            }
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(tandoorJson));
        var (format, recipes, _) = ExternalRecipeImportParsers.Parse(
            stream,
            "soup.json",
            ExternalRecipeImportFormat.Auto
        );

        Assert.AreEqual(ExternalRecipeImportFormat.Tandoor, format);
        Assert.AreEqual(1, recipes.Count);
        var recipe = recipes[0];
        Assert.AreEqual("Tomato Soup", recipe.Title);
        Assert.AreEqual(15, recipe.PrepTimeMinutes);
        Assert.AreEqual(30, recipe.CookTimeMinutes);
        Assert.AreEqual(2, recipe.Ingredients!.Count);
        Assert.AreEqual(2, recipe.Steps!.Count);
        CollectionAssert.Contains(recipe.TagNames!.ToList(), "Comfort Food");
    }

    [TestMethod]
    public void Parse_EmptyStream_ThrowsDomainValidationException()
    {
        using var empty = new MemoryStream();
        try
        {
            ExternalRecipeImportParsers.Parse(empty, "empty.json");
            Assert.Fail("Expected DomainValidationException for empty stream.");
        }
        catch (DomainValidationException)
        {
            // Expected
        }
    }

    [TestMethod]
    public void ParseFlexibleDurationMinutes_HandlesIsoAndHumanStrings()
    {
        Assert.AreEqual(95, ExternalRecipeImportParsers.ParseFlexibleDurationMinutes("PT1H35M"));
        Assert.AreEqual(45, ExternalRecipeImportParsers.ParseFlexibleDurationMinutes("45 min"));
        Assert.AreEqual(120, ExternalRecipeImportParsers.ParseFlexibleDurationMinutes("2 hours"));
        Assert.IsNull(ExternalRecipeImportParsers.ParseFlexibleDurationMinutes("   "));
    }
}

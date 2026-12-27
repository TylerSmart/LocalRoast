using System.Text.Json;
using App.Core.Exceptions;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Data;
using App.Data.Entities;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class FoodCatalogMergeServiceTests
{
    private AppDbContext _dbContext = null!;
    private FoodCatalogService _service = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _dbContext = new AppDbContext(options);
        _service = new FoodCatalogService(_dbContext);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _dbContext.Dispose();
    }

    [TestMethod]
    public async Task MergeFoodItems_ValidationErrors_ThrowsDomainValidationException()
    {
        // Target is empty
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _service.MergeFoodItemsAsync(new MergeFoodItemsRequest(Guid.Empty, [Guid.NewGuid()]))
        );

        // Sources empty
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _service.MergeFoodItemsAsync(new MergeFoodItemsRequest(Guid.NewGuid(), []))
        );

        // Self-merge
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<DomainValidationException>(() =>
            _service.MergeFoodItemsAsync(new MergeFoodItemsRequest(id, [id]))
        );
    }

    [TestMethod]
    public async Task MergeFoodItems_TargetOrSourceNotFound_ThrowsNotFoundException()
    {
        var targetId = Guid.NewGuid();
        var sourceId = Guid.NewGuid();

        // Target missing
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.MergeFoodItemsAsync(new MergeFoodItemsRequest(targetId, [sourceId]))
        );

        // Create target, source missing
        var target = new FoodItem
        {
            Id = targetId,
            Name = "Garlic",
            NormalizedName = "garlic",
        };
        _dbContext.FoodItems.Add(target);
        await _dbContext.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            _service.MergeFoodItemsAsync(new MergeFoodItemsRequest(targetId, [sourceId]))
        );
    }

    [TestMethod]
    public async Task MergeFoodItems_RepointsRecipeIngredients_AndPreservesAliases()
    {
        var target = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Green Onion",
            NormalizedName = "green onion",
        };
        _dbContext.FoodItems.Add(target);

        var source1 = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Scallion",
            NormalizedName = "scallion",
        };
        source1.Aliases.Add(
            new FoodItemAlias
            {
                Id = Guid.NewGuid(),
                FoodItemId = source1.Id,
                Alias = "Spring Onion",
                NormalizedAlias = "spring onion",
            }
        );
        _dbContext.FoodItems.Add(source1);

        var source2 = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Salad Onion",
            NormalizedName = "salad onion",
        };
        _dbContext.FoodItems.Add(source2);

        var recipe = new Recipe
        {
            Id = Guid.NewGuid(),
            Title = "Fried Rice",
            Slug = "fried-rice",
        };
        var ing1 = new RecipeIngredient
        {
            Id = Guid.NewGuid(),
            RecipeId = recipe.Id,
            FoodItemId = source1.Id,
            DisplayName = "Scallions",
            Quantity = 2,
            Unit = MeasurementUnit.Bunch,
        };
        var ing2 = new RecipeIngredient
        {
            Id = Guid.NewGuid(),
            RecipeId = recipe.Id,
            FoodItemId = source2.Id,
            DisplayName = "Salad Onions",
            Quantity = 1,
            Unit = MeasurementUnit.Bunch,
        };
        recipe.Ingredients.Add(ing1);
        recipe.Ingredients.Add(ing2);
        _dbContext.Recipes.Add(recipe);

        await _dbContext.SaveChangesAsync();

        var result = await _service.MergeFoodItemsAsync(
            new MergeFoodItemsRequest(
                TargetFoodItemId: target.Id,
                SourceFoodItemIds: [source1.Id, source2.Id],
                KeepSourceNamesAsAliases: true
            )
        );

        Assert.AreEqual(2, result.MergedSourceCount);
        Assert.AreEqual(2, result.RepointedRecipeIngredientCount);
        Assert.IsTrue(result.AddedAliases.Contains("Scallion"));
        Assert.IsTrue(result.AddedAliases.Contains("Spring Onion"));
        Assert.IsTrue(result.AddedAliases.Contains("Salad Onion"));

        // Refresh target
        var refreshedTarget = await _dbContext
            .FoodItems.Include(f => f.Aliases)
            .FirstAsync(f => f.Id == target.Id);
        Assert.AreEqual(3, refreshedTarget.Aliases.Count);

        // Sources should be removed
        Assert.IsFalse(
            await _dbContext.FoodItems.AnyAsync(f => f.Id == source1.Id || f.Id == source2.Id)
        );

        // Recipe ingredients repointed to target
        var refreshedIng1 = await _dbContext.RecipeIngredients.FindAsync(ing1.Id);
        var refreshedIng2 = await _dbContext.RecipeIngredients.FindAsync(ing2.Id);
        Assert.AreEqual(target.Id, refreshedIng1!.FoodItemId);
        Assert.AreEqual(target.Id, refreshedIng2!.FoodItemId);
    }

    [TestMethod]
    public async Task MergeFoodItems_ConsolidatesShoppingListItems_WhenCompatibleDimensions()
    {
        var target = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Olive Oil",
            NormalizedName = "olive oil",
        };
        var source = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Extra Virgin Olive Oil",
            NormalizedName = "extra virgin olive oil",
        };
        _dbContext.FoodItems.AddRange(target, source);

        var list = new ShoppingList
        {
            Id = Guid.NewGuid(),
            Name = "Weekly Groceries",
            NormalizedName = "weekly groceries",
        };
        _dbContext.ShoppingLists.Add(list);

        var targetItem = new ShoppingListItem
        {
            Id = Guid.NewGuid(),
            ShoppingListId = list.Id,
            FoodItemId = target.Id,
            DisplayName = "Olive Oil",
            Quantity = 1,
            Unit = MeasurementUnit.Cup,
            Dimension = MeasurementDimension.Volume,
            IsChecked = false,
        };
        targetItem.Sources.Add(
            new ShoppingListItemSource
            {
                Id = Guid.NewGuid(),
                ShoppingListItemId = targetItem.Id,
                SourceLabel = "Recipe A",
                ContributedQuantity = 1,
            }
        );

        var sourceItem = new ShoppingListItem
        {
            Id = Guid.NewGuid(),
            ShoppingListId = list.Id,
            FoodItemId = source.Id,
            DisplayName = "Extra Virgin Olive Oil",
            Quantity = 2,
            Unit = MeasurementUnit.Tbsp,
            Dimension = MeasurementDimension.Volume,
            IsChecked = false,
        };
        sourceItem.Sources.Add(
            new ShoppingListItemSource
            {
                Id = Guid.NewGuid(),
                ShoppingListItemId = sourceItem.Id,
                SourceLabel = "Recipe B",
                ContributedQuantity = 2,
            }
        );

        _dbContext.ShoppingListItems.AddRange(targetItem, sourceItem);
        await _dbContext.SaveChangesAsync();

        var result = await _service.MergeFoodItemsAsync(
            new MergeFoodItemsRequest(
                TargetFoodItemId: target.Id,
                SourceFoodItemIds: [source.Id],
                KeepSourceNamesAsAliases: true
            )
        );

        Assert.AreEqual(1, result.MergedSourceCount);
        Assert.AreEqual(1, result.RepointedShoppingListItemCount);
        Assert.AreEqual(1, result.ConsolidatedShoppingListItemCount);

        var remainingItems = await _dbContext
            .ShoppingListItems.Include(i => i.Sources)
            .Where(i => i.ShoppingListId == list.Id)
            .ToListAsync();

        Assert.AreEqual(1, remainingItems.Count);
        var mergedItem = remainingItems[0];
        Assert.AreEqual(target.Id, mergedItem.FoodItemId);
        Assert.AreEqual(target.Name, mergedItem.DisplayName);
        Assert.AreEqual(2, mergedItem.Sources.Count);
    }

    [TestMethod]
    public async Task MergeFoodItems_UpdatesReadyForReviewIngestionDrafts()
    {
        var target = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Cilantro",
            NormalizedName = "cilantro",
        };
        var source = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "Fresh Coriander",
            NormalizedName = "fresh coriander",
        };
        _dbContext.FoodItems.AddRange(target, source);

        var draft = new IngestionExtractedDraftDto(
            Title: "Guacamole",
            Ingredients:
            [
                new IngestionDraftIngredientDto(
                    DisplayName: "Fresh Coriander",
                    MatchedFoodItemId: source.Id,
                    MatchedFoodItemName: source.Name
                ),
            ]
        );

        var job = new IngestionJob
        {
            Id = Guid.NewGuid(),
            Channel = IngestionChannel.RawText,
            Status = IngestionJobStatus.ReadyForReview,
            ExtractedDraftJson = JsonSerializer.Serialize(draft),
        };
        _dbContext.IngestionJobs.Add(job);
        await _dbContext.SaveChangesAsync();

        await _service.MergeFoodItemsAsync(
            new MergeFoodItemsRequest(TargetFoodItemId: target.Id, SourceFoodItemIds: [source.Id])
        );

        var updatedJob = await _dbContext.IngestionJobs.FindAsync(job.Id);
        var updatedDraft = JsonSerializer.Deserialize<IngestionExtractedDraftDto>(
            updatedJob!.ExtractedDraftJson!
        );
        Assert.IsNotNull(updatedDraft);
        Assert.AreEqual(target.Id, updatedDraft.Ingredients![0].MatchedFoodItemId);
        Assert.AreEqual(target.Name, updatedDraft.Ingredients[0].MatchedFoodItemName);
    }

    [TestMethod]
    public async Task MergeFoodItems_TargetRename_SelectiveAliases_AndInPlaceRecipePatches_PreservesIngredientIds()
    {
        var target = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breasts",
            NormalizedName = "chicken breasts",
        };
        var sourceTrim = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "skiness chicken breast",
            NormalizedName = "skiness chicken breast",
        };
        var sourceSynonym = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "poultry breast",
            NormalizedName = "poultry breast",
        };
        _dbContext.FoodItems.AddRange(target, sourceTrim, sourceSynonym);

        var recipeId = Guid.NewGuid();
        var ingId = Guid.NewGuid();
        var originalModified = DateTimeOffset.UtcNow.AddDays(-2);
        var recipe = new Recipe
        {
            Id = recipeId,
            Title = "Lemon Chicken",
            Slug = "lemon-chicken",
            ModifiedAt = originalModified,
        };
        var ing = new RecipeIngredient
        {
            Id = ingId,
            RecipeId = recipeId,
            FoodItemId = sourceTrim.Id,
            DisplayName = "skiness chicken breasts",
            PreparationNote = "pounded thin",
            Quantity = 2,
            Unit = MeasurementUnit.Lb,
        };
        ing.Replacements.Add(
            new RecipeIngredientReplacement
            {
                Id = Guid.NewGuid(),
                RecipeIngredientId = ingId,
                FoodItemId = sourceTrim.Id,
                DisplayName = "boneless, skinless chicken breasts",
                PreparationNote = null,
            }
        );
        recipe.Ingredients.Add(ing);
        recipe.Steps.Add(
            new RecipeStep
            {
                Id = Guid.NewGuid(),
                RecipeId = recipeId,
                StepNumber = 1,
                Instruction =
                    $"Sear ||{{\"type\":\"ingredient\",\"ingredientId\":\"{ingId}\",\"ingredient\":\"chicken breasts\",\"amount\":2,\"unit\":\"lb\"}}||.",
            }
        );
        _dbContext.Recipes.Add(recipe);
        await _dbContext.SaveChangesAsync();

        var result = await _service.MergeFoodItemsAsync(
            new MergeFoodItemsRequest(
                TargetFoodItemId: target.Id,
                SourceFoodItemIds: [sourceTrim.Id, sourceSynonym.Id],
                KeepSourceNamesAsAliases: true,
                TargetCanonicalName: "chicken breast",
                ExplicitAliasesToKeep: ["poultry breast"],
                RecipeIngredientPatches:
                [
                    new RecipeIngredientMergePatchInput(
                        ingId,
                        "chicken breasts",
                        "skinless, pounded thin"
                    ),
                ]
            )
        );

        Assert.AreEqual("chicken breast", result.TargetFoodItem.Name);
        Assert.AreEqual(2, result.MergedSourceCount);
        Assert.AreEqual(1, result.RepointedRecipeIngredientCount);
        Assert.AreEqual(1, result.UpdatedRecipeIngredientCount);
        Assert.HasCount(1, result.AddedAliases);
        Assert.AreEqual("poultry breast", result.AddedAliases[0]);
        Assert.IsFalse(result.TargetFoodItem.Aliases.Contains("skiness chicken breast"));

        var updatedIng = await _dbContext
            .RecipeIngredients.Include(ri => ri.Replacements)
            .FirstAsync(ri => ri.Id == ingId);
        Assert.AreEqual(target.Id, updatedIng.FoodItemId);
        Assert.AreEqual("chicken breasts", updatedIng.DisplayName);
        Assert.AreEqual("skinless, pounded thin", updatedIng.PreparationNote);
        Assert.AreEqual("chicken breasts", updatedIng.Replacements.First().DisplayName);
        Assert.AreEqual("boneless, skinless", updatedIng.Replacements.First().PreparationNote);

        var updatedStep = await _dbContext.RecipeSteps.FirstAsync(s => s.RecipeId == recipeId);
        Assert.Contains(ingId.ToString(), updatedStep.Instruction);

        var updatedRecipe = await _dbContext.Recipes.FirstAsync(r => r.Id == recipeId);
        Assert.IsGreaterThan(originalModified, updatedRecipe.ModifiedAt);
    }

    [TestMethod]
    public async Task MergeFoodItems_TargetCanonicalNameCollision_ThrowsConflictException()
    {
        var target = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breasts",
            NormalizedName = "chicken breasts",
        };
        var source = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "skinless chicken breast",
            NormalizedName = "skinless chicken breast",
        };
        var unrelated = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breast",
            NormalizedName = "chicken breast",
        };
        _dbContext.FoodItems.AddRange(target, source, unrelated);
        await _dbContext.SaveChangesAsync();

        await Assert.ThrowsAsync<ConflictException>(() =>
            _service.MergeFoodItemsAsync(
                new MergeFoodItemsRequest(
                    TargetFoodItemId: target.Id,
                    SourceFoodItemIds: [source.Id],
                    TargetCanonicalName: "chicken breast"
                )
            )
        );
    }

    [TestMethod]
    public async Task MergeFoodItems_RenameTargetToSourceName_AndKeepDeletedSourceAlias_Succeeds()
    {
        var target = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breasts",
            NormalizedName = "chicken breasts",
        };
        var sourceWithTargetName = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "chicken breast",
            NormalizedName = "chicken breast",
            Aliases =
            [
                new FoodItemAlias
                {
                    Id = Guid.NewGuid(),
                    Alias = "poultry breast",
                    NormalizedAlias = "poultry breast",
                },
            ],
        };
        var sourceTypo = new FoodItem
        {
            Id = Guid.NewGuid(),
            Name = "skiness chicken breast",
            NormalizedName = "skiness chicken breast",
        };
        _dbContext.FoodItems.AddRange(target, sourceWithTargetName, sourceTypo);
        await _dbContext.SaveChangesAsync();

        var result = await _service.MergeFoodItemsAsync(
            new MergeFoodItemsRequest(
                TargetFoodItemId: target.Id,
                SourceFoodItemIds: [sourceWithTargetName.Id, sourceTypo.Id],
                KeepSourceNamesAsAliases: true,
                TargetCanonicalName: "chicken breast",
                ExplicitAliasesToKeep: ["poultry breast"]
            )
        );

        Assert.AreEqual("chicken breast", result.TargetFoodItem.Name);
        Assert.AreEqual(2, result.MergedSourceCount);
        Assert.HasCount(1, result.AddedAliases);
        Assert.AreEqual("poultry breast", result.AddedAliases[0]);
        Assert.IsFalse(await _dbContext.FoodItems.AnyAsync(f => f.Id == sourceWithTargetName.Id));
        Assert.IsFalse(await _dbContext.FoodItems.AnyAsync(f => f.Id == sourceTypo.Id));
    }
}

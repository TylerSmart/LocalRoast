using System.ComponentModel;
using System.Security.Claims;
using App.Core.Exceptions;
using App.Core.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerResourceType]
public sealed class LocalRoastMcpResources(
    IMcpMealAndShoppingService mcpMealAndShoppingService,
    IMcpCookbookService mcpCookbookService,
    IMcpFoodCatalogService mcpFoodCatalogService
)
{
    [McpServerResource(
        UriTemplate = "localroast://meal-plan/current-week",
        Name = "current_week_meal_plan",
        Title = "Current Week Meal Plan",
        MimeType = "application/json"
    )]
    [Description(
        "Current household week meal plan schedule (Sunday through Saturday) including on-deck meals."
    )]
    public async Task<TextResourceContents> GetCurrentWeekMealPlanAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = McpToolResultHelper.BeginUserScope(user);
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.Date);
        var sunday = today.AddDays(-(int)today.DayOfWeek);
        var saturday = sunday.AddDays(6);

        var mealPlan = await mcpMealAndShoppingService.GetMealPlanAsync(
            new McpGetMealPlanRequest(
                StartDate: sunday.ToString("yyyy-MM-dd"),
                EndDate: saturday.ToString("yyyy-MM-dd"),
                IncludeOnDeck: true
            ),
            cancellationToken
        );

        return new TextResourceContents
        {
            Uri = "localroast://meal-plan/current-week",
            MimeType = "application/json",
            Text = McpToolResultHelper.SerializeJson(mealPlan),
        };
    }

    [McpServerResource(
        UriTemplate = "localroast://shopping-lists/active",
        Name = "active_shopping_lists",
        Title = "Active Shopping Lists",
        MimeType = "application/json"
    )]
    [Description(
        "All household shopping lists with active checklist items, checked items, and excluded pantry staples."
    )]
    public async Task<TextResourceContents> GetActiveShoppingListsAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = McpToolResultHelper.BeginUserScope(user);
        var lists = await mcpMealAndShoppingService.GetShoppingListsAsync(
            new McpGetShoppingListsRequest(IncludeItems: true),
            cancellationToken
        );

        return new TextResourceContents
        {
            Uri = "localroast://shopping-lists/active",
            MimeType = "application/json",
            Text = McpToolResultHelper.SerializeJson(lists),
        };
    }

    [McpServerResource(
        UriTemplate = "localroast://cookbook/taxonomy",
        Name = "cookbook_taxonomy",
        Title = "Cookbook Taxonomy",
        MimeType = "application/json"
    )]
    [Description("All household collections, categorized tags, and supported measurement units.")]
    public async Task<TextResourceContents> GetCookbookTaxonomyAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = McpToolResultHelper.BeginUserScope(user);
        var taxonomy = await mcpCookbookService.GetHouseholdTaxonomyAsync(cancellationToken);

        return new TextResourceContents
        {
            Uri = "localroast://cookbook/taxonomy",
            MimeType = "application/json",
            Text = McpToolResultHelper.SerializeJson(taxonomy),
        };
    }

    [McpServerResource(
        UriTemplate = "localroast://catalog/pantry-staples",
        Name = "pantry_staples_catalog",
        Title = "Pantry Staples Catalog",
        MimeType = "application/json"
    )]
    [Description("Canonical food catalog items marked as always-stocked pantry staples.")]
    public async Task<TextResourceContents> GetPantryStaplesCatalogAsync(
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = McpToolResultHelper.BeginUserScope(user);
        var staples = await mcpFoodCatalogService.ListFoodItemsAsync(
            new McpListFoodItemsRequest(IsPantryStaple: true, Page: 1, PageSize: 200),
            cancellationToken
        );

        return new TextResourceContents
        {
            Uri = "localroast://catalog/pantry-staples",
            MimeType = "application/json",
            Text = McpToolResultHelper.SerializeJson(staples),
        };
    }

    [McpServerResource(
        UriTemplate = "localroast://recipes/{slug}",
        Name = "recipe_by_slug",
        Title = "Recipe by Slug",
        MimeType = "application/json"
    )]
    [Description("Full structured recipe details fetched by kebab-case slug.")]
    public async Task<TextResourceContents> GetRecipeBySlugAsync(
        string slug,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = McpToolResultHelper.BeginUserScope(user);
        var detail = await mcpCookbookService.GetRecipeAsync(
            slug: slug,
            cancellationToken: cancellationToken
        );
        if (detail is null)
        {
            throw new NotFoundException($"Recipe '{slug}' not found.");
        }

        return new TextResourceContents
        {
            Uri = $"localroast://recipes/{slug}",
            MimeType = "application/json",
            Text = McpToolResultHelper.SerializeJson(detail),
        };
    }
}

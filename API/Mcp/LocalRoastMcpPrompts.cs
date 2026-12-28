using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerPromptType]
public sealed class LocalRoastMcpPrompts
{
    [McpServerPrompt(Name = "plan-week", Title = "Plan Weekly Meals")]
    [Description(
        "Guide the assistant to plan balanced household dinners for the upcoming week using existing recipes, cook history, and pantry staples."
    )]
    public IEnumerable<PromptMessage> PlanWeek(
        [Description("Optional theme or dietary focus (e.g. 'quick weeknights', 'vegetarian')")]
            string? focus = null,
        [Description("Number of dinners to plan (default 5)")] int days = 5
    )
    {
        var count = Math.Clamp(days, 1, 14);
        var focusClause = string.IsNullOrWhiteSpace(focus)
            ? string.Empty
            : $" with a focus on '{focus.Trim()}'";

        return
        [
            new PromptMessage
            {
                Role = Role.User,
                Content = new TextContentBlock
                {
                    Text =
                        $"Read `localroast://meal-plan/current-week`, `localroast://cookbook/taxonomy`, and `localroast://catalog/pantry-staples`. "
                        + $"Propose {count} dinners{focusClause} drawn from our household cookbook (mix recent favorites and forgotten favorites). "
                        + "Flag any night-before prep cues (marinate, soak, thaw, chill), ask before calling `plan_meals`, and offer to generate the consolidated shopping list afterwards.",
                },
            },
        ];
    }

    [McpServerPrompt(Name = "dinner-prep-timeline", Title = "Dinner Prep Timeline")]
    [Description(
        "Generate a reverse-timed cooking schedule working backwards from target serve time for a recipe and its linked sub-recipes."
    )]
    public IEnumerable<PromptMessage> DinnerPrepTimeline(
        [Description("Recipe title or slug to prepare")] string recipe,
        [Description("Target serve time in HH:mm format (default 18:30)")]
            string? serveTime = "18:30"
    )
    {
        var targetTime = string.IsNullOrWhiteSpace(serveTime) ? "18:30" : serveTime.Trim();
        return
        [
            new PromptMessage
            {
                Role = Role.User,
                Content = new TextContentBlock
                {
                    Text =
                        $"Fetch the recipe '{recipe}' (via `localroast://recipes/{recipe}` if it is a slug, or `search_recipes` + `get_recipe`). "
                        + $"Build a clear minute-by-minute prep and cook timeline working backwards from serving at {targetTime}, including mise en place, oven preheat, active vs passive blocks, and sub-recipe timing.",
                },
            },
        ];
    }

    [McpServerPrompt(Name = "audit-food-catalog", Title = "Audit Food Catalog")]
    [Description(
        "Review likely duplicate canonical food items and pantry-staple hygiene issues across the household catalog."
    )]
    public IEnumerable<PromptMessage> AuditFoodCatalog(
        [Description("Maximum number of duplicate candidate pairs to inspect (default 25)")]
            int limit = 25
    )
    {
        var clamped = Math.Clamp(limit, 1, 100);
        return
        [
            new PromptMessage
            {
                Role = Role.User,
                Content = new TextContentBlock
                {
                    Text =
                        $"Call `find_duplicate_food_items` with limit={clamped} and inspect `localroast://catalog/pantry-staples`. "
                        + "Group the candidates into: (1) safe exact/alias merges, (2) parent/child 'shop-as' families to keep separate, and (3) questionable matches needing user confirmation. Do NOT execute `merge_food_items` until I approve each group.",
                },
            },
        ];
    }
}

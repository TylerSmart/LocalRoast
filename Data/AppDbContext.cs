using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<FoodItem> FoodItems => Set<FoodItem>();

    public DbSet<FoodItemAlias> FoodItemAliases => Set<FoodItemAlias>();

    public DbSet<Recipe> Recipes => Set<Recipe>();

    public DbSet<RecipeIngredient> RecipeIngredients => Set<RecipeIngredient>();

    public DbSet<RecipeIngredientReplacement> RecipeIngredientReplacements =>
        Set<RecipeIngredientReplacement>();

    public DbSet<CatalogEmbedding> CatalogEmbeddings => Set<CatalogEmbedding>();

    public DbSet<RecipeEmbedding> RecipeEmbeddings => Set<RecipeEmbedding>();

    public DbSet<RecipeStep> RecipeSteps => Set<RecipeStep>();

    public DbSet<RecipeStepTimer> RecipeStepTimers => Set<RecipeStepTimer>();

    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<RecipeCollection> RecipeCollections => Set<RecipeCollection>();

    public DbSet<Tag> Tags => Set<Tag>();

    public DbSet<RecipeTag> RecipeTags => Set<RecipeTag>();

    public DbSet<ShareLink> ShareLinks => Set<ShareLink>();

    public DbSet<HouseholdLlmSettings> HouseholdLlmSettings => Set<HouseholdLlmSettings>();

    public DbSet<LlmModelProfile> LlmModelProfiles => Set<LlmModelProfile>();

    public DbSet<LlmConnection> LlmConnections => Set<LlmConnection>();

    public DbSet<LlmModelConfiguration> LlmModelConfigurations => Set<LlmModelConfiguration>();

    public DbSet<IngestionJob> IngestionJobs => Set<IngestionJob>();

    public DbSet<RecipeAttachment> RecipeAttachments => Set<RecipeAttachment>();

    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    public DbSet<McpOAuthClient> McpOAuthClients => Set<McpOAuthClient>();

    public DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes =>
        Set<McpOAuthAuthorizationCode>();

    public DbSet<McpOAuthToken> McpOAuthTokens => Set<McpOAuthToken>();

    public DbSet<MealPlanEntry> MealPlanEntries => Set<MealPlanEntry>();

    public DbSet<MealPlanTemplate> MealPlanTemplates => Set<MealPlanTemplate>();

    public DbSet<MealPlanTemplateItem> MealPlanTemplateItems => Set<MealPlanTemplateItem>();

    public DbSet<ShoppingList> ShoppingLists => Set<ShoppingList>();

    public DbSet<ShoppingListItem> ShoppingListItems => Set<ShoppingListItem>();

    public DbSet<ShoppingListItemSource> ShoppingListItemSources => Set<ShoppingListItemSource>();

    public DbSet<KitchenTimer> KitchenTimers => Set<KitchenTimer>();

    public DbSet<CookLog> CookLogs => Set<CookLog>();

    public DbSet<UserInvite> UserInvites => Set<UserInvite>();

    public DbSet<PushVapidConfiguration> PushVapidConfigurations => Set<PushVapidConfiguration>();

    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    public DbSet<UserNotificationPreference> UserNotificationPreferences =>
        Set<UserNotificationPreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}

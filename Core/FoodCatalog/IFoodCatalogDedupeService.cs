namespace App.Core.FoodCatalog;

public interface IFoodCatalogDedupeService
{
    Task<SuggestDuplicateFoodItemsResponseDto> SuggestDuplicatesAsync(
        SuggestDuplicateFoodItemsRequest request,
        CancellationToken cancellationToken = default
    );
}

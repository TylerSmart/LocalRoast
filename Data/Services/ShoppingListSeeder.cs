using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public static class ShoppingListSeeder
{
    public const string DefaultListName = "Shopping List";
    public const string NormalizedDefaultListName = "shopping list";

    public static async Task EnsureDefaultShoppingListAsync(
        AppDbContext dbContext,
        CancellationToken cancellationToken = default
    )
    {
        var hasDefault = await dbContext.ShoppingLists.AnyAsync(
            l => l.IsDefault,
            cancellationToken
        );
        if (hasDefault)
        {
            return;
        }

        var existingByName = await dbContext.ShoppingLists.FirstOrDefaultAsync(
            l => l.NormalizedName == NormalizedDefaultListName,
            cancellationToken
        );

        if (existingByName is not null)
        {
            existingByName.IsDefault = true;
            existingByName.IsPinned = true;
        }
        else
        {
            dbContext.ShoppingLists.Add(
                new ShoppingList
                {
                    Id = Guid.NewGuid(),
                    Name = DefaultListName,
                    NormalizedName = NormalizedDefaultListName,
                    IsDefault = true,
                    IsPinned = true,
                    CreatedBy = "System",
                    ModifiedBy = "System",
                }
            );
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another concurrent request/startup seeded the default list first.
            var alreadySeeded = await dbContext.ShoppingLists.AnyAsync(
                l => l.IsDefault,
                cancellationToken
            );
            if (!alreadySeeded)
            {
                throw;
            }
        }
    }
}

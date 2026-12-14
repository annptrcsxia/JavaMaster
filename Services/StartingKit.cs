using JavaMaster.Api.Data;
using JavaMaster.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace JavaMaster.Api.Services;

public static class StartingKit
{
    // Gives a new player their starting items.
    public static async Task GiveAsync(AppDbContext db, User user)
    {
        await AddToAsync(db, user);
        await db.SaveChangesAsync();
    }

    // Stages the same items without saving, so a sign-up can commit the account
    // and its kit as one write. The navigation is set instead of the id because
    // the user has no database id until that save.
    public static async Task AddToAsync(AppDbContext db, User user)
    {
        var items = await db.ShopItems.ToListAsync();
        foreach (var (code, qty) in GameRules.StartingItems)
        {
            var item = items.FirstOrDefault(i => string.Equals(i.Code, code, StringComparison.OrdinalIgnoreCase));
            if (item != null)
                db.UserInventory.Add(new UserInventory
                {
                    User = user, ShopItemId = item.Id, Quantity = qty
                });
        }
    }
}

using System;
using System.Collections.Generic;

namespace MarketShoppingList.Services;

/// <summary>The part of a purchase made on one world.</summary>
public sealed record WorldShare(uint? WorldId, int Quantity, long Gil);

/// <summary>
/// Gil for the cheapest Filled units, which may be fewer than asked for, and
/// the worlds they are on, cheapest listing first.
/// </summary>
public sealed record PurchaseCost(long Gil, int Filled, IReadOnlyList<WorldShare> Worlds)
{
    /// <summary>
    /// Fills the quantity from the cheapest listings up. Counts only the units
    /// needed, although the game sells each listing as a whole stack.
    /// </summary>
    public static PurchaseCost Of(IReadOnlyList<Listing> listings, int quantity)
    {
        long gil = 0;
        var filled = 0;
        var worlds = new List<WorldShare>();
        foreach (var listing in listings)
        {
            var take = Math.Min(listing.Quantity, quantity - filled);
            var takeGil = listing.PricePerUnit * take;
            gil += takeGil;
            filled += take;

            var index = worlds.FindIndex(w => w.WorldId == listing.WorldId);
            if (index < 0)
                worlds.Add(new WorldShare(listing.WorldId, take, takeGil));
            else
                worlds[index] = new WorldShare(listing.WorldId, worlds[index].Quantity + take, worlds[index].Gil + takeGil);

            if (filled == quantity)
                break;
        }

        return new PurchaseCost(gil, filled, worlds);
    }
}

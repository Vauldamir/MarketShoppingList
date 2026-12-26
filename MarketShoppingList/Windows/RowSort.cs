using System;
using System.Collections.Generic;
using System.Linq;

namespace MarketShoppingList.Windows;

internal static class RowSort
{
    /// <summary>Sorts by key; rows without one come last in either direction.</summary>
    public static List<T> By<T>(IEnumerable<T> rows, Func<T, IComparable?> key, bool descending)
    {
        var presentFirst = rows.OrderBy(row => key(row) is null);
        return (descending ? presentFirst.ThenByDescending(key) : presentFirst.ThenBy(key)).ToList();
    }
}

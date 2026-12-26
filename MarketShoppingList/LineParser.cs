using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MarketShoppingList;

public sealed record ParsedLine(string Name, int Quantity);

/// <summary>
/// Parses pasted lines into item names with quantities. Supports "2x Name",
/// "Name x2", "Name ×2" and "Name *2". Lines naming the same item (case
/// insensitive) are merged by summing their quantities; the first spelling
/// is kept for display.
/// </summary>
public static partial class LineParser
{
    private const int MaxQuantity = 9999;

    [GeneratedRegex(@"^(\d+)\s*[x×]\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingQty();

    [GeneratedRegex(@"^(.+?)\s*[x×*]\s*(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingQty();

    public static List<ParsedLine> Parse(string text)
    {
        var order = new List<string>();
        var merged = new Dictionary<string, (string Name, int Quantity)>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in text.Split('\n'))
        {
            var name = raw.Trim();
            if (name.Length == 0)
                continue;
            var quantity = 1;

            var leading = LeadingQty().Match(name);
            var trailing = leading.Success ? null : TrailingQty().Match(name);
            if (leading.Success)
            {
                quantity = ParseQty(leading.Groups[1].Value);
                name = leading.Groups[2].Value.Trim();
            }
            else if (trailing is { Success: true })
            {
                quantity = ParseQty(trailing.Groups[2].Value);
                name = trailing.Groups[1].Value.Trim();
            }

            if (merged.TryGetValue(name, out var existing))
            {
                merged[name] = (existing.Name, Math.Min(existing.Quantity + quantity, MaxQuantity));
            }
            else
            {
                merged[name] = (name, quantity);
                order.Add(name);
            }
        }

        var result = new List<ParsedLine>(order.Count);
        foreach (var key in order)
        {
            var (name, quantity) = merged[key];
            result.Add(new ParsedLine(name, quantity));
        }

        return result;
    }

    private static int ParseQty(string digits)
    {
        if (!int.TryParse(digits, out var qty))
            return MaxQuantity; // overflow-length digit runs clamp high
        return Math.Clamp(qty, 1, MaxQuantity);
    }
}

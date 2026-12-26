using System;

namespace MarketShoppingList.Services;

public static class RelativeTime
{
    /// <summary>A short age such as "5m ago"; "unknown" for a missing (zero) time.</summary>
    public static string Format(long unixMilliseconds, DateTimeOffset now)
    {
        if (unixMilliseconds <= 0)
            return "unknown";
        var age = now - DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds);
        return age switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes}m ago",
            { TotalDays: < 1 } => $"{(int)age.TotalHours}h ago",
            _ => $"{(int)age.TotalDays}d ago",
        };
    }
}

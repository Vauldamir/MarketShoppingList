using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace MarketShoppingList.Services;

/// <summary>What the game itself knows about an item.</summary>
public sealed record ItemInfo(uint IconId, string Category, string Description, uint StackSize, bool CanBeHq)
{
    public static ItemInfo? FromGameData(IDataManager dataManager, uint itemId)
    {
        if (dataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } item)
            return null;
        return new ItemInfo(
            item.Icon,
            item.ItemUICategory.ValueNullable?.Name.ExtractText() ?? string.Empty,
            item.Description.ExtractText().Trim(),
            item.StackSize,
            item.CanBeHq);
    }
}

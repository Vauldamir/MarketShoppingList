using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using MarketShoppingList.Services;

namespace MarketShoppingList.Windows;

/// <summary>Listings, recent sales and per-world prices of a single item.</summary>
public sealed class ItemDetailsWindow : Window, IDisposable
{
    private readonly ScopeData scopes;
    private readonly UniversalisClient universalis;
    private readonly LatestTask<ItemDetails?> fetchTask = new();

    private readonly SortableTable<MarketListing> listingsTable;
    private readonly SortableTable<MarketSale> salesTable;
    private readonly SortableTable<WorldSummary> worldsTable;

    private ItemCandidate? item;
    private ItemInfo? info;
    private ScopeOption? scope;
    private ItemDetails? details;
    private string? error;

    private Quality quality;
    private long? typicalNq;
    private long? typicalHq;
    private List<MarketListing> listings = [];
    private List<MarketSale> sales = [];
    private List<WorldSummary> worlds = [];

    public ItemDetailsWindow(ScopeData scopes, UniversalisClient universalis)
        : base("Item Details###MarketShoppingListDetails")
    {
        this.scopes = scopes;
        this.universalis = universalis;

        this.Size = new Vector2(760, 560);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        const ImGuiTableColumnFlags cheapestFirst = ImGuiTableColumnFlags.DefaultSort;
        const ImGuiTableColumnFlags newestFirst =
            ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending;
        this.listingsTable = new SortableTable<MarketListing>(
            "##listings",
            new("World", 2f, l => this.WorldName(l.WorldId), l => this.WorldName(l.WorldId)),
            new("HQ", 0.5f, l => l.Hq, l => l.Hq ? "HQ" : string.Empty),
            new("Price", 1.2f, l => l.PricePerUnit, l => $"{l.PricePerUnit:N0}", cheapestFirst),
            new("Qty", 0.7f, l => l.Quantity, l => $"{l.Quantity:N0}"),
            new("Total", 1.2f, l => l.Total, l => $"{l.Total:N0}"),
            new("vs typical", 1f, l => this.VersusTypical(l) ?? double.MaxValue, l => PercentText(this.VersusTypical(l))),
            new("Retainer", 1.5f, l => l.RetainerName ?? string.Empty, l => l.RetainerName ?? string.Empty),
            new("Updated", 1f, l => this.UpdatedAt(l.WorldId), l => Age(this.UpdatedAt(l.WorldId))));
        this.salesTable = new SortableTable<MarketSale>(
            "##sales",
            new("World", 2f, s => this.WorldName(s.WorldId), s => this.WorldName(s.WorldId)),
            new("HQ", 0.5f, s => s.Hq, s => s.Hq ? "HQ" : string.Empty),
            new("Price", 1.2f, s => s.PricePerUnit, s => $"{s.PricePerUnit:N0}"),
            new("Qty", 0.7f, s => s.Quantity, s => $"{s.Quantity:N0}"),
            new("Sold", 1f, s => s.Timestamp, s => Age(s.Timestamp * 1000), newestFirst));
        this.worldsTable = new SortableTable<WorldSummary>(
            "##worlds",
            new("World", 2f, w => this.WorldName(w.WorldId), w => this.WorldName(w.WorldId)),
            new("Cheapest NQ", 1.2f, w => w.CheapestNq ?? long.MaxValue, w => PriceOrDash(w.CheapestNq), cheapestFirst),
            new("Cheapest HQ", 1.2f, w => w.CheapestHq ?? long.MaxValue, w => PriceOrDash(w.CheapestHq)),
            new("For sale", 1f, w => w.Units, w => $"{w.Units:N0}"),
            new("Updated", 1f, w => w.UpdatedAt, w => Age(w.UpdatedAt)));
    }

    private enum Quality
    {
        All,
        Nq,
        Hq,
    }

    public void Dispose() => this.fetchTask.Dispose();

    public void Show(ItemCandidate newItem, ScopeOption newScope)
    {
        this.item = newItem;
        this.scope = newScope;
        this.info = ItemInfo.FromGameData(Plugin.DataManager, newItem.Id);
        this.quality = Quality.All;
        this.WindowName = $"{newItem.Name}###MarketShoppingListDetails";
        this.IsOpen = true;
        this.BringToFront();
        this.StartFetch(newItem, newScope);
    }

    public override void Draw()
    {
        if (this.item is not { } shownItem || this.scope is not { } shownScope)
            return;

        this.CollectDetails();
        this.DrawHeader(shownItem, shownScope);
        ImGui.Separator();

        if (this.fetchTask.IsPending)
            ImGui.TextColored(Colors.Muted, "Loading…");
        else if (this.error is { } err)
            ImGui.TextColored(Colors.Error, err);
        else if (this.details is not { } shownDetails)
            ImGui.TextColored(Colors.Muted, "Universalis has no data for this item.");
        else
            this.DrawDetails(shownDetails);
    }

    private static string Age(long unixMilliseconds) =>
        RelativeTime.Format(unixMilliseconds, DateTimeOffset.UtcNow);

    private static string PriceOrDash(long? price) => price is { } gil ? $"{gil:N0}" : "—";

    // Joke prices would otherwise fill the column with digits.
    private static string PercentText(double? ratio) =>
        ratio > 9.99 ? ">999%" : $"{ratio:+0%;-0%;0%}";

    private void StartFetch(ItemCandidate newItem, ScopeOption newScope)
    {
        this.details = null;
        this.error = null;
        this.fetchTask.Start(ct => this.universalis.FetchDetailsAsync(newScope.ScopeName, newItem.Id, ct));
    }

    private void CollectDetails()
    {
        if (!this.fetchTask.TryTake(out var result, out var failure))
            return;

        this.details = result;
        if (failure is not null)
        {
            Plugin.Log.Error(failure, "Item details request failed");
            this.error = $"Universalis request failed: {failure.Message}";
        }

        this.typicalNq = result?.TypicalPrice(hq: false);
        this.typicalHq = result?.TypicalPrice(hq: true);
        this.worlds = result?.SummarizeWorlds() ?? [];
        this.ApplyQuality();
    }

    private void ApplyQuality()
    {
        bool Shown(bool hq) => this.quality == Quality.All || hq == (this.quality == Quality.Hq);
        this.listings = this.details?.Listings.Where(l => Shown(l.Hq)).ToList() ?? [];
        this.sales = this.details?.RecentHistory.Where(s => Shown(s.Hq)).ToList() ?? [];
    }

    private void DrawHeader(ItemCandidate shownItem, ScopeOption shownScope)
    {
        if (this.info is { } shownInfo)
        {
            var icon = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(shownInfo.IconId)).GetWrapOrEmpty();
            ImGui.Image(icon.Handle, new Vector2(40, 40) * ImGuiHelpers.GlobalScale);
            ImGui.SameLine();
        }

        ImGui.BeginGroup();
        ImGui.TextColored(Colors.Accent, shownItem.Name);
        if (this.info is { } about)
        {
            var stack = about.StackSize > 1 ? $" · stacks to {about.StackSize:N0}" : string.Empty;
            ImGui.TextColored(Colors.Muted, about.Category + stack);
        }

        ImGui.EndGroup();
        if (this.info is { Description.Length: > 0 } described)
            ImGui.TextWrapped(described.Description);

        ImGui.TextColored(Colors.Muted, shownScope.Label.Trim());
        ImGui.SameLine();
        ImGui.BeginDisabled(this.fetchTask.IsPending);
        if (ImGui.SmallButton("Refresh"))
            this.StartFetch(shownItem, shownScope);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.SmallButton("Open on Universalis"))
            Util.OpenLink($"https://universalis.app/market/{shownItem.Id}");
    }

    private void DrawDetails(ItemDetails shown)
    {
        this.DrawQualitySummary("NQ", false, shown.NqSaleVelocity, this.typicalNq);
        if (this.info?.CanBeHq != false)
            this.DrawQualitySummary("HQ", true, shown.HqSaleVelocity, this.typicalHq);
        else
            ImGui.TextColored(Colors.Muted, "This item has no HQ version.");
        ImGui.TextUnformatted($"For sale: {shown.UnitsForSale:N0} in {shown.Listings.Count:N0} listings");

        if (!ImGui.BeginTabBar("##tabs"))
            return;
        if (ImGui.BeginTabItem("Listings"))
        {
            this.DrawQualityFilter();
            this.listingsTable.Draw(this.listings);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Recent sales"))
        {
            this.DrawQualityFilter();
            this.salesTable.Draw(this.sales);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Worlds"))
        {
            this.worldsTable.Draw(this.worlds);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawQualitySummary(string label, bool hq, double soldPerDay, long? typical)
    {
        var cheapest = this.details?.Listings.FirstOrDefault(l => l.Hq == hq);
        ImGui.TextUnformatted(cheapest is null
            ? $"Cheapest {label}: none listed"
            : $"Cheapest {label}: {cheapest.PricePerUnit:N0} gil x{cheapest.Quantity:N0}, {this.WorldName(cheapest.WorldId)}");
        ImGui.SameLine();
        var typicalText = typical is { } gil ? $"typical sale {gil:N0} gil" : "no recent sales";
        ImGui.TextColored(Colors.Muted, $"{typicalText} · {soldPerDay:N1} sold per day");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Typical is the median of the latest sales, so joke prices do not skew it.");
    }

    private void DrawQualityFilter()
    {
        if (this.info?.CanBeHq == false)
            return;
        var changed = ImGui.RadioButton("All", ref this.quality, Quality.All);
        ImGui.SameLine();
        changed |= ImGui.RadioButton("NQ", ref this.quality, Quality.Nq);
        ImGui.SameLine();
        changed |= ImGui.RadioButton("HQ", ref this.quality, Quality.Hq);
        if (changed)
            this.ApplyQuality();
    }

    private string WorldName(uint? worldId) =>
        this.scope is { } shownScope ? this.scopes.DisplayWorld(worldId, shownScope) : string.Empty;

    private long UpdatedAt(uint? worldId) => this.details?.UpdatedAt(worldId) ?? 0;

    private double? VersusTypical(MarketListing listing) =>
        (listing.Hq ? this.typicalHq : this.typicalNq) is > 0 and var typical
            ? ((double)listing.PricePerUnit / typical) - 1
            : null;
}

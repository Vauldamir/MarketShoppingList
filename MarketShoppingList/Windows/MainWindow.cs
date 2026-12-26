using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using MarketShoppingList.Services;

namespace MarketShoppingList.Windows;

public sealed class MainWindow : Window, IDisposable
{
    private static readonly Vector4 MutedColor = new(0.62f, 0.60f, 0.66f, 1f);
    private static readonly Vector4 AccentColor = new(0.84f, 0.70f, 0.37f, 1f);
    private static readonly Vector4 ErrorColor = new(0.88f, 0.52f, 0.52f, 1f);

    private const int MaxTooltipItems = 10;

    private readonly Plugin plugin;
    private readonly ItemLookup lookup;
    private readonly ScopeData scopes;
    private readonly UniversalisClient universalis;

    private string inputText = string.Empty;
    private ScopeOption scope;

    private List<Row>? rows;
    private PriceFetchResult? prices;
    private bool pricesDirty;
    private string? error;

    // Background work hands its result over through these tasks, which only
    // Draw inspects, so all window state stays on the render thread.
    private Task<List<Row>>? lookupTask;
    private Task<PriceFetchResult>? fetchTask;
    private CancellationTokenSource fetchCts = new();

    public MainWindow(Plugin plugin, ItemLookup lookup, ScopeData scopes, UniversalisClient universalis)
        : base("Market Shopping List##Main")
    {
        this.plugin = plugin;
        this.lookup = lookup;
        this.scopes = scopes;
        this.universalis = universalis;
        this.scope = scopes.Find(plugin.Configuration.Scope);

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public void Dispose()
    {
        this.fetchCts.Cancel();
        this.fetchCts.Dispose();
    }

    public override void Draw()
    {
        this.DrawControls();
        this.UpdateTasks();
        ImGui.Separator();
        if (this.error is { } err)
            ImGui.TextColored(ErrorColor, err);
        this.DrawResults();
    }

    private void DrawControls()
    {
        ImGui.TextUnformatted("Item names, one per line; quantities like \"x2\" are understood.");
        ImGui.InputTextMultiline(
            "##items",
            ref this.inputText,
            16384,
            new Vector2(-1, ImGui.GetTextLineHeight() * 8),
            ImGuiInputTextFlags.CallbackEdit,
            StartNewLineAfterPaste);

        ImGui.SetNextItemWidth(260);
        if (ImGui.BeginCombo("##scope", this.scope.Label.TrimStart()))
        {
            foreach (var option in this.scopes.Options)
            {
                if (ImGui.Selectable(option.Label, option.Value == this.scope.Value)
                    && option.Value != this.scope.Value)
                {
                    this.scope = option;
                    this.plugin.Configuration.Scope = option.Value;
                    this.plugin.Configuration.Save();
                    this.pricesDirty = true;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var busy = this.lookupTask is not null || this.fetchTask is not null;
        ImGui.BeginDisabled(busy || this.inputText.Trim().Length == 0);
        if (ImGui.Button(this.lookupTask is not null ? "Looking up…" : "Search prices"))
            this.StartSearch();
        ImGui.EndDisabled();
    }

    /// <summary>
    /// Lets item names copied in game be pasted one after another. Pasting
    /// anywhere but the end of the list is left alone.
    /// </summary>
    private static int StartNewLineAfterPaste(ImGuiInputTextCallbackDataPtr data)
    {
        var io = ImGui.GetIO();
        var pasted = (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.V))
                     || (io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Insert));
        var text = data.BufTextSpan;
        if (pasted && text.Length > 0 && data.CursorPos == text.Length && text[^1] != (byte)'\n')
            data.InsertChars(data.CursorPos, "\n");
        return 0;
    }

    private void StartSearch()
    {
        var lines = LineParser.Parse(this.inputText);
        if (lines.Count == 0)
            return;

        this.error = null;
        this.prices = null;

        // Sheet scans are cheap but not free; keep the render thread clean.
        this.lookupTask = Task.Run(() =>
            lines.Select(line => new Row(line, this.lookup.Resolve(line.Name))).ToList());
    }

    private void UpdateTasks()
    {
        if (this.lookupTask is { IsCompleted: true } finishedLookup)
        {
            this.lookupTask = null;
            if (finishedLookup.IsCompletedSuccessfully)
            {
                this.rows = finishedLookup.Result;
                this.pricesDirty = true;
            }
            else
            {
                this.ReportFailure("Item lookup failed", finishedLookup.Exception);
            }
        }

        if (this.pricesDirty && this.rows is not null)
            this.StartPriceFetch(this.rows);

        if (this.fetchTask is { IsCompleted: true } finishedFetch)
        {
            this.fetchTask = null;
            if (finishedFetch.IsCompletedSuccessfully)
            {
                this.prices = finishedFetch.Result;
                if (this.prices.LastError is { } partial)
                    Plugin.Log.Warning(partial, "Some Universalis requests failed");
            }
            else
            {
                this.ReportFailure("Universalis request failed", finishedFetch.Exception);
            }
        }
    }

    private void ReportFailure(string what, AggregateException? exception)
    {
        var cause = exception?.InnerException;
        Plugin.Log.Error(cause, what);
        this.error = $"{what}: {cause?.Message}";
    }

    /// <summary>Replaces any fetch still in flight; its result is dropped.</summary>
    private void StartPriceFetch(List<Row> currentRows)
    {
        this.pricesDirty = false;
        this.prices = null;
        this.error = null;
        this.fetchTask = null;
        this.fetchCts.Cancel();
        this.fetchCts.Dispose();
        this.fetchCts = new CancellationTokenSource();

        var ids = currentRows
            .Where(r => r.Chosen is not null)
            .Select(r => r.Chosen!.Id)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return;

        var ct = this.fetchCts.Token;
        var scopeName = this.scope.ScopeName;
        this.fetchTask = Task.Run(() => this.universalis.FetchListingsAsync(scopeName, ids, ct));
    }

    private void DrawResults()
    {
        if (this.rows is not { } currentRows)
            return;

        var ambiguous = currentRows.Count(r => r.Result.Status == ResolveStatus.Ambiguous);
        if (ambiguous > 0)
        {
            ImGui.TextColored(
                MutedColor,
                $"{ambiguous} name(s) matched several items — the shortest match was picked; click a name to change it.");
        }

        if (!ImGui.BeginTable("##results", 3, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Lowest NQ", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Lowest HQ", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableHeadersRow();

        var currentPrices = this.prices;
        foreach (var row in currentRows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            this.DrawItemCell(row);
            this.DrawPriceCells(row, currentPrices);
        }

        this.DrawTotals(currentRows, currentPrices);
        ImGui.EndTable();
    }

    private void DrawItemCell(Row row)
    {
        if (row.Chosen is not { } chosen)
        {
            var message = row.Result.Status switch
            {
                ResolveStatus.Unmarketable => $"“{row.Result.UnmarketableName}” cannot be bought on the market board",
                _ => $"“{row.Line.Name}” — no marketable item found",
            };
            ImGui.TextColored(MutedColor, message);
            return;
        }

        if (row.Result.Candidates.Count > 1)
        {
            // Leave room for the quantity and copy button on the same line.
            var style = ImGui.GetStyle();
            var reserved = style.ItemSpacing.X + ImGui.CalcTextSize("copy").X + (style.FramePadding.X * 2);
            if (row.Line.Quantity > 1)
                reserved += style.ItemSpacing.X + ImGui.CalcTextSize($"x{row.Line.Quantity}").X;
            ImGui.SetNextItemWidth(-reserved);
            if (ImGui.BeginCombo($"##pick{row.Line.Name}", chosen.Name))
            {
                foreach (var candidate in row.Result.Candidates)
                {
                    if (ImGui.Selectable(candidate.Name, candidate.Id == chosen.Id))
                    {
                        row.Chosen = candidate;
                        this.pricesDirty = true;
                    }
                }

                ImGui.EndCombo();
            }
        }
        else
        {
            ImGui.TextUnformatted(chosen.Name);
        }

        if (row.Line.Quantity > 1)
        {
            ImGui.SameLine();
            ImGui.TextColored(AccentColor, $"x{row.Line.Quantity}");
        }

        ImGui.SameLine();
        if (ImGui.SmallButton($"copy##{row.Line.Name}"))
            ImGui.SetClipboardText(chosen.Name);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Copy “{chosen.Name}”");
    }

    private void DrawPriceCells(Row row, PriceFetchResult? currentPrices)
    {
        for (var hq = 0; hq < 2; hq++)
        {
            ImGui.TableNextColumn();
            if (row.Chosen is not { } chosen)
                continue;
            if (this.lookupTask is not null || this.fetchTask is not null)
            {
                ImGui.TextColored(MutedColor, "…");
                continue;
            }

            if (currentPrices is null || !currentPrices.Prices.TryGetValue(chosen.Id, out var itemPrices))
            {
                ImGui.TextColored(MutedColor, "query failed");
                continue;
            }

            var listings = hq == 0 ? itemPrices.Nq : itemPrices.Hq;
            if (listings.Count == 0)
            {
                ImGui.TextColored(MutedColor, "—");
                continue;
            }

            ImGui.TextUnformatted($"{listings[0].PricePerUnit:N0} gil");
            ImGui.SameLine();
            ImGui.TextColored(MutedColor, this.DisplayWorld(listings[0].WorldId));

            if (row.Line.Quantity > 1)
                this.DrawCost(listings, row.Line.Quantity);
        }
    }

    private void DrawCost(IReadOnlyList<Listing> listings, int quantity)
    {
        var cost = PurchaseCost.Of(listings, quantity);
        var isShort = cost.Filled < quantity;

        // At the listing cap the board may hold more than was fetched.
        var shortWord = listings.Count >= UniversalisClient.MaxListings ? "first" : "only";
        var filled = isShort ? $"{shortWord} {cost.Filled} of {quantity}" : $"x{quantity}";
        var across = cost.Worlds.Count > 1 ? $" across {cost.Worlds.Count} worlds" : string.Empty;
        ImGui.TextColored(isShort ? ErrorColor : MutedColor, $"{filled}: {cost.Gil:N0} gil{across}");

        if (cost.Worlds.Count > 1 && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(string.Join('\n', cost.Worlds.Select(
                w => $"{this.DisplayWorld(w.WorldId)}: x{w.Quantity} for {w.Gil:N0} gil")));
        }
    }

    private void DrawTotals(List<Row> currentRows, PriceFetchResult? currentPrices)
    {
        if (currentPrices is null)
            return;

        // Rows can resolve to the same item; they draw on the same listings.
        var wanted = currentRows
            .Where(r => r.Chosen is not null)
            .GroupBy(r => r.Chosen!, r => r.Line.Quantity)
            .ToDictionary(g => g.Key, g => g.Sum());
        if (wanted.Count < 2)
            return;

        // Only items whose full quantity is listed count towards a total.
        long nqTotal = 0, hqTotal = 0;
        List<string> nqExcluded = [], hqExcluded = [];
        foreach (var (item, quantity) in wanted)
        {
            var itemPrices = currentPrices.Prices.GetValueOrDefault(item.Id);
            var nq = PurchaseCost.Of(itemPrices?.Nq ?? [], quantity);
            if (nq.Filled == quantity)
                nqTotal += nq.Gil;
            else
                nqExcluded.Add(item.Name);

            var hq = PurchaseCost.Of(itemPrices?.Hq ?? [], quantity);
            if (hq.Filled == quantity)
                hqTotal += hq.Gil;
            else
                hqExcluded.Add(item.Name);
        }

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted("Total");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Counts only the units you need. Listings sell as whole stacks, so you may pay more.");
        DrawTotalCell(nqTotal, nqExcluded, wanted.Count);
        DrawTotalCell(hqTotal, hqExcluded, wanted.Count);
    }

    private static void DrawTotalCell(long total, List<string> excluded, int items)
    {
        ImGui.TableNextColumn();
        if (excluded.Count == items)
        {
            ImGui.TextColored(MutedColor, "—");
            return;
        }

        ImGui.TextUnformatted($"{total:N0} gil");
        if (excluded.Count == 0)
            return;

        // The names go in a tooltip so the total stays short however many there are.
        ImGui.TextColored(MutedColor, $"{items - excluded.Count} of {items} items");
        if (ImGui.IsItemHovered())
        {
            var names = string.Join('\n', excluded.Take(MaxTooltipItems));
            var more = excluded.Count > MaxTooltipItems ? $"\nand {excluded.Count - MaxTooltipItems} more" : string.Empty;
            ImGui.SetTooltip($"Not in this total:\n{names}{more}");
        }
    }

    private string DisplayWorld(uint? id)
    {
        if (id is not { } worldId)
            return this.scope.Kind == ScopeKind.World ? this.scope.ScopeName : string.Empty;
        var world = this.scopes.WorldNames.GetValueOrDefault(worldId, $"World {worldId}");
        // Region-wide results span several logical DCs; name the DC so the
        // user knows where to travel.
        if (this.scope.Kind == ScopeKind.Region
            && this.scopes.WorldDcNames.TryGetValue(worldId, out var dc))
        {
            return $"{world} ({dc})";
        }

        return world;
    }

    private sealed class Row(ParsedLine line, ResolveResult result)
    {
        public ParsedLine Line { get; } = line;

        public ResolveResult Result { get; } = result;

        public ItemCandidate? Chosen { get; set; } = result.Item;
    }
}

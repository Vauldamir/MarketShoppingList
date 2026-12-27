using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using MarketShoppingList.Services;

namespace MarketShoppingList.Windows;

public sealed class MainWindow : Window, IDisposable
{
    private const int MaxTooltipItems = 10;

    private readonly Plugin plugin;
    private readonly ItemLookup lookup;
    private readonly ScopeData scopes;
    private readonly UniversalisClient universalis;
    private readonly ItemDetailsWindow detailsWindow;

    private string inputText = string.Empty;
    private ScopeOption scope;

    private List<Row>? rows;

    // Prices by item id for the current rows and scope; null until some arrive.
    // Items without a price here are fetched the next time pricesDirty is set.
    private Dictionary<uint, ItemPrices>? prices;
    private bool pricesDirty;
    private string? error;

    private readonly LatestTask<List<Row>> lookupTask = new();
    private readonly LatestTask<PriceFetchResult> fetchTask = new();

    public MainWindow(
        Plugin plugin,
        ItemLookup lookup,
        ScopeData scopes,
        UniversalisClient universalis,
        ItemDetailsWindow detailsWindow)
        : base("Market Shopping List##Main")
    {
        this.plugin = plugin;
        this.lookup = lookup;
        this.scopes = scopes;
        this.universalis = universalis;
        this.detailsWindow = detailsWindow;
        this.scope = scopes.Find(plugin.Configuration.Scope);

        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 400),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public void Dispose()
    {
        this.lookupTask.Dispose();
        this.fetchTask.Dispose();
    }

    public override void Draw()
    {
        this.DrawControls();
        this.UpdateTasks();
        ImGui.Separator();
        if (this.error is { } err)
            ImGui.TextColored(Colors.Error, err);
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
                    this.prices = null;
                    this.pricesDirty = true;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var busy = this.lookupTask.IsPending || this.fetchTask.IsPending;
        ImGui.BeginDisabled(busy || this.inputText.Trim().Length == 0);
        if (ImGui.Button(this.lookupTask.IsPending ? "Looking up…" : "Search prices"))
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
        this.lookupTask.Start(_ => Task.FromResult(
            lines.Select(line => new Row(line, this.lookup.Resolve(line.Name))).ToList()));
    }

    private void UpdateTasks()
    {
        if (this.lookupTask.TryTake(out var newRows, out var lookupError))
        {
            if (lookupError is null)
            {
                KeepChoices(this.rows, newRows!);
                this.rows = newRows;
                this.prices = null;
                this.pricesDirty = true;
            }
            else
            {
                this.ReportFailure("Item lookup failed", lookupError);
            }
        }

        if (this.pricesDirty && this.rows is not null)
            this.StartPriceFetch(this.rows);

        if (this.fetchTask.TryTake(out var newPrices, out var fetchError))
        {
            if (fetchError is not null)
                this.ReportFailure("Universalis request failed", fetchError);
            else if (newPrices is not null)
                this.AddPrices(newPrices);
        }
    }

    /// <summary>Searching the same list again should not mean choosing every item again.</summary>
    private static void KeepChoices(List<Row>? oldRows, List<Row> newRows)
    {
        foreach (var row in newRows.Where(r => r.NeedsChoice))
        {
            var old = oldRows?.Find(r => r.Line.Name.Equals(row.Line.Name, StringComparison.OrdinalIgnoreCase));
            row.Chosen = old?.Chosen;
        }
    }

    private void AddPrices(PriceFetchResult fetched)
    {
        this.prices ??= [];
        foreach (var (id, itemPrices) in fetched.Prices)
            this.prices[id] = itemPrices;
        if (fetched.LastError is { } partial)
            Plugin.Log.Warning(partial, "Some Universalis requests failed");
    }

    private void ReportFailure(string what, Exception cause)
    {
        Plugin.Log.Error(cause, what);
        this.error = $"{what}: {cause.Message}";
    }

    private void StartPriceFetch(List<Row> currentRows)
    {
        this.pricesDirty = false;
        this.error = null;
        this.fetchTask.Cancel();

        var ids = currentRows
            .Where(r => r.Chosen is not null)
            .Select(r => r.Chosen!.Id)
            .Where(id => this.prices?.ContainsKey(id) != true)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return;

        var scopeName = this.scope.ScopeName;
        this.fetchTask.Start(ct => this.universalis.FetchListingsAsync(scopeName, ids, ct));
    }

    private void DrawResults()
    {
        if (this.rows is not { } currentRows)
            return;

        var undecided = currentRows.Count(r => r.NeedsChoice);
        if (undecided > 0)
            ImGui.TextColored(Colors.Error, $"{undecided} name(s) matched several items. Choose which one you want to see its price.");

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
        if (row.Chosen is null && !row.NeedsChoice)
        {
            var message = row.Result.Status switch
            {
                ResolveStatus.Unmarketable => $"“{row.Result.UnmarketableName}” cannot be bought on the market board",
                _ => $"“{row.Line.Name}” — no marketable item found",
            };
            ImGui.TextColored(Colors.Muted, message);
            return;
        }

        var style = ImGui.GetStyle();
        var buttonsWidth = ImGui.CalcTextSize("copy").X + ImGui.CalcTextSize("details").X
                           + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        if (row.Result.Candidates.Count > 1)
        {
            // Leave room for the quantity and buttons on the same line.
            var reserved = style.ItemSpacing.X + buttonsWidth;
            if (row.Line.Quantity > 1)
                reserved += style.ItemSpacing.X + ImGui.CalcTextSize($"x{row.Line.Quantity}").X;
            ImGui.SetNextItemWidth(-reserved);
            if (ImGui.BeginCombo($"##pick{row.Line.Name}", row.Chosen?.Name ?? $"“{row.Line.Name}” — choose an item"))
            {
                foreach (var candidate in row.Result.Candidates)
                {
                    if (ImGui.Selectable(candidate.Name, candidate.Id == row.Chosen?.Id))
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
            ImGui.TextUnformatted(row.Chosen?.Name);
        }

        if (row.Line.Quantity > 1)
        {
            ImGui.SameLine();
            ImGui.TextColored(Colors.Accent, $"x{row.Line.Quantity}");
        }

        if (row.Chosen is not { } chosen)
            return;

        // Right-aligned so the buttons line up from row to row.
        ImGui.SameLine();
        var slack = ImGui.GetContentRegionAvail().X - buttonsWidth;
        if (slack > 0)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + slack);
        if (ImGui.SmallButton($"copy##{row.Line.Name}"))
            ImGui.SetClipboardText(chosen.Name);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"Copy “{chosen.Name}”");

        ImGui.SameLine();
        if (ImGui.SmallButton($"details##{row.Line.Name}"))
            this.detailsWindow.Show(chosen, this.scope);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Show every listing, recent sales and prices by world");
    }

    private void DrawPriceCells(Row row, Dictionary<uint, ItemPrices>? currentPrices)
    {
        for (var hq = 0; hq < 2; hq++)
        {
            ImGui.TableNextColumn();
            if (row.Chosen is not { } chosen)
                continue;
            if (currentPrices is null || !currentPrices.TryGetValue(chosen.Id, out var itemPrices))
            {
                var loading = this.lookupTask.IsPending || this.fetchTask.IsPending || this.pricesDirty;
                ImGui.TextColored(Colors.Muted, loading ? "…" : "query failed");
                continue;
            }

            var listings = hq == 0 ? itemPrices.Nq : itemPrices.Hq;
            if (listings.Count == 0)
            {
                ImGui.TextColored(Colors.Muted, "—");
                continue;
            }

            ImGui.TextUnformatted($"{listings[0].PricePerUnit:N0} gil");
            ImGui.SameLine();
            ImGui.TextColored(Colors.Muted, this.scopes.DisplayWorld(listings[0].WorldId, this.scope));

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
        ImGui.TextColored(isShort ? Colors.Error : Colors.Muted, $"{filled}: {cost.Gil:N0} gil{across}");

        if (cost.Worlds.Count > 1 && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(string.Join('\n', cost.Worlds.Select(
                w => $"{this.scopes.DisplayWorld(w.WorldId, this.scope)}: x{w.Quantity} for {w.Gil:N0} gil")));
        }
    }

    private void DrawTotals(List<Row> currentRows, Dictionary<uint, ItemPrices>? currentPrices)
    {
        if (currentPrices is null)
            return;

        // Rows can resolve to the same item; they draw on the same listings.
        var wanted = currentRows
            .Where(r => r.Chosen is not null)
            .GroupBy(r => r.Chosen!, r => r.Line.Quantity)
            .ToDictionary(g => g.Key, g => g.Sum());
        var undecided = currentRows.Where(r => r.NeedsChoice).Select(r => $"“{r.Line.Name}” (not chosen yet)").ToList();
        var itemCount = wanted.Count + undecided.Count;
        if (itemCount < 2)
            return;

        // Only items whose full quantity is listed count towards a total.
        long nqTotal = 0, hqTotal = 0;
        List<string> nqExcluded = [.. undecided], hqExcluded = [.. undecided];
        foreach (var (item, quantity) in wanted)
        {
            var itemPrices = currentPrices.GetValueOrDefault(item.Id);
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
        DrawTotalCell(nqTotal, nqExcluded, itemCount);
        DrawTotalCell(hqTotal, hqExcluded, itemCount);
    }

    private static void DrawTotalCell(long total, List<string> excluded, int items)
    {
        ImGui.TableNextColumn();
        if (excluded.Count == items)
        {
            ImGui.TextColored(Colors.Muted, "—");
            return;
        }

        ImGui.TextUnformatted($"{total:N0} gil");
        if (excluded.Count == 0)
            return;

        // The names go in a tooltip so the total stays short however many there are.
        ImGui.TextColored(Colors.Muted, $"{items - excluded.Count} of {items} items");
        if (ImGui.IsItemHovered())
        {
            var names = string.Join('\n', excluded.Take(MaxTooltipItems));
            var more = excluded.Count > MaxTooltipItems ? $"\nand {excluded.Count - MaxTooltipItems} more" : string.Empty;
            ImGui.SetTooltip($"Not in this total:\n{names}{more}");
        }
    }

    private sealed class Row(ParsedLine line, ResolveResult result)
    {
        public ParsedLine Line { get; } = line;

        public ResolveResult Result { get; } = result;

        /// <summary>Null when nothing matched, or until the user chooses between several matches.</summary>
        public ItemCandidate? Chosen { get; set; } = result.Item;

        public bool NeedsChoice => this.Result.Status == ResolveStatus.Ambiguous && this.Chosen is null;
    }
}

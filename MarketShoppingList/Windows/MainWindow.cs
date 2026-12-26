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

    private readonly Plugin plugin;
    private readonly ItemLookup lookup;
    private readonly ScopeData scopes;
    private readonly UniversalisClient universalis;

    private string inputText = string.Empty;
    private ScopeOption scope;

    private List<Row>? rows;
    private PriceFetchResult? prices;
    private bool resolving;
    private bool fetchingPrices;
    private bool pricesDirty;
    private string? error;
    private int fetchGeneration;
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
        ImGui.Separator();
        if (this.error is { } err)
            ImGui.TextColored(ErrorColor, err);
        this.DrawResults();
        this.MaybeStartPriceFetch();
    }

    private void DrawControls()
    {
        ImGui.TextUnformatted("Item names, one per line; quantities like \"x2\" are understood.");
        ImGui.InputTextMultiline(
            "##items",
            ref this.inputText,
            16384,
            new Vector2(-1, ImGui.GetTextLineHeight() * 8));

        ImGui.SetNextItemWidth(260);
        if (ImGui.BeginCombo("##scope", this.scope.Label.TrimStart()))
        {
            foreach (var option in this.scopes.Options)
            {
                if (ImGui.Selectable(option.Label, option.Value == this.scope.Value))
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
        var busy = this.resolving || this.fetchingPrices;
        ImGui.BeginDisabled(busy || this.inputText.Trim().Length == 0);
        if (ImGui.Button(this.resolving ? "Looking up…" : "Search prices"))
            this.StartSearch();
        ImGui.EndDisabled();
    }

    private void StartSearch()
    {
        var lines = LineParser.Parse(this.inputText);
        if (lines.Count == 0)
            return;

        this.error = null;
        this.prices = null;
        this.resolving = true;

        // Sheet scans are cheap but not free; keep the render thread clean.
        Task.Run(() =>
        {
            var newRows = new List<Row>(lines.Count);
            foreach (var line in lines)
            {
                var result = this.lookup.Resolve(line.Name);
                newRows.Add(new Row(line, result));
            }

            this.rows = newRows;
            this.resolving = false;
            this.pricesDirty = true;
        });
    }

    private void MaybeStartPriceFetch()
    {
        if (!this.pricesDirty || this.fetchingPrices || this.rows is not { } currentRows)
            return;
        this.pricesDirty = false;

        var ids = currentRows
            .Where(r => r.Chosen is not null)
            .Select(r => r.Chosen!.Id)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
        {
            this.prices = null;
            return;
        }

        this.fetchCts.Cancel();
        this.fetchCts.Dispose();
        this.fetchCts = new CancellationTokenSource();
        var ct = this.fetchCts.Token;
        var generation = ++this.fetchGeneration;
        var scopeSnapshot = this.scope;
        this.fetchingPrices = true;
        this.error = null;

        Task.Run(async () =>
        {
            try
            {
                var result = await this.universalis.FetchLowestPricesAsync(
                    scopeSnapshot.ScopeName, scopeSnapshot.Kind, ids, ct);
                if (generation == this.fetchGeneration)
                    this.prices = result;
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer fetch; its owner updates the state.
            }
            catch (Exception e)
            {
                if (generation == this.fetchGeneration)
                {
                    this.prices = null;
                    this.error = $"Universalis request failed: {e.Message}";
                }
            }
            finally
            {
                if (generation == this.fetchGeneration)
                    this.fetchingPrices = false;
            }
        });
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
            ImGui.SetNextItemWidth(-1);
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
            if (this.fetchingPrices || currentPrices is null)
            {
                ImGui.TextColored(MutedColor, "…");
                continue;
            }

            if (currentPrices.FailedItems.Contains(chosen.Id) || currentPrices.ErrorItems.Contains(chosen.Id))
            {
                ImGui.TextColored(MutedColor, "query failed");
                continue;
            }

            currentPrices.Prices.TryGetValue(chosen.Id, out var itemPrices);
            var price = hq == 0 ? itemPrices?.Nq : itemPrices?.Hq;
            if (price is null)
            {
                ImGui.TextColored(MutedColor, "—");
                continue;
            }

            ImGui.TextUnformatted($"{price.Price:N0} gil");
            ImGui.SameLine();
            ImGui.TextColored(MutedColor, this.DisplayWorld(price));
        }
    }

    private void DrawTotals(List<Row> currentRows, PriceFetchResult? currentPrices)
    {
        if (currentPrices is null || this.fetchingPrices)
            return;
        var priced = currentRows.Where(r => r.Chosen is not null).ToList();
        if (priced.Count < 2)
            return;

        long nqTotal = 0, hqTotal = 0;
        int nqCovered = 0, hqCovered = 0;
        foreach (var row in priced)
        {
            currentPrices.Prices.TryGetValue(row.Chosen!.Id, out var itemPrices);
            if (itemPrices?.Nq is { } nq)
            {
                nqTotal += nq.Price * row.Line.Quantity;
                nqCovered++;
            }

            if (itemPrices?.Hq is { } hq)
            {
                hqTotal += hq.Price * row.Line.Quantity;
                hqCovered++;
            }
        }

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted("Total");
        DrawTotalCell(nqTotal, nqCovered, priced.Count);
        DrawTotalCell(hqTotal, hqCovered, priced.Count);
    }

    private static void DrawTotalCell(long total, int covered, int rows)
    {
        ImGui.TableNextColumn();
        if (covered == 0)
        {
            ImGui.TextColored(MutedColor, "—");
            return;
        }

        ImGui.TextUnformatted($"{total:N0} gil");
        if (covered < rows)
            ImGui.TextColored(MutedColor, $"{covered} of {rows} items");
    }

    private string DisplayWorld(LowestPrice price)
    {
        if (price.WorldId is not { } worldId)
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

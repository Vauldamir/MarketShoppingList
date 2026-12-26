using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace MarketShoppingList.Windows;

/// <summary>A column: how a row sorts and what its cell says.</summary>
internal sealed record Column<T>(
    string Header,
    float Weight,
    Func<T, IComparable> SortKey,
    Func<T, string> Text,
    ImGuiTableColumnFlags Flags = ImGuiTableColumnFlags.None);

/// <summary>
/// A scrolling table sorted by clicking its headers. Only visible rows are
/// drawn, since a busy item can have thousands of listings.
/// </summary>
internal sealed class SortableTable<T>(string id, params Column<T>[] columns)
{
    private IReadOnlyList<T>? source;
    private List<T> sorted = [];

    /// <summary>Re-sorts only for a new list instance or a header click.</summary>
    public void Draw(IReadOnlyList<T> rows)
    {
        const ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY
                                      | ImGuiTableFlags.Sortable | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable(id, columns.Length, flags, new Vector2(0, -1)))
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        foreach (var column in columns)
            ImGui.TableSetupColumn(column.Header, column.Flags | ImGuiTableColumnFlags.WidthStretch, column.Weight);
        ImGui.TableHeadersRow();
        this.UpdateSort(rows);

        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(this.sorted.Count);
        while (clipper.Step())
        {
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                ImGui.TableNextRow();
                foreach (var column in columns)
                {
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(column.Text(this.sorted[i]));
                }
            }
        }

        clipper.End();
        clipper.Destroy();
        ImGui.EndTable();
    }

    private void UpdateSort(IReadOnlyList<T> rows)
    {
        var specs = ImGui.TableGetSortSpecs();
        var dirty = !specs.IsNull && specs.SpecsDirty;
        if (ReferenceEquals(rows, this.source) && !dirty)
            return;

        this.source = rows;
        if (specs.IsNull || specs.SpecsCount == 0)
        {
            this.sorted = rows.ToList();
            return;
        }

        var key = columns[specs.Specs.ColumnIndex].SortKey;
        this.sorted = (specs.Specs.SortDirection == ImGuiSortDirection.Descending
            ? rows.OrderByDescending(key)
            : rows.OrderBy(key)).ToList();
        specs.SpecsDirty = false;
    }
}

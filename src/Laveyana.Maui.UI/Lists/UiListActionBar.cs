using Microsoft.Maui;
using Microsoft.Maui.Controls;

namespace Laveyana.Maui.UI.Lists;

/// <summary>Orders a list's sort, search settings, query field and optional edit action.</summary>
public sealed class UiListActionBar : Grid
{
    /// <summary>Places application-themed controls in one row. The query fills the remaining width.</summary>
    public UiListActionBar(View sort, View searchSettings, Entry query, View? edit = null)
    {
        ColumnSpacing = 4;
        ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star)];
        this.Add(sort);
        this.Add(searchSettings, 1);
        this.Add(query, 2);
        if (edit is null) return;
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        this.Add(edit, 3);
    }
}

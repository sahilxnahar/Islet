// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Windows;
using System.Windows.Controls;
using Islet.Core;

namespace Islet.Modules.Storage;

/// <summary>The map with the list beside it, or under it where the window is narrow.</summary>
internal sealed class Pair : Grid
{
    private const double Narrow = 620;
    private readonly ColumnDefinition _side = new();
    private readonly RowDefinition _under = new() { Height = GridLength.Auto };

    internal Pair(MapView map, ItemList list, double height)
    {
        Map = map;
        List = list;
        map.Height = height;
        list.Height = height;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        ColumnDefinitions.Add(_side);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(_under);
        Children.Add(map);
        Children.Add(list);
        Margin = new Thickness(0, Space.Md, 0, 0);
        Lay(wide: true);
        SizeChanged += (_, e) => Lay(e.NewSize.Width >= Narrow);

        map.Chosen += item => List.Select(item.Key);
    }

    internal MapView Map { get; }

    internal ItemList List { get; }

    private void Lay(bool wide)
    {
        _side.Width = wide ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        SetColumn(List, wide ? 1 : 0);
        SetRow(List, wide ? 0 : 1);
        List.Margin = wide ? new Thickness(Space.Md, 0, 0, 0) : new Thickness(0, Space.Md, 0, 0);
    }

    internal void Show(IReadOnlyList<Item> items, bool mayMove = true)
    {
        List.Show(items, mayMove);
        Map.Show(items);
        Map.Selected = List.Current?.Key;
    }
}

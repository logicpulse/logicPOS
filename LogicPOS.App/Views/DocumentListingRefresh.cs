using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LogicPOS.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

internal static class DocumentListingRefresh
{
    private static readonly TimeSpan CloudRefreshInterval = TimeSpan.FromSeconds(15);
    private static event Action<Control>? Changed;

    public static void NotifyChanged(Control source) => Changed?.Invoke(source);

    public static void Attach(Control listing, Func<Task> reload, Func<bool> canPoll, Func<Task> poll, Func<bool>? isRelevant = null)
    {
        var timer = new DispatcherTimer { Interval = CloudRefreshInterval };
        var polling = false;

        void OnChanged(Control source)
        {
            if (source != listing && listing.IsEffectivelyVisible && (isRelevant?.Invoke() ?? true))
            {
                _ = reload();
            }
        }

        timer.Tick += async (_, _) =>
        {
            if (polling || listing.IsEffectivelyVisible == false || canPoll() == false)
            {
                return;
            }

            polling = true;
            var anchor = Capture(listing);
            try
            {
                await poll();
                if (listing.IsEffectivelyVisible)
                {
                    await Dispatcher.UIThread.InvokeAsync(() => Restore(listing, anchor), DispatcherPriority.Render);
                }
            }
            finally
            {
                polling = false;
            }
        };

        listing.AttachedToVisualTree += (_, _) =>
        {
            Changed += OnChanged;
            var configuration = AppComposition.Services?.GetService<IConfiguration>();
            if (bool.TryParse(configuration?["DatabaseSettings:UseCloud"], out var useCloud) && useCloud)
            {
                timer.Start();
            }
        };
        listing.DetachedFromVisualTree += (_, _) =>
        {
            timer.Stop();
            Changed -= OnChanged;
        };
    }

    private sealed class ViewAnchor
    {
        public SelectorAnchor[] Selectors { get; init; } = [];
        public string? FocusKey { get; init; }
    }

    private sealed class SelectorAnchor
    {
        public required string Key { get; init; }
        public bool Grid { get; init; }
        public Guid? CurrentId { get; init; }
        public int CurrentIndex { get; init; }
        public Guid[] SelectedIds { get; init; } = [];
        public int[] SelectedIndices { get; init; } = [];
        public bool IdsComplete { get; init; }
        public Vector[] Offsets { get; init; } = [];
    }

    private static ViewAnchor Capture(Control listing)
    {
        var selectors = new List<SelectorAnchor>();
        string? focusKey = null;
        var focused = TopLevel.GetTopLevel(listing)?.FocusManager?.GetFocusedElement() as Visual;
        var grids = listing.GetVisualDescendants().OfType<DataGrid>().ToList();
        for (var index = 0; index < grids.Count; index++)
        {
            var grid = grids[index];
            var anchor = CaptureGrid(grid, index);
            selectors.Add(anchor);
            if (focused is not null && (ReferenceEquals(focused, grid) || grid.IsVisualAncestorOf(focused)))
            {
                focusKey = anchor.Key;
            }
        }

        var lists = listing.GetVisualDescendants().OfType<ListBox>().ToList();
        for (var index = 0; index < lists.Count; index++)
        {
            var list = lists[index];
            var anchor = CaptureList(list, index);
            selectors.Add(anchor);
            if (focused is not null && (ReferenceEquals(focused, list) || list.IsVisualAncestorOf(focused)))
            {
                focusKey = anchor.Key;
            }
        }

        return new ViewAnchor { Selectors = selectors.ToArray(), FocusKey = focusKey };
    }

    private static SelectorAnchor CaptureGrid(DataGrid grid, int index)
    {
        var selected = new List<object>();
        foreach (var item in grid.SelectedItems)
        {
            if (item is not null)
            {
                selected.Add(item);
            }
        }

        var read = ReadSelection(grid.ItemsSource, selected, grid.SelectedItem, grid.SelectedIndex);
        return new SelectorAnchor
        {
            Key = Key(grid, index),
            Grid = true,
            CurrentId = read.CurrentId,
            CurrentIndex = read.CurrentIndex,
            SelectedIds = read.Ids,
            SelectedIndices = read.Indices,
            IdsComplete = read.Complete,
            Offsets = Offsets(grid)
        };
    }

    private static SelectorAnchor CaptureList(ListBox list, int index)
    {
        var selected = new List<object>();
        if (list.SelectedItem is not null)
        {
            selected.Add(list.SelectedItem);
        }

        var read = ReadSelection(list.ItemsSource ?? list.Items, selected, list.SelectedItem, list.SelectedIndex);
        return new SelectorAnchor
        {
            Key = Key(list, index),
            Grid = false,
            CurrentId = read.CurrentId,
            CurrentIndex = read.CurrentIndex,
            SelectedIds = read.Ids,
            SelectedIndices = read.Indices,
            IdsComplete = read.Complete,
            Offsets = Offsets(list)
        };
    }

    private static void Restore(Control listing, ViewAnchor anchor)
    {
        var grids = listing.GetVisualDescendants().OfType<DataGrid>().ToList();
        var lists = listing.GetVisualDescendants().OfType<ListBox>().ToList();
        foreach (var selector in anchor.Selectors)
        {
            if (selector.Grid)
            {
                var grid = grids.FirstOrDefault(item => Key(item, grids.IndexOf(item)) == selector.Key);
                if (grid is not null)
                {
                    RestoreGrid(grid, selector);
                }
            }
            else
            {
                var list = lists.FirstOrDefault(item => Key(item, lists.IndexOf(item)) == selector.Key);
                if (list is not null)
                {
                    RestoreList(list, selector);
                }
            }
        }

        if (anchor.FocusKey is not null && ShouldRestoreFocus(listing, anchor.FocusKey))
        {
            Find(listing, anchor.FocusKey)?.Focus();
        }

        ApplyScroll(listing, anchor);
        Dispatcher.UIThread.Post(() => ApplyScroll(listing, anchor), DispatcherPriority.Background);
    }

    private static void ApplyScroll(Control listing, ViewAnchor anchor)
    {
        if (listing.IsEffectivelyVisible == false)
        {
            return;
        }

        var grids = listing.GetVisualDescendants().OfType<DataGrid>().ToList();
        var lists = listing.GetVisualDescendants().OfType<ListBox>().ToList();
        foreach (var selector in anchor.Selectors)
        {
            Control? host = selector.Grid
                ? grids.FirstOrDefault(item => Key(item, grids.IndexOf(item)) == selector.Key)
                : lists.FirstOrDefault(item => Key(item, lists.IndexOf(item)) == selector.Key);
            if (host is not null)
            {
                ApplyOffsets(host, selector.Offsets);
            }
        }
    }

    private static void RestoreGrid(DataGrid grid, SelectorAnchor anchor)
    {
        if (anchor.IdsComplete == false && anchor.SelectedIndices.Length > 0 && grid.SelectedIndex < 0)
        {
            RestoreIndices(grid.SelectedItems, Rows(grid.ItemsSource), anchor.SelectedIndices);
        }
        else if (anchor.SelectedIds.Length > 0 && SameIds(grid.SelectedItems, anchor.SelectedIds) == false)
        {
            grid.SelectedItems.Clear();
            foreach (var row in Rows(grid.ItemsSource))
            {
                if (TryRowId(row) is Guid id && anchor.SelectedIds.Contains(id))
                {
                    grid.SelectedItems.Add(row);
                }
            }
        }
        else if (anchor.SelectedIds.Length == 0 && grid.SelectedIndex < 0 && anchor.CurrentIndex >= 0)
        {
            var rows = Rows(grid.ItemsSource).ToList();
            if (anchor.CurrentIndex < rows.Count)
            {
                grid.SelectedItem = rows[anchor.CurrentIndex];
            }
        }
    }

    private static void RestoreList(ListBox list, SelectorAnchor anchor)
    {
        var rows = Rows(list.ItemsSource ?? list.Items).ToList();
        if (rows.Count == 0)
        {
            return;
        }

        if (anchor.IdsComplete && anchor.CurrentId is Guid current && TryRowId(list.SelectedItem) != current)
        {
            var match = rows.FirstOrDefault(row => TryRowId(row) == current);
            if (match is not null)
            {
                list.SelectedItem = match;
            }
        }
        else if (anchor.IdsComplete == false && list.SelectedIndex < 0 && anchor.CurrentIndex >= 0 && anchor.CurrentIndex < rows.Count)
        {
            list.SelectedIndex = anchor.CurrentIndex;
        }
    }

    private static void RestoreIndices(IList selected, List<object?> rows, int[] indices)
    {
        selected.Clear();
        foreach (var index in indices)
        {
            if (index >= 0 && index < rows.Count && rows[index] is not null)
            {
                selected.Add(rows[index]);
            }
        }
    }

    private static bool ShouldRestoreFocus(Control listing, string focusKey)
    {
        var focused = TopLevel.GetTopLevel(listing)?.FocusManager?.GetFocusedElement();
        if (focused is not Visual visual || ReferenceEquals(visual, listing))
        {
            return true;
        }

        var host = Find(listing, focusKey);
        if (host is null)
        {
            return false;
        }

        if (listing.IsVisualAncestorOf(visual) == false)
        {
            return true;
        }

        return ReferenceEquals(visual, host) || host.IsVisualAncestorOf(visual);
    }

    private static Control? Find(Control listing, string key)
    {
        var grids = listing.GetVisualDescendants().OfType<DataGrid>().ToList();
        var grid = grids.FirstOrDefault(item => Key(item, grids.IndexOf(item)) == key);
        if (grid is not null)
        {
            return grid;
        }

        var lists = listing.GetVisualDescendants().OfType<ListBox>().ToList();
        return lists.FirstOrDefault(item => Key(item, lists.IndexOf(item)) == key);
    }

    private static string Key(Control control, int index)
    {
        var name = string.IsNullOrEmpty(control.Name) ? "#" + index : control.Name;
        return control.GetType().Name + ":" + name;
    }

    private static (Guid[] Ids, bool Complete, int[] Indices, Guid? CurrentId, int CurrentIndex) ReadSelection(
        IEnumerable? rows,
        IReadOnlyList<object> selected,
        object? current,
        int currentIndex)
    {
        var ids = new List<Guid>();
        var complete = true;
        foreach (var item in selected)
        {
            if (TryRowId(item) is Guid id)
            {
                ids.Add(id);
            }
            else
            {
                complete = false;
            }
        }

        var indices = new List<int>();
        if (rows is not null)
        {
            var chosen = new HashSet<object>(selected);
            var index = 0;
            foreach (var row in rows)
            {
                if (row is not null && chosen.Contains(row))
                {
                    indices.Add(index);
                }

                index++;
            }
        }

        return (ids.ToArray(), complete, indices.ToArray(), TryRowId(current), currentIndex);
    }

    private static bool SameIds(IEnumerable selected, Guid[] ids)
    {
        var current = new List<Guid>();
        foreach (var item in selected)
        {
            if (TryRowId(item) is not Guid id)
            {
                return false;
            }

            current.Add(id);
        }

        if (current.Count != ids.Length)
        {
            return false;
        }

        foreach (var id in ids)
        {
            if (current.Contains(id) == false)
            {
                return false;
            }
        }

        return true;
    }

    private static List<object?> Rows(IEnumerable? source)
    {
        var rows = new List<object?>();
        if (source is null)
        {
            return rows;
        }

        foreach (var row in source)
        {
            rows.Add(row);
        }

        return rows;
    }

    private static Guid? TryRowId(object? item)
    {
        if (item is null)
        {
            return null;
        }

        var type = item.GetType();
        if (type.GetProperty("Id")?.GetValue(item) is Guid id)
        {
            return id;
        }

        var source = type.GetProperty("Source")?.GetValue(item);
        if (source?.GetType().GetProperty("Id")?.GetValue(source) is Guid sourceId)
        {
            return sourceId;
        }

        return null;
    }

    private static Vector[] Offsets(Control host)
        => host.GetVisualDescendants().OfType<ScrollViewer>().Select(viewer => viewer.Offset).ToArray();

    private static void ApplyOffsets(Control host, Vector[] offsets)
    {
        var viewers = host.GetVisualDescendants().OfType<ScrollViewer>().ToList();
        var count = Math.Min(viewers.Count, offsets.Length);
        for (var index = 0; index < count; index++)
        {
            viewers[index].Offset = offsets[index];
        }
    }
}

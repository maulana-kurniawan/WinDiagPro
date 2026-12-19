using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WinDiagPro.Services;

/// <summary>
/// Rock-solid responsive layout utilities for WinUI 3 pages.
/// Handles bidirectional resizing (wide -> narrow -> wide, maximize/restore, sidebar collapse/expand)
/// without stale Grid/ScrollViewer measure caches by syncing RootStack.Width to exact ScrollViewer ViewportWidth,
/// coalescing Grid reflows onto a clean UI tick, resetting ColumnSpan/RowSpan, and invalidating measure/arrange.
/// </summary>
public static class ResponsiveLayoutHelper
{
    /// <summary>
    /// Attaches a coalesced responsive resize dispatcher to a Page + root StackPanel.
    /// Guarantees layout reflow runs cleanly on Loaded, SizeChanged, and ScrollViewer viewport changes
    /// in either direction (shrinking OR expanding back wide).
    /// </summary>
    public static void AttachResponsiveHandler(Page page, StackPanel rootStack, Action<double> applyLayout)
    {
        bool pending = false;
        double lastAppliedWidth = -1;

        var scrollViewer = page.Content as ScrollViewer;
        if (scrollViewer is not null)
        {
            scrollViewer.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            scrollViewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scrollViewer.HorizontalScrollMode = ScrollMode.Disabled;
        }
        rootStack.HorizontalAlignment = HorizontalAlignment.Left;

        void ScheduleApply(bool force = false)
        {
            if (force) lastAppliedWidth = -1;
            if (pending) return;
            pending = true;

            page.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
            {
                pending = false;

                double rawW = scrollViewer is not null && scrollViewer.ViewportWidth > 0
                    ? scrollViewer.ViewportWidth
                    : (scrollViewer is not null && scrollViewer.ActualWidth > 0
                        ? scrollViewer.ActualWidth
                        : page.ActualWidth);

                double w = Math.Floor(rawW);
                if (w <= 0) return;

                if (Math.Abs(w - lastAppliedWidth) < 1.0) return;
                lastAppliedWidth = w;

                // Explicitly lock RootStack to the exact available viewport width so cards can NEVER
                // get stuck at a previous narrow width when widening back out OR overflow past the right edge.
                rootStack.Width = w;
                ApplyPagePadding(rootStack, w);
                applyLayout(w);

                rootStack.InvalidateMeasure();
                rootStack.InvalidateArrange();
                if (scrollViewer is not null)
                {
                    scrollViewer.InvalidateMeasure();
                    scrollViewer.InvalidateArrange();
                }
                page.UpdateLayout();
            });
        }

        page.Loaded += (_, _) => ScheduleApply(force: true);
        page.SizeChanged += (_, _) => ScheduleApply();
        if (scrollViewer is not null)
        {
            scrollViewer.SizeChanged += (_, _) => ScheduleApply();
        }
    }

    /// <summary>
    /// Arranges a 2-part header or split container either side-by-side (wide) or stacked vertically (narrow).
    /// </summary>
    public static void ApplyTwoPartSplit(
        Grid grid,
        FrameworkElement first,
        FrameworkElement second,
        bool isStacked,
        GridLength wideFirstCol,
        GridLength wideSecondCol,
        double colSpacing = 16,
        double rowSpacing = 14)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();

        Grid.SetColumnSpan(first, 1);
        Grid.SetRowSpan(first, 1);
        Grid.SetColumnSpan(second, 1);
        Grid.SetRowSpan(second, 1);

        if (isStacked)
        {
            grid.ColumnSpacing = 0;
            grid.RowSpacing = rowSpacing;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(first, 0);
            Grid.SetColumn(first, 0);
            Grid.SetRow(second, 1);
            Grid.SetColumn(second, 0);
        }
        else
        {
            grid.ColumnSpacing = colSpacing;
            grid.RowSpacing = 0;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = wideFirstCol });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = wideSecondCol });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(first, 0);
            Grid.SetColumn(first, 0);
            Grid.SetRow(second, 0);
            Grid.SetColumn(second, 1);
        }

        first.InvalidateMeasure();
        second.InvalidateMeasure();
        grid.InvalidateMeasure();
        grid.InvalidateArrange();
    }

    /// <summary>
    /// Reflows an ordered list of items (buttons, KPI cards, metrics) into the requested number of columns.
    /// Set useAutoColumns=true when horizontal items should size to content (e.g. tab buttons).
    /// </summary>
    public static void ApplyUniformGrid(
        Grid grid,
        IReadOnlyList<FrameworkElement> items,
        int columns,
        double colSpacing = 12,
        double rowSpacing = 12,
        bool useAutoColumns = false)
    {
        columns = Math.Max(1, columns);
        int rows = (items.Count + columns - 1) / columns;

        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        grid.ColumnSpacing = columns > 1 ? colSpacing : 0;
        grid.RowSpacing = rows > 1 ? rowSpacing : 0;

        for (int c = 0; c < columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = useAutoColumns ? GridLength.Auto : new GridLength(1, GridUnitType.Star)
            });
        }

        for (int r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (int i = 0; i < items.Count; i++)
        {
            Grid.SetColumnSpan(items[i], 1);
            Grid.SetRowSpan(items[i], 1);
            Grid.SetRow(items[i], i / columns);
            Grid.SetColumn(items[i], i % columns);
            items[i].InvalidateMeasure();
        }

        grid.InvalidateMeasure();
        grid.InvalidateArrange();
    }

    /// <summary>
    /// Adjusts root page StackPanel padding gracefully for narrow vs standard/wide views.
    /// </summary>
    public static void ApplyPagePadding(StackPanel rootPanel, double availableWidth)
    {
        rootPanel.Padding = availableWidth < 680
            ? new Thickness(14, 14, 14, 24)
            : availableWidth < 900
                ? new Thickness(20, 16, 20, 28)
                : new Thickness(26, 20, 26, 32);
    }
}
